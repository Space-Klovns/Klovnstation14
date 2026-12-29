namespace Content.Shared._KS14.Integrity;

/// <summary>
///     What the server makes of a player's integrity reports, for admins to see. Ordered by how much an admin
///         should care, which is what the player list sorts by.
/// </summary>
public enum KsIntegrityStatus : byte
{
    /// <summary>The checks are off on this server.</summary>
    Disabled = 0,

    /// <summary>An admin, whom the checks leave alone.</summary>
    Exempt,

    /// <summary>The last report covered every check asked for, and nothing has been found.</summary>
    Clean,

    /// <summary>No challenge has been answered yet.</summary>
    Pending,

    /// <summary>
    ///     The last report left out checks it was asked for. A slow or loading client does that too, so it says nothing
    ///         about cheating; the next full report clears it.
    /// </summary>
    Incomplete,

    /// <summary>Several challenges in a row went unanswered.</summary>
    NoResponse,

    /// <summary>Something an unmodified client can do, but seldom does.</summary>
    Suspicious,

    /// <summary>Something an unmodified client cannot do.</summary>
    Flagged,
}

public static class KsIntegrityStatusNames
{
    public static LocId Get(KsIntegrityStatus status)
    {
        return status switch
        {
            KsIntegrityStatus.Disabled => "ks-integrity-status-disabled",
            KsIntegrityStatus.Exempt => "ks-integrity-status-exempt",
            KsIntegrityStatus.Clean => "ks-integrity-status-clean",
            KsIntegrityStatus.Incomplete => "ks-integrity-status-incomplete",
            KsIntegrityStatus.NoResponse => "ks-integrity-status-no-response",
            KsIntegrityStatus.Suspicious => "ks-integrity-status-suspicious",
            KsIntegrityStatus.Flagged => "ks-integrity-status-flagged",
            _ => "ks-integrity-status-pending",
        };
    }
}
