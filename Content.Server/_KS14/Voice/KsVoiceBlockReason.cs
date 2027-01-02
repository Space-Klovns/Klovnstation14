namespace Content.Server._KS14.Voice;

/// <summary>
///     Why a talker's audio is not being relayed right now.
/// </summary>
public enum KsVoiceBlockReason : byte
{
    Disabled,
    AdminMuted,
    AutoMuted,
    Cooldown,
    NoBody,
    NotHoldingKey,
    CannotSpeak,
}
