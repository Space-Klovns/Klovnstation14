using Robust.Shared.Timing;

namespace Content.Shared._KS14.Timing;

/// <summary>
///     A repeating timer in shared code that doesn't dirty its component every time it goes off.
/// </summary>
/// <remarks>
///     The server moves the networked "next" time on as usual, without dirtying it. A client never moves it: the value it
///         holds is one point of the schedule, and every later point is a whole number of intervals after it, so which
///         ticks are due follows from the clock alone, on the first prediction of a tick and on every repeat of it.
///     A client-side entity is never rolled back, so it is advanced as on the server: callers pass false for it.
///     Whoever changes the interval on the server must dirty the "next" time along with it.
/// </remarks>
public static class KsSchedule
{
    public static bool TryAdvance(ref TimeSpan next, TimeSpan interval, IGameTiming timing, bool isClient)
    {
        if (!isClient)
        {
            if (timing.CurTime < next)
                return false;

            next += interval;
            return true;
        }

        return IsDue(next, interval, timing.CurTime, timing.TickPeriod);
    }

    /// <summary>
    ///     Whether this tick is the first at or after some point of the schedule that starts at <paramref name="anchor"/>.
    /// </summary>
    public static bool IsDue(TimeSpan anchor, TimeSpan interval, TimeSpan curTime, TimeSpan tickPeriod)
    {
        var elapsed = curTime - anchor;
        if (elapsed < TimeSpan.Zero)
            return false;

        return interval <= tickPeriod || elapsed.Ticks % interval.Ticks < tickPeriod.Ticks;
    }
}
