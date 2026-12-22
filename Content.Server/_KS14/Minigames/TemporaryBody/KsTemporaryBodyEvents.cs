namespace Content.Server._KS14.Minigames.TemporaryBody;

/// <summary>
///     Why a mind left its temporary body.
/// </summary>
public enum KsTemporaryBodyReleaseReason : byte
{
    /// <summary>
    ///     <see cref="KsTemporaryBodySystem.Release"/> was called.
    /// </summary>
    Requested,

    /// <summary>
    ///     The player tried to ghost (the ghost button or command; the suicide and aghost commands release it too).
    /// </summary>
    GhostAttempt,

    /// <summary>
    ///     The body is being deleted.
    /// </summary>
    BodyDeleted,

    /// <summary>
    ///     The player's session left the body without a release: a disconnect, or something attaching it elsewhere.
    ///         The ghost is deleted, as a ghost whose player leaves it is.
    /// </summary>
    SessionDetached,

    /// <summary>
    ///     Something else took the mind out of the body (an admin's control-mob, a mind swap); it is left where it
    ///         went.
    /// </summary>
    MindMovedAway,

    /// <summary>
    ///     The mind itself was deleted (an admin erase) while visiting. Nothing is returned: the ghost goes with it.
    /// </summary>
    MindDeleted,
}

/// <summary>
///     Raised on a temporary body after its mind was released, whatever released it. The body still exists, unless
///         it is being deleted (<see cref="KsTemporaryBodyReleaseReason.BodyDeleted"/>); whoever lent it decides
///         what becomes of it.
/// </summary>
[ByRefEvent]
public readonly record struct KsTemporaryBodyReleasedEvent(EntityUid Mind, KsTemporaryBodyReleaseReason Reason);
