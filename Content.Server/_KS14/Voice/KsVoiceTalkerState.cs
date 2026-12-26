using Content.Shared.ActionBlocker;

namespace Content.Server._KS14.Voice;

/// <summary>
///     What <see cref="KsVoiceSystem"/> keeps about one player who has talked, or has a microphone page connected.
/// </summary>
internal sealed class KsVoiceTalkerState
{
    public bool PushToTalkHeld;
    public ushort Sequence;
    public EntityUid? IndicatorUid;
    public TimeSpan TalkingUntil;
    public TimeSpan? BurstStart;
    public TimeSpan LastRelay;
    public TimeSpan CooldownUntil;
    public TimeSpan AutoMuteUntil;
    public bool PageStateSent;
    public TimeSpan NextLinkResetAllowed;
    public KsVoiceBlockReason? LastPageBlock;
    public bool LastPageVoiceActivation;

    /// <summary>
    ///     When the last chunk arrived from the page, relayed or not.
    /// </summary>
    public TimeSpan LastChunkReceived;

    /// <summary>
    ///     The body that failed <see cref="ActionBlockerSystem.CanSpeak"/> during the current key press, if any.
    /// </summary>
    public EntityUid? CannotSpeakBodyUid;
}
