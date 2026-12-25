using Content.Shared.Actions;

namespace Content.Shared._KS14.Flood.Overseer;

/// <summary>
/// An overseer sends nearby forms to a tile, or against whoever is on it.
/// </summary>
public sealed partial class KsFloodOrderActionEvent : WorldTargetActionEvent;
