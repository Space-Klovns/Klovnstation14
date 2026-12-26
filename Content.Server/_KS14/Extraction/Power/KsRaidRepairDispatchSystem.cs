using System.Numerics;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.NPC.Repair;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;

namespace Content.Server._KS14.Extraction.Power;

/// <summary>
///     Sends a repair crew member (<see cref="KsNpcRepairCrewComponent"/>) to a raid district that has gone dark. Nobody is
///         spawned: the nearest living crew member already on the raid map that is not busy takes the job, and when none
///         is left the district stays dark. A district gone dark with nothing the crew can mend (the generator gone, a
///         wrecked substation) is nobody's job. Which act comes next is in <c>KsRaidRepairDispatchSystem.Steps.cs</c>, what
///         a switched-off generator changes in <c>KsRaidRepairDispatchSystem.Generator.cs</c>; the acts themselves are the
///         crew's (<see cref="KsNpcRepairCrewSystem"/>).
/// </summary>
public sealed partial class KsRaidRepairDispatchSystem : EntitySystem
{
    [Dependency] private KsNpcRepairCrewSystem _repairCrewSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    [Dependency] private EntityQuery<KsRaidPowerGridComponent> _gridQuery = default!;
    [Dependency] private EntityQuery<KsRaidRepairJobComponent> _jobQuery = default!;

    [SubscribeLocalEvent]
    private void OnDistrictPowerChanged(ref KsRaidDistrictPowerChangedEvent args)
    {
        if (args.Powered)
        {
            ClearJobs(args.RaidMapUid, args.District);
            return;
        }

        // The plant's own restore is already putting the strips right.
        if (args.Cause == KsRaidPowerChangeCause.Remote ||
            !_gridQuery.TryComp(args.RaidMapUid, out var gridComponent) ||
            !gridComponent.Strips.TryGetValue(args.District, out var strip))
            return;

        if (TryPickCrew(args.RaidMapUid, args.District, strip, out var crew))
            AssignJob(crew, args.RaidMapUid, args.District);
    }

    /// <summary>
    ///     A crew member that falls on its way, or at the strip, leaves its job to the next nearest living one: only
    ///         when none is left does the district stay dark.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnMobStateChanged(Entity<KsRaidRepairJobComponent> entity, ref MobStateChangedEvent args)
    {
        if (args.NewMobState == MobState.Alive ||
            entity.Comp.RaidMap is not { } raidMapUid ||
            entity.Comp.District is not { } district ||
            !_crewQuery.TryComp(entity, out var crewComponent))
            return;

        _repairCrewSystem.EndJob((entity.Owner, crewComponent));
        if (_gridQuery.TryComp(raidMapUid, out var gridComponent) &&
            gridComponent.Strips.TryGetValue(district, out var strip) &&
            TryPickCrew(raidMapUid, district, strip, out var crew))
            AssignJob(crew, raidMapUid, district);
    }

    [SubscribeLocalEvent]
    private void OnJobEnded(Entity<KsRaidRepairJobComponent> entity, ref KsNpcRepairJobEndedEvent args)
    {
        if (entity.Comp.RaidMap is { } raidMapUid)
            _raidMapsToLookOver.Add(raidMapUid);

        entity.Comp.RaidMap = null;
        entity.Comp.District = null;
    }

    /// <summary>
    ///     The nearest living crew member on the map that has work at the strip and is not already at work on a district's.
    ///         A member that is repairing is never re-tasked, and a district one is on is not given a second. While the
    ///         generator is switched off it is every district's first act: one member on the map is enough, the nearest to it.
    /// </summary>
    private bool TryPickCrew(EntityUid raidMapUid, int district, KsRaidStrip strip, out Entity<KsNpcRepairCrewComponent> picked)
    {
        picked = default;
        var generatorOff = TryGetSwitchedOffGenerator(raidMapUid, out var generatorUid);
        var targetPosition = generatorOff ? _transformSystem.GetWorldPosition(generatorUid) : GetStripPosition(strip);
        var bestDistance = float.MaxValue;

        var query = EntityQueryEnumerator<KsNpcRepairCrewComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var crewComponent, out var transformComponent))
        {
            if (transformComponent.MapUid != raidMapUid || !_mobStateSystem.IsAlive(uid))
                continue;

            var crew = (uid, crewComponent);
            if (IsBusy(crew, out var busyDistrict))
            {
                if (busyDistrict == district || generatorOff)
                    return false;

                continue;
            }

            if (!TryGetNextStep(crew, raidMapUid, strip, out _))
                continue;

            var distance = (_transformSystem.GetWorldPosition(transformComponent) - targetPosition).LengthSquared();
            if (distance >= bestDistance)
                continue;

            bestDistance = distance;
            picked = crew;
        }

        return bestDistance < float.MaxValue;
    }

    /// <summary>
    ///     Whether <paramref name="crew"/> has a job with work still to do, and in which district.
    /// </summary>
    private bool IsBusy(Entity<KsNpcRepairCrewComponent> crew, out int district)
    {
        district = default;
        if (!_jobQuery.TryComp(crew, out var jobComponent) ||
            !TryGetJobStrip(jobComponent, out var strip) ||
            !TryGetNextStep(crew, jobComponent.RaidMap!.Value, strip, out _))
            return false;

        district = jobComponent.District!.Value;
        return true;
    }

    private bool TryGetJobStrip(KsRaidRepairJobComponent jobComponent, out KsRaidStrip strip)
    {
        strip = default!;
        return jobComponent.RaidMap is { } raidMapUid &&
            jobComponent.District is { } district &&
            _gridQuery.TryComp(raidMapUid, out var gridComponent) &&
            gridComponent.Strips.TryGetValue(district, out strip!);
    }

    private void AssignJob(Entity<KsNpcRepairCrewComponent> crew, EntityUid raidMapUid, int district)
    {
        var jobComponent = EnsureComp<KsRaidRepairJobComponent>(crew);
        jobComponent.RaidMap = raidMapUid;
        jobComponent.District = district;
        _repairCrewSystem.BeginJob(crew);
    }

    private void ClearJobs(EntityUid raidMapUid, int district)
    {
        var query = EntityQueryEnumerator<KsRaidRepairJobComponent, KsNpcRepairCrewComponent>();
        while (query.MoveNext(out var uid, out var jobComponent, out var crewComponent))
        {
            if (jobComponent.RaidMap == raidMapUid && jobComponent.District == district)
                _repairCrewSystem.EndJob((uid, crewComponent));
        }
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
