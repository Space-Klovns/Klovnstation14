using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.NPC.Repair;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;

namespace Content.Server._KS14.Extraction.Power;

/// <summary>
///     Sends a repair crew member (<see cref="KsNpcRepairCrewComponent"/>) to what has left a raid district dark. Nobody is
///         spawned: the nearest living crew member already on the raid map that is not busy takes the job, and when none
///         is left the district stays dark. There are two kinds of job (<see cref="KsRaidRepairJobComponent"/>): the
///         generator's, and one district's. While the generator is switched off only its job has anything to do; while it
///         is gone, unbolted or cut from afar, neither has. Events only mark the raid map, which is looked over on the
///         next tick, and every few seconds without one (<c>KsRaidRepairDispatchSystem.LookOver.cs</c>). Which act comes next is in
///         <c>KsRaidRepairDispatchSystem.Steps.cs</c>, the generator's part in
///         <c>KsRaidRepairDispatchSystem.Generator.cs</c>; the acts themselves are the crew's
///         (<see cref="KsNpcRepairCrewSystem"/>).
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
        _raidMapsToLookOver.Add(args.RaidMapUid);
    }

    /// <summary>
    ///     A crew member that falls on its way, or at its work, leaves its job: the look-over hands it on.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnMobStateChanged(Entity<KsRaidRepairJobComponent> entity, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Alive &&
            entity.Comp.RaidMap != null &&
            _crewQuery.TryComp(entity, out var crewComponent))
            _repairCrewSystem.EndJob((entity.Owner, crewComponent));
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
    ///     Deleted or gibbed alive, a member raises no change of mob state, and its job is still to be handed on.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnJobShutdown(Entity<KsRaidRepairJobComponent> entity, ref ComponentShutdown args)
    {
        if (entity.Comp.RaidMap is { } raidMapUid)
            _raidMapsToLookOver.Add(raidMapUid);
    }

    /// <summary>
    ///     Gives <paramref name="crew"/> the job of <paramref name="district"/>, or the generator's if null.
    /// </summary>
    private void AssignJob(Entity<KsNpcRepairCrewComponent> crew, EntityUid raidMapUid, int? district)
    {
        var jobComponent = EnsureComp<KsRaidRepairJobComponent>(crew);
        jobComponent.RaidMap = raidMapUid;
        jobComponent.District = district;
        _repairCrewSystem.BeginJob(crew);
    }
}
