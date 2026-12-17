using Content.Server.NodeContainer.NodeGroups;
using Content.Server.NodeContainer.Nodes;
using Content.Shared.NodeContainer;
using Content.Shared.NodeContainer.NodeGroups;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Avaria;

/// <summary>Connects adjacent life-support conduits without representing a gas pipe.</summary>
[DataDefinition]
public sealed partial class KsLifeSupportNode : Node
{
    public override IEnumerable<Node> GetReachableNodes(
        Entity<TransformComponent> xform,
        EntityQuery<NodeContainerComponent> nodeQuery,
        EntityQuery<TransformComponent> xformQuery,
        Entity<MapGridComponent>? grid,
        IEntityManager entMan)
    {
        if (!xform.Comp.Anchored || grid is not { } gridEnt)
            yield break;

        var maps = entMan.System<SharedMapSystem>();
        var tile = maps.TileIndicesFor(gridEnt, xform.Comp.Coordinates);
        foreach (var (_, node) in NodeHelpers.GetCardinalNeighborNodes(nodeQuery, gridEnt, tile, maps, includeSameTile: false))
        {
            if (node is KsLifeSupportNode && node != this)
                yield return node;
        }
    }
}

/// <summary>The conduit network carries connectivity only, never a gas mixture.</summary>
[NodeGroup(NodeGroupID.KsLifeSupport)]
public sealed class KsLifeSupportNodeGroup : BaseNodeGroup { }
