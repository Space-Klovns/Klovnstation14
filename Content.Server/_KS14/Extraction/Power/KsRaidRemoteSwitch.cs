namespace Content.Server._KS14.Extraction.Power;

/// <summary>
///     The rule the plant and each district share for a bus change after <c>KsRaidPowerSystem.TrySwitchPower</c>: the
///         power network takes a few ticks to settle, so a change to the state the switch asked for, within the window
///         (<c>KsRaidPowerSettings.RemoteSwitchWindow</c>) of the switch, is the switch's doing; a later one is not.
/// </summary>
public static class KsRaidRemoteSwitch
{
    /// <summary>
    ///     Whether a bus now <paramref name="live"/> (or not) is the remote switch's doing: the last remote switch put it
    ///         to that state (<paramref name="switchedTo"/>, null if none is pending) and its window
    ///         (<paramref name="end"/>) has not run out.
    /// </summary>
    public static bool Counts(bool? switchedTo, TimeSpan end, bool live, TimeSpan now)
    {
        return switchedTo == live && now <= end;
    }
}
