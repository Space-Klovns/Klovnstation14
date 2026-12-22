using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._KS14.Flood.Npc.HTN;

/// <summary>
/// Drops empty guns and makes the best held weapon active.
/// </summary>
public sealed partial class KsFloodReadyWeaponOperator : HTNOperator
{
    [Dependency] private KsFloodWeaponSystem _weaponSystem = default!;

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        _weaponSystem.ReadyBestWeapon(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
        return HTNOperatorStatus.Finished;
    }
}
