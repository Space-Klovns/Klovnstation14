namespace Content.Server._KS14.Flood.Biomass;

/// <summary>
/// A door that the carpet beside it is slowly working into.
/// </summary>
[RegisterComponent, Access(typeof(KsFloodDoorDigestionSystem))]
public sealed partial class KsFloodDigestedDoorComponent : Component
{
    /// <summary>
    /// How much of the work is done, as the time it would have taken the smallest hive.
    /// </summary>
    [DataField]
    public TimeSpan Progress;
}
