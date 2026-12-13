using Content.Server.Atmos.Piping.Components;
using Content.Server.NodeContainer.Nodes;
using Content.Shared.Atmos;
using Content.Shared.NodeContainer;

namespace Content.Server._KS14.Piping.Shaping;

/// <summary>
/// Decides which neighbouring entities with pipe nodes (pipes and devices alike) a pipe being shaped joins. Shaping code (<see cref="KsPipeShapeSpawnerSystem"/>
/// today, pipes that reshape themselves later) asks here rather than deciding for itself, so every shaper agrees.
/// </summary>
public sealed partial class KsPipeJoinSystem : EntitySystem
{
    [Dependency] private EntityQuery<NodeContainerComponent> _nodeContainerQuery = default!;
    [Dependency] private EntityQuery<AtmosPipeColorComponent> _pipeColorQuery = default!;

    /// <summary>
    /// Whether two pipe colours may join: equal, or either one neutral (none, or the default white).
    /// </summary>
    public static bool ColorsCompatible(Color? first, Color? second)
    {
        return IsNeutral(first) || IsNeutral(second) || first == second;
    }

    private static bool IsNeutral(Color? color)
    {
        return color is not { } value || value == Color.White;
    }

    /// <summary>
    /// The colour of an existing entity, for <see cref="ColorsCompatible"/>; null if it has none.
    /// </summary>
    public Color? GetColor(EntityUid uid)
    {
        return _pipeColorQuery.TryComp(uid, out var pipeColorComponent) ? pipeColorComponent.Color : null;
    }

    /// <summary>
    /// Whether an existing entity has a pipe node that joins <paramref name="network"/> from the neighbouring tile:
    /// same node group and layer, a compatible colour, and pointing <paramref name="towards"/> it.
    /// </summary>
    /// <remarks>
    /// Any node counts, so a device joins through whichever of its nodes points back (a pump's outlet, say).
    /// The node must already point back, because nothing reshapes an existing pipe yet. Once pipes can, a node that
    /// could be reshaped to point back joins too, and this is where that goes.
    /// </remarks>
    public bool CanJoin(EntityUid uid, KsPipeNetwork network, PipeDirection towards)
    {
        if (!_nodeContainerQuery.TryComp(uid, out var nodeContainerComponent))
            return false;

        foreach (var node in nodeContainerComponent.Nodes.Values)
        {
            // The same test PipeNode uses to link, plus colour.
            if (node is PipeNode pipeNode
                && pipeNode.NodeGroupID == network.NodeGroup
                && pipeNode.CurrentPipeLayer == network.Layer
                && pipeNode.CurrentPipeDirection.HasDirection(towards))
                return ColorsCompatible(network.Color, GetColor(uid));
        }

        return false;
    }
}
