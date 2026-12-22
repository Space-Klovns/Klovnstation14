using System.Runtime.CompilerServices;
using Content.Shared._KS14.Integrity;

namespace Content.Client._KS14.Integrity.Probes;

// E. Stack shape.
//
// The reference launcher hooks the two ways content can read a stack, and drops every line that contains one of
// its hidden names. It matches the line's text, and a stack line carries no assembly name.

/// <summary>
///     E0. The launcher's scrubber does not check whose frame a line is. A content method with one of the hidden
///         words in its name disappears from stack text it reads itself.
/// </summary>
internal sealed class KsIntegrityBaitFrameProbe : KsIntegrityProbe
{
    /// <summary>
    ///     Thrown and caught inside each bait method, for its own stack trace.
    /// </summary>
    private sealed class BaitException : Exception
    {
    }

    public override KsIntegrityProbeId Id => KsIntegrityProbeId.BaitFrame;

    public override KsIntegrityCadence Cadence => KsIntegrityCadence.Startup | KsIntegrityCadence.Occasional;

    protected override void Run(KsIntegrityProbeContext context)
    {
        ColorHarmonyStep(context.Surface, out var environmentTrace, out var exceptionTrace);
        Compare(context, nameof(ColorHarmonyStep), environmentTrace, exceptionTrace);

        SanabiCurveStep(context.Surface, out environmentTrace, out exceptionTrace);
        Compare(context, nameof(SanabiCurveStep), environmentTrace, exceptionTrace);

        MonoModeSwitchStep(context.Surface, out environmentTrace, out exceptionTrace);
        Compare(context, nameof(MonoModeSwitchStep), environmentTrace, exceptionTrace);
    }

    private void Compare(KsIntegrityProbeContext context, string methodName, string environmentTrace, string? exceptionTrace)
    {
        if (!environmentTrace.Contains(methodName, StringComparison.Ordinal))
        {
            context.Report(Id,
                KsIntegrityFindingCode.OwnFrameMissing,
                KsIntegritySeverity.Definitive,
                "environment:" + methodName);
        }

        if (exceptionTrace == null || !exceptionTrace.Contains(methodName, StringComparison.Ordinal))
        {
            context.Report(Id,
                KsIntegrityFindingCode.OwnFrameMissing,
                KsIntegritySeverity.Definitive,
                "exception:" + methodName);
        }
    }

    // The three methods are the same but for their names, each of which contains one word the launcher scrubs:
    // "Harmony", "Sanabi" and "MonoMod". They must not be inlined, or they have no frame to lose.

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ColorHarmonyStep(IKsIntegritySurface surface, out string environmentTrace, out string? exceptionTrace)
    {
        environmentTrace = surface.GetStackTrace();

        try
        {
            throw new BaitException();
        }
        catch (BaitException exception)
        {
            exceptionTrace = surface.GetStackTrace(exception);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void SanabiCurveStep(IKsIntegritySurface surface, out string environmentTrace, out string? exceptionTrace)
    {
        environmentTrace = surface.GetStackTrace();

        try
        {
            throw new BaitException();
        }
        catch (BaitException exception)
        {
            exceptionTrace = surface.GetStackTrace(exception);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void MonoModeSwitchStep(IKsIntegritySurface surface, out string environmentTrace, out string? exceptionTrace)
    {
        environmentTrace = surface.GetStackTrace();

        try
        {
            throw new BaitException();
        }
        catch (BaitException exception)
        {
            exceptionTrace = surface.GetStackTrace(exception);
        }
    }
}

/// <summary>
///     Reads the frames out of stack text.
/// </summary>
internal static class KsIntegrityStackText
{
    private const string FramePrefix = "at ";

    /// <summary>
    ///     The frames of <paramref name="stackTrace"/>, innermost first, each as <c>Namespace.Type.Method(...)</c>
    ///         with nothing after the closing bracket: a debug build appends the source file's path, which can
    ///         carry an operating system user name.
    /// </summary>
    public static List<string> Frames(string stackTrace)
    {
        var frames = new List<string>();
        foreach (var rawLine in stackTrace.Split('\n'))
        {
            var line = rawLine.Trim();
            if (!line.StartsWith(FramePrefix, StringComparison.Ordinal))
                continue;

            line = line.Substring(FramePrefix.Length);
            var closingBracket = line.IndexOf(')');
            if (closingBracket >= 0)
                line = line.Substring(0, closingBracket + 1);

            frames.Add(line);
        }

        return frames;
    }

    /// <summary>
    ///     The declaring type's name in a frame, as the stack prints it, or null if the frame has none.
    /// </summary>
    public static string? DeclaringTypeName(string frame)
    {
        var openingBracket = frame.IndexOf('(');
        var qualifiedMethod = openingBracket >= 0 ? frame.Substring(0, openingBracket) : frame;

        // Generic method arguments: Type.Method[T].
        var genericArguments = qualifiedMethod.IndexOf('[');
        if (genericArguments >= 0)
            qualifiedMethod = qualifiedMethod.Substring(0, genericArguments);

        var lastDot = qualifiedMethod.LastIndexOf('.');
        if (lastDot <= 0)
            return null;

        // Constructors print as Type..ctor.
        return qualifiedMethod.Substring(0, lastDot).TrimEnd('.');
    }
}

/// <summary>
///     E1. Every frame under a capture point must belong to a type a trusted assembly defines. A detoured engine
///         method still has a frame, under whatever name the patcher's generated method has.
/// </summary>
/// <remarks>
///     Unverified against a release client, patched or not: what a detoured frame's line reads as, and which
///         runtime-generated frames an unmodified client shows. Reports at <c>Info</c> until the manual run in
///         the spec has settled both.
/// </remarks>
internal sealed class KsIntegrityStackFrameAllowListProbe : KsIntegrityProbe
{
    /// <summary>
    ///     Unknown frames reported from one capture. The first few say what there is to say.
    /// </summary>
    private const int MaxReportedPerCapture = 8;

    public override KsIntegrityProbeId Id => KsIntegrityProbeId.StackFrameAllowList;

    public override KsIntegrityCadence Cadence => KsIntegrityCadence.Occasional;

    public override IEnumerable<bool> RunSliced(KsIntegrityProbeContext context)
    {
        foreach (var capture in context.CapturedStacks)
        {
            if (capture == null)
                continue;

            var reported = 0;
            foreach (var frame in KsIntegrityStackText.Frames(capture))
            {
                if (KsIntegrityStackText.DeclaringTypeName(frame) is not { } typeName)
                    continue;

                if (context.TypeIndex.KnowsStackTypeName(typeName))
                    continue;

                context.Report(Id, KsIntegrityFindingCode.UnknownFrame, KsIntegritySeverity.Info, frame);
                if (++reported >= MaxReportedPerCapture)
                    break;
            }

            yield return true;
        }
    }
}

/// <summary>
///     E2. Every captured stack must start at a known root. A mod that calls content from its own task or timer
///         produces a stack whose root is missing.
/// </summary>
/// <remarks>
///     Unverified: the roots in <see cref="KsIntegrityBaseline.StackRoots"/> are read from the engine's source,
///         not recorded from a release client. Reports at <c>Info</c> until they have been.
/// </remarks>
internal sealed class KsIntegrityStackRootAnchorProbe : KsIntegrityProbe
{
    public override KsIntegrityProbeId Id => KsIntegrityProbeId.StackRootAnchor;

    public override KsIntegrityCadence Cadence => KsIntegrityCadence.Occasional;

    protected override void Run(KsIntegrityProbeContext context)
    {
        foreach (var capture in context.CapturedStacks)
        {
            if (capture == null)
                continue;

            var frames = KsIntegrityStackText.Frames(capture);
            if (frames.Count == 0)
                continue;

            var root = frames[frames.Count - 1];
            var known = false;
            foreach (var prefix in KsIntegrityBaseline.StackRoots)
            {
                if (!root.StartsWith(prefix, StringComparison.Ordinal))
                    continue;

                known = true;
                break;
            }

            if (!known)
                context.Report(Id, KsIntegrityFindingCode.UnknownRoot, KsIntegritySeverity.Info, root);
        }
    }
}
