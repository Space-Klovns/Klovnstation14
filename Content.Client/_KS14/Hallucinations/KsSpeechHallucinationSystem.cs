using Content.Client.UserInterface.Systems.Chat;
using Content.Shared._KS14.Hallucinations;
using Content.Shared._KS14.Hallucinations.Kinds;
using Content.Shared._KS14.Language;
using Content.Shared.Chat;
using Robust.Client.Player;
using Robust.Client.UserInterface;
using Robust.Shared.Random;
using Robust.Shared.Utility;

namespace Content.Client._KS14.Hallucinations;

/// <summary>
///     The lines only this player reads, put in their chat as if they had been spoken.
/// </summary>
public sealed partial class KsSpeechHallucinationSystem : EntitySystem
{
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IUserInterfaceManager _userInterfaceManager = default!;
    [Dependency] private KsFigureHallucinationSystem _figureSystem = default!;
    [Dependency] private KsSoundHallucinationSystem _soundSystem = default!;
    [Dependency] private SharedChatSystem _chatSystem = default!;

    private static readonly LocId SayWrapMessage = "chat-manager-entity-say-wrap-message";
    private static readonly LocId BoldSayWrapMessage = "chat-manager-entity-say-bold-wrap-message";
    private static readonly LocId WhisperWrapMessage = "chat-manager-entity-whisper-wrap-message";

    [SubscribeLocalEvent]
    private void OnPlaySpeech(ref KsPlayHallucinationEvent<KsSpeechHallucination> args)
    {
        if (_playerManager.LocalEntity is not { } playerUid ||
            args.Message.Line is not { } line ||
            !TryResolveSpeaker(args.Kind, args.Message.Speaker, out var speakerUid, out var name))
            return;

        Show(args.Kind.Channel, speakerUid, name, Loc.GetString(line), args.Message.Speaker);

        if (args.Kind.Sound is { } sound)
            _soundSystem.Play(sound, playerUid, speakerUid.IsValid() ? Transform(speakerUid).Coordinates : null);
    }

    /// <summary>
    ///     Who seems to be speaking. <paramref name="speakerUid"/> is invalid if nobody is there to be seen saying it.
    /// </summary>
    private bool TryResolveSpeaker(
        KsSpeechHallucination speech,
        KsCreditedSpeaker? credited,
        out EntityUid speakerUid,
        out string name)
    {
        speakerUid = EntityUid.Invalid;
        name = Loc.GetString(speech.SpeakerName ?? KsSpeechHallucination.UnknownSpeakerName);

        switch (speech.Source)
        {
            case KsSpeechSource.RealPlayer:
                // A speaker this client was never told of can't be named.
                if (credited is not { } speaker || !TryGetEntity(speaker.Entity, out var creditedUid))
                    return false;

                speakerUid = creditedUid.Value;
                name = speaker.Name;
                return true;

            case KsSpeechSource.Figure:
                if (speech.Figure is not { } figure || !_figureSystem.TrySpawnFigure(figure, out speakerUid))
                    return false;

                if (speech.SpeakerName is null)
                    name = Name(speakerUid);

                return true;

            default:
                return true;
        }
    }

    private void Show(KsSpeechChannel channel, EntityUid speakerUid, string name, string message, KsCreditedSpeaker? credited)
    {
        var isWhisper = channel == KsSpeechChannel.Whisper;
        var speakerNetEntity = speakerUid.IsValid() ? GetNetEntity(speakerUid) : NetEntity.Invalid;

        var chatMessage = new ChatMessage(
            isWhisper ? ChatChannel.Whisper : ChatChannel.Local,
            message,
            isWhisper ? WrapWhisper(name, message, credited) : WrapSay(speakerUid, name, message, credited),
            speakerNetEntity,
            senderKey: null);

        _userInterfaceManager.GetUIController<ChatUIController>()
            .ProcessChatMessage(chatMessage, speechBubble: speakerUid.IsValid());
    }

    private string WrapWhisper(string name, string message, KsCreditedSpeaker? credited)
    {
        return Loc.GetString(WhisperWrapMessage,
            ("entityName", FormattedMessage.EscapeText(name)),
            ("message", Style(TryGetLanguage(credited), message)));
    }

    private string WrapSay(EntityUid speakerUid, string name, string message, KsCreditedSpeaker? credited)
    {
        var speech = _chatSystem.GetSpeechVerb(speakerUid, message);
        if (credited?.SpeechVerb is { } verbId && ProtoMan.Resolve(verbId, out var verb))
            speech = verb;

        var language = TryGetLanguage(credited);
        var (fontId, fontSize) = language?.ResolveFont(speech) ?? (speech.FontId, speech.FontSize);

        return Loc.GetString(speech.Bold ? BoldSayWrapMessage : SayWrapMessage,
            ("entityName", FormattedMessage.EscapeText(name)),
            ("verb", Loc.GetString(_random.Pick(speech.SpeechVerbStrings))),
            ("fontType", fontId),
            ("fontSize", fontSize),
            ("message", Style(language, message)));
    }

    private KsLanguagePrototype? TryGetLanguage(KsCreditedSpeaker? credited)
    {
        return credited?.Language is { } id && ProtoMan.Resolve(id, out var language) ? language : null;
    }

    private static string Style(KsLanguagePrototype? language, string message)
    {
        var escaped = FormattedMessage.EscapeText(message);
        return language?.StyleMessage(escaped) ?? escaped;
    }
}
