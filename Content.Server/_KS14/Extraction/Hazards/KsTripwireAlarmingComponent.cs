namespace Content.Server._KS14.Extraction.Hazards;

/// <summary>
///     On a tripwire while its alarm sounds, so that only sounding alarms are walked each tick.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause, Access(typeof(KsTripwireSystem))]
public sealed partial class KsTripwireAlarmingComponent : Component
{
    [ViewVariables, AutoPausedField]
    public TimeSpan AlarmEnd;

    /// <summary>
    ///     The lights this alarm turned red, to give back at its end.
    /// </summary>
    [ViewVariables]
    public HashSet<EntityUid> ReddenedLights = new();
}
