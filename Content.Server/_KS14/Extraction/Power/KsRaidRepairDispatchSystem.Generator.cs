using Content.Server._KS14.NPC.Repair;
using Content.Shared._KS14.Power;

namespace Content.Server._KS14.Extraction.Power;

// The plant's generator, which every strip hangs on: the first act of any job while it is switched off, and whoever
//      switches it on leaves the strips that still need work to be dispatched again (KsRaidRepairDispatchSystem.Waiting.cs).
public sealed partial class KsRaidRepairDispatchSystem
{
    [Dependency] private EntityQuery<KsRaidPowerComponent> _raidPowerQuery = default!;

    [SubscribeLocalEvent]
    private void OnPowerSwitched(ref KsPowerSwitchedEvent args)
    {
        if (!args.On ||
            Transform(args.MachineUid).MapUid is not { } raidMapUid ||
            !_raidPowerQuery.TryComp(raidMapUid, out var powerComponent) ||
            powerComponent.Generator != args.MachineUid)
            return;

        // A member sent only for the generator, to a district with nothing else it can do, is free again.
        EndFinishedJobs(raidMapUid);
        DispatchWaitingStrips(raidMapUid);
    }

    private void EndFinishedJobs(EntityUid raidMapUid)
    {
        var query = EntityQueryEnumerator<KsRaidRepairJobComponent, KsNpcRepairCrewComponent>();
        while (query.MoveNext(out var uid, out var jobComponent, out var crewComponent))
        {
            if (jobComponent.RaidMap == raidMapUid && !IsBusy((uid, crewComponent), out _))
                _repairCrewSystem.EndJob((uid, crewComponent));
        }
    }

    /// <summary>
    ///     The raid map's generator, if it can still be worked: not gone, and bolted down.
    /// </summary>
    private bool TryGetStandingGenerator(EntityUid raidMapUid, out EntityUid generatorUid)
    {
        generatorUid = default;
        if (!_raidPowerQuery.TryComp(raidMapUid, out var powerComponent) ||
            powerComponent.Generator is not { } uid ||
            !IsStanding(uid))
            return false;

        generatorUid = uid;
        return true;
    }

    private bool TryGetSwitchedOffGenerator(EntityUid raidMapUid, out EntityUid generatorUid)
    {
        return TryGetStandingGenerator(raidMapUid, out generatorUid) && IsSwitchedOff(generatorUid);
    }
}
