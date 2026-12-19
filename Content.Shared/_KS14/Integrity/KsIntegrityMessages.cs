using System.IO;
using System.Text;
using Content.Shared._KS14.Network;
using Lidgren.Network;
using Robust.Shared.Network;
using Robust.Shared.Serialization;
using SpaceWizards.Sodium;

namespace Content.Shared._KS14.Integrity;

/// <summary>
///     Sizes and limits both integrity messages share.
/// </summary>
public static class KsIntegrityProtocol
{
    /// <summary>
    ///     Version of the wire format and of what the probes mean. A client that does not know the version a
    ///         challenge carries answers with an empty report carrying its own.
    /// </summary>
    public const ushort Version = 1;

    public const int NonceBytes = 16;
    public const int TokenBytes = 32;
    public const int DigestBytes = 32;

    /// <summary>
    ///     Seconds the probes a challenge asks for may take on the client before it sends the report without the
    ///         rest. The server's <c>klovn.integrity.response_timeout</c> should not be shorter.
    /// </summary>
    public const float ChallengeDeadlineSeconds = 20f;

    /// <summary>
    ///     Probe runs in one report. There is one per probe, so a real report holds
    ///         <see cref="KsIntegrityProbes.Count"/>.
    /// </summary>
    public const int MaxRuns = 64;

    /// <summary>
    ///     Findings in one report. The client merges repeats and sends the most severe first, so a real report
    ///         holds a handful.
    /// </summary>
    public const int MaxFindings = 64;

    /// <summary>
    ///     The console command a client sends alongside each report, carrying the challenge's nonce in hex. The
    ///         reference launcher drops outgoing commands that do not start with one of sixteen words, so a report
    ///         that arrives without its command says something. The name must start with none of
    ///         <see cref="CommandPrefixesAPatchedClientStillSends"/>.
    /// </summary>
    public const string EchoCommand = "kssync";

    /// <summary>
    ///     The words the reference launcher lets an outgoing console command start with.
    /// </summary>
    public static readonly string[] CommandPrefixesAPatchedClientStillSends =
    {
        "observe", "joingame", "mapping", "toggleready", "suicide", "ghostroles", "deadmin", "readmin", "say",
        "whisper", "me", "ghost", "ooc", "looc", "adminremarks", "forcemap",
    };

    /// <summary>
    ///     Reads a block that is either absent or exactly <paramref name="length"/> bytes long.
    /// </summary>
    internal static byte[] ReadOptionalBlock(NetIncomingMessage buffer, int length)
    {
        var declared = buffer.ReadByte();
        if (declared == 0)
            return Array.Empty<byte>();

        if (declared != length)
            throw new InvalidOperationException($"Net message declares a block of {declared} bytes, not 0 or {length}.");

        buffer.AssertAtLeastSize(length);
        return buffer.ReadBytes(length);
    }

    internal static void WriteOptionalBlock(NetOutgoingMessage buffer, byte[] block, int length)
    {
        if (block.Length != length)
        {
            buffer.Write((byte)0);
            return;
        }

        buffer.Write((byte)length);
        buffer.Write(block);
    }

    internal static void WriteFixedBlock(NetOutgoingMessage buffer, byte[] block, int length)
    {
        if (block.Length == length)
        {
            buffer.Write(block);
            return;
        }

        // Never write a block of the wrong size: the reader would take whatever follows for the rest of it.
        buffer.Write(new byte[length]);
    }
}

/// <summary>
///     Server to client: run these probes and report, quoting this nonce.
/// </summary>
public sealed class KsIntegrityChallengeMessage : NetMessage
{
    public override MsgGroups MsgGroup => MsgGroups.Command;

    public override NetDeliveryMethod DeliveryMethod => NetDeliveryMethod.ReliableOrdered;

    public ushort ProtocolVersion = KsIntegrityProtocol.Version;

    /// <summary>
    ///     Random per challenge, <see cref="KsIntegrityProtocol.NonceBytes"/> long.
    /// </summary>
    public byte[] Nonce = Array.Empty<byte>();

    /// <summary>
    ///     One bit per <see cref="KsIntegrityProbeId"/>. Lets the server vary what it asks for.
    /// </summary>
    public uint ProbeMask;

    /// <summary>
    ///     A new persistence token for the client to store, <see cref="KsIntegrityProtocol.TokenBytes"/> long, or
    ///         empty when the server issues none.
    /// </summary>
    public byte[] Token = Array.Empty<byte>();

    public override void ReadFromBuffer(NetIncomingMessage buffer, IRobustSerializer serializer)
    {
        KsNetMessageLimits.AssertNotReceivedByServer(this);

        ProtocolVersion = buffer.ReadUInt16();
        buffer.AssertAtLeastSize(KsIntegrityProtocol.NonceBytes);
        Nonce = buffer.ReadBytes(KsIntegrityProtocol.NonceBytes);
        ProbeMask = buffer.ReadUInt32();
        Token = KsIntegrityProtocol.ReadOptionalBlock(buffer, KsIntegrityProtocol.TokenBytes);
    }

    public override void WriteToBuffer(NetOutgoingMessage buffer, IRobustSerializer serializer)
    {
        buffer.Write(ProtocolVersion);
        KsIntegrityProtocol.WriteFixedBlock(buffer, Nonce, KsIntegrityProtocol.NonceBytes);
        buffer.Write(ProbeMask);
        KsIntegrityProtocol.WriteOptionalBlock(buffer, Token, KsIntegrityProtocol.TokenBytes);
    }

    public override int EstimateBufferSize()
    {
        return sizeof(ushort) + KsIntegrityProtocol.NonceBytes + sizeof(uint) + 1 + KsIntegrityProtocol.TokenBytes;
    }
}

/// <summary>
///     Client to server: what the probes saw. Everything in it is client input.
/// </summary>
public sealed class KsIntegrityReportMessage : NetMessage
{
    public override MsgGroups MsgGroup => MsgGroups.Command;

    public override NetDeliveryMethod DeliveryMethod => NetDeliveryMethod.ReliableOrdered;

    public ushort ProtocolVersion = KsIntegrityProtocol.Version;

    /// <summary>
    ///     The nonce of the challenge this answers, or all zeroes for a report nobody asked for.
    /// </summary>
    public byte[] Nonce = new byte[KsIntegrityProtocol.NonceBytes];

    /// <summary>
    ///     Counts up from zero for each report sent over one connection.
    /// </summary>
    public uint Sequence;

    public List<KsIntegrityProbeRun> Runs = new();

    public List<KsIntegrityFinding> Findings = new();

    /// <summary>
    ///     The persistence token the client found in its user data, or empty if it found none.
    /// </summary>
    public byte[] StoredToken = Array.Empty<byte>();

    /// <summary>
    ///     <see cref="ComputeDigest"/> as the sender computed it.
    /// </summary>
    public byte[] Digest = new byte[KsIntegrityProtocol.DigestBytes];

    /// <summary>
    ///     True if <see cref="Nonce"/> is all zeroes: a report nobody asked for.
    /// </summary>
    public bool IsUnsolicited
    {
        get
        {
            foreach (var value in Nonce)
            {
                if (value != 0)
                    return false;
            }

            return true;
        }
    }

    public override void ReadFromBuffer(NetIncomingMessage buffer, IRobustSerializer serializer)
    {
        ProtocolVersion = buffer.ReadUInt16();
        buffer.AssertAtLeastSize(KsIntegrityProtocol.NonceBytes);
        Nonce = buffer.ReadBytes(KsIntegrityProtocol.NonceBytes);
        Sequence = buffer.ReadUInt32();

        var runCount = buffer.ReadVariableInt32();
        KsNetMessageLimits.AssertAtMost(runCount, KsIntegrityProtocol.MaxRuns);
        // A probe id and two counters each.
        buffer.AssertAtLeastSize(runCount * (sizeof(byte) + sizeof(uint) + sizeof(uint)));
        Runs = new List<KsIntegrityProbeRun>(runCount);
        for (var i = 0; i < runCount; i++)
        {
            // Unknown ids are kept as they came: the server logs them, and must check before using one.
            var probe = (KsIntegrityProbeId)buffer.ReadByte();
            var count = buffer.ReadUInt32();
            var duration = buffer.ReadUInt32();
            Runs.Add(new KsIntegrityProbeRun(probe, count, duration));
        }

        var findingCount = buffer.ReadVariableInt32();
        KsNetMessageLimits.AssertAtMost(findingCount, KsIntegrityProtocol.MaxFindings);
        // A probe id, a code, a severity and a count each, before any detail.
        buffer.AssertAtLeastSize(findingCount * (sizeof(byte) + sizeof(ushort) + sizeof(byte) + sizeof(uint) + NetMessageExt.MinSizeOfString));
        Findings = new List<KsIntegrityFinding>(findingCount);
        for (var i = 0; i < findingCount; i++)
        {
            var probe = (KsIntegrityProbeId)buffer.ReadByte();
            var code = (KsIntegrityFindingCode)buffer.ReadUInt16();
            var severity = (KsIntegritySeverity)buffer.ReadByte();
            var count = buffer.ReadUInt32();
            var detail = buffer.ReadString();
            KsNetMessageLimits.AssertAtMost(detail.Length, KsIntegrityFinding.MaxDetailLength);
            Findings.Add(new KsIntegrityFinding(probe, code, severity, count, detail));
        }

        StoredToken = KsIntegrityProtocol.ReadOptionalBlock(buffer, KsIntegrityProtocol.TokenBytes);
        buffer.AssertAtLeastSize(KsIntegrityProtocol.DigestBytes);
        Digest = buffer.ReadBytes(KsIntegrityProtocol.DigestBytes);
    }

    public override void WriteToBuffer(NetOutgoingMessage buffer, IRobustSerializer serializer)
    {
        buffer.Write(ProtocolVersion);
        KsIntegrityProtocol.WriteFixedBlock(buffer, Nonce, KsIntegrityProtocol.NonceBytes);
        buffer.Write(Sequence);

        buffer.WriteVariableInt32(Runs.Count);
        foreach (var run in Runs)
        {
            buffer.Write((byte)run.Probe);
            buffer.Write(run.RunCount);
            buffer.Write(run.LastDurationMicroseconds);
        }

        buffer.WriteVariableInt32(Findings.Count);
        foreach (var finding in Findings)
        {
            buffer.Write((byte)finding.Probe);
            buffer.Write((ushort)finding.Code);
            buffer.Write((byte)finding.Severity);
            buffer.Write(finding.Count);
            buffer.Write(finding.Detail);
        }

        KsIntegrityProtocol.WriteOptionalBlock(buffer, StoredToken, KsIntegrityProtocol.TokenBytes);
        KsIntegrityProtocol.WriteFixedBlock(buffer, Digest, KsIntegrityProtocol.DigestBytes);
    }

    public override int EstimateBufferSize()
    {
        var size = 64 + KsIntegrityProtocol.TokenBytes + KsIntegrityProtocol.DigestBytes + Runs.Count * 9;
        foreach (var finding in Findings)
            size += 12 + finding.Detail.Length * 2;

        return size;
    }

    /// <summary>
    ///     Blake2b over every field but <see cref="Digest"/>, keyed with the nonce. It ties a report to its
    ///         challenge, and makes one edited or replayed outside the game process fail. Code inside the process
    ///         can compute it as easily as this does: it is not a signature.
    /// </summary>
    public byte[] ComputeDigest()
    {
        using var stream = new MemoryStream();
        WriteUInt32(stream, ProtocolVersion);
        stream.Write(Nonce, 0, Nonce.Length);
        WriteUInt32(stream, Sequence);

        WriteUInt32(stream, (uint)Runs.Count);
        foreach (var run in Runs)
        {
            stream.WriteByte((byte)run.Probe);
            WriteUInt32(stream, run.RunCount);
            WriteUInt32(stream, run.LastDurationMicroseconds);
        }

        WriteUInt32(stream, (uint)Findings.Count);
        foreach (var finding in Findings)
        {
            stream.WriteByte((byte)finding.Probe);
            WriteUInt32(stream, (uint)finding.Code);
            stream.WriteByte((byte)finding.Severity);
            WriteUInt32(stream, finding.Count);

            // Length first, so that two details cannot be re-split into different ones with the same bytes.
            var detail = Encoding.UTF8.GetBytes(finding.Detail);
            WriteUInt32(stream, (uint)detail.Length);
            stream.Write(detail, 0, detail.Length);
        }

        WriteUInt32(stream, (uint)StoredToken.Length);
        stream.Write(StoredToken, 0, StoredToken.Length);

        // Blake2b takes a key of 16 to 64 bytes. A nonce of any other length is not one the server issued.
        var key = Nonce.Length == KsIntegrityProtocol.NonceBytes ? Nonce : new byte[KsIntegrityProtocol.NonceBytes];
        return CryptoGenericHashBlake2B.Hash(KsIntegrityProtocol.DigestBytes, stream.ToArray(), key);
    }

    private static void WriteUInt32(Stream stream, uint value)
    {
        stream.WriteByte((byte)value);
        stream.WriteByte((byte)(value >> 8));
        stream.WriteByte((byte)(value >> 16));
        stream.WriteByte((byte)(value >> 24));
    }
}
