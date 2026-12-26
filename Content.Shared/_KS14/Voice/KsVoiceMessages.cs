using System.Numerics;
using Content.Shared._KS14.Network;
using Lidgren.Network;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Voice;

/// <summary>
///     Server to client: one chunk of a talker's voice, encoded with <see cref="Codec"/>. Sent unreliably, since
///         audio that arrives late is useless; <see cref="Sequence"/> lets the client reorder and detect gaps.
/// </summary>
public sealed class KsVoiceFrameMessage : NetMessage
{
    /// <summary>
    ///     Largest payload accepted: an ADPCM chunk of <see cref="KsVoiceConstants.MaxChunkSamples"/>, which is also
    ///         the cap the Opus encoder is given.
    /// </summary>
    public static readonly int MaxPayloadBytes = KsVoiceAdpcm.EncodedSize(KsVoiceConstants.MaxChunkSamples);

    public override MsgGroups MsgGroup => MsgGroups.Command;

    public override NetDeliveryMethod DeliveryMethod => NetDeliveryMethod.Unreliable;

    public NetEntity Source;
    public ushort Sequence;
    public KsVoiceCodec Codec;

    /// <summary>
    ///     The first packet of a fresh encoder: listeners decode it, and what follows, with a fresh decoder.
    /// </summary>
    public bool StreamStart;

    public byte[] Payload = [];

    /// <summary>
    ///     Whether <see cref="Position"/> is set: the talker is heard through a crew vehicle's hull, from the other
    ///         side of it than the listener is on, so there is no place on the listener's map that their entity stands.
    /// </summary>
    public bool HasPosition;

    /// <summary>
    ///     Where the talker is heard from, on the map the listener's eye is on: over the vehicle's interior for a
    ///         listener inside it, or on the world outside, where the talker sits over it, for one outside or one
    ///         whose view seat has the eye out there. Only with <see cref="HasPosition"/>.
    /// </summary>
    public Vector2 Position;

    /// <summary>
    ///     How far, in tiles, this talker can be heard from <see cref="Position"/>, when that is more than the voice range
    ///         setting (<c>klovn.voice.range</c>) the client holds: a crew vehicle's intercom carries voice from the hull
    ///         as far as its own range. Zero is the setting's range. Only with <see cref="HasPosition"/>; clamped on read
    ///         to <see cref="MaxHullRange"/>.
    /// </summary>
    public float HullRange;

    /// <summary>
    ///     The most a <see cref="HullRange"/> can ask of a client, in tiles. A larger or non-finite value is read as this
    ///         or as zero.
    /// </summary>
    public const float MaxHullRange = 100f;

    /// <summary>
    ///     A <see cref="HullRange"/> as sent: finite and within <c>0</c> to <see cref="MaxHullRange"/>, since anything
    ///         else is no range a client should play at.
    /// </summary>
    public static float SanitizeHullRange(float range)
        => float.IsFinite(range) ? Math.Clamp(range, 0f, MaxHullRange) : 0f;

    public override void ReadFromBuffer(NetIncomingMessage buffer, IRobustSerializer serializer)
    {
        KsNetMessageLimits.AssertNotReceivedByServer(this);

        Source = buffer.ReadNetEntity();
        Sequence = buffer.ReadUInt16();
        Codec = (KsVoiceCodec)buffer.ReadByte();
        StreamStart = buffer.ReadBoolean();
        HasPosition = buffer.ReadBoolean();
        if (HasPosition)
        {
            Position = new Vector2(buffer.ReadFloat(), buffer.ReadFloat());
            HullRange = SanitizeHullRange(buffer.ReadFloat());
        }

        var length = (int)buffer.ReadUInt16();
        KsNetMessageLimits.AssertAtMost(length, MaxPayloadBytes);
        buffer.AssertAtLeastSize(length);

        Payload = new byte[length];
        buffer.ReadBytes(Payload, 0, length);
    }

    public override void WriteToBuffer(NetOutgoingMessage buffer, IRobustSerializer serializer)
    {
        buffer.Write(Source);
        buffer.Write(Sequence);
        buffer.Write((byte)Codec);
        buffer.Write(StreamStart);
        buffer.Write(HasPosition);
        if (HasPosition)
        {
            buffer.Write(Position.X);
            buffer.Write(Position.Y);
            buffer.Write(SanitizeHullRange(HullRange));
        }

        buffer.Write((ushort)Payload.Length);
        buffer.Write(Payload);
    }

    public override int EstimateBufferSize()
        => 22 + Payload.Length;
}

/// <summary>
///     Client to server: the push-to-talk key was pressed or released.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsVoicePushToTalkEvent(bool held) : EntityEventArgs
{
    public readonly bool Held = held;
}

/// <summary>
///     Client to server: send me my voice link, optionally invalidating the old one first.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsVoiceRequestLinkEvent(bool reset) : EntityEventArgs
{
    public readonly bool Reset = reset;
}

/// <summary>
///     Server to client: this session's personal voice link, or null with an error when none can be issued.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsVoiceLinkEvent(string? url, string? errorLocId) : EntityEventArgs
{
    public readonly string? Url = url;
    public readonly string? ErrorLocId = errorLocId;
}

/// <summary>
///     Server to client: whether this session currently has a microphone page connected.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsVoiceUplinkStatusEvent(bool connected) : EntityEventArgs
{
    public readonly bool Connected = connected;
}

/// <summary>
///     One relayed voice chunk, as recorded into replays: the same data as <see cref="KsVoiceFrameMessage"/>, as an
///         event, because replays only carry events. Never sent over the network; a replay plays it back as if it
///         had been.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsVoiceReplayFrameEvent(
    NetEntity source,
    ushort sequence,
    KsVoiceCodec codec,
    bool streamStart,
    byte[] payload,
    MapCoordinates? hullCoordinates = null,
    float hullRange = 0f)
    : EntityEventArgs
{
    public readonly NetEntity Source = source;
    public readonly ushort Sequence = sequence;
    public readonly KsVoiceCodec Codec = codec;
    public readonly bool StreamStart = streamStart;
    public readonly byte[] Payload = payload;

    /// <summary>
    ///     Where the player who recorded this heard the talker from, when it was through a crew vehicle's hull
    ///         (<see cref="KsVoiceFrameMessage.Position"/>), with the map they were on: whoever watches the replay may be
    ///         on another. Null otherwise, in server recordings, which are nobody's hearing, and in recordings older
    ///         than this field.
    /// </summary>
    public readonly MapCoordinates? HullCoordinates = hullCoordinates;

    /// <inheritdoc cref="KsVoiceFrameMessage.HullRange"/>
    public readonly float HullRange = hullRange;
}
