using Content.Shared._KS14.Voice;

namespace Content.Server._KS14.Voice;

/// <summary>
///     Which codec relayed audio is encoded with, from <c>klovn.voice.codec</c> and the <c>klovn.voice.opus_*</c> cvars.
/// </summary>
public readonly record struct KsVoiceEncoderSettings(KsVoiceCodec Codec, int OpusBitrate, int OpusComplexity)
{
    /// <summary>
    ///     Whether an existing encoder already produces what these settings ask for.
    /// </summary>
    public bool Fits(KsVoiceEncoder encoder)
    {
        return encoder.Codec == Codec &&
               (encoder is not KsVoiceOpusEncoder opusEncoder ||
                opusEncoder.Bitrate == KsVoiceOpus.ClampBitrate(OpusBitrate) &&
                opusEncoder.Complexity == KsVoiceOpus.ClampComplexity(OpusComplexity));
    }

    public KsVoiceEncoder CreateEncoder()
        => KsVoiceEncoder.Create(Codec, OpusBitrate, OpusComplexity);
}
