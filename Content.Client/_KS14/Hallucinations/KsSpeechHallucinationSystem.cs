using Content.Client.UserInterface.Systems.Chat;
using Content.Shared._KS14.Hallucinations.Kinds;
using Content.Shared.Chat;
using Content.Shared.IdentityManagement;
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
            !TryResolveSpeaker(args.Kind, args.Message.Speaker, playerUid, out var speakerUid, out var name))
            return;

        Show(args.Kind.Channel, speakerUid, name, Loc.GetString(line));

        if (args.Kind.Sound is { } sound)
            _soundSystem.Play(sound, playerUid, speakerUid.IsValid() ? Transform(speakerUid).Coordinates : null);
    }

    /// <summary>
    ///     Who seems to be speaking. <paramref name="speakerUid"/> is invalid if nobody is there to be seen saying it.
    /// </summary>
    private bool TryResolveSpeaker(
        KsSpeechHallucination speech,
        NetEntity? speakerNetEntity,
        EntityUid playerUid,
        out EntityUid speakerUid,
        out string name)
    {
        speakerUid = EntityUid.Invalid;
        name = Loc.GetString(speech.SpeakerName ?? KsSpeechHallucination.UnknownSpeakerName);

        switch (speech.Source)
        {
            case KsSpeechSource.RealPlayer:
                // A speaker this client was never told of can't be named.
                if (!TryGetEntity(speakerNetEntity, out var creditedUid))
                    return false;

                speakerUid = creditedUid.Value;
                name = Identity.Name(speakerUid, EntityManager, playerUid);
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

    private void Show(KsSpeechChannel channel, EntityUid speakerUid, string name, string message)
    {
        var isWhisper = channel == KsSpeechChannel.Whisper;
        var speakerNetEntity = speakerUid.IsValid() ? GetNetEntity(speakerUid) : NetEntity.Invalid;

        var chatMessage = new ChatMessage(
            isWhisper ? ChatChannel.Whisper : ChatChannel.Local,
            message,
            isWhisper ? WrapWhisper(name, message) : WrapSay(speakerUid, name, message),
            speakerNetEntity,
            senderKey: null);

        _userInterfaceManager.GetUIController<ChatUIController>()
            .ProcessChatMessage(chatMessage, speechBubble: speakerUid.IsValid());
    }

    private string WrapWhisper(string name, string message)
    {
        return Loc.GetString(WhisperWrapMessage,
            ("entityName", FormattedMessage.EscapeText(name)),
            ("message", FormattedMessage.EscapeText(message)));
    }

    private string WrapSay(EntityUid speakerUid, string name, string message)
    {
        var speech = _chatSystem.GetSpeechVerb(speakerUid, message);
        return Loc.GetString(speech.Bold ? BoldSayWrapMessage : SayWrapMessage,
            ("entityName", FormattedMessage.EscapeText(name)),
            ("verb", Loc.GetString(_random.Pick(speech.SpeechVerbStrings))),
            ("fontType", speech.FontId),
            ("fontSize", speech.FontSize),
            ("message", FormattedMessage.EscapeText(message)));
    }
}
