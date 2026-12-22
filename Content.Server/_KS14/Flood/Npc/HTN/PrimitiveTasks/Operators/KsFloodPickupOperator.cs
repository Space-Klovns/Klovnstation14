using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Server._KS14.Flood.Npc.Weapons;

namespace Content.Server._KS14.Flood.Npc.HTN.PrimitiveTasks.Operators;

/// <summary>
/// Picks up the weapon upgrade that was walked to.
/// </summary>
public sealed partial class KsFloodPickupOperator : HTNOperator
{
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private KsFloodWeaponSystem _weaponSystem = default!;

    /// <summary>
    /// Blackboard key holding the weapon to pick up.
    /// </summary>
    [DataField]
    public string TargetKey = "FloodWeapon";

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
        => blackboard.TryGetValue<EntityUid>(TargetKey, out var weaponUid, _entityManager) &&
           _weaponSystem.TryPickupUpgrade(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner), weaponUid)
            ? HTNOperatorStatus.Finished
            : HTNOperatorStatus.Failed;
}
