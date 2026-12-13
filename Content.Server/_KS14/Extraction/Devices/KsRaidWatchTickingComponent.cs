namespace Content.Server._KS14.Extraction.Devices;

/// <summary>
///     On a held chronometer while its holder is being irradiated: when it ticks next, and the gap between ticks, set by
///         <see cref="KsRaidWatchSystem"/> at each radiation update. Not saved.
/// </summary>
[RegisterComponent, UnsavedComponent, AutoGenerateComponentPause, Access(typeof(KsRaidWatchSystem))]
public sealed partial class KsRaidWatchTickingComponent : Component
{
    [ViewVariables, AutoPausedField]
    public TimeSpan NextTick;

    [ViewVariables(VVAccess.ReadOnly)]
    public TimeSpan Interval;
}
