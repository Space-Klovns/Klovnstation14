using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Flood.Overseer;

/// <summary>
/// Shows the hive where an order was given.
/// </summary>
[RegisterComponent, NetworkedComponent, Access(typeof(KsSharedFloodOrderSystem))]
public sealed partial class KsFloodOrderMarkerComponent : Component
{
    /// <summary>
    /// The glyph drawn over the marked tile.
    /// </summary>
    [DataField(required: true)]
    public string Label = string.Empty;

    /// <summary>
    /// The color of <see cref="Label"/>.
    /// </summary>
    [DataField(required: true)]
    public Color Color;
}
