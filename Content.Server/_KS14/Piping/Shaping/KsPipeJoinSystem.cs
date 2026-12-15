using Content.Server.Atmos.Piping.Components;
using Content.Shared._Starlight.Atmos;
using Content.Shared.Atmos;
using Content.Shared.NodeContainer;

namespace Content.Server._KS14.Piping.Shaping;

/// <summary>
/// Decides which neighbours a pipe being shaped joins: other shapers' networks, and existing entities with pipe nodes
/// (pipes and devices alike, gas or plumbing). Shaping code asks here rather than deciding for itself, so every shaper
/// applies the same rule.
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
    /// Whether two networks may join: same node group and layer, and compatible colours.
    /// </summary>
    public static bool NetworksCompatible(KsPipeNetwork first, KsPipeNetwork second)
    {
        return first.NodeGroup == second.NodeGroup
               && first.Layer == second.Layer
               && ColorsCompatible(first.Color, second.Color);
    }

    /// <summary>
    /// Whether an existing anchored entity joins <paramref name="network"/> from the neighbouring tile: it has a pipe
    /// node of the same node group and layer pointing <paramref name="towards"/> it, and a compatible colour. Any node
    /// counts, so a device joins through whichever of its nodes points back (a pump's outlet, say), closed valves
    /// included, since they link once opened.
    /// </summary>
    /// <remarks>
    /// TODO: the node must already point back because nothing reshapes an existing pipe yet. Once pipes reshape
    /// themselves, a pipe that could turn to point back joins too, and that belongs here.
    /// </remarks>
    public bool CanJoin(EntityUid uid, KsPipeNetwork network, PipeDirection towards)
    {
        if (!_nodeContainerQuery.TryComp(uid, out var nodeContainerComponent))
            return false;

        // Rotated as PipeRestrictOverlapSystem does, since IPipeNode only exposes the unrotated direction.
        var rotation = EntityManager.TransformQuery.GetComponent(uid).LocalRotation;
        foreach (var node in nodeContainerComponent.Nodes.Values)
        {
            if (node is IPipeNode pipeNode
                && node.NodeGroupID == network.NodeGroup
                && pipeNode.Layer == network.Layer
                && pipeNode.Direction.RotatePipeDirection(rotation).HasDirection(towards))
                return ColorsCompatible(network.Color, GetColor(uid));
        }

        return false;
    }

    private Color? GetColor(EntityUid uid)
    {
        return _pipeColorQuery.TryComp(uid, out var pipeColorComponent) ? pipeColorComponent.Color : null;
    }
}
