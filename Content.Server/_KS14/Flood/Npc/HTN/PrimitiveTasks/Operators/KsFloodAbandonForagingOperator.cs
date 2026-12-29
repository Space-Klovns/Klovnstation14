using Content.Server._KS14.Flood.Npc.Coordination;
using Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators;
using Content.Server.NPC;

namespace Content.Server._KS14.Flood.Npc.HTN.PrimitiveTasks.Operators;

/// <summary>
/// Gives up on a place to forage that there is no way to.
/// </summary>
public sealed partial class KsFloodAbandonForagingOperator : KsInstantOperator
{
    [Dependency] private KsFloodCoordinationSystem _coordinationSystem = default!;

    protected override void OnStartup(EntityUid ownerUid, NPCBlackboard blackboard)
        => _coordinationSystem.AbandonForaging(ownerUid, blackboard);
}
