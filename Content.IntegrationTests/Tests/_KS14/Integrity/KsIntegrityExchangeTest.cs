using System.Collections.Generic;
using System.Linq;
using Content.Client._KS14.Integrity;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Integrity;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Integrity;
using Robust.Shared.Player;

namespace Content.IntegrationTests.Tests._KS14.Integrity;

/// <summary>
///     The integrity exchange between a real client and server: a pooled client is an unmodified one, so its
///         probes must find nothing; a challenge is answered with a report and its echo command; and the server's
///         receiver accepts only what it should.
/// </summary>
/// <remarks>
///     A pooled client is driven by the test harness, loads content without the sandbox and keeps user data in
///         memory. So this cannot pin what a release client's stack looks like, or what its files do: those
///         probes report <c>Info</c> here, and are settled by the manual run the spec describes.
/// </remarks>
[TestFixture]
[TestOf(typeof(KsIntegrityServerManager))]
public sealed class KsIntegrityExchangeTest : GameTest
{
    /// <summary>
    ///     Assemblies only an integration test loads, which the client's probes are right to call foreign.
    /// </summary>
    private static readonly string[] TestOnlyAssemblies =
    {
        "Content.IntegrationTests",
        "Robust.UnitTesting",
        "Robust.Shared.Testing",
        "Robust.Server",
        "Content.Server",
    };

    /// <summary>
    ///     Ticks to wait for something that takes a handful, before calling it lost.
    /// </summary>
    private const int MaxWaitTicks = 3000;

    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private static string Describe(IEnumerable<KsIntegrityFinding> findings)
    {
        return string.Join("\n", findings.Select(finding => $"  {finding.Severity} {finding.Probe} {finding.Code} x{finding.Count} [{finding.Detail}]"));
    }

    private async Task Enable()
    {
        await OverrideCVar(Side.Server, KsCCVars.IntegrityEnabled, true);
        // A pooled client may be a local one, and so a host.
        await OverrideCVar(Side.Server, KsCCVars.IntegrityExemptAdmins, false);
        await Pair.RunTicksSync(5);
    }

    /// <summary>
    ///     Lets any challenge already open run out, and starts the session's state over.
    /// </summary>
    private async Task Settle()
    {
        var server = Pair.Server;
        var manager = server.ResolveDependency<KsIntegrityServerManager>();
        ICommonSession session = Pair.Player;

        for (var i = 0; i < MaxWaitTicks; i++)
        {
            var open = false;
            await server.WaitPost(() => open = manager.TryGetOpenChallengeNonce(session, out _));
            if (!open)
                break;

            await Pair.RunTicksSync(5);
        }

        await server.WaitPost(() => manager.ForgetSession(session));
    }

    [Test]
    public async Task PooledClientHasNoDefinitiveFinding()
    {
        await Enable();

        var client = Pair.Client;
        var manager = client.ResolveDependency<KsIntegrityManager>();

        List<KsIntegrityFinding> findings = null;
        await client.WaitPost(() => findings = manager.RunNow(KsIntegrityProbes.AllMask));

        await TestContext.Out.WriteLineAsync($"Findings on a pooled client:\n{Describe(findings)}");

        var definitive = findings.Where(finding => finding.Severity == KsIntegritySeverity.Definitive).ToList();
        Assert.That(definitive, Is.Empty, $"Probes found tampering on an unmodified client:\n{Describe(definitive)}");

        // The trusted set is the mod loader's modules and the baseline's anchors. Anything else a pooled client
        // loads types from is test scaffolding, and an engine assembly showing up here is an anchor to add.
        var suspicious = findings
            .Where(finding => finding.Severity == KsIntegritySeverity.Suspicious)
            .Where(finding => finding.Code != KsIntegrityFindingCode.ForeignAssembly
                              || !TestOnlyAssemblies.Any(assembly => finding.Detail.Contains(assembly + "!")))
            .ToList();
        Assert.That(suspicious, Is.Empty, $"Probes were suspicious of an unmodified client:\n{Describe(suspicious)}");
    }

    [Test]
    public async Task ChallengeIsAnsweredWithReportAndEcho()
    {
        await Enable();
        await Settle();

        var server = Pair.Server;
        var manager = server.ResolveDependency<KsIntegrityServerManager>();
        var tokenStore = server.ResolveDependency<IKsIntegrityTokenStore>();
        ICommonSession session = Pair.Player;

        var outcomes = new List<KsIntegrityChallengeOutcome>();
        var reports = new List<KsIntegrityReportMessage>();
        void OnClosed(ICommonSession closedSession, KsIntegrityChallengeOutcome outcome) => outcomes.Add(outcome);
        void OnReport(ICommonSession reportSession, KsIntegrityReportMessage report) => reports.Add(report);

        await server.WaitPost(() =>
        {
            manager.ChallengeClosed += OnClosed;
            manager.ReportReceived += OnReport;
        });

        try
        {
            for (var round = 0; round < 2; round++)
            {
                await server.WaitAssertion(() => Assert.That(manager.ChallengeNow(session), "The server would not challenge a connected client."));

                for (var i = 0; i < MaxWaitTicks && outcomes.Count <= round; i++)
                    await Pair.RunTicksSync(1);

                Assert.That(outcomes, Has.Count.EqualTo(round + 1), "The challenge never closed.");
                Assert.That(outcomes[round], Is.EqualTo(KsIntegrityChallengeOutcome.Answered),
                    "An unmodified client must answer with both a report and the echo command.");
            }

            var answers = reports.Where(report => !report.IsUnsolicited).ToList();
            Assert.That(answers, Has.Count.EqualTo(2));

            await TestContext.Out.WriteLineAsync($"First report:\n{Describe(answers[0].Findings)}");

            Assert.Multiple(() =>
            {
                Assert.That(answers[0].Runs, Has.Count.EqualTo(KsIntegrityProbes.Count));
                // Exception provenance has nothing to look at until a probe catches an exception, and on an
                // unmodified client with in-memory user data none does.
                Assert.That(answers[0].Runs.Where(run => run.RunCount == 0).Select(run => run.Probe),
                    Is.EquivalentTo(new[] { KsIntegrityProbeId.ExceptionProvenance }),
                    "A challenge for every probe should have run every probe.");
                Assert.That(answers.SelectMany(report => report.Findings).Where(finding => finding.Severity == KsIntegritySeverity.Definitive),
                    Is.Empty);
                Assert.That(answers[1].Sequence, Is.GreaterThan(answers[0].Sequence));
            });

            // The first challenge of a session issues a token, the client stores it, and its next report returns it.
            byte[] issued = null;
            await server.WaitPost(() => tokenStore.TryGetToken(session.UserId, out issued));
            Assert.That(issued, Has.Length.EqualTo(KsIntegrityProtocol.TokenBytes), "No token was issued.");
            Assert.That(answers[1].StoredToken, Is.EqualTo(issued), "The client did not return the token it was told to store.");
        }
        finally
        {
            await server.WaitPost(() =>
            {
                manager.ChallengeClosed -= OnClosed;
                manager.ReportReceived -= OnReport;
            });
        }
    }

    /// <summary>
    ///     A session that has been here a while is overdue, but its client still has to hear that the feature is on.
    /// </summary>
    [Test]
    public async Task TurningItOnGivesClientsTimeToHearOfIt()
    {
        var server = Pair.Server;
        var manager = server.ResolveDependency<KsIntegrityServerManager>();
        var policy = server.ResolveDependency<IKsIntegrityPolicy>();
        ICommonSession session = Pair.Player;

        await OverrideCVar(Side.Server, KsCCVars.IntegrityEnabled, false);
        await OverrideCVar(Side.Server, KsCCVars.IntegrityExemptAdmins, false);
        await OverrideCVar(Side.Server, KsCCVars.IntegrityChallengeInterval, 1f);
        await Settle();

        var ready = false;
        for (var i = 0; i < 100 && !ready; i++)
        {
            await Task.Delay(200);
            await server.WaitPost(() => ready = policy.IsReady(session));
        }

        Assert.That(ready, "precondition: the session may be challenged");
        await Task.Delay(1500); // past the interval

        var outcomes = new List<KsIntegrityChallengeOutcome>();
        void OnClosed(ICommonSession closedSession, KsIntegrityChallengeOutcome outcome) => outcomes.Add(outcome);
        await server.WaitPost(() => manager.ChallengeClosed += OnClosed);

        try
        {
            await OverrideCVar(Side.Server, KsCCVars.IntegrityEnabled, true);
            await server.WaitRunTicks(2);
            await server.WaitAssertion(() => Assert.That(manager.TryGetOpenChallengeNonce(session, out _), Is.False,
                "a client was challenged before it could know the feature is on"));

            for (var i = 0; i < 300 && outcomes.Count == 0; i++)
            {
                await Pair.RunTicksSync(5);
                await Task.Delay(50);
            }

            Assert.That(outcomes, Is.Not.Empty, "nobody was ever challenged");
            Assert.That(outcomes[0], Is.EqualTo(KsIntegrityChallengeOutcome.Answered));
        }
        finally
        {
            await server.WaitPost(() =>
            {
                manager.ChallengeClosed -= OnClosed;
                manager.ForgetSession(session);
            });
        }
    }

    private static KsIntegrityReportMessage Report(uint sequence, byte[] nonce = null)
    {
        var report = new KsIntegrityReportMessage { Sequence = sequence };
        if (nonce != null)
            report.Nonce = nonce;

        report.Findings.Add(new KsIntegrityFinding(KsIntegrityProbeId.BaitFrame, KsIntegrityFindingCode.OwnFrameMissing, KsIntegritySeverity.Definitive, 1, "test"));
        report.Digest = report.ComputeDigest();
        return report;
    }

    [Test]
    public async Task ReceiverAcceptsOnlyWhatItShould()
    {
        await Enable();
        await Settle();

        var server = Pair.Server;
        var manager = server.ResolveDependency<KsIntegrityServerManager>();
        ICommonSession session = Pair.Player;

        var received = new List<KsIntegrityReportMessage>();
        void OnReport(ICommonSession reportSession, KsIntegrityReportMessage report) => received.Add(report);

        try
        {
            await server.WaitAssertion(() =>
            {
                manager.ReportReceived += OnReport;

                // Far above anything the real client sends during the test.
                const uint Sequence = 1_000_000;

                var edited = Report(Sequence);
                edited.Findings.Clear();
                Assert.That(manager.HandleReport(session, edited), Is.EqualTo(KsIntegrityReportVerdict.BadDigest),
                    "A report edited after its digest was computed was accepted.");

                var unknownNonce = new byte[KsIntegrityProtocol.NonceBytes];
                unknownNonce[0] = 0xAA;
                Assert.That(manager.HandleReport(session, Report(Sequence, unknownNonce)), Is.EqualTo(KsIntegrityReportVerdict.UnknownNonce),
                    "A report for a challenge the server never sent was accepted.");

                var otherVersion = Report(Sequence);
                otherVersion.ProtocolVersion++;
                otherVersion.Digest = otherVersion.ComputeDigest();
                Assert.That(manager.HandleReport(session, otherVersion), Is.EqualTo(KsIntegrityReportVerdict.VersionMismatch));

                Assert.That(received, Is.Empty, "A refused report was handed on.");

                // None of the refusals may have changed state: this sequence number is still unused.
                Assert.That(manager.HandleReport(session, Report(Sequence)), Is.EqualTo(KsIntegrityReportVerdict.AcceptedUnsolicited));
                Assert.That(received, Has.Count.EqualTo(1));

                Assert.That(manager.HandleReport(session, Report(Sequence)), Is.EqualTo(KsIntegrityReportVerdict.RepeatedSequence),
                    "A replayed report was accepted.");
                Assert.That(manager.HandleReport(session, Report(Sequence - 1)), Is.EqualTo(KsIntegrityReportVerdict.RepeatedSequence));

                // Client input: values this server does not know are logged, never cast and used.
                var unknownValues = new KsIntegrityReportMessage { Sequence = Sequence + 1 };
                unknownValues.Findings.Add(new KsIntegrityFinding((KsIntegrityProbeId)250, (KsIntegrityFindingCode)60000, (KsIntegritySeverity)77, 1, "\n[forged]"));
                unknownValues.Runs.Add(new KsIntegrityProbeRun((KsIntegrityProbeId)251, 1, 1));
                unknownValues.Digest = unknownValues.ComputeDigest();
                Assert.That(manager.HandleReport(session, unknownValues), Is.EqualTo(KsIntegrityReportVerdict.AcceptedUnsolicited));
            });
        }
        finally
        {
            await server.WaitPost(() =>
            {
                manager.ReportReceived -= OnReport;
                manager.ForgetSession(session);
            });
        }
    }

    [Test]
    public async Task ServerNoticesAMissingAnswerAndAMissingEcho()
    {
        await Enable();
        await Settle();

        // Expire at once: the real client needs a few frames to answer, so it is always late.
        await OverrideCVar(Side.Server, KsCCVars.IntegrityResponseTimeout, 0f);

        var server = Pair.Server;
        var manager = server.ResolveDependency<KsIntegrityServerManager>();
        ICommonSession session = Pair.Player;

        var outcomes = new List<KsIntegrityChallengeOutcome>();
        void OnClosed(ICommonSession closedSession, KsIntegrityChallengeOutcome outcome) => outcomes.Add(outcome);
        await server.WaitPost(() => manager.ChallengeClosed += OnClosed);

        try
        {
            await server.WaitAssertion(() => Assert.That(manager.ChallengeNow(session)));
            await Pair.RunTicksSync(2);
            Assert.That(outcomes, Is.EqualTo(new[] { KsIntegrityChallengeOutcome.NoAnswer }),
                "A challenge that ran out with no report must close as unanswered.");

            // Let the client's late answer arrive and be dropped, so that it cannot answer the next challenge.
            await Pair.RunTicksSync(MaxWaitTicks / 10);
            await server.WaitPost(() => manager.ForgetSession(session));
            outcomes.Clear();

            // A valid report, by hand, and no console command beside it: what a client that drops outgoing
            // commands produces.
            await server.WaitAssertion(() =>
            {
                Assert.That(manager.ChallengeNow(session));
                Assert.That(manager.TryGetOpenChallengeNonce(session, out var nonce));
                Assert.That(manager.HandleReport(session, Report(sequence: 2_000_000, nonce)), Is.EqualTo(KsIntegrityReportVerdict.Accepted));
            });

            await Pair.RunTicksSync(2);
            Assert.That(outcomes, Is.EqualTo(new[] { KsIntegrityChallengeOutcome.NoEcho }),
                "A report whose echo command never arrived must close as such.");
        }
        finally
        {
            await Pair.RunTicksSync(MaxWaitTicks / 10);
            await server.WaitPost(() =>
            {
                manager.ChallengeClosed -= OnClosed;
                manager.ForgetSession(session);
            });
        }
    }

    [Test]
    public async Task NothingHappensWhileDisabled()
    {
        // Off is the default, and the override of an earlier test is undone before this one starts.
        await Pair.RunTicksSync(5);
        await Settle();

        var server = Pair.Server;
        var manager = server.ResolveDependency<KsIntegrityServerManager>();
        ICommonSession session = Pair.Player;

        var reports = 0;
        void OnReport(ICommonSession reportSession, KsIntegrityReportMessage report) => reports++;
        await server.WaitPost(() => manager.ReportReceived += OnReport);

        try
        {
            // Even a challenge sent by hand goes unanswered: a client told the feature is off runs nothing.
            await server.WaitPost(() => manager.ChallengeNow(session));
            await Pair.RunTicksSync(MaxWaitTicks / 10);

            await server.WaitAssertion(() =>
            {
                Assert.That(reports, Is.Zero, "A client sent a report with the feature off.");
                Assert.That(manager.HandleReport(session, Report(sequence: 3_000_000)), Is.EqualTo(KsIntegrityReportVerdict.NotExpected),
                    "The server took a report with the feature off.");
            });
        }
        finally
        {
            await server.WaitPost(() =>
            {
                manager.ReportReceived -= OnReport;
                manager.ForgetSession(session);
            });
        }
    }
}
