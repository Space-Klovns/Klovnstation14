using Robust.Shared.Network;

namespace Content.Server._KS14.Voice;

/// <summary>
///     What a talker's microphone page is told about whether, and why not, their audio is being relayed.
/// </summary>
public sealed partial class KsVoiceSystem
{
    private void UpdatePageState(NetUserId userId, KsVoiceTalkerState state, KsVoiceBlockReason? block, bool voiceActivation, TimeSpan now)
    {
        _uplinkManager.SetTransmitting(userId, block == null);

        if (state.PageStateSent && state.LastPageBlock == block && state.LastPageVoiceActivation == voiceActivation)
            return;

        state.PageStateSent = true;
        state.LastPageBlock = block;
        state.LastPageVoiceActivation = voiceActivation;

        double? seconds = block switch
        {
            KsVoiceBlockReason.AutoMuted => (state.AutoMuteUntil - now).TotalSeconds,
            KsVoiceBlockReason.Cooldown => (state.CooldownUntil - now).TotalSeconds,
            // Admin mutes run on real time so that they survive round restarts.
            KsVoiceBlockReason.AdminMuted when _mutes.TryGetValue(userId, out var mute) && mute.Until is { } until => (until - _gameTiming.RealTime).TotalSeconds,
            _ => null,
        };

        _uplinkManager.SendStatus(userId, new
        {
            type = "state",
            transmitting = block == null,
            reason = block == null ? null : ReasonId(block.Value),
            seconds = seconds == null ? (int?)null : (int)Math.Ceiling(Math.Max(0d, seconds.Value)),
            voiceActivation,
        });
    }

    /// <summary>
    ///     Re-evaluates and pushes the user's page state now, for changes that don't come with a chunk.
    /// </summary>
    private void RefreshPageState(NetUserId userId)
    {
        if (!_uplinkManager.IsConnected(userId) || !_playerManager.TryGetSessionById(userId, out var session))
            return;

        var state = GetTalker(userId);
        var now = _gameTiming.CurTime;
        var voiceActivation = IsVoiceActivated(session);

        // Pressing the key is trying to talk; a page just being told the current state isn't.
        var block = GetBlockReason(session, state, now, voiceActivation, attempt: state.PushToTalkHeld, out _);
        UpdatePageState(userId, state, block, voiceActivation, now);
    }

    /// <summary>
    ///     Resends every connected page's state, for a server setting the page shows.
    /// </summary>
    private void RefreshAllPageStates()
    {
        _scratchUsers.Clear();
        foreach (var (userId, state) in _talkers)
        {
            state.PageStateSent = false;
            _scratchUsers.Add(userId);
        }

        foreach (var userId in _scratchUsers)
            RefreshPageState(userId);
    }

    private static string ReasonId(KsVoiceBlockReason reason)
    {
        return reason switch
        {
            KsVoiceBlockReason.Disabled => "disabled",
            KsVoiceBlockReason.AdminMuted => "admin-muted",
            KsVoiceBlockReason.AutoMuted => "auto-muted",
            KsVoiceBlockReason.Cooldown => "cooldown",
            KsVoiceBlockReason.NoBody => "no-body",
            KsVoiceBlockReason.NotHoldingKey => "not-holding-key",
            KsVoiceBlockReason.CannotSpeak => "cannot-speak",
            _ => "unknown",
        };
    }
}
