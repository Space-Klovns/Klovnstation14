using Content.Shared._KS14.Voice;
using Robust.Shared.Network;

namespace Content.Server._KS14.Voice;

/// <summary>
///     One moderated chunk of microphone audio waiting on the main thread. <see cref="Payload"/> is empty when the page
///         wasn't transmitting, so the chunk wasn't encoded: it still counts for everything but relay.
///         <see cref="StreamStart"/> marks the first packet of a fresh encoder, where listeners start a fresh decoder.
/// </summary>
public readonly record struct KsVoiceInboundChunk(
    NetUserId UserId,
    KsVoiceCodec Codec,
    byte[] Payload,
    bool StreamStart,
    bool AbuseTriggered);
