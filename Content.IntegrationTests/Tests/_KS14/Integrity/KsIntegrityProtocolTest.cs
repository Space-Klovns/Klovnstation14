using System.Collections.Generic;
using System.Linq;
using Content.Server._KS14.Integrity;
using Content.Shared._KS14.Integrity;
using Lidgren.Network;
using Robust.Shared.Network;

namespace Content.IntegrationTests.Tests._KS14.Integrity;

/// <summary>
///     The integrity messages on the wire: everything a real sender writes is read back, and a message past any
///         limit is refused before it is allocated for. A reader that throws disconnects whoever sent the message,
///         so both halves matter.
/// </summary>
[TestFixture]
[TestOf(typeof(KsIntegrityReportMessage))]
public sealed class KsIntegrityProtocolTest
{
    private static NetOutgoingMessage NewBuffer()
    {
        return (NetOutgoingMessage)Activator.CreateInstance(typeof(NetOutgoingMessage), nonPublic: true)!;
    }

    /// <summary>
    ///     What was written to <paramref name="written"/>, as it would arrive.
    /// </summary>
    private static NetIncomingMessage Incoming(NetOutgoingMessage written)
    {
        var incoming = (NetIncomingMessage)Activator.CreateInstance(typeof(NetIncomingMessage), nonPublic: true)!;
        var data = new byte[Math.Max(written.LengthBytes, 1)];
        Array.Copy(written.Data, data, written.LengthBytes);
        incoming.Data = data;
        incoming.LengthBits = written.LengthBits;
        incoming.Position = 0;
        return incoming;
    }

    private static TMessage RoundTrip<TMessage>(TMessage message) where TMessage : NetMessage, new()
    {
        var buffer = NewBuffer();
        message.WriteToBuffer(buffer, null);

        var read = new TMessage();
        read.ReadFromBuffer(Incoming(buffer), null);
        return read;
    }

    private static byte[] Bytes(int length, byte first)
    {
        var bytes = new byte[length];
        for (var i = 0; i < length; i++)
            bytes[i] = (byte)(first + i);

        return bytes;
    }

    private static KsIntegrityReportMessage FullReport()
    {
        var report = new KsIntegrityReportMessage
        {
            Nonce = Bytes(KsIntegrityProtocol.NonceBytes, 1),
            Sequence = 41,
            StoredToken = Bytes(KsIntegrityProtocol.TokenBytes, 100),
        };

        for (var i = 0; i < KsIntegrityProbes.Count; i++)
            report.Runs.Add(new KsIntegrityProbeRun((KsIntegrityProbeId)i, (uint)i + 1, (uint)i * 1000));

        report.Findings.Add(new KsIntegrityFinding(KsIntegrityProbeId.TypeMembership, KsIntegrityFindingCode.NotInReportedAssembly, KsIntegritySeverity.Definitive, 3, "Robust.Client!Some.Mod.Type"));
        report.Findings.Add(new KsIntegrityFinding(KsIntegrityProbeId.HookLatency, KsIntegrityFindingCode.LatencyMeasured, KsIntegritySeverity.Info, 1, new string('x', KsIntegrityFinding.MaxDetailLength)));
        report.Digest = report.ComputeDigest();
        return report;
    }

    [Test]
    public void ReportSurvivesTheWire()
    {
        var sent = FullReport();
        var read = RoundTrip(sent);

        Assert.Multiple(() =>
        {
            Assert.That(read.ProtocolVersion, Is.EqualTo(KsIntegrityProtocol.Version));
            Assert.That(read.Nonce, Is.EqualTo(sent.Nonce));
            Assert.That(read.Sequence, Is.EqualTo(sent.Sequence));
            Assert.That(read.Runs, Is.EqualTo(sent.Runs));
            Assert.That(read.Findings, Is.EqualTo(sent.Findings));
            Assert.That(read.StoredToken, Is.EqualTo(sent.StoredToken));
            Assert.That(read.Digest, Is.EqualTo(sent.Digest));
            Assert.That(read.ComputeDigest(), Is.EqualTo(read.Digest), "A report read back should still match its digest.");
            Assert.That(read.IsUnsolicited, Is.False);
        });
    }

    [Test]
    public void EmptyReportSurvivesTheWire()
    {
        var read = RoundTrip(new KsIntegrityReportMessage());

        Assert.Multiple(() =>
        {
            Assert.That(read.Runs, Is.Empty);
            Assert.That(read.Findings, Is.Empty);
            Assert.That(read.StoredToken, Is.Empty);
            Assert.That(read.IsUnsolicited, "A report with no nonce set is one nobody asked for.");
        });
    }

    [Test]
    public void ChallengeSurvivesTheWire([Values] bool withToken)
    {
        var sent = new KsIntegrityChallengeMessage
        {
            Nonce = Bytes(KsIntegrityProtocol.NonceBytes, 9),
            ProbeMask = 0b1010_0101,
            Token = withToken ? Bytes(KsIntegrityProtocol.TokenBytes, 50) : Array.Empty<byte>(),
        };

        var read = RoundTrip(sent);

        Assert.Multiple(() =>
        {
            Assert.That(read.ProtocolVersion, Is.EqualTo(sent.ProtocolVersion));
            Assert.That(read.Nonce, Is.EqualTo(sent.Nonce));
            Assert.That(read.ProbeMask, Is.EqualTo(sent.ProbeMask));
            Assert.That(read.Token, Is.EqualTo(sent.Token));
        });
    }

    [Test]
    public void DigestCoversEveryField()
    {
        var baseline = FullReport().ComputeDigest();
        var variants = new List<(string What, KsIntegrityReportMessage Report)>();

        void Vary(string what, Action<KsIntegrityReportMessage> change)
        {
            var report = FullReport();
            change(report);
            variants.Add((what, report));
        }

        Vary("the nonce", report => report.Nonce[5] ^= 1);
        Vary("the sequence", report => report.Sequence++);
        Vary("a probe run", report => report.Runs[4] = report.Runs[4] with { RunCount = 99 });
        Vary("a dropped run", report => report.Runs.RemoveAt(0));
        Vary("a finding's severity", report => report.Findings[0] = report.Findings[0] with { Severity = KsIntegritySeverity.Info });
        Vary("a finding's detail", report => report.Findings[0] = report.Findings[0] with { Detail = "Robust.Client!Some.Mod.Typf" });
        Vary("a dropped finding", report => report.Findings.RemoveAt(0));
        Vary("the stored token", report => report.StoredToken[0] ^= 1);
        Vary("the protocol version", report => report.ProtocolVersion++);

        Assert.Multiple(() =>
        {
            foreach (var (what, report) in variants)
                Assert.That(report.ComputeDigest(), Is.Not.EqualTo(baseline), $"Changing {what} left the digest as it was.");
        });
    }

    private static void WriteReportHeader(NetOutgoingMessage buffer)
    {
        buffer.Write(KsIntegrityProtocol.Version);
        buffer.Write(new byte[KsIntegrityProtocol.NonceBytes]);
        buffer.Write(0u);
    }

    private static void AssertRefused(NetOutgoingMessage buffer, string why)
    {
        // Lidgren throws its own exception for reading past the end; ours are InvalidOperationException.
        Assert.That(() => new KsIntegrityReportMessage().ReadFromBuffer(Incoming(buffer), null),
            Throws.Exception,
            $"A report was read although {why}.");
    }

    [Test]
    public void ReportOverALimitIsRefused()
    {
        var tooManyRuns = NewBuffer();
        WriteReportHeader(tooManyRuns);
        tooManyRuns.WriteVariableInt32(KsIntegrityProtocol.MaxRuns + 1);
        tooManyRuns.Write(new byte[(KsIntegrityProtocol.MaxRuns + 1) * 9]);
        AssertRefused(tooManyRuns, "it holds more probe runs than the limit");

        var lyingRuns = NewBuffer();
        WriteReportHeader(lyingRuns);
        lyingRuns.WriteVariableInt32(KsIntegrityProtocol.MaxRuns);
        AssertRefused(lyingRuns, "it declares probe runs with no data behind them");

        var tooManyFindings = NewBuffer();
        WriteReportHeader(tooManyFindings);
        tooManyFindings.WriteVariableInt32(0);
        tooManyFindings.WriteVariableInt32(KsIntegrityProtocol.MaxFindings + 1);
        tooManyFindings.Write(new byte[(KsIntegrityProtocol.MaxFindings + 1) * 9]);
        AssertRefused(tooManyFindings, "it holds more findings than the limit");

        var longDetail = NewBuffer();
        WriteReportHeader(longDetail);
        longDetail.WriteVariableInt32(0);
        longDetail.WriteVariableInt32(1);
        longDetail.Write((byte)KsIntegrityProbeId.BaitFrame);
        longDetail.Write((ushort)KsIntegrityFindingCode.OwnFrameMissing);
        longDetail.Write((byte)KsIntegritySeverity.Definitive);
        longDetail.Write(1u);
        longDetail.Write(new string('x', KsIntegrityFinding.MaxDetailLength + 1));
        longDetail.Write((byte)0);
        longDetail.Write(new byte[KsIntegrityProtocol.DigestBytes]);
        AssertRefused(longDetail, "a finding's detail is longer than the limit");

        var oddToken = NewBuffer();
        WriteReportHeader(oddToken);
        oddToken.WriteVariableInt32(0);
        oddToken.WriteVariableInt32(0);
        oddToken.Write((byte)5);
        oddToken.Write(new byte[5 + KsIntegrityProtocol.DigestBytes]);
        AssertRefused(oddToken, "its token is neither absent nor whole");
    }

    /// <summary>
    ///     The reference cheat launcher drops any outgoing console command that does not start with one of these
    ///         words. The echo command is only worth sending while it is one the launcher drops.
    /// </summary>
    [Test]
    public void EchoCommandIsOneAPatchedClientDrops()
    {
        Assert.That(KsIntegrityProtocol.CommandPrefixesAPatchedClientStillSends, Is.Not.Empty, "No words to compare the echo command with.");

        var sent = $"{KsIntegrityProtocol.EchoCommand} 00FF";
        Assert.That(KsIntegrityProtocol.CommandPrefixesAPatchedClientStillSends.Where(prefix => sent.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)),
            Is.Empty,
            "The echo command starts with a word the reference launcher lets through, so it no longer says anything.");
    }

    [Test]
    public void LoggedDetailCannotForgeALine()
    {
        var escaped = KsIntegrityServerManager.Escape("ok\n[WARN] forged {User} [color=red]‮text\\");

        Assert.Multiple(() =>
        {
            Assert.That(escaped, Does.StartWith("ok"));
            Assert.That(escaped.Any(character => character < ' ' || character > '~'), Is.False, "Control and non-ASCII characters must be escaped.");
            Assert.That(escaped, Does.Not.Contain("[").And.Not.Contain("{"), "Markup and log template brackets must be escaped.");
            Assert.That(escaped, Does.Contain("\\u000a"));
        });
    }
}
