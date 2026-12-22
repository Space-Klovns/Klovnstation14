using System.Globalization;
using System.Runtime.CompilerServices;
using Content.Shared._KS14.Integrity;

namespace Content.Client._KS14.Integrity.Probes;

/// <summary>
///     D1. Every hook of the reference launcher starts by walking the whole stack, which turns a getter costing
///         nanoseconds into one costing microseconds, more the deeper the stack. This measures a hooked getter
///         against an unhooked one, and against itself at two stack depths.
/// </summary>
/// <remarks>
///     The depth ratio compares the client with itself, so it does not depend on how fast the machine is. It is
///         the figure <c>klovn.integrity.latency_ratio</c> is set on, and that cvar stays zero until measurements
///         from real unmodified clients have been looked at. Until then this only reports what it measured.
/// </remarks>
internal sealed class KsIntegrityLatencyProbe : KsIntegrityProbe
{
    /// <summary>
    ///     Calls timed as one sample. One call is far below the clock's resolution.
    /// </summary>
    private const int CallsPerSample = 64;

    /// <summary>
    ///     Samples per measurement. The median is taken, so a garbage collection inside one changes nothing.
    /// </summary>
    private const int Samples = 9;

    /// <summary>
    ///     Samples taken however slow they are. The fewest whose median one garbage collection cannot decide.
    /// </summary>
    private const int MinimumSamples = 3;

    private const int ShallowDepth = 8;
    private const int DeepDepth = 256;

    /// <summary>
    ///     Past <see cref="MinimumSamples"/>, a measurement stops once one sample has taken this long: it has its answer, and a hooked
    ///         client should not be made to stutter for a more precise one.
    /// </summary>
    private const double SampleCutoffNanoseconds = 2_000_000d;

    private enum Subject : byte
    {
        /// <summary><c>Type.Assembly</c>, which the launcher hooks.</summary>
        TypeAssembly,

        /// <summary><c>Type.BaseType</c>, the control.</summary>
        TypeBaseType,

        /// <summary><c>IReflectionManager.Assemblies</c>, which the launcher hooks.</summary>
        AssemblyList,
    }

    private Type[]? _sampleTypes;
    private readonly double[] _sampleBuffer = new double[Samples];
    private int _sink;

    public override KsIntegrityProbeId Id => KsIntegrityProbeId.HookLatency;

    public override KsIntegrityCadence Cadence => KsIntegrityCadence.Frequent;

    public override IEnumerable<bool> RunSliced(KsIntegrityProbeContext context)
    {
        if (_sampleTypes == null)
        {
            var types = context.Surface.GetTypes(typeof(KsIntegrityLatencyProbe).Assembly);
            var sampleTypes = new Type[Math.Min(CallsPerSample, types.Length)];
            Array.Copy(types, sampleTypes, sampleTypes.Length);
            _sampleTypes = sampleTypes;
            yield return true;
        }

        if (_sampleTypes.Length == 0)
            yield break;

        var subject = Measure(context, Subject.TypeAssembly, _sampleTypes);
        yield return true;
        var control = Measure(context, Subject.TypeBaseType, _sampleTypes);
        yield return true;
        var assemblyList = Measure(context, Subject.AssemblyList, _sampleTypes);
        yield return true;
        var shallow = MeasureAtDepth(context, _sampleTypes, ShallowDepth);
        yield return true;
        var deep = MeasureAtDepth(context, _sampleTypes, DeepDepth);

        var culture = CultureInfo.InvariantCulture;
        context.Report(Id,
            KsIntegrityFindingCode.LatencyMeasured,
            KsIntegritySeverity.Info,
            $"assembly={subject.ToString("F0", culture)};baseType={control.ToString("F0", culture)};"
            + $"list={assemblyList.ToString("F0", culture)};depth{ShallowDepth}={shallow.ToString("F0", culture)};"
            + $"depth{DeepDepth}={deep.ToString("F0", culture)}",
            replaceDetail: true);

        if (context.LatencyRatio <= 0f)
            yield break;

        // A getter that costs nothing measurable must not divide into a ratio of thousands.
        var ratio = deep / Math.Max(shallow, 1d);
        if (ratio > (double)context.LatencyRatio && deep > (double)context.LatencyFloorNanoseconds)
        {
            context.Report(Id,
                KsIntegrityFindingCode.LatencyScalesWithDepth,
                KsIntegritySeverity.Suspicious,
                $"ratio={ratio.ToString("F1", culture)};depth{ShallowDepth}={shallow.ToString("F0", culture)};"
                + $"depth{DeepDepth}={deep.ToString("F0", culture)}",
                replaceDetail: true);
        }
    }

    /// <summary>
    ///     The median cost of one call of <paramref name="subject"/>, in nanoseconds.
    /// </summary>
    private double Measure(KsIntegrityProbeContext context, Subject subject, Type[] types)
    {
        var surface = context.Surface;
        var frequency = surface.TimestampFrequency;
        if (frequency <= 0)
            return 0d;

        var taken = 0;
        for (var sample = 0; sample < Samples; sample++)
        {
            var sink = 0;
            var start = surface.GetTimestamp();

            switch (subject)
            {
                case Subject.TypeAssembly:
                    for (var i = 0; i < types.Length; i++)
                        sink += surface.GetAssembly(types[i]) is null ? 0 : 1;
                    break;

                case Subject.TypeBaseType:
                    for (var i = 0; i < types.Length; i++)
                        sink += surface.GetBaseType(types[i]) is null ? 0 : 1;
                    break;

                default:
                    for (var i = 0; i < types.Length; i++)
                        sink += surface.GetAssemblyList() is null ? 0 : 1;
                    break;
            }

            var elapsedTicks = surface.GetTimestamp() - start;
            // Kept, so that the calls above cannot be optimised away.
            _sink += sink;

            var perCall = (double)elapsedTicks * 1_000_000_000d / (double)frequency / (double)types.Length;
            _sampleBuffer[taken++] = perCall;

            if (taken >= MinimumSamples && perCall * (double)types.Length > SampleCutoffNanoseconds)
                break;
        }

        Array.Sort(_sampleBuffer, 0, taken);
        return _sampleBuffer[taken / 2];
    }

    private double MeasureAtDepth(KsIntegrityProbeContext context, Type[] types, int depth)
    {
        try
        {
            return Descend(context, types, depth);
        }
        catch (Exception)
        {
            // Out of stack before the depth was reached. Nothing to compare.
            return 0d;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private double Descend(KsIntegrityProbeContext context, Type[] types, int remaining)
    {
        RuntimeHelpers.EnsureSufficientExecutionStack();

        if (remaining <= 0)
            return Measure(context, Subject.TypeAssembly, types);

        // Not a tail call: the frame has to stay on the stack while the measurement runs.
        var result = Descend(context, types, remaining - 1);
        return result + 0d;
    }
}
