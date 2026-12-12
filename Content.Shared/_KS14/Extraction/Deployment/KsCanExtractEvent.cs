using Content.Shared._KS14.PopupLocalization;
using Robust.Shared.Audio;

namespace Content.Shared._KS14.Extraction.Deployment;

/// <summary>
///     Asks an extraction point's kind whether <see cref="User"/> may take it now. Raised at the point, on both sides,
///         whenever the answer is wanted: before the point locks on, when it finishes, on the server before anyone is
///         moved, and when it is examined. Pure: a handler only calls <see cref="Refuse"/>, so the question can be asked
///         any number of times. Which refusal stands does not depend on the order handlers run in: the one of the
///         earliest <see cref="KsExtractRefusalRank"/>, then of the first message id in ordinal order.
/// </summary>
[ByRefEvent]
public record struct KsCanExtractEvent(EntityUid User)
{
    /// <summary>
    ///     Why the user is turned away; null if nothing refuses.
    /// </summary>
    public KsPopupMessage? Refusal { get; private set; }

    /// <summary>
    ///     The sound of the refusal; null for the point's own.
    /// </summary>
    public SoundSpecifier? RefuseSound { get; private set; }

    /// <summary>
    ///     The rank of <see cref="Refusal"/>.
    /// </summary>
    public KsExtractRefusalRank RefusalRank { get; private set; }

    public readonly bool Refused => Refusal != null;

    public void Refuse(KsPopupMessage message, SoundSpecifier? sound = null, KsExtractRefusalRank rank = KsExtractRefusalRank.State)
    {
        if (Refusal is { } current
            && (rank > RefusalRank || rank == RefusalRank && string.CompareOrdinal(message.Id, current.Id) >= 0))
            return;

        Refusal = message;
        RefuseSound = sound;
        RefusalRank = rank;
    }
}

/// <summary>
///     How a refusal of <see cref="KsCanExtractEvent"/> ranks against another on the same point: the earliest stands, so
///         the user hears first what no effort of theirs fixes, and last what they could bring or pay.
/// </summary>
public enum KsExtractRefusalRank : byte
{
    /// <summary>
    ///     The point, or the user, is not fit for it: closed, unpowered, not a contractor.
    /// </summary>
    State,

    /// <summary>
    ///     The point wants something brought to it: a crate in its cradle.
    /// </summary>
    Cargo,

    /// <summary>
    ///     The point wants paying.
    /// </summary>
    Price,
}
