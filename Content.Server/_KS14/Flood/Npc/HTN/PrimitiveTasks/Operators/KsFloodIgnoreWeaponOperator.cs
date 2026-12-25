using Content.Server.NPC;
using Content.Server._KS14.Flood.Npc.Weapons;
using Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators;

namespace Content.Server._KS14.Flood.Npc.HTN.PrimitiveTasks.Operators;

/// <summary>
/// Gives up for a while on a weapon there is no way to.
/// </summary>
public sealed partial class KsFloodIgnoreWeaponOperator : KsInstantOperator
{
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private KsFloodWeaponSystem _weaponSystem = default!;

    /// <summary>
    /// Blackboard key holding the weapon.
    /// </summary>
    [DataField]
    public string TargetKey = "KsFloodWeapon";

    protected override void OnStartup(EntityUid ownerUid, NPCBlackboard blackboard)
    {
        if (blackboard.TryGetValue<EntityUid>(TargetKey, out var weaponUid, _entityManager))
            _weaponSystem.IgnoreWeapon(ownerUid, weaponUid);
    }
}
