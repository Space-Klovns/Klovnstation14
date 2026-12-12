using Content.Shared.Construction;

namespace Content.Shared._KS14.Construction;

/// <summary>
///     Raised on something when its current construction node is changed. Only the server runs construction, so
///         it's raised there, and shared systems subscribe to it to mirror the node into networked state.
/// </summary>
/// <param name="NewNode">The new node. May be null for various reasons.</param>
[ByRefEvent]
public record struct KsConstructionNodeChangedEvent(ConstructionGraphNode? NewNode);
