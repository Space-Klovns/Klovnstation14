using Content.Shared._KS14.Atmos.HazeEdges;
using Content.Shared._KS14.Fluidmos.Vapor;
using Content.Shared.Chunking;
using Microsoft.Extensions.ObjectPool;
using Robust.Server.Player;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.Player;

namespace Content.Server._KS14.Fluidmos.Vapor;

/// <summary>
///     Sends each player the chunks of <see cref="KsVaporHazeComponent"/> and <see cref="KsHazeEdgesComponent"/> in range that
///         they don't have as they are now, and nothing when there are none.
/// </summary>
public sealed partial class KsVaporHazeSenderSystem : EntitySystem
{
    [Dependency] private ChunkingSystem _chunkingSystem = default!;
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private EntityQuery<KsHazeEdgesComponent> _edgesQuery = default!;
    [Dependency] private EntityQuery<KsVaporHazeComponent> _hazeQuery = default!;

    private readonly ObjectPool<HashSet<Vector2i>> _indexPool = new DefaultObjectPool<HashSet<Vector2i>>(new DefaultPooledObjectPolicy<HashSet<Vector2i>>());
    private readonly ObjectPool<Dictionary<NetEntity, HashSet<Vector2i>>> _rangePool =
        new DefaultObjectPool<Dictionary<NetEntity, HashSet<Vector2i>>>(new DefaultPooledObjectPolicy<Dictionary<NetEntity, HashSet<Vector2i>>>());

    private readonly KsSentChunks<KsVaporHazeChunk> _sentHaze = new(chunk => chunk.LastUpdate);
    private readonly KsSentChunks<KsHazeEdgeChunk> _sentEdges = new(chunk => chunk.LastUpdate);

    private readonly List<Entity<KsVaporHazeComponent>> _hazyGrids = new();
    private readonly List<Entity<KsHazeEdgesComponent>> _edgedGrids = new();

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
        if (args.NewStatus == SessionStatus.InGame)
            return;

        _sentHaze.Forget(args.Session);
        _sentEdges.Forget(args.Session);
    }

    public void SendUpdates()
    {
        CollectGrids();
        if (_hazyGrids.Count == 0 && _edgedGrids.Count == 0 && _sentHaze.IsEmpty && _sentEdges.IsEmpty)
            return;

        foreach (var session in _playerManager.Sessions)
        {
            if (session.Status == SessionStatus.InGame)
                SendUpdate(session);
        }
    }

    private void CollectGrids()
    {
        _hazyGrids.Clear();
        var hazeQuery = AllEntityQuery<KsVaporHazeComponent>();
        while (hazeQuery.MoveNext(out var gridUid, out var hazeComponent))
        {
            if (hazeComponent.Chunks.Count > 0)
                _hazyGrids.Add((gridUid, hazeComponent));
        }

        _edgedGrids.Clear();
        var edgesQuery = AllEntityQuery<KsHazeEdgesComponent>();
        while (edgesQuery.MoveNext(out var gridUid, out var edgesComponent))
        {
            if (edgesComponent.Chunks.Count > 0)
                _edgedGrids.Add((gridUid, edgesComponent));
        }
    }

    private void SendUpdate(ICommonSession session)
    {
        var range = _pvsEnabled
            ? _chunkingSystem.GetChunksForSession(session, KsVaporHazeChunk.Size, _indexPool, _rangePool)
            : null;

        foreach (var grid in _hazyGrids)
        {
            _sentHaze.CollectUpdated(session, GetNetEntity(grid.Owner), grid.Comp.Chunks, range, _update.Updated);
        }

        foreach (var grid in _edgedGrids)
        {
            _sentEdges.CollectUpdated(session, GetNetEntity(grid.Owner), grid.Comp.Chunks, range, _update.Edges);
        }

        _sentHaze.CollectRemoved(session, TryGetHaze, range, _update.Removed);
        // Without haze over them they do nothing, so the client keeps those until it is sent newer ones.
        _sentEdges.CollectRemoved(session, TryGetEdges, range, removed: null);
        Return(range);

        if (_update.Updated.Count == 0 && _update.Removed.Count == 0 && _update.Edges.Count == 0)
            return;

        RaiseNetworkEvent(_update, session.Channel);
        _update = new KsVaporHazeUpdateEvent();
    }

    private bool TryGetHaze(NetEntity gridNetEntity, out Dictionary<Vector2i, KsVaporHazeChunk>? chunks)
    {
        var exists = TryGetEntity(gridNetEntity, out var gridUid);
        chunks = _hazeQuery.CompOrNull(gridUid ?? EntityUid.Invalid)?.Chunks;
        return exists;
    }

    private bool TryGetEdges(NetEntity gridNetEntity, out Dictionary<Vector2i, KsHazeEdgeChunk>? chunks)
    {
        var exists = TryGetEntity(gridNetEntity, out var gridUid);
        chunks = _edgesQuery.CompOrNull(gridUid ?? EntityUid.Invalid)?.Chunks;
        return exists;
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
