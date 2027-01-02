using Content.Shared.Dataset;
using Robust.Shared.Audio;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Hallucinations.Kinds;

/// <summary>
///     A line of speech only that player reads. The server picks the line, and the speaker if it is a real player:
///         see <see cref="KsPrivateHallucinationEvent"/>.
/// </summary>
public sealed partial class KsSpeechHallucination : KsHallucinationKindBase<KsSpeechHallucination>
{
    /// <summary>
    ///     Shown as the speaker's name when there is no other.
    /// </summary>
    public static readonly LocId UnknownSpeakerName = "ks-hallucination-speaker-unknown";

    [DataField(required: true)]
    public ProtoId<LocalizedDatasetPrototype> Lines;

    [DataField]
    public KsSpeechSource Source = KsSpeechSource.Nobody;

    /// <summary>
    ///     The name shown for <see cref="KsSpeechSource.Nobody"/> (null: <see cref="UnknownSpeakerName"/>) or
    ///         <see cref="KsSpeechSource.Figure"/> (null: the figure's own name). Ignored for a real player.
    /// </summary>
    [DataField]
    public LocId? SpeakerName;

    /// <summary>
    ///     The figure that appears and says the line, for <see cref="KsSpeechSource.Figure"/>.
    /// </summary>
    [DataField]
    public KsFigureHallucination? Figure;

    [DataField]
    public KsSpeechChannel Channel = KsSpeechChannel.Local;

    /// <summary>
    ///     Played with the line, in place of a voice. Lines are never voiced.
    /// </summary>
    [DataField]
    public SoundSpecifier? Sound;
}

public enum KsSpeechSource : byte
{
    Nobody,
    Figure,

    /// <summary>
    ///     Credited to another player nearby, who never said it. Admin logged.
    /// </summary>
    RealPlayer,
}

public enum KsSpeechChannel : byte
{
    Local,
    Whisper,
}
