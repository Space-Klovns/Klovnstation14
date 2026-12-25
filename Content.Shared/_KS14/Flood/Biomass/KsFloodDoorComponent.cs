namespace Content.Shared._KS14.Flood.Biomass;

/// <summary>
/// A door of Flood tissue. Only the Flood can open it, and it closes by itself.
/// </summary>
[RegisterComponent]
[Access(typeof(KsFloodDoorSystem))]
public sealed partial class KsFloodDoorComponent : Component
{
    /// <summary>
    /// How long the door stays open.
    /// </summary>
    [DataField]
    public TimeSpan OpenTime = TimeSpan.FromSeconds(3);
}
