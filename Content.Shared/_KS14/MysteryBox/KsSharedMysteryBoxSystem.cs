namespace Content.Shared._KS14.MysteryBox;

/// <summary>
///     Shared helpers for the mystery box timeline. The server drives the state machine, the client drives
///         the visuals; both derive from this.
/// </summary>
public abstract partial class KsSharedMysteryBoxSystem : EntitySystem
{
    /// <summary>
    ///     The times, measured from activation, at which the rolling prize prop changes icon. This is tgstation's
    ///         <c>loop_icon_changes</c>: each step's delay grows by one decisecond, so the changes slow down.
    /// </summary>
    public static List<TimeSpan> GetRollTimes(TimeSpan chooseDuration)
    {
        var times = new List<TimeSpan>();
        var chooseDeciseconds = (int)Math.Round(chooseDuration.TotalSeconds * 10);

        var delay = 1;
        var delta = 1;
        var counter = 0;
        while (counter + delta + delay < chooseDeciseconds)
        {
            delay += delta;
            counter += delay;
            times.Add(TimeSpan.FromSeconds(counter / 10.0));
        }

        if (times.Count == 0)
            times.Add(TimeSpan.Zero);

        return times;
    }

    /// <summary>
    ///     Whether the prize is currently claimable.
    /// </summary>
    public static bool IsClaimable(KsMysteryBoxState state) =>
        state is KsMysteryBoxState.Presenting or KsMysteryBoxState.Expiring;

    /// <summary>
    ///     Whether the box is open (the prop is visible).
    /// </summary>
    public static bool IsOpen(KsMysteryBoxState state) =>
        state is KsMysteryBoxState.Choosing or KsMysteryBoxState.Presenting or KsMysteryBoxState.Expiring;
}
