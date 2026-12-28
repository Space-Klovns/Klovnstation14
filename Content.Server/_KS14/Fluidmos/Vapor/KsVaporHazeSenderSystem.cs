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

    /// <summary>
    ///     What the player at hand gets. Kept for the next one while it is empty.
    /// </summary>
    private KsVaporHazeUpdateEvent _update = new();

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
        var range = _pvsEnabled
            ? _chunkingSystem.GetChunksForSession(session, KsVaporHazeChunk.Size, _indexPool, _rangePool)
            : null;

        foreach (var grid in _hazyGrids)
        {
            CollectUpdated(session, grid, range);
        }

        CollectRemoved(session, range);
        Return(range);

        if (_update.Updated.Count == 0 && _update.Removed.Count == 0)
            return;

        RaiseNetworkEvent(_update, session.Channel);
        _update = new KsVaporHazeUpdateEvent();
    }

    private void CollectUpdated(ICommonSession session, Entity<KsVaporHazeComponent> grid, Dictionary<NetEntity, HashSet<Vector2i>>? range)
    {
        var gridNetEntity = GetNetEntity(grid.Owner);
        foreach (var (index, chunk) in grid.Comp.Chunks)
        {
            if (!InRange(range, gridNetEntity, index))
                continue;

            var sentChunks = _sent.GetOrNew(session).GetOrNew(gridNetEntity);
            if (sentChunks.TryGetValue(index, out var sentUpdate) && sentUpdate == chunk.LastUpdate)
                continue;

            sentChunks[index] = chunk.LastUpdate;
            _update.Updated.GetOrNew(gridNetEntity).Add(chunk);
        }
    }

    private void CollectRemoved(ICommonSession session, Dictionary<NetEntity, HashSet<Vector2i>>? range)
    {
        if (!_sent.TryGetValue(session, out var sent))
            return;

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
                _update.Removed.GetOrNew(gridNetEntity).Add(index);
            }

            if (sentChunks.Count == 0)
                sent.Remove(gridNetEntity);
        }

        if (sent.Count == 0)
            _sent.Remove(session);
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
