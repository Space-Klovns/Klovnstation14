#nullable enable
using Content.Server._KS14.Voice;
using Content.Shared._KS14.Voice;
using Robust.Shared.Network;

namespace Content.IntegrationTests.Tests._KS14.Voice;

/// <summary>
///     One chunk of silent microphone audio, handed to the server as a player's voice link does.
/// </summary>
internal static class KsVoiceTestChunk
{
    /// <remarks>Call it on the server thread.</remarks>
    public static void Send(KsVoiceSystem voiceSystem, NetUserId speaker)
    {
        var samples = new short[KsVoiceConstants.MaxChunkSamples];
        var payload = KsVoiceEncoder.Create(KsVoiceCodec.Adpcm, opusBitrate: 32000, opusComplexity: 2).Encode(samples);
        voiceSystem.HandleChunk(new KsVoiceInboundChunk(speaker, KsVoiceCodec.Adpcm, payload, StreamStart: false, AbuseTriggered: false));
    }
}
