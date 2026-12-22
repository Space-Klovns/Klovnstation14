namespace Content.Shared._KS14.Flood.Biomass;

/// <summary>
/// Lets a Flood form grow structures with <see cref="KsFloodBuildActionEvent"/>.
/// </summary>
[RegisterComponent]
[Access(typeof(KsSharedFloodBuildingSystem))]
public sealed partial class KsFloodBuilderComponent : Component
{
    /// <summary>
    /// How long every build action is locked after one of them, unless its own cooldown is longer.
    /// </summary>
    [DataField]
    public TimeSpan Recovery = TimeSpan.Zero;
}
