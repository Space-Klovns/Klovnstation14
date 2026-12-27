using Content.Server._KS14.NPC.Squad.Tactics.Plan;
using Content.Shared._KS14.NPC;

namespace Content.Server._KS14.NPC.Squad.Tactics;

/// <summary>
///     The hunt inside a squad plan (<see cref="NpcSquadPlanSystem"/>): stacking up, forcing doors and going in are a hunt's
///         own, and a plan runs them for a hostile it can see.
/// </summary>
public sealed partial class NpcSquadTacticsSystem
{
    /// <summary>
    ///     The hunt a squad plan drives a step at a time, for a hostile in sight: its room and the ways into it, or what a charge
    ///         has to go by where there are none. Nobody is on their way in yet. It is the plan's to keep, and never on
    ///         <see cref="NpcHuntComponent"/>.
    /// </summary>
    internal NpcHunt StartPlanHunt(NpcSquadGroup group, EntityUid targetUid)
    {
        var targetCoordinates = _transformSystem.GetMoverCoordinates(targetUid);
        var hunt = CreateHunt(group, targetUid: null,
            lastKnownCoordinates: targetCoordinates,
            predictedCoordinates: targetCoordinates,
            allowCharges: true,
            phase: NpcHuntPhase.Stage);

        var foundRoom = _npcHuntEntranceSystem.PrepareRoom(group, hunt) != null;
        PrepareSealedRoom(group, hunt, targetUid, group.GetWalker(group.LeaderUid), foundRoom);

        return hunt;
    }

    /// <summary>
    ///     Keeps a plan's <paramref name="hunt"/> in <paramref name="phase"/>, one of getting into the room, and updates it. The
    ///         first member stands for the leader. Returns whether the phase has done its job.
    /// </summary>
    internal bool RunPlanPhase(NpcSquadGroup group, NpcHunt hunt, NpcHuntPhase phase)
    {
        EnsurePhase(hunt, phase, group.Now);

        return phase switch
        {
            NpcHuntPhase.Stage => UpdateStage(group, leaderUid: null, hunt),
            NpcHuntPhase.Breach => UpdateBreach(group, hunt),
            NpcHuntPhase.Entry => UpdateEntry(group, leaderUid: null, hunt),
            _ => throw new ArgumentOutOfRangeException(nameof(phase), phase, null),
        };
    }

    /// <summary>
    ///     A room with no way in at all is no room to anything that goes by its ways in, and it is what a wall charge is for.
    ///         So is one with no way out, with the squad in it.
    /// </summary>
    private void PrepareSealedRoom(NpcSquadGroup group, NpcHunt hunt, EntityUid targetUid, EntityUid walkerUid, bool foundRoom)
    {
        if (!_npcSquadKitSystem.AnyoneHasACharge(group))
            return;

        if (!foundRoom && _npcChargeSiteSystem.TryPrepareSealedRoom(group, hunt, targetUid, Transform(targetUid).Coordinates))
            return;

        if (_npcChargeSiteSystem.IsSealedIn(group, walkerUid, hunt.PredictedCoordinates, besideCounts: _npcHuntSearchSystem.IsBelievedInAnyLocker(group, hunt)))
            SealIn(hunt, walkerUid);
    }
}
