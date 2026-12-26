using System.Numerics;
using Content.Server._KS14.NPC.Repair;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Extraction.Power;

// The one place jobs are called off and handed out. Deferred to Update: what calls for it comes in the middle of loops
//      over the jobs, and several changes in a tick are one look.
public sealed partial class KsRaidRepairDispatchSystem
{
    [Dependency] private IGameTiming _gameTiming = default!;

    /// <summary>
    ///     Every raid map is looked over this often anyway: much that gives or takes away work raises nothing the
    ///         dispatcher hears (an APC's breaker, a smashed substation, a mended trunk, a cable coil lost).
    /// </summary>
    private static readonly TimeSpan LookOverInterval = TimeSpan.FromSeconds(5);

    private TimeSpan _nextLookOver;

    private readonly HashSet<EntityUid> _raidMapsToLookOver = new();
    private readonly List<EntityUid> _raidMapsLookedOver = new();

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        QueueRegularLookOver();
        if (_raidMapsToLookOver.Count == 0)
            return;

        _raidMapsLookedOver.Clear();
        _raidMapsLookedOver.AddRange(_raidMapsToLookOver);
        _raidMapsToLookOver.Clear();

        foreach (var raidMapUid in _raidMapsLookedOver)
        {
            LookOver(raidMapUid);
        }
    }

    private void QueueRegularLookOver()
    {
        if (_gameTiming.CurTime < _nextLookOver)
            return;

        _nextLookOver = _gameTiming.CurTime + LookOverInterval;
        var query = EntityQueryEnumerator<KsRaidPowerGridComponent>();
        while (query.MoveNext(out var raidMapUid, out _))
        {
            _raidMapsToLookOver.Add(raidMapUid);
        }
    }

    /// <summary>
    ///     Calls off the jobs with nothing left to do, then sends members to what needs work: one to a switched-off
    ///         generator, otherwise one to each strip, while there are any free.
    /// </summary>
    private void LookOver(EntityUid raidMapUid)
    {
        // A job ended here marks the map again: the next look finds nothing to end, and marks nothing.
        EndFinishedJobs(raidMapUid);

        if (!_gridQuery.TryComp(raidMapUid, out var gridComponent) || !TryGetWorkableGenerator(raidMapUid, out var generatorUid))
            return;

        if (IsSwitchedOff(generatorUid))
        {
            Dispatch(raidMapUid, null, _transformSystem.GetWorldPosition(generatorUid));
            return;
        }

        foreach (var strip in gridComponent.Strips.Values)
        {
            Dispatch(raidMapUid, strip.District, GetStripPosition(strip));
        }
    }

    private void EndFinishedJobs(EntityUid raidMapUid)
    {
        var query = EntityQueryEnumerator<KsRaidRepairJobComponent, KsNpcRepairCrewComponent>();
        while (query.MoveNext(out var uid, out var jobComponent, out var crewComponent))
        {
            if (jobComponent.RaidMap == raidMapUid && !TryGetNextStep((uid, crewComponent), raidMapUid, jobComponent.District, out _))
                _repairCrewSystem.EndJob((uid, crewComponent));
        }
    }

    /// <summary>
    ///     Gives the job to the living crew member on the map nearest to <paramref name="targetPosition"/> that is free and
    ///         has something to do on it, unless one is on it already. A member on a job is never re-tasked.
    /// </summary>
    private void Dispatch(EntityUid raidMapUid, int? district, Vector2 targetPosition)
    {
        Entity<KsNpcRepairCrewComponent> picked = default;
        var bestDistance = float.MaxValue;

        var query = EntityQueryEnumerator<KsNpcRepairCrewComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var crewComponent, out var transformComponent))
        {
            if (transformComponent.MapUid != raidMapUid || !_mobStateSystem.IsAlive(uid))
                continue;

            if (_jobQuery.TryComp(uid, out var jobComponent) && jobComponent.RaidMap != null)
            {
                if (jobComponent.RaidMap == raidMapUid && jobComponent.District == district)
                    return;

                continue;
            }

            if (!TryGetNextStep((uid, crewComponent), raidMapUid, district, out _))
                continue;

            var distance = (_transformSystem.GetWorldPosition(transformComponent) - targetPosition).LengthSquared();
            if (distance >= bestDistance)
                continue;

            bestDistance = distance;
            picked = (uid, crewComponent);
        }

        if (bestDistance < float.MaxValue)
            AssignJob(picked, raidMapUid, district);
    }

    /// <summary>
    ///     Where the strip is, for who is nearest to it: the first of its machines still standing.
    /// </summary>
    private Vector2 GetStripPosition(KsRaidStrip strip)
    {
        foreach (var machineUid in new[] { strip.Relay, strip.Apc, strip.Substation })
        {
            if (!TerminatingOrDeleted(machineUid))
                return _transformSystem.GetWorldPosition(machineUid);
        }

        return Vector2.Zero;
    }
}
