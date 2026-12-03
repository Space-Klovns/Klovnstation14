namespace Content.Server._KS14.Extraction.Devices;

/// <summary>
///     The server's clock of a chronometer (<see cref="Content.Shared._KS14.Extraction.Devices.KsRaidWatchComponent"/>):
///         when it next buzzes or crackles, and which raid map it buzzes for. Added at map init; nothing here is saved.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause, Access(typeof(KsRaidWatchSystem))]
public sealed partial class KsRaidWatchTimerComponent : Component
{
    /// <summary>
    ///     The open raid's map; null while no raid is open.
    /// </summary>
    [ViewVariables]
    public EntityUid? RaidMapUid;

    [ViewVariables, AutoPausedField]
    public TimeSpan NextBuzz;

    [ViewVariables, AutoPausedField]
    public TimeSpan NextCrackle;
}
