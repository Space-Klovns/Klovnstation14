using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Server._KS14.Flood.Npc.Weapons;

namespace Content.Server._KS14.Flood.Npc.HTN.PrimitiveTasks.Operators;

/// <summary>
/// Picks up the weapon upgrade that was walked to. One it cannot take is ignored for a while.
/// </summary>
public sealed partial class KsFloodPickupOperator : HTNOperator
{
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private KsFloodWeaponSystem _weaponSystem = default!;

    /// <summary>
    /// Blackboard key holding the weapon to pick up.
    /// </summary>
    [DataField]
    public string TargetKey = "KsFloodWeapon";

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        if (!blackboard.TryGetValue<EntityUid>(TargetKey, out var weaponUid, _entityManager))
            return HTNOperatorStatus.Failed;

        var ownerUid = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (_weaponSystem.TryPickupUpgrade(ownerUid, weaponUid, out var refused))
            return HTNOperatorStatus.Finished;

        _weaponSystem.IgnoreWeapon(ownerUid, weaponUid, refused);
        return HTNOperatorStatus.Failed;
    }
}
