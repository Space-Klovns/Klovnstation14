namespace Content.Shared._KS14.Integrity;

/// <summary>
///     One check the client runs on itself. The value is the probe's bit in a challenge's probe mask, and its id
///         on the wire, so values are never reused or reordered.
/// </summary>
public enum KsIntegrityProbeId : byte
{
    /// <summary>A1. Two reads of the reflection manager's assembly list must be one object of the engine's type.</summary>
    AssemblyListIdentity = 0,

    /// <summary>A2. The reflection manager's list of all types must be of the engine's type.</summary>
    AllTypesResultType = 1,

    /// <summary>A3. An assembly's type array must be of the runtime's own array type.</summary>
    GetTypesArrayType = 2,

    /// <summary>B1. Every type the engine's inheritance cache knows must be in its list of all types.</summary>
    EnumeratorDisagreement = 3,

    /// <summary>B2. Every type reachable from an engine registry must be defined by the assembly it reports.</summary>
    TypeMembership = 4,

    /// <summary>B3. Every entry point type must belong to a module the mod loader lists.</summary>
    UnlistedModule = 5,

    /// <summary>C1. Types of known patching libraries must not resolve by name.</summary>
    DirectTypeLookup = 6,

    /// <summary>D1. Reflection getters must cost the same as their controls, at any stack depth.</summary>
    HookLatency = 7,

    /// <summary>E0. Content's own frames must be in the stack text it reads, whatever they are called.</summary>
    BaitFrame = 8,

    /// <summary>E1. Every frame under a capture point must belong to a known type.</summary>
    StackFrameAllowList = 9,

    /// <summary>E2. Every captured stack must start at a known root.</summary>
    StackRootAnchor = 10,

    /// <summary>F1. A console command sent to the server must arrive. The server judges; the client only sends.</summary>
    CommandEcho = 11,

    /// <summary>F2. A content method called by the probe must run its first line.</summary>
    SelfCallCanary = 12,

    /// <summary>F3. What the client stored in user data last session must still be there. The server judges.</summary>
    PersistenceToken = 13,

    /// <summary>G1. Asking whether a file exists under a missing directory must answer no.</summary>
    UserDataExistsUnderMissingDirectory = 14,

    /// <summary>G2. Opening a missing file for reading must fail.</summary>
    UserDataOpenMissingFile = 15,

    /// <summary>G3. Creating over an existing file must empty it.</summary>
    UserDataTruncateOnCreate = 16,

    /// <summary>G4. A file two directories deep must be writable.</summary>
    UserDataNestedFile = 17,

    /// <summary>G5. A user data file's stream must be the runtime's file stream.</summary>
    UserDataStreamType = 18,

    /// <summary>H1. An exception a probe catches must have been thrown by known code.</summary>
    ExceptionProvenance = 19,
}

/// <summary>
///     How much a finding says about the client process. It says nothing about the player's intent.
/// </summary>
public enum KsIntegritySeverity : byte
{
    /// <summary>
    ///     Telemetry. Means nothing alone.
    /// </summary>
    Info = 0,

    /// <summary>
    ///     A heuristic crossed its line. Possible on an unmodified client.
    /// </summary>
    Suspicious = 1,

    /// <summary>
    ///     Cannot happen on an unmodified client, by construction.
    /// </summary>
    Definitive = 2,
}

/// <summary>
///     What a probe saw. Values are wire ids, so they are never reused or reordered.
/// </summary>
public enum KsIntegrityFindingCode : ushort
{
    /// <summary>The probe itself failed with an exception. The detail is the exception's type.</summary>
    ProbeFailed = 0,

    // A. Result shape.
    /// <summary>Two reads of the same engine list returned different objects.</summary>
    ResultNotSameObject = 10,
    /// <summary>An engine or runtime call returned an object of a type other than the one it creates.</summary>
    ResultTypeUnexpected = 11,

    // B. Cross-view consistency.
    /// <summary>A type known to the engine's inheritance cache is missing from its list of all types.</summary>
    TypeHiddenFromAllTypes = 20,
    /// <summary>A type's reported assembly does not define it.</summary>
    NotInReportedAssembly = 21,
    /// <summary>A type's reported assembly is neither a listed module nor a known engine or runtime assembly.</summary>
    ForeignAssembly = 22,
    /// <summary>An entry point type whose assembly the mod loader does not list.</summary>
    EntryPointOutsideLoadedModules = 23,
    /// <summary>An assembly's types could not be listed, so nothing could be checked against it.</summary>
    AssemblyTypesUnreadable = 24,

    // C. Direct lookup.
    /// <summary>A type of a known patching library resolved by name.</summary>
    PatcherTypeResolved = 30,

    // D. Timing.
    /// <summary>Medians of the measured calls, in nanoseconds. Sent every run.</summary>
    LatencyMeasured = 40,
    /// <summary>A reflection getter got slower with stack depth by more than the configured ratio.</summary>
    LatencyScalesWithDepth = 41,

    // E. Stack shape.
    /// <summary>A content frame is missing from a stack trace read inside that very frame.</summary>
    OwnFrameMissing = 50,
    /// <summary>A stack frame whose declaring type no known assembly defines.</summary>
    UnknownFrame = 51,
    /// <summary>A captured stack whose outermost frame is not a known root.</summary>
    UnknownRoot = 52,

    // F. Behavioural canaries.
    /// <summary>A content method was called and its first line never ran.</summary>
    CanaryNotTouched = 60,
    /// <summary>The canary's target could not be reached, so nothing was checked.</summary>
    CanaryUnavailable = 61,
    /// <summary>The persistence token could not be read or written.</summary>
    TokenUnavailable = 62,

    // G. User data semantics.
    /// <summary>User data is not the engine's on-disk provider, so its semantics were not checked.</summary>
    UserDataNotDiskBacked = 70,
    /// <summary>A call that must return or throw did the other. The detail says which.</summary>
    UserDataSemanticsDiffer = 71,
    /// <summary>A user data call failed in a way neither the engine nor a known replacement does.</summary>
    UserDataUnexpectedFailure = 72,

    // H. Exception provenance.
    /// <summary>An exception has no throwing method recorded.</summary>
    ThrowSiteMissing = 80,
    /// <summary>An exception names a source assembly that is not a known one.</summary>
    SourceUnknown = 81,
}

/// <summary>
///     One thing a probe saw. A probe never decides anything: it reports, and the server's policy decides.
/// </summary>
/// <param name="Probe">The probe that saw it.</param>
/// <param name="Code">What it saw.</param>
/// <param name="Severity">How much that says about the process.</param>
/// <param name="Count">How many times it was seen since the last report.</param>
/// <param name="Detail">
///     Raw evidence, at most <see cref="MaxDetailLength"/> characters: a type name, a stack line, two medians.
///         Never an exception message or a path, which can carry the player's operating system user name.
/// </param>
public readonly record struct KsIntegrityFinding(
    KsIntegrityProbeId Probe,
    KsIntegrityFindingCode Code,
    KsIntegritySeverity Severity,
    uint Count,
    string Detail)
{
    public const int MaxDetailLength = 256;

    /// <summary>
    ///     <paramref name="detail"/>, cut to what a finding may carry.
    /// </summary>
    public static string TrimDetail(string? detail)
    {
        if (string.IsNullOrEmpty(detail))
            return string.Empty;

        return detail.Length <= MaxDetailLength ? detail : detail.Substring(0, MaxDetailLength);
    }
}

/// <summary>
///     How often a probe has run on this client, and how long its last run took. The server compares these with
///         what a real run looks like.
/// </summary>
public readonly record struct KsIntegrityProbeRun(KsIntegrityProbeId Probe, uint RunCount, uint LastDurationMicroseconds);

public static class KsIntegrityProbes
{
    /// <summary>
    ///     How many probes there are. Probe ids run from zero to one less than this.
    /// </summary>
    public const int Count = 20;

    /// <summary>
    ///     A probe mask selecting every probe.
    /// </summary>
    public const uint AllMask = (1u << Count) - 1u;

    public static uint MaskOf(KsIntegrityProbeId probe)
    {
        return 1u << (int)probe;
    }

    public static bool IsDefined(byte probe)
    {
        return probe < Count;
    }

    public static bool IsDefined(KsIntegritySeverity severity)
    {
        return severity == KsIntegritySeverity.Info
               || severity == KsIntegritySeverity.Suspicious
               || severity == KsIntegritySeverity.Definitive;
    }
}
