using System.Linq;
using System.Numerics;
using Content.Shared._KS14.Voice;
using Robust.Shared.Map;

namespace Content.Client._KS14.Voice;

/// <summary>
///     One relayed chunk, still encoded. <see cref="StreamStart"/> marks where the server started a fresh encoder.
/// </summary>
internal readonly record struct KsVoicePacket(KsVoiceCodec Codec, byte[] Payload, bool StreamStart);

/// <summary>
///     One talker's jitter buffer and the chunks currently playing for them.
/// </summary>
internal sealed class KsVoiceSpeaker : IDisposable
{
    /// <summary>
    ///     Buffered audio beyond this is dropped, to stop latency growing after a network stall.
    /// </summary>
    private const int MaxBufferedSamples = KsVoiceConstants.SampleRate;

    /// <summary>
    ///     Packets that must arrive past a missing one before it is given up for lost.
    /// </summary>
    private const int MaxPendingBeforeSkip = 3;

    private readonly Dictionary<ushort, KsVoicePacket> _pending = [];
    private readonly List<short> _buffer = [];
    private ushort? _nextSequence;

    /// <summary>
    ///     This talker's decoder, replaced when their packets change codec. Stateful for Opus, so one per talker.
    /// </summary>
    private KsVoiceDecoder? _decoder;

    /// <summary>
    ///     Length of the last packet decoded, taken as the length of any that go missing.
    /// </summary>
    private int _lastPacketSamples = KsVoiceConstants.MaxChunkSamples;

    public readonly List<KsVoiceChunk> Chunks = [];
    public KsVoiceChunk? PendingStart;
    public TimeSpan LastReceived;
    public bool Started;
    public bool PreviousHadLookahead;

    /// <summary>
    ///     When the newest chunk will finish, kept here rather than on the chunk so it survives the chunk being
    ///         disposed. Refined from the source's own playback position while it plays.
    /// </summary>
    public TimeSpan LastChunkEndsAt;

    /// <summary>
    ///     Whether this talker is on the listener's map and in range, as of the last frame.
    /// </summary>
    public bool Audible;

    public float Occlusion;
    public TimeSpan OcclusionRefreshAt;

    /// <summary>
    ///     Where this talker is heard from, when heard through a crew vehicle's hull; null for one heard where their
    ///         entity is.
    /// </summary>
    public Vector2? HullPosition;

    /// <summary>
    ///     How far this talker is heard from <see cref="HullPosition"/> when that is not the voice range setting
    ///         (a crew vehicle's intercom), otherwise zero.
    /// </summary>
    public float HullRange;

    /// <summary>
    ///     The map <see cref="HullPosition"/> is on, in a replay; null for the one the listener is on.
    /// </summary>
    public MapId? HullMapId;

    public int BufferedSamples => _buffer.Count;

    public bool HasSources => Chunks.Count > 0;

    public KsVoiceChunk? Current => Chunks.Count > 0 ? Chunks[^1] : null;

    /// <summary>
    ///     Seconds until the newest chunk finishes; negative once it has.
    /// </summary>
    public float RemainingSeconds(TimeSpan now)
    {
        if (Current is { Started: true } current && current.Source.Playing)
        {
            var remaining = current.LengthSeconds - current.Source.PlaybackPosition;
            LastChunkEndsAt = now + TimeSpan.FromSeconds((double)remaining);
            return remaining;
        }

        return (float)(LastChunkEndsAt - now).TotalSeconds;
    }

    /// <summary>
    ///     While the talker's entity is unknown, keeps only the newest <paramref name="keepSamples"/> of audio.
    /// </summary>
    public void KeepNewest(int keepSamples)
    {
        if (_buffer.Count <= keepSamples)
            return;

        _buffer.RemoveRange(0, _buffer.Count - keepSamples);
        PreviousHadLookahead = false;
    }

    public void Receive(ushort sequence, KsVoicePacket packet, int jitterSamples, short[] scratch)
    {
        if (_nextSequence is { } next && (short)(sequence - next) < 0)
            return; // Arrived after we gave up on it.

        _nextSequence ??= sequence;
        _pending[sequence] = packet;

        Drain(scratch);

        if (_buffer.Count > MaxBufferedSamples)
        {
            // Dropping the head also drops any lookahead the playing chunk was going to crossfade into.
            _buffer.RemoveRange(0, _buffer.Count - jitterSamples);
            PreviousHadLookahead = false;
        }
    }

    private void Drain(short[] scratch)
    {
        while (true)
        {
            while (_nextSequence is { } next && _pending.Remove(next, out var packet))
            {
                Decode(packet, scratch);
                _nextSequence = (ushort)(next + 1);
            }

            if (_pending.Count < MaxPendingBeforeSkip || _nextSequence is not { } missing)
                return;

            // Give up on the missing packets and resume from the oldest one we have, letting the decoder fill in
            //      for what was lost if it can.
            var resume = _pending.Keys.MinBy(sequence => (short)(sequence - missing));
            Conceal((ushort)(resume - missing), scratch);
            _nextSequence = resume;
        }
    }

    private void Decode(KsVoicePacket packet, short[] scratch)
    {
        // A stream start is a fresh encoder on the server, so its packets need a decoder with no history either.
        if (_decoder == null || _decoder.Codec != packet.Codec || packet.StreamStart)
            _decoder = KsVoiceDecoder.Create(packet.Codec);

        var sampleCount = _decoder.Decode(packet.Payload, scratch);
        if (sampleCount <= 0)
        {
            // Malformed: as good as lost.
            Conceal(1, scratch);
            return;
        }

        _lastPacketSamples = sampleCount;
        Append(scratch, sampleCount);
    }

    private void Conceal(int lostPackets, short[] scratch)
    {
        if (_decoder == null)
            return;

        var sampleCount = _decoder.Conceal(lostPackets * _lastPacketSamples, scratch);
        if (sampleCount > 0)
            Append(scratch, sampleCount);
    }

    private void Append(short[] samples, int count)
    {
        // Not AddRange(ReadOnlySpan<T>), an extension the sandbox may not allow.
        _buffer.EnsureCapacity(_buffer.Count + count);
        for (var i = 0; i < count; i++)
            _buffer.Add(samples[i]);
    }

    /// <summary>
    ///     Takes up to <paramref name="count"/> samples for the next chunk, plus (without consuming them) the
    ///         following <paramref name="overlap"/> samples when available, to be crossfaded into the chunk after.
    /// </summary>
    public short[] TakeChunk(int count, int overlap, out bool hasLookahead)
    {
        // Keep back enough to carry a lookahead whenever the buffer allows it, even if that shortens the chunk:
        //      a chunk without one can't crossfade into the next.
        var take = _buffer.Count >= count + overlap
            ? count
            : _buffer.Count >= overlap * 2 ? _buffer.Count - overlap : _buffer.Count;
        hasLookahead = _buffer.Count - take >= overlap;

        var length = take + (hasLookahead ? overlap : 0);
        var samples = new short[length];
        _buffer.CopyTo(0, samples, 0, length);
        _buffer.RemoveRange(0, take);

        return samples;
    }

    public void AddChunk(KsVoiceChunk chunk)
        => Chunks.Add(chunk);

    /// <summary>
    ///     After a stall, discards the lookahead the last chunk already played (faded out), which no chunk will
    ///         now crossfade from.
    /// </summary>
    public void DropPlayedLookahead(int overlap)
    {
        if (!PreviousHadLookahead)
            return;

        PreviousHadLookahead = false;
        _buffer.RemoveRange(0, Math.Min(overlap, _buffer.Count));
    }

    public void DisposeFinished()
    {
        for (var i = Chunks.Count - 1; i >= 0; i--)
        {
            var chunk = Chunks[i];
            if (chunk == PendingStart || chunk.Source.Playing)
                continue;

            chunk.Dispose();
            Chunks.RemoveAt(i);
        }
    }

    public void Dispose()
    {
        foreach (var chunk in Chunks)
            chunk.Dispose();

        Chunks.Clear();
        PendingStart = null;
        _pending.Clear();
        _buffer.Clear();
        _decoder = null;
        _nextSequence = null;
        Started = false;
        PreviousHadLookahead = false;
    }
}
