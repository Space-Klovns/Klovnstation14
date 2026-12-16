namespace Content.Shared._KS14.Extraction;

/// <summary>
///     Raid clock arithmetic.
/// </summary>
public static class KsRaidTime
{
    /// <summary>
    ///     Whole minutes and the seconds past them, the time rounded up to the second and floored at nothing.
    /// </summary>
    public static (int Minutes, int Seconds) SplitTime(TimeSpan time)
    {
        var totalSeconds = Math.Max(0, (int) Math.Ceiling(time.TotalSeconds));
        return (totalSeconds / 60, totalSeconds % 60);
    }
}
