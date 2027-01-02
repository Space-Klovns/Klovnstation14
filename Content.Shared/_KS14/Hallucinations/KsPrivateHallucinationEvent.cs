using Content.Shared._KS14.Language;
using Content.Shared.Speech;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Hallucinations;

/// <summary>
///     Tells one client, and nobody else, to perceive something.
/// </summary>
/// <param name="id">What to perceive. The client reads the rest from the prototype.</param>
/// <param name="line">The line to show, for speech.</param>
/// <param name="speaker">Who the line is credited to, for speech from a real player.</param>
[Serializable, NetSerializable]
public sealed class KsPrivateHallucinationEvent(
    ProtoId<KsHallucinationPrototype> id,
    LocId? line = null,
    KsCreditedSpeaker? speaker = null) : EntityEventArgs
{
    public readonly ProtoId<KsHallucinationPrototype> Id = id;
    public readonly LocId? Line = line;
    public readonly KsCreditedSpeaker? Speaker = speaker;
}

/// <summary>
///     A real player a line is credited to, as the server would show them saying it. The client can't know a voice
///         mask, or anyone else's language.
/// </summary>
/// <param name="Name">The name they are heard by, which a hidden face doesn't change.</param>
/// <param name="SpeechVerb">The speech verb their voice is given, if not their own.</param>
/// <param name="Language">The language they are speaking, if their lines look any different for it.</param>
[Serializable, NetSerializable]
public readonly record struct KsCreditedSpeaker(
    NetEntity Entity,
    string Name,
    ProtoId<SpeechVerbPrototype>? SpeechVerb = null,
    ProtoId<KsLanguagePrototype>? Language = null);
