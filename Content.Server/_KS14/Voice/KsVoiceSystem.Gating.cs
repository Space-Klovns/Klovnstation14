using Content.Shared._KS14.CCVar;
using Content.Shared.ActionBlocker;
using Robust.Shared.Player;

namespace Content.Server._KS14.Voice;

/// <summary>
///     Whether a player may talk right now, and why not.
/// </summary>
public sealed partial class KsVoiceSystem
{
    /// <summary>
    ///     Whether this player talks without holding push-to-talk: their own setting, if the server allows it.
    /// </summary>
    public bool IsVoiceActivated(ICommonSession session)
    {
        return _voiceActivationAllowed && _configurationManager.GetClientCVar(session.Channel, KsCCVars.VoiceActivation);
    }

    /// <param name="attempt">
    ///     Whether the player is trying to talk right now (audio arrived, or the key is down), rather than their page's
    ///         state just being brought up to date. Only an attempt runs <see cref="ActionBlockerSystem.CanSpeak"/>,
    ///         whose refusal can show a popup.
    /// </param>
    private KsVoiceBlockReason? GetBlockReason(ICommonSession session, KsVoiceTalkerState state, TimeSpan now, bool voiceActivation, bool attempt, out EntityUid speakerUid)
    {
        speakerUid = default;

        if (!_enabled)
            return KsVoiceBlockReason.Disabled;

        if (_mutes.ContainsKey(session.UserId))
            return KsVoiceBlockReason.AdminMuted;

        if (state.AutoMuteUntil > now)
            return KsVoiceBlockReason.AutoMuted;

        if (state.CooldownUntil > now)
            return KsVoiceBlockReason.Cooldown;

        if (session.AttachedEntity is not { Valid: true } attachedUid ||
            _ghostQuery.HasComp(attachedUid))
        {
            return KsVoiceBlockReason.NoBody;
        }

        speakerUid = attachedUid;

        if (!state.PushToTalkHeld && !voiceActivation)
            return KsVoiceBlockReason.NotHoldingKey;

        // CanSpeak runs every chunk, so something that starts blocking mid-sentence stops the voice at once. But the
        //      handlers that refuse speech also show a popup (MutingSystem's "you can't speak", for one), which would
        //      then fire several times a second. So once this body is refused, the refusal stands for the rest of the
        //      key press (or, with voice activation, the utterance): one popup per attempt to talk, and a fresh check
        //      on the next.
        if (state.CannotSpeakBodyUid == attachedUid)
            return KsVoiceBlockReason.CannotSpeak;

        // Not trying to talk, so no CanSpeak: its refusals show popups. Report what can be seen without it instead, so a
        //      page isn't told it's live for a body that plainly can't speak. The real check runs on the next attempt.
        if (!attempt)
        {
            return _mobStateSystem.IsIncapacitated(attachedUid) ||
                   _sleepingQuery.HasComp(attachedUid) ||
                   _mutedQuery.HasComp(attachedUid)
                ? KsVoiceBlockReason.CannotSpeak
                : null;
        }

        if (!_actionBlockerSystem.CanSpeak(attachedUid))
        {
            state.CannotSpeakBodyUid = attachedUid;
            return KsVoiceBlockReason.CannotSpeak;
        }

        return null;
    }
}
