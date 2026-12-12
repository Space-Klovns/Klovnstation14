using Content.Shared._KS14.PopupLocalization;
using Robust.Shared.Audio;

namespace Content.Shared._KS14.Extraction.Deployment;

/// <summary>
///     Asks an extraction point's kind whether <see cref="User"/> may take it now. Raised at the point, on both sides,
///         whenever the answer is wanted: before the point locks on, when it finishes, on the server before anyone is
///         moved, and when it is examined. Pure: a handler only calls <see cref="Refuse"/>, so the question can be asked
///         any number of times. The first refusal stands.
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

    public readonly bool Refused => Refusal != null;

    public void Refuse(KsPopupMessage message, SoundSpecifier? sound = null)
    {
        if (Refused)
            return;

        Refusal = message;
        RefuseSound = sound;
    }
}
