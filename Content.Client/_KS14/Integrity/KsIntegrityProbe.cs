using System.Reflection;
using Content.Shared._KS14.Integrity;

namespace Content.Client._KS14.Integrity;

/// <summary>
///     When a probe runs without the server asking.
/// </summary>
[Flags]
internal enum KsIntegrityCadence : byte
{
    None = 0,

    /// <summary>
    ///     Once, when the client first becomes active. Hooks are installed before content starts, so the first
    ///         look is as good as any.
    /// </summary>
    Startup = 1 << 0,

    /// <summary>
    ///     Every 30 to 90 seconds: cheap, and what it looks at can change at any time.
    /// </summary>
    Frequent = 1 << 1,

    /// <summary>
    ///     Every 5 to 10 minutes: costs tens to hundreds of microseconds.
    /// </summary>
    Occasional = 1 << 2,

    /// <summary>
    ///     When the engine reports a newly loaded assembly.
    /// </summary>
    AssemblyAdded = 1 << 3,
}

/// <summary>
///     Where a stack is captured for the stack shape probes.
/// </summary>
internal enum KsIntegrityCapturePoint : byte
{
    /// <summary>
    ///     The entry point's frame update.
    /// </summary>
    FrameUpdate = 0,

    /// <summary>
    ///     The handler of the server's challenge message.
    /// </summary>
    ChallengeHandler = 1,
}

/// <summary>
///     Counts calls of the canary methods. An instance, not statics: pooled test clients share a process, and
///         one client's canary must not satisfy another's.
/// </summary>
internal sealed class KsIntegrityCanaryCounters
{
    private readonly int[] _counts = new int[4];

    public void Touch(KsIntegrityCanary canary)
    {
        var index = (int)canary;
        if (index < _counts.Length)
            _counts[index]++;
    }

    public int Count(KsIntegrityCanary canary)
    {
        var index = (int)canary;
        return index < _counts.Length ? _counts[index] : 0;
    }
}

/// <summary>
///     Everything a probe may read, and the one place it may write.
/// </summary>
internal sealed class KsIntegrityProbeContext
{
    /// <summary>
    ///     How deep a chain of inner exceptions is followed.
    /// </summary>
    private const int MaxInnerExceptions = 8;

    public readonly IKsIntegritySurface Surface;
    public readonly KsIntegrityTypeIndex TypeIndex;
    public readonly KsIntegrityReporter Reporter;
    public readonly KsIntegrityCanaryCounters Canaries;

    /// <summary>
    ///     <c>klovn.integrity.latency_ratio</c>. Zero means the timing probe only reports what it measured.
    /// </summary>
    public float LatencyRatio;

    /// <summary>
    ///     <c>klovn.integrity.latency_floor_ns</c>.
    /// </summary>
    public float LatencyFloorNanoseconds;

    /// <summary>
    ///     Probes the server has asked for, or every probe when nothing was asked. Exception provenance is checked
    ///         from inside other probes, and reads its bit here.
    /// </summary>
    public uint ProbeMask = KsIntegrityProbes.AllMask;

    /// <summary>
    ///     Assembly-qualified type names of patching libraries.
    /// </summary>
    public IReadOnlyList<string> PatcherTypeNames = KsIntegrityBaseline.PatcherTypeNames;

    /// <summary>
    ///     The latest stack captured at each capture point, or null.
    /// </summary>
    public readonly string?[] CapturedStacks = new string?[2];

    /// <summary>
    ///     The persistence token the last run of the token probe found in user data, or empty.
    /// </summary>
    public byte[] StoredToken = Array.Empty<byte>();

    /// <summary>
    ///     A persistence token the server wants stored, or empty.
    /// </summary>
    public byte[] TokenToStore = Array.Empty<byte>();

    /// <summary>
    ///     A counter that makes scratch file names differ between runs.
    /// </summary>
    public uint ScratchCounter;

    public KsIntegrityProbeContext(
        IKsIntegritySurface surface,
        KsIntegrityTypeIndex typeIndex,
        KsIntegrityReporter reporter,
        KsIntegrityCanaryCounters canaries)
    {
        Surface = surface;
        TypeIndex = typeIndex;
        Reporter = reporter;
        Canaries = canaries;
    }

    public void Report(
        KsIntegrityProbeId probe,
        KsIntegrityFindingCode code,
        KsIntegritySeverity severity,
        string? detail,
        bool replaceDetail = false)
    {
        Reporter.Add(probe, code, severity, detail, replaceDetail);
    }

    /// <summary>
    ///     A type's name for a finding: its reported assembly, then its full name.
    /// </summary>
    public static string Describe(Type type, Assembly? reportedAssembly)
    {
        var assemblyName = reportedAssembly == null ? "?" : KsIntegrityTypeIndex.NameOf(reportedAssembly) ?? "?";
        return $"{assemblyName}!{type.FullName ?? type.Name}";
    }

    /// <summary>
    ///     Checks <paramref name="type"/> against the assembly it reports, and reports what is wrong with it as a
    ///         finding of <paramref name="probe"/>.
    /// </summary>
    /// <param name="prefix">What the type is, for the detail: where it was found.</param>
    /// <returns>True if the type is trusted, or nothing can be said about it.</returns>
    public bool CheckType(KsIntegrityProbeId probe, Type type, string prefix)
    {
        var verdict = TypeIndex.Check(type, out var reportedAssembly);
        switch (verdict)
        {
            case KsIntegrityTypeVerdict.NotInReportedAssembly:
                // No honest runtime answers so: the assembly a type reports always lists it.
                Report(probe,
                    KsIntegrityFindingCode.NotInReportedAssembly,
                    KsIntegritySeverity.Definitive,
                    prefix + Describe(type, reportedAssembly));
                return false;

            case KsIntegrityTypeVerdict.ForeignAssembly:
                // The trusted set is a list of anchors someone maintains, so an engine assembly missing from it
                // lands here as well. Suspicious, not definitive.
                Report(probe,
                    KsIntegrityFindingCode.ForeignAssembly,
                    KsIntegritySeverity.Suspicious,
                    prefix + Describe(type, reportedAssembly));
                return false;

            case KsIntegrityTypeVerdict.Unreadable:
                Report(probe,
                    KsIntegrityFindingCode.AssemblyTypesUnreadable,
                    KsIntegritySeverity.Info,
                    reportedAssembly == null ? "?" : KsIntegrityTypeIndex.NameOf(reportedAssembly) ?? "?");
                return true;

            default:
                return true;
        }
    }

    /// <summary>
    ///     H1, exception provenance. An exception records the method that threw it, apart from the stack text a
    ///         patch can scrub. Every exception a probe catches comes here.
    /// </summary>
    /// <remarks>
    ///     Never reads <see cref="Exception.Message"/>: file exception messages contain the absolute path of the
    ///         user data directory, which includes the player's operating system user name.
    /// </remarks>
    public void CheckException(Exception? exception)
    {
        const KsIntegrityProbeId probe = KsIntegrityProbeId.ExceptionProvenance;
        if ((ProbeMask & KsIntegrityProbes.MaskOf(probe)) == 0 || exception == null)
            return;

        var startTimestamp = Surface.GetTimestamp();

        for (var depth = 0; exception != null && depth < MaxInnerExceptions; depth++)
        {
            var exceptionType = exception.GetType();
            CheckType(probe, exceptionType, "type:");

            Type? siteType;
            bool hasSite;
            string? source;
            try
            {
                siteType = Surface.GetThrowSiteType(exception, out hasSite);
                source = Surface.GetSource(exception);
            }
            catch (Exception)
            {
                Report(probe, KsIntegrityFindingCode.ProbeFailed, KsIntegritySeverity.Info, exceptionType.FullName);
                exception = exception.InnerException;
                continue;
            }

            // Unverified against a release client: whether the runtime records a throw site for every exception
            // the probes provoke. Info until the manual run in the spec has settled it.
            if (!hasSite)
                Report(probe, KsIntegrityFindingCode.ThrowSiteMissing, KsIntegritySeverity.Info, exceptionType.FullName);
            else if (siteType != null)
                CheckType(probe, siteType, "site:");

            if (!string.IsNullOrEmpty(source) && !TypeIndex.IsTrustedAssemblyName(source))
                Report(probe, KsIntegrityFindingCode.SourceUnknown, KsIntegritySeverity.Info, source);

            exception = exception.InnerException;
        }

        Reporter.RecordRun(probe, ElapsedMicroseconds(startTimestamp));
    }

    public uint ElapsedMicroseconds(long startTimestamp)
    {
        var elapsedTicks = Surface.GetTimestamp() - startTimestamp;
        var frequency = Surface.TimestampFrequency;
        if (elapsedTicks <= 0 || frequency <= 0)
            return 0;

        var microseconds = (double)elapsedTicks * 1_000_000d / (double)frequency;
        return microseconds >= uint.MaxValue ? uint.MaxValue : (uint)microseconds;
    }
}

/// <summary>
///     One check. A probe never decides anything: it reports what it saw and returns.
/// </summary>
internal abstract class KsIntegrityProbe
{
    public abstract KsIntegrityProbeId Id { get; }

    /// <summary>
    ///     When the probe runs unasked. It also runs whenever a challenge's mask selects it.
    /// </summary>
    public abstract KsIntegrityCadence Cadence { get; }

    /// <summary>
    ///     Runs the probe in slices. The scheduler stops between two slices when the frame's budget is spent, so
    ///         a long walk yields every few hundred items.
    /// </summary>
    public virtual IEnumerable<bool> RunSliced(KsIntegrityProbeContext context)
    {
        Run(context);
        yield break;
    }

    /// <summary>
    ///     The whole probe, for one short enough to run in one go.
    /// </summary>
    protected virtual void Run(KsIntegrityProbeContext context)
    {
    }
}
