using Content.Shared._KS14.Integrity;

namespace Content.Client._KS14.Integrity;

/// <summary>
///     Runs queued probes a slice at a time, so that no frame pays more than <see cref="FrameBudgetMicroseconds"/>
///         for them, and decides when the unasked runs are due.
/// </summary>
internal sealed class KsIntegrityScheduler
{
    /// <summary>
    ///     What one frame may spend on probes. A single slice can exceed it (listing an assembly's types for the
    ///         first time takes milliseconds); nothing is started after it is spent.
    /// </summary>
    public const int FrameBudgetMicroseconds = 500;

    private static readonly TimeSpan FrequentMinimum = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan FrequentMaximum = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan OccasionalMinimum = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan OccasionalMaximum = TimeSpan.FromMinutes(10);

    private sealed class QueuedRun
    {
        public readonly KsIntegrityProbe Probe;
        public IEnumerator<bool>? Slices;
        public long SpentTicks;

        public QueuedRun(KsIntegrityProbe probe)
        {
            Probe = probe;
        }
    }

    private readonly KsIntegrityProbeContext _context;
    private readonly IReadOnlyList<KsIntegrityProbe> _probes;
    private readonly Queue<QueuedRun> _queue = new();
    private readonly HashSet<KsIntegrityProbeId> _queued = new();

    private bool _startupDone;
    private TimeSpan _nextFrequent;
    private TimeSpan _nextOccasional;

    public KsIntegrityScheduler(KsIntegrityProbeContext context, IReadOnlyList<KsIntegrityProbe> probes)
    {
        _context = context;
        _probes = probes;
    }

    /// <summary>
    ///     Whether every queued probe has finished.
    /// </summary>
    public bool Idle => _queue.Count == 0;

    /// <summary>
    ///     Queues every probe <paramref name="mask"/> selects that is not queued already.
    /// </summary>
    public void EnqueueMask(uint mask)
    {
        foreach (var probe in _probes)
        {
            if ((mask & KsIntegrityProbes.MaskOf(probe.Id)) != 0)
                Enqueue(probe);
        }
    }

    public void EnqueueCadence(KsIntegrityCadence cadence)
    {
        foreach (var probe in _probes)
        {
            if ((probe.Cadence & cadence) != 0)
                Enqueue(probe);
        }
    }

    private void Enqueue(KsIntegrityProbe probe)
    {
        if (!_queued.Add(probe.Id))
            return;

        _queue.Enqueue(new QueuedRun(probe));
    }

    /// <summary>
    ///     Queues whatever is due at <paramref name="now"/>.
    /// </summary>
    /// <param name="now">Real time, which does not pause or scale.</param>
    /// <param name="nextJitter">Returns a random fraction from zero to one.</param>
    /// <returns>True if the occasional probes were queued, so the caller can capture stacks for them.</returns>
    public bool QueueDue(TimeSpan now, Func<float> nextJitter)
    {
        if (!_startupDone)
        {
            _startupDone = true;
            EnqueueCadence(KsIntegrityCadence.Startup);
            _nextFrequent = now + Jittered(FrequentMinimum, FrequentMaximum, nextJitter());
            _nextOccasional = now + Jittered(OccasionalMinimum, OccasionalMaximum, nextJitter());
        }

        if (now >= _nextFrequent)
        {
            // The jitter only keeps probes off each other's frames. The schedule is no secret.
            _nextFrequent = now + Jittered(FrequentMinimum, FrequentMaximum, nextJitter());
            EnqueueCadence(KsIntegrityCadence.Frequent);
        }

        if (now < _nextOccasional)
            return false;

        _nextOccasional = now + Jittered(OccasionalMinimum, OccasionalMaximum, nextJitter());
        EnqueueCadence(KsIntegrityCadence.Occasional);
        return true;
    }

    private static TimeSpan Jittered(TimeSpan minimum, TimeSpan maximum, float fraction)
    {
        return minimum + (maximum - minimum) * (double)Math.Clamp(fraction, 0f, 1f);
    }

    /// <summary>
    ///     Runs queued slices until the frame's budget is spent or nothing is queued.
    /// </summary>
    public void RunFrame()
    {
        RunSlices(FrameBudgetMicroseconds);
    }

    /// <summary>
    ///     Runs everything queued to the end, however long it takes. For tests, and for nothing else.
    /// </summary>
    public void RunToCompletion()
    {
        RunSlices(budgetMicroseconds: null);
    }

    private void RunSlices(int? budgetMicroseconds)
    {
        var surface = _context.Surface;
        var frameStart = surface.GetTimestamp();
        var frequency = surface.TimestampFrequency;
        var budgetTicks = budgetMicroseconds is { } microseconds && frequency > 0
            ? (long)microseconds * frequency / 1_000_000L
            : long.MaxValue;

        while (_queue.TryPeek(out var run))
        {
            var sliceStart = surface.GetTimestamp();
            var finished = RunSlice(run);
            var sliceEnd = surface.GetTimestamp();
            run.SpentTicks += sliceEnd - sliceStart;

            if (finished)
            {
                _queue.Dequeue();
                _queued.Remove(run.Probe.Id);
                run.Slices?.Dispose();

                var spentMicroseconds = frequency > 0 ? (double)run.SpentTicks * 1_000_000d / (double)frequency : 0d;
                _context.Reporter.RecordRun(run.Probe.Id,
                    spentMicroseconds >= uint.MaxValue ? uint.MaxValue : (uint)Math.Max(spentMicroseconds, 0d));
            }

            if (sliceEnd - frameStart >= budgetTicks)
                return;
        }
    }

    /// <returns>True if the probe has finished.</returns>
    private bool RunSlice(QueuedRun run)
    {
        try
        {
            run.Slices ??= run.Probe.RunSliced(_context).GetEnumerator();
            return !run.Slices.MoveNext();
        }
        catch (Exception exception)
        {
            // A probe that throws says something too, and must never take the client down with it.
            _context.Report(run.Probe.Id,
                KsIntegrityFindingCode.ProbeFailed,
                KsIntegritySeverity.Info,
                exception.GetType().FullName);
            _context.CheckException(exception);
            return true;
        }
    }

    /// <summary>
    ///     Drops everything queued and starts the schedule over, for a new connection.
    /// </summary>
    public void Reset()
    {
        foreach (var run in _queue)
            run.Slices?.Dispose();

        _queue.Clear();
        _queued.Clear();
        _startupDone = false;
    }
}
