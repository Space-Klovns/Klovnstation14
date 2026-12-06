namespace Content.Client._KS14.Extraction.Devices;

/// <summary>
///     The client's own clock of a chronometer the local player holds: how far it has looked for warnings, and when it
///         last buzzed and crackled. Client-side only; kept by <see cref="KsRaidWatchSystem"/>, on a watch in one of
///         the local player's containers. Its times are not paused fields: a client does not pause entities, and the
///         routine buzz follows the server's <see cref="Content.Shared._KS14.Extraction.Devices.KsRaidWatchComponent.NextBuzz"/>, which is.
/// </summary>
[RegisterComponent, Access(typeof(KsRaidWatchSystem))]
public sealed partial class KsRaidWatchAlarmComponent : Component
{
    /// <summary>
    ///     The end time the warnings were last looked for against; a new one starts the look over from now.
    /// </summary>
    [ViewVariables]
    public TimeSpan SeenEndTime;

    /// <summary>
    ///     The time the warnings were looked for up to.
    /// </summary>
    [ViewVariables]
    public TimeSpan CheckedUntil;

    /// <summary>
    ///     When this client last buzzed (or crackled for a buzz) or found the holder off the raid map at a due time: the
    ///         server puts the routine buzz an interval after each, before its new due time arrives here.
    /// </summary>
    [ViewVariables]
    public TimeSpan LastBuzz;

    [ViewVariables]
    public TimeSpan NextCrackle;
}
