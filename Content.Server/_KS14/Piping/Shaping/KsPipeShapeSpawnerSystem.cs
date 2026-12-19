using System.Linq;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Atmos.Piping.Components;
using Content.Server.Atmos.Piping.EntitySystems;
using Content.Server.DeviceNetwork.Systems;
using Content.Shared._Starlight.Atmos;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.DeviceNetwork.Components;
using Content.Shared.DeviceNetwork.Systems;
using Content.Shared.NodeContainer;
using Content.Shared.NodeContainer.NodeGroups;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Server._KS14.Piping.Shaping;

/// <summary>
/// Turns <see cref="KsPipeShapeSpawnerComponent"/> markers into connected pipe pieces once their map is initialised.
/// </summary>
/// <remarks>
/// Every set of a spawner, its own and then its additional ones, is planned and spawned as if it were a spawner of its
/// own on that tile.
/// <para>
/// Spawners are collected on <see cref="MapInitEvent"/> and resolved together in the next <see cref="Update"/>: every
/// spawner of the batch is planned against the layout as it stands, then every piece is spawned. So the result
/// doesn't depend on the order spawners initialise in, a whole map loads as one batch, and markers spawned one by one
/// in a tick on a live map still see each other.
/// </para>
/// <para>
/// A spawner with a <see cref="DeviceNetworkComponent"/> can be put on device lists (an air alarm's, say) as the
/// device it becomes would be; once spawned, those devices take its place on every list it was on.
/// </para>
/// </remarks>
public sealed partial class KsPipeShapeSpawnerSystem : EntitySystem
{
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private AtmosPipeLayersSystem _pipeLayersSystem = default!;
    [Dependency] private AtmosPipeColorSystem _pipeColorSystem = default!;
    [Dependency] private KsPipeJoinSystem _pipeJoinSystem = default!;
    [Dependency] private DeviceListSystem _deviceListSystem = default!;
    [Dependency] private EntityQuery<KsPipeShapeSpawnerComponent> _spawnerQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;
    [Dependency] private EntityQuery<AtmosPipeLayersComponent> _pipeLayersQuery = default!;
    [Dependency] private EntityQuery<AtmosPipeColorComponent> _pipeColorQuery = default!;
    [Dependency] private EntityQuery<DeviceNetworkComponent> _deviceNetworkQuery = default!;
    [Dependency] private EntityQuery<DeviceListComponent> _deviceListQuery = default!;

    private static readonly IReadOnlyDictionary<PipeShape, EntProtoId> EmptyPrototypes = new Dictionary<PipeShape, EntProtoId>();

    /// <summary>
    /// A planned piece: the spawner it comes from, which of its sets, where, and which directions it opens.
    /// </summary>
    private readonly record struct Plan(Entity<KsPipeShapeSpawnerComponent> Spawner, KsPipeShapeSet Set, EntityCoordinates Coordinates, KsPipeNetwork Network, PipeDirection Directions);

    // Per-batch work lists, emptied by every Update.
    private readonly HashSet<EntityUid> _pendingSpawners = new();
    private readonly List<Plan> _plans = new();
    private readonly Dictionary<(EntityUid Spawner, int SetIndex), KsPipeNetwork?> _networkCache = new();
    private readonly Dictionary<EntityUid, List<EntityUid>> _spawnedDevices = new();

    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsPipeShapeSpawnerComponent> entity, ref MapInitEvent args)
    {
        _pendingSpawners.Add(entity);
    }

    public override void Update(float frameTime)
    {
        if (_pendingSpawners.Count != 0)
            ResolvePending();
    }

    /// <summary>
    /// Resolves every spawner on a grid now, whether or not its map is initialised, along with any already waiting
    /// for the next update. The pieces are spawned as map init would spawn them; on an uninitialised map they stay
    /// uninitialised until it is.
    /// </summary>
    /// <returns>How many spawners on the grid were resolved.</returns>
    public int ResolveGrid(EntityUid gridUid)
    {
        var count = 0;
        var query = AllEntityQuery<KsPipeShapeSpawnerComponent, TransformComponent>();
        while (query.MoveNext(out var spawnerUid, out _, out var transformComponent))
        {
            if (transformComponent.GridUid != gridUid || EntityManager.IsQueuedForDeletion(spawnerUid))
                continue;

            _pendingSpawners.Add(spawnerUid);
            count++;
        }

        if (_pendingSpawners.Count != 0)
            ResolvePending();

        return count;
    }

    private void ResolvePending()
    {
        try
        {
            // Plan everything before spawning anything, so no spawner sees another's piece.
            foreach (var spawnerUid in _pendingSpawners)
            {
                // A spawner resolved earlier this tick is still there until the end of it.
                if (!TerminatingOrDeleted(spawnerUid)
                    && !EntityManager.IsQueuedForDeletion(spawnerUid)
                    && _spawnerQuery.TryComp(spawnerUid, out var spawnerComponent))
                    PlanSpawner((spawnerUid, spawnerComponent));
            }

            foreach (var plan in _plans)
            {
                if (SpawnPiece(plan) is { } pieceUid && _deviceNetworkQuery.HasComp(pieceUid))
                    _spawnedDevices.GetOrNew(plan.Spawner.Owner).Add(pieceUid);
            }

            foreach (var (spawnerUid, deviceUids) in _spawnedDevices)
            {
                TransferDeviceLists(spawnerUid, deviceUids);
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
            _spawnedDevices.Clear();
        }
    }

    private void PlanSpawner(Entity<KsPipeShapeSpawnerComponent> entity)
    {
        var transformComponent = Transform(entity);
        if (transformComponent.GridUid is not { } gridUid || !_gridQuery.TryComp(gridUid, out var gridComponent))
        {
            Log.Info($"{ToPrettyString(entity)} at {transformComponent.Coordinates} is not on a grid; spawning nothing.");
            return;
        }

        var grid = new Entity<MapGridComponent>(gridUid, gridComponent);
        var tile = _mapSystem.TileIndicesFor(grid, transformComponent.Coordinates);
        var usedLayers = 0;

        for (var setIndex = 0; setIndex < SetCount(entity.Comp); setIndex++)
        {
            var set = GetSet(entity.Comp, setIndex);
            var layerBit = 1 << (int)set.Layer;
            if ((usedLayers & layerBit) != 0)
            {
                Log.Error($"{ToPrettyString(entity)} has more than one set on the {set.Layer} layer; only the first is spawned.");
                continue;
            }

            usedLayers |= layerBit;
            if (TryPlan(entity, setIndex, set, transformComponent.Coordinates, grid, tile, out var plan))
                _plans.Add(plan);
        }
    }

    private bool TryPlan(Entity<KsPipeShapeSpawnerComponent> entity, int setIndex, KsPipeShapeSet set, EntityCoordinates coordinates, Entity<MapGridComponent> grid, Vector2i tile, out Plan plan)
    {
        plan = default;
        if (TryGetNetwork(entity, setIndex) is not { } network)
        {
            Log.Error($"{ToPrettyString(entity)} has a set with no shape prototype with a pipe node.");
            return false;
        }

        if (IsStackedDuplicate(entity, network, grid, tile))
        {
            Log.Info($"{ToPrettyString(entity)} shares its tile with another spawner of its network; only one piece is spawned.");
            return false;
        }

        PipeDirection directions;
        if (set.Terminal)
        {
            // A device with nothing to connect to is still placed, facing its default way.
            directions = ChooseTerminalDirection(set, network, grid, tile);
            if (directions == PipeDirection.None)
                directions = PipeShape.Half.ToBaseDirection();
        }
        else
        {
            directions = GetDirections(set, network, grid, tile);
            if (directions == PipeDirection.None)
            {
                Log.Info($"{ToPrettyString(entity)} at {coordinates} has nothing on the {set.Layer} layer to connect to; spawning nothing there.");
                return false;
            }
        }

        plan = new Plan(entity, set, coordinates, network, directions);
        return true;
    }

    private EntityUid? SpawnPiece(Plan plan)
    {
        var (spawner, set, coordinates, network, directions) = plan;
        if (!KsPipeShapes.TryGetCoveringShape(directions, GetPrototypes(spawner.Comp, set), out var shape, out var rotation))
        {
            Log.Error($"{ToPrettyString(spawner)} has no shape prototype covering {directions}.");
            return null;
        }

        var pieceUid = EntityManager.CreateEntityUninitialized(GetLayerPrototype(GetPrototypes(spawner.Comp, set)[shape], network.Layer), coordinates, rotation: rotation);

        // Before initialising, so the piece anchors, and is checked for overlaps, on its own layer.
        var pipeLayersComponent = _pipeLayersQuery.CompOrNull(pieceUid);
        if (pipeLayersComponent != null && pipeLayersComponent.CurrentPipeLayer != network.Layer)
            _pipeLayersSystem.SetPipeLayer((pieceUid, pipeLayersComponent), network.Layer);

        if ((pipeLayersComponent?.CurrentPipeLayer ?? AtmosPipeLayer.Primary) != network.Layer)
            Log.Error($"{ToPrettyString(spawner)} can't put {ToPrettyString(pieceUid)} on the {network.Layer} layer.");

        EntityManager.InitializeAndStartEntity(pieceUid);

        if (network.Color is { } color && _pipeColorQuery.TryComp(pieceUid, out var pipeColorComponent))
            _pipeColorSystem.SetColor(pieceUid, pipeColorComponent, color);

        return pieceUid;
    }

    /// <summary>
    /// Puts the devices a spawner became in its place on every device list it is on, so an air alarm keeps the vents
    /// and scrubbers it was given as spawners.
    /// </summary>
    private void TransferDeviceLists(EntityUid spawnerUid, List<EntityUid> deviceUids)
    {
        if (!_deviceNetworkQuery.TryComp(spawnerUid, out var spawnerNetworkComponent) || spawnerNetworkComponent.DeviceLists.Count == 0)
            return;

        // Copied: updating a list takes the spawner off it, which changes this set.
        foreach (var listUid in spawnerNetworkComponent.DeviceLists.ToArray())
        {
            if (!_deviceListQuery.TryComp(listUid, out var deviceListComponent))
                continue;

            // Replaced rather than added to, so a full list still has room.
            var devices = new List<EntityUid>(deviceListComponent.Devices);
            devices.Remove(spawnerUid);
            devices.AddRange(deviceUids);

            var result = _deviceListSystem.UpdateDeviceList(listUid, devices, deviceList: deviceListComponent);
            if (result != DeviceListUpdateResult.UpdateOk)
                Log.Error($"{ToPrettyString(spawnerUid)} couldn't put its devices on {ToPrettyString(listUid)}: {result}.");
        }
    }

    /// <summary>
    /// Every direction a non-terminal set connects in.
    /// </summary>
    private PipeDirection GetDirections(KsPipeShapeSet set, KsPipeNetwork network, Entity<MapGridComponent> grid, Vector2i tile)
    {
        var directions = set.ForcedDirections & PipeDirection.Fourway;

        for (var i = 0; i < PipeDirectionHelpers.PipeDirections; i++)
        {
            var direction = (PipeDirection)(1 << i);
            if ((directions & direction) == 0 && NeighbourAccepts(network, grid, tile, direction, fromTerminal: false))
                directions |= direction;
        }

        return directions;
    }

    /// <summary>
    /// The one direction a terminal set connects in, or <see cref="PipeDirection.None"/>. Deterministic, since a
    /// neighbouring spawner asks the same question to decide whether to point back.
    /// </summary>
    private PipeDirection ChooseTerminalDirection(KsPipeShapeSet set, KsPipeNetwork network, Entity<MapGridComponent> grid, Vector2i tile)
    {
        var forcedDirections = (int)(set.ForcedDirections & PipeDirection.Fourway);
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
            for (var setIndex = 0; setIndex < SetCount(neighbourComponent); setIndex++)
            {
                if (TryGetNetwork(neighbour, setIndex) is not { } neighbourNetwork || !KsPipeJoinSystem.NetworksCompatible(network, neighbourNetwork))
                    continue;

                var neighbourSet = GetSet(neighbourComponent, setIndex);
                if (!neighbourSet.Terminal)
                    return true;

                // Asked in the terminal's own network, so it reaches the same answer as when it resolves itself.
                if (!fromTerminal && ChooseTerminalDirection(neighbourSet, neighbourNetwork, grid, neighbourTile) == backDirection)
                    return true;
            }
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

            for (var setIndex = 0; setIndex < SetCount(otherComponent); setIndex++)
            {
                if (TryGetNetwork((otherUid.Value, otherComponent), setIndex) is { } otherNetwork
                    && otherNetwork.NodeGroup == network.NodeGroup
                    && otherNetwork.Layer == network.Layer)
                    return true;
            }
        }

        return false;
    }

    private static int SetCount(KsPipeShapeSpawnerComponent spawnerComponent)
    {
        return 1 + spawnerComponent.AdditionalSets.Count;
    }

    /// <summary>
    /// Set 0 is the spawner's own; set <c>n</c> is additional set <c>n - 1</c>.
    /// </summary>
    private static KsPipeShapeSet GetSet(KsPipeShapeSpawnerComponent spawnerComponent, int setIndex)
    {
        return setIndex == 0 ? spawnerComponent.Set : spawnerComponent.AdditionalSets[setIndex - 1];
    }

    /// <summary>
    /// The set's shape prototypes, or the spawner's own when it lists none; empty when neither does.
    /// </summary>
    private static IReadOnlyDictionary<PipeShape, EntProtoId> GetPrototypes(KsPipeShapeSpawnerComponent spawnerComponent, KsPipeShapeSet set)
    {
        return set.Prototypes ?? spawnerComponent.Set.Prototypes ?? EmptyPrototypes;
    }

    /// <summary>
    /// The network of one of the spawner's sets, its node group read from the set's shape prototypes' pipe node;
    /// cached for the batch.
    /// </summary>
    private KsPipeNetwork? TryGetNetwork(Entity<KsPipeShapeSpawnerComponent> entity, int setIndex)
    {
        if (_networkCache.TryGetValue((entity, setIndex), out var cached))
            return cached;

        var set = GetSet(entity.Comp, setIndex);
        KsPipeNetwork? network = TryGetNodeGroup(GetPrototypes(entity.Comp, set)) is { } nodeGroup
            ? new KsPipeNetwork(nodeGroup, set.Layer, set.Color)
            : null;
        _networkCache[(entity, setIndex)] = network;
        return network;
    }

    private NodeGroupID? TryGetNodeGroup(IReadOnlyDictionary<PipeShape, EntProtoId> shapePrototypes)
    {
        foreach (var shapePrototype in shapePrototypes.Values)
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
        // KS14 start: resolve pipe layer variants via variant collection
        if (ProtoMan.Index(shapePrototype).TryComp<AtmosPipeLayersComponent>(out _, Factory)
            && ProtoMan.TryGetVariantCollection<EntityPrototype>(new ProtoId<EntityPrototype>(shapePrototype.Id), out var variants)
            && (int)layer < variants.Count)
            return new EntProtoId(variants[(int)layer].Id);
        // KS14 end

        return shapePrototype;
    }
}
