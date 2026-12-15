using System.Threading.Tasks;

namespace Content.Server._KS14.Administration.AdminMenu;

/// <summary>
///     What an admin asks of the F7 menu, each kind gated on its own.
/// </summary>
public enum KsAdminMenuRequestKind : byte
{
    Players,
    Round,
    Details,
    Bans,
    Pardon,
    OpenLogs,
}

/// <summary>
///     One admin's limit for one kind of request: one runs at a time, no closer than <see cref="MinGap"/> to the last, and the
///         requests that arrived meanwhile wait here. A plain class held by the system and dropped with the session.
/// </summary>
public sealed class KsAdminMenuRequestGate(TimeSpan minGap)
{
    public readonly TimeSpan MinGap = minGap;

    /// <summary>
    ///     The earliest time the next request may start.
    /// </summary>
    public TimeSpan NextAllowed;

    public bool InFlight;

    /// <summary>
    ///     Whether a timer is already set to start the waiting request.
    /// </summary>
    public bool Scheduled;

    /// <summary>
    ///     Set when the session leaves, so work that finishes afterwards starts nothing.
    /// </summary>
    public bool Closed;

    public readonly Queue<Func<Task>> Pending = new();
}
