using Content.Server.Atmos.EntitySystems;
using Content.Server.Atmos.Piping.Components;
using Content.Server.Atmos.Piping.EntitySystems;
using Content.Shared._Starlight.Atmos;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.NodeContainer;
using Content.Shared.NodeContainer.NodeGroups;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Piping.Shaping;

/// <summary>
/// Turns <see cref="KsPipeShapeSpawnerComponent"/> markers into connected pipe pieces once their map is initialised.
/// </summary>
/// <remarks>
/// Spawners are collected on <see cref="MapInitEvent"/> and resolved together in the next <see cref="Update"/>: every
/// spawner of the batch is planned against the layout as it stands, then every piece is spawned. So the result
/// doesn't depend on the order spawners initialise in, a whole map loads as one batch, and markers spawned one by one
/// in a tick on a live map still see each other.
/// </remarks>
public sealed partial class KsPipeShapeSpawnerSystem : EntitySystem
{
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private AtmosPipeLayersSystem _pipeLayersSystem = default!;
    [Dependency] private AtmosPipeColorSystem _pipeColorSystem = default!;
    [Dependency] private KsPipeJoinSystem _pipeJoinSystem = default!;
    [Dependency] private EntityQuery<KsPipeShapeSpawnerComponent> _spawnerQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;
    [Dependency] private EntityQuery<AtmosPipeLayersComponent> _pipeLayersQuery = default!;
    [Dependency] private EntityQuery<AtmosPipeColorComponent> _pipeColorQuery = default!;

    /// <summary>
    /// A planned piece: the spawner it replaces, where, and which directions it opens.
    /// </summary>
    private readonly record struct Plan(Entity<KsPipeShapeSpawnerComponent> Spawner, EntityCoordinates Coordinates, KsPipeNetwork Network, PipeDirection Directions);

    // Per-batch work lists, emptied by every Update.
    private readonly List<EntityUid> _pendingSpawners = new();
    private readonly List<Plan> _plans = new();
    private readonly Dictionary<EntityUid, KsPipeNetwork?> _networkCache = new();

    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsPipeShapeSpawnerComponent> entity, ref MapInitEvent args)
    {
        _pendingSpawners.Add(entity);
    }

    public override void Update(float frameTime)
    {
        if (_pendingSpawners.Count == 0)
            return;

        try
        {
            // Plan everything before spawning anything, so no spawner sees another's piece.
            foreach (var spawnerUid in _pendingSpawners)
            {
                if (!TerminatingOrDeleted(spawnerUid)
                    && _spawnerQuery.TryComp(spawnerUid, out var spawnerComponent)
                    && TryPlan((spawnerUid, spawnerComponent), out var plan))
                    _plans.Add(plan);
            }

            foreach (var plan in _plans)
            {
                SpawnPiece(plan);
            }

            foreach (var spawnerUid in _pendingSpawners)
            {
                if (!TerminatingOrDeleted(spawnerUid))
                    QueueDel(spawnerUid);
            }
        }
        finally
        {
            // A failed batch is dropped rather than retried, and failing, every tick.
            _pendingSpawners.Clear();
            _plans.Clear();
            _networkCache.Clear();
        }
    }

    private bool TryPlan(Entity<KsPipeShapeSpawnerComponent> entity, out Plan plan)
    {
        plan = default;
        var transformComponent = Transform(entity);
        if (transformComponent.GridUid is not { } gridUid || !_gridQuery.TryComp(gridUid, out var gridComponent))
        {
            Log.Info($"{ToPrettyString(entity)} at {transformComponent.Coordinates} is not on a grid; spawning nothing.");
            return false;
        }

        if (TryGetNetwork(entity) is not { } network)
        {
            Log.Error($"{ToPrettyString(entity)} has no shape prototype with a pipe node.");
            return false;
        }

        var grid = new Entity<MapGridComponent>(gridUid, gridComponent);
        var tile = _mapSystem.TileIndicesFor(grid, transformComponent.Coordinates);
        if (IsStackedDuplicate(entity, network, grid, tile))
        {
            Log.Info($"{ToPrettyString(entity)} shares its tile with another spawner of its network; only one piece is spawned.");
            return false;
        }

        PipeDirection directions;
        if (entity.Comp.Terminal)
        {
            // A device with nothing to connect to is still placed, facing its default way.
            directions = ChooseTerminalDirection(entity, network, grid, tile);
            if (directions == PipeDirection.None)
                directions = PipeShape.Half.ToBaseDirection();
        }
        else
        {
            directions = GetDirections(entity, network, grid, tile);
            if (directions == PipeDirection.None)
            {
                Log.Info($"{ToPrettyString(entity)} at {transformComponent.Coordinates} has nothing to connect to; spawning nothing.");
                return false;
            }
        }

        plan = new Plan(entity, transformComponent.Coordinates, network, directions);
        return true;
    }

    private void SpawnPiece(Plan plan)
    {
        var (spawner, coordinates, network, directions) = plan;
        if (!KsPipeShapes.TryGetCoveringShape(directions, spawner.Comp.Prototypes, out var shape, out var rotation))
        {
            Log.Error($"{ToPrettyString(spawner)} has no shape prototype covering {directions}.");
            return;
        }

        var pieceUid = EntityManager.CreateEntityUninitialized(GetLayerPrototype(spawner.Comp.Prototypes[shape], network.Layer), coordinates, rotation: rotation);

        // Before initialising, so the piece anchors, and is checked for overlaps, on its own layer.
        var pipeLayersComponent = _pipeLayersQuery.CompOrNull(pieceUid);
        if (pipeLayersComponent != null && pipeLayersComponent.CurrentPipeLayer != network.Layer)
            _pipeLayersSystem.SetPipeLayer((pieceUid, pipeLayersComponent), network.Layer);

        if ((pipeLayersComponent?.CurrentPipeLayer ?? AtmosPipeLayer.Primary) != network.Layer)
            Log.Error($"{ToPrettyString(spawner)} can't put {ToPrettyString(pieceUid)} on the {network.Layer} layer.");

        EntityManager.InitializeAndStartEntity(pieceUid);

        if (network.Color is { } color && _pipeColorQuery.TryComp(pieceUid, out var pipeColorComponent))
            _pipeColorSystem.SetColor(pieceUid, pipeColorComponent, color);
    }

    /// <summary>
    /// Every direction a non-terminal spawner connects in.
    /// </summary>
    private PipeDirection GetDirections(Entity<KsPipeShapeSpawnerComponent> entity, KsPipeNetwork network, Entity<MapGridComponent> grid, Vector2i tile)
    {
        var directions = entity.Comp.ForcedDirections & PipeDirection.Fourway;

        for (var i = 0; i < PipeDirectionHelpers.PipeDirections; i++)
        {
            var direction = (PipeDirection)(1 << i);
            if ((directions & direction) == 0 && NeighbourAccepts(network, grid, tile, direction, fromTerminal: false))
                directions |= direction;
        }

        return directions;
    }

    /// <summary>
    /// The one direction a terminal spawner connects in, or <see cref="PipeDirection.None"/>. Deterministic, since a
    /// neighbouring spawner asks the same question to decide whether to point back.
    /// </summary>
    private PipeDirection ChooseTerminalDirection(Entity<KsPipeShapeSpawnerComponent> entity, KsPipeNetwork network, Entity<MapGridComponent> grid, Vector2i tile)
    {
        var forcedDirections = (int)(entity.Comp.ForcedDirections & PipeDirection.Fourway);
        if (forcedDirections != 0)
            return (PipeDirection)(forcedDirections & -forcedDirections); // lowest set bit

        for (var i = 0; i < PipeDirectionHelpers.PipeDirections; i++)
        {
            var direction = (PipeDirection)(1 << i);
            if (NeighbourAccepts(network, grid, tile, direction, fromTerminal: true))
                return direction;
        }

        return PipeDirection.None;
    }

    /// <summary>
    /// Whether something on the neighbouring tile in <paramref name="direction"/> takes a connection from a spawner of
    /// <paramref name="network"/>.
    /// </summary>
    /// <param name="fromTerminal">
    /// Asked by a terminal choosing its direction: terminals never connect to each other, which also keeps this from
    /// recursing more than one level.
    /// </param>
    private bool NeighbourAccepts(KsPipeNetwork network, Entity<MapGridComponent> grid, Vector2i tile, PipeDirection direction, bool fromTerminal)
    {
        var neighbourTile = tile + direction.ToDirection().ToIntVec();
        var backDirection = direction.GetOpposite();
        var anchoredEnumerator = _mapSystem.GetAnchoredEntities(grid, neighbourTile);

        while (anchoredEnumerator.MoveNext(out var neighbourUid))
        {
            if (!_spawnerQuery.TryComp(neighbourUid, out var neighbourComponent))
            {
                if (_pipeJoinSystem.CanJoin(neighbourUid.Value, network, backDirection))
                    return true;

                continue;
            }

            var neighbour = new Entity<KsPipeShapeSpawnerComponent>(neighbourUid.Value, neighbourComponent);
            if (TryGetNetwork(neighbour) is not { } neighbourNetwork || !KsPipeJoinSystem.NetworksCompatible(network, neighbourNetwork))
                continue;

            if (!neighbourComponent.Terminal)
                return true;

            // Asked in the terminal's own network, so it reaches the same answer as when it resolves itself.
            if (!fromTerminal && ChooseTerminalDirection(neighbour, neighbourNetwork, grid, neighbourTile) == backDirection)
                return true;
        }

        return false;
    }

    /// <summary>
    /// Whether another spawner of the same node group and layer on this tile goes first, so only one piece is spawned
    /// where two would overlap.
    /// </summary>
    private bool IsStackedDuplicate(Entity<KsPipeShapeSpawnerComponent> entity, KsPipeNetwork network, Entity<MapGridComponent> grid, Vector2i tile)
    {
        var anchoredEnumerator = _mapSystem.GetAnchoredEntities(grid, tile);
        while (anchoredEnumerator.MoveNext(out var otherUid))
        {
            if (otherUid.Value.Id >= entity.Owner.Id || !_spawnerQuery.TryComp(otherUid, out var otherComponent))
                continue;

            if (TryGetNetwork((otherUid.Value, otherComponent)) is { } otherNetwork
                && otherNetwork.NodeGroup == network.NodeGroup
                && otherNetwork.Layer == network.Layer)
                return true;
        }

        return false;
    }

    /// <summary>
    /// The spawner's network, its node group read from its shape prototypes' pipe node; cached for the batch.
    /// </summary>
    private KsPipeNetwork? TryGetNetwork(Entity<KsPipeShapeSpawnerComponent> entity)
    {
        if (_networkCache.TryGetValue(entity, out var cached))
            return cached;

        KsPipeNetwork? network = TryGetNodeGroup(entity.Comp) is { } nodeGroup
            ? new KsPipeNetwork(nodeGroup, entity.Comp.Layer, entity.Comp.Color)
            : null;
        _networkCache[entity] = network;
        return network;
    }

    private NodeGroupID? TryGetNodeGroup(KsPipeShapeSpawnerComponent spawnerComponent)
    {
        foreach (var shapePrototype in spawnerComponent.Prototypes.Values)
        {
            if (!ProtoMan.TryIndex(shapePrototype, out var prototype)
                || !prototype.TryComp<NodeContainerComponent>(out var nodeContainerComponent, Factory))
                continue;

            foreach (var node in nodeContainerComponent.Nodes.Values)
            {
                if (node is IPipeNode)
                    return node.NodeGroupID;
            }
        }

        return null;
    }

    /// <summary>
    /// The shape prototype's alternative for <paramref name="layer"/>, if it has one, so the right sprite, draw depth
    /// and construction node come with it. Otherwise the shape prototype, whose layer is set before it initialises.
    /// </summary>
    private EntProtoId GetLayerPrototype(EntProtoId shapePrototype, AtmosPipeLayer layer)
    {
        if (ProtoMan.Index(shapePrototype).TryComp<AtmosPipeLayersComponent>(out var pipeLayersComponent, Factory)
            && _pipeLayersSystem.TryGetAlternativePrototype(pipeLayersComponent, layer, out var alternativePrototype))
            return alternativePrototype;

        return shapePrototype;
    }
}
