using System.Numerics;
using Content.Server._KS14.Language;
using Content.Server.Administration.Logs;
using Content.Shared._KS14.Hallucinations;
using Content.Shared._KS14.Hallucinations.Kinds;
using Content.Shared._KS14.Language;
using Content.Shared.ActionBlocker;
using Content.Shared.Chat;
using Content.Shared.Database;
using Content.Shared.Mobs.Systems;
using Content.Shared.Speech.Muting;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._KS14.Hallucinations;

/// <summary>
///     Tells one player to perceive something, having picked whatever has to be agreed or logged server-side.
/// </summary>
public sealed partial class KsPrivateHallucinationSystem : EntitySystem
{
    [Dependency] private IAdminLogManager _adminLogManager = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private ActionBlockerSystem _actionBlockerSystem = default!;
    [Dependency] private KsLanguageSystem _languageSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private EntityQuery<MutedComponent> _mutedQuery = default!;

    private readonly List<EntityUid> _speakers = new();

    /// <summary>
    ///     Sends a hallucination to <paramref name="session"/> alone, and returns whether it was sent. It isn't if the
    ///         player has no body, or if the line needs a real speaker and nobody qualifies.
    /// </summary>
    public bool TrySend(ICommonSession session, ProtoId<KsHallucinationPrototype> id)
    {
        if (session.AttachedEntity is not { } targetUid || !ProtoMan.TryIndex(id, out var hallucination))
            return false;

        if (hallucination.Kind is not KsSpeechHallucination speech)
        {
            RaiseNetworkEvent(new KsPrivateHallucinationEvent(id), session);
            return true;
        }

        var lines = ProtoMan.Index(speech.Lines).Values;
        LocId line = lines[_random.Next(lines.Count)];
        KsCreditedSpeaker? speaker = null;

        if (speech.Source == KsSpeechSource.RealPlayer)
        {
            if (!TryPickSpeaker(targetUid, speech.Channel, out var speakerUid))
                return false;

            speaker = DescribeSpeaker(speakerUid, line);

            // Logged as chat, so that an admin searching for a reported line finds that it was never said.
            _adminLogManager.Add(LogType.Chat, LogImpact.Low,
                $"Private hallucination, never spoken: {ToPrettyString(targetUid):target} alone was shown a line credited to {ToPrettyString(speakerUid):speaker}: {line.Id} \"{Loc.GetString(line)}\"");
        }

        RaiseNetworkEvent(new KsPrivateHallucinationEvent(id, line, speaker), session);
        return true;
    }

    /// <summary>
    ///     How chat would show <paramref name="speakerUid"/> saying <paramref name="line"/>.
    /// </summary>
    private KsCreditedSpeaker DescribeSpeaker(EntityUid speakerUid, LocId line)
    {
        var nameEvent = new TransformSpeakerNameEvent(speakerUid, Name(speakerUid));
        RaiseLocalEvent(speakerUid, nameEvent);

        var language = _languageSystem.TryStartUtterance(speakerUid, Loc.GetString(line), out var utterance)
            ? utterance.LanguageId
            : (ProtoId<KsLanguagePrototype>?)null;

        return new KsCreditedSpeaker(GetNetEntity(speakerUid), nameEvent.VoiceName, nameEvent.SpeechVerb, language);
    }

    /// <summary>
    ///     Another victim near enough that <paramref name="targetUid"/> could have heard them.
    /// </summary>
    private bool TryPickSpeaker(EntityUid targetUid, KsSpeechChannel channel, out EntityUid speakerUid)
    {
        var range = channel == KsSpeechChannel.Whisper
            ? SharedChatSystem.WhisperClearRange
            : SharedChatSystem.VoiceRange;
        var targetMapUid = Transform(targetUid).MapUid;
        var targetPosition = _transformSystem.GetWorldPosition(targetUid);

        _speakers.Clear();
        var query = EntityQueryEnumerator<KsHallucinationVictimComponent, ActorComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out _, out var transformComponent))
        {
            if (uid != targetUid &&
                transformComponent.MapUid == targetMapUid &&
                Vector2.Distance(_transformSystem.GetWorldPosition(transformComponent), targetPosition) <= range &&
                CanBeCredited(uid, targetUid))
                _speakers.Add(uid);
        }

        speakerUid = _speakers.Count > 0 ? _random.Pick(_speakers) : EntityUid.Invalid;
        return speakerUid.IsValid();
    }

    private bool CanBeCredited(EntityUid uid, EntityUid targetUid)
    {
        return _mobStateSystem.IsAlive(uid) &&
               _actionBlockerSystem.CanConsciouslyPerformAction(uid) &&
               !_mutedQuery.HasComp(uid) &&
               IsUnderstoodBy(uid, targetUid);
    }

    /// <summary>
    ///     Whether <paramref name="targetUid"/> would hear <paramref name="speakerUid"/> unscrambled. A made-up line is
    ///         always readable, which would give it away.
    /// </summary>
    private bool IsUnderstoodBy(EntityUid speakerUid, EntityUid targetUid)
    {
        // No utterance means the default language, which is never scrambled.
        return !_languageSystem.TryStartUtterance(speakerUid, string.Empty, out var utterance) ||
               _languageSystem.Understands(targetUid, utterance);
    }
}
