namespace Content.Server._KS14.Flood.Hive;

/// <summary>
/// Put on a station once its crew has been warned of the Flood, so that no warning is repeated.
/// </summary>
[RegisterComponent, Access(typeof(KsFloodAlertSystem))]
public sealed partial class KsFloodStationAlertComponent : Component
{
    /// <summary>
    /// The highest infestation stage announced to this station.
    /// </summary>
    [DataField]
    public int AnnouncedStage;
}
