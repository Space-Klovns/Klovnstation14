using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Flood.Overseer;

/// <summary>
/// A camera that moves freely over the biomass: an overseer's view, or a scout's (<see cref="KsFloodScoutComponent"/>).
/// </summary>
[RegisterComponent, NetworkedComponent, Access(typeof(KsSharedFloodViewSystem))]
public sealed partial class KsFloodViewComponent : Component
{
    /// <summary>
    /// Tiles per second.
    /// </summary>
    [DataField]
    public float Speed = 6f;

    /// <summary>
    /// Tiles per second while the walk key is held.
    /// </summary>
    [DataField]
    public float WalkSpeed = 3f;

    /// <summary>
    /// How far inside its tile the view is held when it may not enter the next one.
    /// </summary>
    [DataField]
    public float EdgeMargin = 0.05f;

    /// <summary>
    /// Whether the view only moves over carpet. If not, it moves over any floor.
    /// </summary>
    [DataField]
    public bool CarpetOnly = true;

    /// <summary>
    /// The glyph that marks this view for those who see the hive's plans.
    /// </summary>
    [DataField]
    public string Label = "◊";

    /// <summary>
    /// The color of <see cref="Label"/>.
    /// </summary>
    [DataField]
    public Color Color = Color.LightGreen;
}
