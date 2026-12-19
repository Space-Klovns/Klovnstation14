using System.Collections.Generic;
using System.Linq;
using Content.Client._KS14.Integrity;
using Content.Client._KS14.Integrity.Probes;
using Content.Shared._KS14.Integrity;

namespace Content.IntegrationTests.Tests._KS14.Integrity;

/// <summary>
///     Each integrity probe against a client that answers as the reference cheat launcher's hooks make one answer,
///         one hook at a time, and against one that answers as the engine does. The second half matters as much:
///         a probe that fires on an unmodified client accuses honest players.
/// </summary>
[TestFixture]
[TestOf(typeof(KsIntegrityProbe))]
public sealed class KsIntegrityProbeTest
{
    /// <summary>
    ///     Thresholds for the timing probe, which only measures while they are zero. Far below what a stack walk
    ///         per call costs, and far above the noise of a getter that costs nanoseconds.
    /// </summary>
    private const float TestLatencyRatio = 2f;
    private const float TestLatencyFloorNanoseconds = 1000f;

    private static List<KsIntegrityFinding> RunProbes(KsIntegrityFakeSurface surface, string capturedStack = null)
    {
        var reporter = new KsIntegrityReporter();
        var canaries = new KsIntegrityCanaryCounters();
        surface.Canaries = canaries;

        var context = new KsIntegrityProbeContext(surface, new KsIntegrityTypeIndex(surface), reporter, canaries)
        {
            LatencyRatio = TestLatencyRatio,
            LatencyFloorNanoseconds = TestLatencyFloorNanoseconds,
        };
        context.CapturedStacks[(int)KsIntegrityCapturePoint.FrameUpdate] = capturedStack;

        var scheduler = new KsIntegrityScheduler(context, KsIntegrityManager.CreateProbes());
        scheduler.EnqueueMask(KsIntegrityProbes.AllMask);
        scheduler.RunToCompletion();
        return reporter.PendingFindings();
    }

    private static string Describe(IEnumerable<KsIntegrityFinding> findings)
    {
        return string.Join("\n", findings.Select(finding => $"  {finding.Severity} {finding.Probe} {finding.Code} [{finding.Detail}]"));
    }

    private static void AssertFound(
        List<KsIntegrityFinding> findings,
        KsIntegrityProbeId probe,
        KsIntegrityFindingCode code,
        KsIntegritySeverity severity)
    {
        Assert.That(findings.Any(finding => finding.Probe == probe && finding.Code == code && finding.Severity == severity),
            $"Expected a {severity} {code} finding from {probe}. Findings:\n{Describe(findings)}");
    }

    [Test]
    public void UnmodifiedClientHasNothingAboveInfo()
    {
        using var surface = new KsIntegrityFakeSurface();
        var findings = RunProbes(surface);

        var above = findings.Where(finding => finding.Severity != KsIntegritySeverity.Info).ToList();
        Assert.That(above, Is.Empty, $"Probes accused an unmodified client:\n{Describe(above)}");

        // The timing probe reports what it measured every time, so that thresholds can be set from real clients.
        AssertFound(findings, KsIntegrityProbeId.HookLatency, KsIntegrityFindingCode.LatencyMeasured, KsIntegritySeverity.Info);
    }

    [Test]
    public void RebuiltResultsAreSeen()
    {
        using var surface = new KsIntegrityFakeSurface { RebuildResults = true };
        var findings = RunProbes(surface);

        AssertFound(findings, KsIntegrityProbeId.AssemblyListIdentity, KsIntegrityFindingCode.ResultNotSameObject, KsIntegritySeverity.Definitive);
        AssertFound(findings, KsIntegrityProbeId.AssemblyListIdentity, KsIntegrityFindingCode.ResultTypeUnexpected, KsIntegritySeverity.Definitive);
        AssertFound(findings, KsIntegrityProbeId.AllTypesResultType, KsIntegrityFindingCode.ResultTypeUnexpected, KsIntegritySeverity.Definitive);
        AssertFound(findings, KsIntegrityProbeId.GetTypesArrayType, KsIntegrityFindingCode.ResultTypeUnexpected, KsIntegritySeverity.Definitive);
    }

    [Test]
    public void LoadedModsAreSeen()
    {
        using var surface = new KsIntegrityFakeSurface { ModsLoaded = true };
        var findings = RunProbes(surface);

        AssertFound(findings, KsIntegrityProbeId.EnumeratorDisagreement, KsIntegrityFindingCode.TypeHiddenFromAllTypes, KsIntegritySeverity.Definitive);
        AssertFound(findings, KsIntegrityProbeId.TypeMembership, KsIntegrityFindingCode.NotInReportedAssembly, KsIntegritySeverity.Definitive);
        AssertFound(findings, KsIntegrityProbeId.UnlistedModule, KsIntegrityFindingCode.EntryPointOutsideLoadedModules, KsIntegritySeverity.Definitive);

        var hiddenName = typeof(KsIntegrityFakeSurface.HiddenMod).FullName;
        Assert.That(findings.Where(finding => finding.Severity == KsIntegritySeverity.Definitive).All(finding => finding.Detail.Contains(hiddenName)),
            $"Every definitive finding should name the hidden type, and only it:\n{Describe(findings)}");
    }

    [Test]
    public void ResolvablePatcherIsSeen()
    {
        using var surface = new KsIntegrityFakeSurface { PatcherResolves = true };
        var findings = RunProbes(surface);

        AssertFound(findings, KsIntegrityProbeId.DirectTypeLookup, KsIntegrityFindingCode.PatcherTypeResolved, KsIntegritySeverity.Definitive);
    }

    [Test]
    public void StackWalkingHooksAreSeen()
    {
        using var surface = new KsIntegrityFakeSurface { WalkStackInHooks = true };
        var findings = RunProbes(surface);

        AssertFound(findings, KsIntegrityProbeId.HookLatency, KsIntegrityFindingCode.LatencyScalesWithDepth, KsIntegritySeverity.Suspicious);
    }

    [Test]
    public void ScrubbedStacksAreSeen()
    {
        using var surface = new KsIntegrityFakeSurface { ScrubStacks = true };
        var findings = RunProbes(surface);

        AssertFound(findings, KsIntegrityProbeId.BaitFrame, KsIntegrityFindingCode.OwnFrameMissing, KsIntegritySeverity.Definitive);

        // Three bait methods, each missing from both the environment's stack and its own exception's.
        Assert.That(findings.Count(finding => finding.Probe == KsIntegrityProbeId.BaitFrame), Is.EqualTo(6), Describe(findings));
    }

    [Test]
    public void SkippedMethodIsSeen()
    {
        using var surface = new KsIntegrityFakeSurface { SkipCanaryMethod = true };
        var findings = RunProbes(surface);

        AssertFound(findings, KsIntegrityProbeId.SelfCallCanary, KsIntegrityFindingCode.CanaryNotTouched, KsIntegritySeverity.Definitive);
    }

    [Test]
    public void VirtualUserDataIsSeen()
    {
        using var surface = new KsIntegrityFakeSurface { VirtualUserData = true };
        var findings = RunProbes(surface);

        AssertFound(findings, KsIntegrityProbeId.UserDataExistsUnderMissingDirectory, KsIntegrityFindingCode.UserDataSemanticsDiffer, KsIntegritySeverity.Definitive);
        AssertFound(findings, KsIntegrityProbeId.UserDataOpenMissingFile, KsIntegrityFindingCode.UserDataSemanticsDiffer, KsIntegritySeverity.Definitive);
        AssertFound(findings, KsIntegrityProbeId.UserDataTruncateOnCreate, KsIntegrityFindingCode.UserDataSemanticsDiffer, KsIntegritySeverity.Definitive);
        AssertFound(findings, KsIntegrityProbeId.UserDataNestedFile, KsIntegrityFindingCode.UserDataSemanticsDiffer, KsIntegritySeverity.Definitive);
        AssertFound(findings, KsIntegrityProbeId.UserDataStreamType, KsIntegrityFindingCode.ResultTypeUnexpected, KsIntegritySeverity.Definitive);
        AssertFound(findings, KsIntegrityProbeId.UserDataStreamType, KsIntegrityFindingCode.NotInReportedAssembly, KsIntegritySeverity.Definitive);

        // The exceptions the replacement throws name the replacement, whatever their stack text says.
        AssertFound(findings, KsIntegrityProbeId.ExceptionProvenance, KsIntegrityFindingCode.NotInReportedAssembly, KsIntegritySeverity.Definitive);
    }

    [Test]
    public void FindingsNeverCarryThePathOfUserData()
    {
        using var surface = new KsIntegrityFakeSurface { VirtualUserData = true };
        var patched = RunProbes(surface);
        using var cleanSurface = new KsIntegrityFakeSurface();
        var clean = RunProbes(cleanSurface);

        var temporaryFolder = System.IO.Path.GetTempPath().TrimEnd('\\', '/');
        foreach (var finding in patched.Concat(clean))
        {
            Assert.That(finding.Detail, Does.Not.Contain(temporaryFolder), "A finding carries a file path, which can hold the player's user name.");
            Assert.That(finding.Detail, Does.Not.Contain("ks_integrity_test_"), "A finding carries a file path.");
        }
    }

    [Test]
    public void UnknownFramesAndRootsAreReportedAsInfo()
    {
        const string Capture =
            "   at System.Environment.get_StackTrace()\n" +
            "   at Content.Client._KS14.Integrity.KsIntegrityManager.FrameUpdate() in C:\\Users\\someone\\KsIntegrityManager.cs:line 1\n" +
            "   at Totally.Legit.Mod.Patches.UpdatePostfix(Object __instance)\n" +
            "   at Totally.Legit.Mod.Runner.Loop()\n";

        using var surface = new KsIntegrityFakeSurface();
        var findings = RunProbes(surface, Capture);

        AssertFound(findings, KsIntegrityProbeId.StackFrameAllowList, KsIntegrityFindingCode.UnknownFrame, KsIntegritySeverity.Info);
        AssertFound(findings, KsIntegrityProbeId.StackRootAnchor, KsIntegrityFindingCode.UnknownRoot, KsIntegritySeverity.Info);

        var frames = findings.Where(finding => finding.Probe == KsIntegrityProbeId.StackFrameAllowList).Select(finding => finding.Detail).ToList();
        Assert.That(frames, Is.EquivalentTo(new[]
        {
            "Totally.Legit.Mod.Patches.UpdatePostfix(Object __instance)",
            "Totally.Legit.Mod.Runner.Loop()",
        }), "Only the frames of unknown types should be reported, without the source path a debug build appends.");
    }

    [Test]
    public void StackTextIsParsed()
    {
        Assert.Multiple(() =>
        {
            Assert.That(KsIntegrityStackText.DeclaringTypeName("Robust.Shared.GameObjects.EntitySystem.Update(Single frameTime)"),
                Is.EqualTo("Robust.Shared.GameObjects.EntitySystem"));
            Assert.That(KsIntegrityStackText.DeclaringTypeName("System.Collections.Generic.List`1..ctor()"),
                Is.EqualTo("System.Collections.Generic.List`1"));
            Assert.That(KsIntegrityStackText.DeclaringTypeName("Some.Type.Method[T](T value)"), Is.EqualTo("Some.Type"));
            Assert.That(KsIntegrityStackText.DeclaringTypeName("Some.Type.<>c.<Method>b__0_0()"), Is.EqualTo("Some.Type.<>c"));
            Assert.That(KsIntegrityStackText.DeclaringTypeName("lambda_method42(Closure )"), Is.Null);
        });
    }

    [Test]
    public void LongWalksAreSpreadOverFrames()
    {
        using var surface = new KsIntegrityFakeSurface();
        var reporter = new KsIntegrityReporter();
        var canaries = new KsIntegrityCanaryCounters();
        surface.Canaries = canaries;
        var context = new KsIntegrityProbeContext(surface, new KsIntegrityTypeIndex(surface), reporter, canaries);
        var scheduler = new KsIntegrityScheduler(context, KsIntegrityManager.CreateProbes());

        scheduler.EnqueueMask(KsIntegrityProbes.AllMask);
        scheduler.RunFrame();
        Assert.That(scheduler.Idle, Is.False, "Every probe ran inside one frame's budget, which listing an assembly's types alone exceeds.");

        var frames = 1;
        while (!scheduler.Idle && frames < 100000)
        {
            scheduler.RunFrame();
            frames++;
        }

        Assert.That(scheduler.Idle, "The probes never finished.");
        Assert.That(reporter.RunCount(KsIntegrityProbeId.TypeMembership), Is.EqualTo(1u));
    }

    [Test]
    public void ReporterMergesRepeatsAndBoundsTheReport()
    {
        var reporter = new KsIntegrityReporter();
        for (var i = 0; i < 5; i++)
            reporter.Add(KsIntegrityProbeId.TypeMembership, KsIntegrityFindingCode.ForeignAssembly, KsIntegritySeverity.Suspicious, "same");

        for (var i = 0; i < KsIntegrityProtocol.MaxFindings * 2; i++)
            reporter.Add(KsIntegrityProbeId.StackFrameAllowList, KsIntegrityFindingCode.UnknownFrame, KsIntegritySeverity.Info, $"frame {i}");

        Assert.That(reporter.HasUnsentDefinitive, Is.False);
        reporter.Add(KsIntegrityProbeId.BaitFrame, KsIntegrityFindingCode.OwnFrameMissing, KsIntegritySeverity.Definitive, "bait");
        Assert.That(reporter.HasUnsentDefinitive);

        var nonce = new byte[KsIntegrityProtocol.NonceBytes];
        nonce[3] = 7;
        var report = reporter.BuildReport(nonce, Array.Empty<byte>());

        Assert.Multiple(() =>
        {
            Assert.That(report.Findings, Has.Count.EqualTo(KsIntegrityProtocol.MaxFindings));
            Assert.That(report.Findings[0].Severity, Is.EqualTo(KsIntegritySeverity.Definitive), "The most severe findings go first, so that the bound drops the least.");
            Assert.That(report.Findings[1], Is.EqualTo(new KsIntegrityFinding(KsIntegrityProbeId.TypeMembership, KsIntegrityFindingCode.ForeignAssembly, KsIntegritySeverity.Suspicious, 5, "same")));
            Assert.That(report.Runs, Has.Count.EqualTo(KsIntegrityProbes.Count));
            Assert.That(report.Sequence, Is.EqualTo(0u));
            Assert.That(report.Digest, Is.EqualTo(report.ComputeDigest()));
            Assert.That(reporter.HasUnsentDefinitive, Is.False, "A sent definitive finding should not prompt another report.");
        });

        // The same definitive finding again is nothing new. A different one is.
        reporter.Add(KsIntegrityProbeId.BaitFrame, KsIntegrityFindingCode.OwnFrameMissing, KsIntegritySeverity.Definitive, "bait");
        Assert.That(reporter.HasUnsentDefinitive, Is.False);
        reporter.Add(KsIntegrityProbeId.BaitFrame, KsIntegrityFindingCode.OwnFrameMissing, KsIntegritySeverity.Definitive, "other bait");
        Assert.That(reporter.HasUnsentDefinitive);

        Assert.That(reporter.BuildReport(null, Array.Empty<byte>()).Sequence, Is.EqualTo(1u));
    }
}
