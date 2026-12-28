using Content.Shared._KS14.Fluidmos.Vapor;
using Content.Shared.Chunking;
using Microsoft.Extensions.ObjectPool;
using Robust.Server.Player;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.Player;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Server._KS14.Fluidmos.Vapor;

/// <summary>
///     Sends each player the chunks of <see cref="KsVaporHazeComponent"/> in range that they don't have as they are now, and
///         nothing when there are none.
/// </summary>
public sealed partial class KsVaporHazeSenderSystem : EntitySystem
{
    [Dependency] private ChunkingSystem _chunkingSystem = default!;
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private EntityQuery<KsVaporHazeComponent> _hazeQuery = default!;

    private readonly ObjectPool<HashSet<Vector2i>> _indexPool = new DefaultObjectPool<HashSet<Vector2i>>(new DefaultPooledObjectPolicy<HashSet<Vector2i>>());
    private readonly ObjectPool<Dictionary<NetEntity, HashSet<Vector2i>>> _rangePool =
        new DefaultObjectPool<Dictionary<NetEntity, HashSet<Vector2i>>>(new DefaultPooledObjectPolicy<Dictionary<NetEntity, HashSet<Vector2i>>>());

    /// <summary>
    ///     The chunks each player has, by grid, and the <see cref="KsVaporHazeChunk.LastUpdate"/> they had when sent.
    /// </summary>
    private readonly Dictionary<ICommonSession, Dictionary<NetEntity, Dictionary<Vector2i, GameTick>>> _sent = new();

    private readonly List<Entity<KsVaporHazeComponent>> _hazyGrids = new();
    private bool _pvsEnabled;

    public override void Initialize()
    {
        base.Initialize();

        Subs.CVar(_configurationManager, CVars.NetPVS, value => _pvsEnabled = value, invokeImmediately: true);
        _playerManager.PlayerStatusChanged += OnPlayerStatusChanged;
    }

    public override void Shutdown()
    {
        base.Shutdown();

        _playerManager.PlayerStatusChanged -= OnPlayerStatusChanged;
    }

    /// <summary>
    ///     Whoever leaves or comes back has nothing.
    /// </summary>
    private void OnPlayerStatusChanged(object? sender, SessionStatusEventArgs args)
    {
        if (args.NewStatus != SessionStatus.InGame)
            _sent.Remove(args.Session);
    }

    public void SendUpdates()
    {
        _hazyGrids.Clear();
        var query = AllEntityQuery<KsVaporHazeComponent>();
        while (query.MoveNext(out var gridUid, out var hazeComponent))
        {
            if (hazeComponent.Chunks.Count > 0)
                _hazyGrids.Add((gridUid, hazeComponent));
        }

        if (_hazyGrids.Count == 0 && _sent.Count == 0)
            return;

        foreach (var session in _playerManager.Sessions)
        {
            if (session.Status == SessionStatus.InGame)
                SendUpdate(session);
        }
    }

    private void SendUpdate(ICommonSession session)
    {
        if (!_sent.TryGetValue(session, out var sent))
            sent = new();

        var range = _pvsEnabled
            ? _chunkingSystem.GetChunksForSession(session, KsVaporHazeChunk.Size, _indexPool, _rangePool)
            : null;

        var update = new KsVaporHazeUpdateEvent();
        foreach (var grid in _hazyGrids)
        {
            CollectUpdated(grid, range, sent, update);
        }

        CollectRemoved(range, sent, update);
        Return(range);

        if (sent.Count > 0)
            _sent[session] = sent;
        else
            _sent.Remove(session);

        if (update.Updated.Count > 0 || update.Removed.Count > 0)
            RaiseNetworkEvent(update, session.Channel);
    }

    private void CollectUpdated(Entity<KsVaporHazeComponent> grid, Dictionary<NetEntity, HashSet<Vector2i>>? range,
        Dictionary<NetEntity, Dictionary<Vector2i, GameTick>> sent, KsVaporHazeUpdateEvent update)
    {
        var gridNetEntity = GetNetEntity(grid.Owner);
        foreach (var (index, chunk) in grid.Comp.Chunks)
        {
            if (!InRange(range, gridNetEntity, index))
                continue;

            var sentChunks = sent.GetOrNew(gridNetEntity);
            if (sentChunks.TryGetValue(index, out var sentUpdate) && sentUpdate == chunk.LastUpdate)
                continue;

            sentChunks[index] = chunk.LastUpdate;
            update.Updated.GetOrNew(gridNetEntity).Add(chunk);
        }
    }

    private void CollectRemoved(Dictionary<NetEntity, HashSet<Vector2i>>? range,
        Dictionary<NetEntity, Dictionary<Vector2i, GameTick>> sent, KsVaporHazeUpdateEvent update)
    {
        foreach (var (gridNetEntity, sentChunks) in sent)
        {
            if (!TryGetEntity(gridNetEntity, out var gridUid))
            {
                sent.Remove(gridNetEntity);
                continue;
            }

            _hazeQuery.TryComp(gridUid, out var hazeComponent);
            foreach (var index in sentChunks.Keys)
            {
                if (hazeComponent?.Chunks.ContainsKey(index) == true && InRange(range, gridNetEntity, index))
                    continue;

                sentChunks.Remove(index);
                update.Removed.GetOrNew(gridNetEntity).Add(index);
            }

            if (sentChunks.Count == 0)
                sent.Remove(gridNetEntity);
        }
    }

    private static bool InRange(Dictionary<NetEntity, HashSet<Vector2i>>? range, NetEntity gridNetEntity, Vector2i index)
    {
        return range == null || range.TryGetValue(gridNetEntity, out var indices) && indices.Contains(index);
    }

    private void Return(Dictionary<NetEntity, HashSet<Vector2i>>? range)
    {
        if (range == null)
            return;

        foreach (var indices in range.Values)
        {
            indices.Clear();
            _indexPool.Return(indices);
        }

        range.Clear();
        _rangePool.Return(range);
    }
}
