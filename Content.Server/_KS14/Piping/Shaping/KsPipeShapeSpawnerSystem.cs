using System.Diagnostics.CodeAnalysis;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Atmos.Piping.Components;
using Content.Server.Atmos.Piping.EntitySystems;
using Content.Server.NodeContainer.Nodes;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.NodeContainer;
using Content.Shared.NodeContainer.NodeGroups;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Piping.Shaping;

/// <summary>
/// Turns <see cref="KsPipeShapeSpawnerComponent"/> markers into connected pipe pieces when their map initialises.
/// </summary>
/// <remarks>
/// Each spawner resolves alone, on its own <see cref="MapInitEvent"/>, and is only queued for deletion, so every
/// spawner of the map is still anchored while the others resolve. A spawner's connections are a pure function of that
/// layout, which is what makes both ends of every link agree without a batch pass.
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

    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsPipeShapeSpawnerComponent> entity, ref MapInitEvent args)
    {
        // Deferred, so neighbours resolving later this tick still see this spawner.
        QueueDel(entity);

        var xform = Transform(entity);
        if (xform.GridUid is not { } gridUid || !_gridQuery.TryComp(gridUid, out var gridComponent))
            return;

        if (!TryGetNodeGroup(entity.Comp, out var nodeGroup))
        {
            Log.Error($"{ToPrettyString(entity)} has no {PipeShape.Half} prototype with a pipe node.");
            return;
        }

        var grid = new Entity<MapGridComponent>(gridUid, gridComponent);
        var tile = _mapSystem.TileIndicesFor(grid, xform.Coordinates);
        var network = new KsPipeNetwork(nodeGroup.Value, entity.Comp.Layer, entity.Comp.Color);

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
                Log.Debug($"{ToPrettyString(entity)} at {xform.Coordinates} has nothing to connect to; spawning nothing.");
                return;
            }
        }

        var (shape, rotation) = KsPipeShapes.GetShapeAndRotation(directions);
        if (!entity.Comp.Prototypes.TryGetValue(shape, out var shapePrototype))
        {
            Log.Error($"{ToPrettyString(entity)} has no {shape} prototype.");
            return;
        }

        var spawnedUid = SpawnAttachedTo(GetLayerPrototype(shapePrototype, network.Layer), xform.Coordinates, rotation: rotation);

        if (_pipeLayersQuery.TryComp(spawnedUid, out var pipeLayersComponent) && pipeLayersComponent.CurrentPipeLayer != network.Layer)
            _pipeLayersSystem.SetPipeLayer((spawnedUid, pipeLayersComponent), network.Layer);

        if (network.Color is { } color && _pipeColorQuery.TryComp(spawnedUid, out var pipeColorComponent))
            _pipeColorSystem.SetColor(spawnedUid, pipeColorComponent, color);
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
            if ((directions & direction) == 0 && NeighbourAccepts(entity.Comp, network, grid, tile, direction, fromTerminal: false))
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
            if (NeighbourAccepts(entity.Comp, network, grid, tile, direction, fromTerminal: true))
                return direction;
        }

        return PipeDirection.None;
    }

    /// <summary>
    /// Whether something on the neighbouring tile in <paramref name="direction"/> takes a connection from this spawner.
    /// </summary>
    /// <param name="fromTerminal">
    /// Asked by a terminal choosing its direction: terminals never connect to each other, which also keeps this from
    /// recursing more than one level.
    /// </param>
    private bool NeighbourAccepts(
        KsPipeShapeSpawnerComponent spawnerComponent,
        KsPipeNetwork network,
        Entity<MapGridComponent> grid,
        Vector2i tile,
        PipeDirection direction,
        bool fromTerminal)
    {
        var neighbourTile = tile + direction.ToDirection().ToIntVec();
        var backDirection = direction.GetOpposite();
        var anchoredEnumerator = _mapSystem.GetAnchoredEntities(grid, neighbourTile);

        while (anchoredEnumerator.MoveNext(out var neighbourUid))
        {
            if (_spawnerQuery.TryComp(neighbourUid, out var neighbourComponent))
            {
                if (!IsInNetwork(neighbourComponent, network))
                    continue;

                if (!neighbourComponent.Terminal)
                    return true;

                // Asked from the terminal's own network: compatible colours needn't be equal (neutral joins any), and
                // the terminal must reach the same answer as when it resolves itself.
                var terminalNetwork = network with { Color = neighbourComponent.Color };
                if (!fromTerminal
                    && ChooseTerminalDirection((neighbourUid.Value, neighbourComponent), terminalNetwork, grid, neighbourTile) == backDirection)
                    return true;

                continue;
            }

            if (spawnerComponent.ConnectToPipes && _pipeJoinSystem.CanJoin(neighbourUid.Value, network, backDirection))
                return true;
        }

        return false;
    }

    private bool IsInNetwork(KsPipeShapeSpawnerComponent spawnerComponent, KsPipeNetwork network)
    {
        // Cheapest first: the node group needs a prototype lookup.
        return spawnerComponent.Layer == network.Layer
               && KsPipeJoinSystem.ColorsCompatible(spawnerComponent.Color, network.Color)
               && TryGetNodeGroup(spawnerComponent, out var nodeGroup)
               && nodeGroup == network.NodeGroup;
    }

    /// <summary>
    /// The node group of the spawner's <see cref="PipeShape.Half"/> prototype's pipe node, which every spawner has.
    /// </summary>
    private bool TryGetNodeGroup(KsPipeShapeSpawnerComponent spawnerComponent, [NotNullWhen(true)] out NodeGroupID? nodeGroup)
    {
        nodeGroup = null;
        if (!spawnerComponent.Prototypes.TryGetValue(PipeShape.Half, out var halfPrototype)
            || !ProtoMan.TryIndex(halfPrototype, out var prototype)
            || !prototype.TryComp<NodeContainerComponent>(out var nodeContainerComponent, Factory))
            return false;

        foreach (var node in nodeContainerComponent.Nodes.Values)
        {
            if (node is not PipeNode)
                continue;

            nodeGroup = node.NodeGroupID;
            return true;
        }

        return false;
    }

    /// <summary>
    /// The shape prototype's alternative for <paramref name="layer"/>, if it has one, so the right sprite, draw depth
    /// and construction node come with it. Otherwise the shape prototype, whose layer is set after spawning.
    /// </summary>
    private EntProtoId GetLayerPrototype(EntProtoId shapePrototype, AtmosPipeLayer layer)
    {
        if (ProtoMan.Index(shapePrototype).TryComp<AtmosPipeLayersComponent>(out var pipeLayersComponent, Factory)
            && _pipeLayersSystem.TryGetAlternativePrototype(pipeLayersComponent, layer, out var alternativePrototype))
            return alternativePrototype;

        return shapePrototype;
    }
}
