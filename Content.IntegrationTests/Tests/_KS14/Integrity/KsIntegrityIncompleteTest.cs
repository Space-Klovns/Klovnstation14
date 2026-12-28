#nullable enable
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
///     Incomplete reports get a status of their own, a full one clears it, and what a client may rightly leave out is not
///         held against it. What admins are told is in <see cref="KsIntegrityAdminPolicyTest"/>.
/// </summary>
[TestFixture]
[TestOf(typeof(KsIntegrityRunHistory))]
public sealed class KsIntegrityIncompleteTest : GameTest
{
    /// <summary>
    ///     Far above anything the real client sends, whose own answers are then dropped.
    /// </summary>
    private const uint FirstSequence = 1_000_000;

    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private KsIntegrityServerManager Manager => Pair.Server.ResolveDependency<KsIntegrityServerManager>();
    private IKsIntegrityPolicy Policy => Pair.Server.ResolveDependency<IKsIntegrityPolicy>();
    private ICommonSession Session => Pair.Player!;

    private uint _sequence;

    /// <summary>
    ///     Turns the checks on with no challenge of the server's own to come.
    /// </summary>
    private async Task Enable()
    {
        await OverrideCVar(Side.Server, KsCCVars.IntegrityExemptAdmins, false);
        await OverrideCVar(Side.Server, KsCCVars.IntegrityChallengeInterval, 86400f);
        await Pair.Server.WaitPost(() => Manager.ForgetSession(Session));
        await OverrideCVar(Side.Server, KsCCVars.IntegrityEnabled, true);
        await Pair.RunTicksSync(5);
        _sequence = FirstSequence;
    }

    [TearDown]
    public async Task ForgetReports()
    {
        await Pair.Server.WaitPost(() => Manager.ForgetSession(Session));
    }

    private KsIntegrityReportMessage Report(byte[]? nonce, uint runCount, uint ranMask)
    {
        var report = new KsIntegrityReportMessage { Sequence = _sequence++ };
        if (nonce != null)
            report.Nonce = nonce;

        for (var i = 0; i < KsIntegrityProbes.Count; i++)
        {
            var probe = (KsIntegrityProbeId)i;
            report.Runs.Add(new KsIntegrityProbeRun(probe, (ranMask & KsIntegrityProbes.MaskOf(probe)) != 0 ? runCount : 0u, 1));
        }

        report.Digest = report.ComputeDigest();
        return report;
    }

    /// <summary>
    ///     Challenges the client and answers for it, in one go: the real client gets no say.
    /// </summary>
    private KsIntegrityStatus Exchange(uint runCount, uint ranMask = KsIntegrityProbes.AllMask, uint askedMask = KsIntegrityProbes.AllMask)
    {
        Assert.That(Manager.ChallengeNow(Session, askedMask), "precondition: the client was challenged");
        Assert.That(Manager.TryGetOpenChallengeNonce(Session, out var nonce));
        Manager.RecordEcho(Session, Convert.ToHexString(nonce));
        Assert.That(Manager.HandleReport(Session, Report(nonce, runCount, ranMask)), Is.EqualTo(KsIntegrityReportVerdict.Accepted));
        return Policy.GetStatus(Session.UserId);
    }

    [Test]
    public async Task AReportMissingAnyCheckIsIncompleteUntilAFullOne()
    {
        await Enable();
        await Pair.Server.WaitAssertion(() =>
        {
            var runCount = 1u;
            Assert.That(Exchange(runCount++, ranMask: 0), Is.EqualTo(KsIntegrityStatus.Incomplete), "nothing ran");
            Assert.That(Exchange(runCount++), Is.EqualTo(KsIntegrityStatus.Clean), "a full report clears it");

            foreach (var probe in Enum.GetValues<KsIntegrityProbeId>().Where(probe => probe != KsIntegrityProbeId.ExceptionProvenance))
            {
                Assert.That(Exchange(runCount++, ranMask: KsIntegrityProbes.AllMask & ~KsIntegrityProbes.MaskOf(probe)),
                    Is.EqualTo(KsIntegrityStatus.Incomplete), $"all but {probe} ran");
                Assert.That(Exchange(runCount++), Is.EqualTo(KsIntegrityStatus.Clean), "a full report clears it");
            }
        });
    }

    [Test]
    public async Task OnlyRunsSinceTheLastReportCount()
    {
        await Enable();
        await Pair.Server.WaitAssertion(() =>
        {
            Assert.That(Exchange(runCount: 5), Is.EqualTo(KsIntegrityStatus.Clean));
            Assert.That(Exchange(runCount: 5), Is.EqualTo(KsIntegrityStatus.Incomplete), "the same count again");
            Assert.That(Exchange(runCount: 3), Is.EqualTo(KsIntegrityStatus.Incomplete), "a lower count");
            Assert.That(Exchange(runCount: 5), Is.EqualTo(KsIntegrityStatus.Incomplete), "back up to a count reported before");
            Assert.That(Exchange(runCount: 6), Is.EqualTo(KsIntegrityStatus.Clean));

            // A report nobody asked for uses its counts up too, and decides nothing itself.
            Assert.That(Manager.HandleReport(Session, Report(nonce: null, runCount: 7, KsIntegrityProbes.AllMask)),
                Is.EqualTo(KsIntegrityReportVerdict.AcceptedUnsolicited));
            Assert.That(Policy.GetStatus(Session.UserId), Is.EqualTo(KsIntegrityStatus.Clean));
            Assert.That(Exchange(runCount: 7), Is.EqualTo(KsIntegrityStatus.Incomplete), "a count from an unasked report");

            // As when it reconnects.
            Manager.ForgetSession(Session);
            Assert.That(Exchange(runCount: 1), Is.EqualTo(KsIntegrityStatus.Clean), "a new connection was held to the counts of the last");
        });
    }

    [Test]
    public async Task OnlyWhatWasAskedForAndCanAlwaysRunIsExpected()
    {
        await Enable();
        await Pair.Server.WaitAssertion(() =>
        {
            var asked = KsIntegrityProbes.MaskOf(KsIntegrityProbeId.TypeMembership) | KsIntegrityProbes.MaskOf(KsIntegrityProbeId.BaitFrame);
            Assert.That(Exchange(runCount: 1, ranMask: asked, askedMask: asked), Is.EqualTo(KsIntegrityStatus.Clean),
                "a check nobody asked for was missed");

            // It runs only when another check catches an exception.
            Assert.That(Exchange(runCount: 2, ranMask: KsIntegrityProbes.AllMask & ~KsIntegrityProbes.MaskOf(KsIntegrityProbeId.ExceptionProvenance)),
                Is.EqualTo(KsIntegrityStatus.Clean), "a client none of whose checks threw was held to one that needs an exception");
        });
    }

    /// <summary>
    ///     A client out of time leaves the rest queued, and what runs after its report counts for the next.
    /// </summary>
    [Test]
    public void ASlowClientCatchesUpByItsNextReport()
    {
        using var surface = new KsIntegrityFakeSurface();
        var reporter = new KsIntegrityReporter();
        var canaries = new KsIntegrityCanaryCounters();
        surface.Canaries = canaries;
        var context = new KsIntegrityProbeContext(surface, new KsIntegrityTypeIndex(surface), reporter, canaries);
        var scheduler = new KsIntegrityScheduler(context, KsIntegrityManager.CreateProbes());
        var history = new KsIntegrityRunHistory();
        // The reporter's owner sends the echo with each answer, and counts it as it does.
        var expected = KsIntegrityRunHistory.ExpectedMask & ~KsIntegrityProbes.MaskOf(KsIntegrityProbeId.CommandEcho);

        scheduler.EnqueueMask(KsIntegrityProbes.AllMask);
        scheduler.RunFrame();
        Assert.That(scheduler.Idle, Is.False, "precondition: the client ran out of time");
        var inTime = history.Record(reporter.BuildReport(null, []).Runs) & expected;
        Assert.That(inTime, Is.Not.EqualTo(expected), "precondition: the first report is short");

        scheduler.RunToCompletion();
        Assert.That(history.Record(reporter.BuildReport(null, []).Runs) & expected, Is.EqualTo(expected & ~inTime),
            "what the first report left out ran after it, and is not owed again");
    }

    /// <summary>
    ///     The server keeps its counts per connection, so the client does too.
    /// </summary>
    [Test]
    public void RunCountsStartOverWithTheConnection()
    {
        var reporter = new KsIntegrityReporter();
        reporter.RecordRun(KsIntegrityProbeId.BaitFrame, durationMicroseconds: 1);
        Assert.That(new KsIntegrityRunHistory().Record(reporter.BuildReport(null, []).Runs),
            Is.EqualTo(KsIntegrityProbes.MaskOf(KsIntegrityProbeId.BaitFrame)), "precondition: a check that ran is reported");

        reporter.ResetConnection();
        Assert.That(new KsIntegrityRunHistory().Record(reporter.BuildReport(null, []).Runs), Is.Zero);
    }
}
