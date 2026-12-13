using Content.Shared.Atmos.Components;
using Content.Shared.NodeContainer.NodeGroups;

namespace Content.Server._KS14.Piping.Shaping;

/// <summary>
/// What a pipe being shaped belongs to: it joins only nodes of this node group and layer, whose colour
/// <see cref="KsPipeJoinSystem.ColorsCompatible"/> accepts.
/// </summary>
/// <param name="Color">The pipe's colour; null is neutral.</param>
public readonly record struct KsPipeNetwork(NodeGroupID NodeGroup, AtmosPipeLayer Layer, Color? Color);
