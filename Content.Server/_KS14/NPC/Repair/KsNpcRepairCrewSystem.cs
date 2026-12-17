using Content.Server._KS14.NPC.Home;
using Content.Server._KS14.NPC.Systems;

namespace Content.Server._KS14.NPC.Repair;

/// <summary>
///     The job of a repair crew member (<see cref="KsNpcRepairCrewComponent"/>): sent somewhere, it is away from its post
///         until the job ends, and does each act its job asks for (<see cref="KsNpcRepairGetNextStepEvent"/>) as a do-after.
///         Who is sent where is for the feature that needs the repair (the raid's is <c>KsRaidRepairDispatchSystem</c>).
///         The acts themselves are in <c>KsNpcRepairCrewSystem.Steps.cs</c>.
/// </summary>
public sealed partial class KsNpcRepairCrewSystem : EntitySystem
{
    [Dependency] private NpcHomeSystem _npcHomeSystem = default!;
    [Dependency] private NpcSensorSystem _npcSensorSystem = default!;

    /// <summary>
    ///     Sends <paramref name="crewUid"/> on a job the caller has set up to answer <see cref="KsNpcRepairGetNextStepEvent"/>.
    /// </summary>
    public void BeginJob(EntityUid crewUid)
    {
        // Far from its post, on an errand: its leashes and the walk back to the post wait until it is done.
        _npcHomeSystem.SetAway(crewUid, true);
        _npcSensorSystem.RequestReplan(crewUid);
    }

    /// <summary>
    ///     Ends the job and any act of it in progress; back to its post it goes, if it has one.
    /// </summary>
    public void EndJob(Entity<KsNpcRepairCrewComponent> crew)
    {
        AbandonStep(crew.AsNullable());

        var ev = new KsNpcRepairJobEndedEvent();
        RaiseLocalEvent(crew.Owner, ref ev);

        _npcHomeSystem.SetAway(crew.Owner, false);
        _npcSensorSystem.RequestReplan(crew.Owner);
    }

    /// <summary>
    ///     The act <paramref name="entity"/> does next on its job, and where: false without a job, or with nothing left it
    ///         can do. Reads only, so planning may ask.
    /// </summary>
    public bool TryGetNextStep(Entity<KsNpcRepairCrewComponent?> entity, out KsRepairStep step)
    {
        step = default;
        if (!Resolve(entity.Owner, ref entity.Comp, logMissing: false))
            return false;

        var ev = new KsNpcRepairGetNextStepEvent();
        RaiseLocalEvent(entity.Owner, ref ev);
        if (ev.Step is not { } next)
            return false;

        step = next;
        return true;
    }
}
