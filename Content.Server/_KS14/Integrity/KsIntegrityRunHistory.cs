using Content.Shared._KS14.Integrity;

namespace Content.Server._KS14.Integrity;

/// <summary>
///     Which checks one client has run since its last report, for as long as it is connected.
/// </summary>
/// <remarks>
///     An unmodified client falls short when it runs out of time (<see cref="KsIntegrityProtocol.ChallengeDeadlineSeconds"/>):
///         it is still loading, or draws too few frames. What it had left stays queued and runs after the report, so it
///         counts for the next one, and only a client that can't get through them between two challenges falls short twice.
///     <para/>
///     A check that fails, or finds it can't look at anything, still ran and is still counted.
/// </remarks>
internal sealed class KsIntegrityRunHistory
{
    /// <summary>
    ///     The checks a full report has to cover: all but the one that needs an exception to look at, of which most
    ///         clients have none.
    /// </summary>
    public const uint ExpectedMask = KsIntegrityProbes.AllMask & ~(1u << (int)KsIntegrityProbeId.ExceptionProvenance);

    private readonly uint[] _highestCounts = new uint[KsIntegrityProbes.Count];

    /// <summary>
    ///     Takes in a report's <paramref name="runs"/>, asked for or not.
    /// </summary>
    /// <returns>A mask of the checks that have run since the last report.</returns>
    public uint Record(List<KsIntegrityProbeRun> runs)
    {
        var ranMask = 0u;
        foreach (var run in runs)
        {
            // Client input: an id this server does not know is no check it asked for.
            if (!KsIntegrityProbes.IsDefined((byte)run.Probe) || run.RunCount <= _highestCounts[(int)run.Probe])
                continue;

            _highestCounts[(int)run.Probe] = run.RunCount;
            ranMask |= KsIntegrityProbes.MaskOf(run.Probe);
        }

        return ranMask;
    }
}
