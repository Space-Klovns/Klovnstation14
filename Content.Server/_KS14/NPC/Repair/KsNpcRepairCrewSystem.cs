using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Power;
using Content.Server._KS14.NPC.Home;
using Content.Server._KS14.NPC.Systems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using System.Numerics;

namespace Content.Server._KS14.NPC.Repair;

/// <summary>
///     Sends a repair crew member (<see cref="KsNpcRepairCrewComponent"/>) to a raid district that has gone dark. Nobody is
///         spawned: the nearest living crew member already on the raid map that is not busy takes the job, and when none
///         is left the district stays dark. A district gone dark with nothing the crew can mend (the generator switched
///         off, a wrecked substation) is nobody's job. The act itself is in <c>KsNpcRepairCrewSystem.Steps.cs</c>.
/// </summary>
public sealed partial class KsNpcRepairCrewSystem : EntitySystem
{
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private NpcHomeSystem _npcHomeSystem = default!;
    [Dependency] private NpcSensorSystem _npcSensorSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    [Dependency] private EntityQuery<KsRaidPowerGridComponent> _gridQuery = default!;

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
    private void OnMobStateChanged(Entity<KsNpcRepairCrewComponent> entity, ref MobStateChangedEvent args)
    {
        if (args.NewMobState == MobState.Alive ||
            entity.Comp.JobRaidMap is not { } raidMapUid ||
            entity.Comp.JobDistrict is not { } district)
            return;

        EndJob(entity);
        if (_gridQuery.TryComp(raidMapUid, out var gridComponent) &&
            gridComponent.Strips.TryGetValue(district, out var strip) &&
            TryPickCrew(raidMapUid, district, strip, out var crew))
            AssignJob(crew, raidMapUid, district);
    }

    /// <summary>
    ///     The nearest living crew member on the map that has work at the strip and is not already at work on a district's.
    ///         A member that is repairing is never re-tasked, and a district one is on is not given a second.
    /// </summary>
    private bool TryPickCrew(EntityUid raidMapUid, int district, KsRaidStrip strip, out Entity<KsNpcRepairCrewComponent> picked)
    {
        picked = default;
        var stripPosition = GetStripPosition(strip);
        var bestDistance = float.MaxValue;

        var query = EntityQueryEnumerator<KsNpcRepairCrewComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var crewComponent, out var transformComponent))
        {
            if (transformComponent.MapUid != raidMapUid || !_mobStateSystem.IsAlive(uid))
                continue;

            var crew = (uid, crewComponent);
            if (IsBusy(crew))
            {
                if (crewComponent.JobDistrict == district)
                    return false;

                continue;
            }

            if (!TryGetNextStep(crew, strip, out _))
                continue;

            var distance = (_transformSystem.GetWorldPosition(transformComponent) - stripPosition).LengthSquared();
            if (distance >= bestDistance)
                continue;

            bestDistance = distance;
            picked = crew;
        }

        return bestDistance < float.MaxValue;
    }

    /// <summary>
    ///     Whether <paramref name="crew"/> has a job with work still to do.
    /// </summary>
    private bool IsBusy(Entity<KsNpcRepairCrewComponent> crew)
    {
        return TryGetJobStrip(crew, out var strip) && TryGetNextStep(crew, strip, out _);
    }

    private bool TryGetJobStrip(Entity<KsNpcRepairCrewComponent> crew, out KsRaidStrip strip)
    {
        strip = default!;
        return crew.Comp.JobRaidMap is { } raidMapUid &&
            crew.Comp.JobDistrict is { } district &&
            _gridQuery.TryComp(raidMapUid, out var gridComponent) &&
            gridComponent.Strips.TryGetValue(district, out strip!);
    }

    private void AssignJob(Entity<KsNpcRepairCrewComponent> crew, EntityUid raidMapUid, int district)
    {
        crew.Comp.JobRaidMap = raidMapUid;
        crew.Comp.JobDistrict = district;

        // Far from its post, on an errand: its leashes and the walk back to the post wait until it is done.
        _npcHomeSystem.SetAway(crew.Owner, true);
        _npcSensorSystem.RequestReplan(crew.Owner);
    }

    private void ClearJobs(EntityUid raidMapUid, int district)
    {
        var query = EntityQueryEnumerator<KsNpcRepairCrewComponent>();
        while (query.MoveNext(out var uid, out var crewComponent))
        {
            if (crewComponent.JobRaidMap == raidMapUid && crewComponent.JobDistrict == district)
                EndJob((uid, crewComponent));
        }
    }

    /// <summary>
    ///     Ends the job and any act of it in progress; back to its post it goes, if it has one.
    /// </summary>
    private void EndJob(Entity<KsNpcRepairCrewComponent> crew)
    {
        AbandonStep(crew.AsNullable());
        crew.Comp.JobRaidMap = null;
        crew.Comp.JobDistrict = null;
        _npcHomeSystem.SetAway(crew.Owner, false);
        _npcSensorSystem.RequestReplan(crew.Owner);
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
