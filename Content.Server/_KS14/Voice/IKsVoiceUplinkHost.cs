using System.Net;
using Robust.Shared.Network;

namespace Content.Server._KS14.Voice;

/// <summary>
///     What a <see cref="KsVoiceUplinkConnection"/> needs from its owner. Called from websocket threads.
/// </summary>
public interface IKsVoiceUplinkHost
{
    KsVoiceProcessorSettings ProcessorSettings { get; }

    KsVoiceEncoderSettings EncoderSettings { get; }

    float UplinkRateFactor { get; }

    bool TryAuthenticate(string token, out NetUserId userId, out string userName);

    void OnAuthenticationFailed(IPAddress remoteAddress);

    void OnAuthenticated(KsVoiceUplinkConnection connection);

    void OnChunk(KsVoiceUplinkConnection connection, KsVoiceInboundChunk chunk);

    void OnClosed(KsVoiceUplinkConnection connection);
}
