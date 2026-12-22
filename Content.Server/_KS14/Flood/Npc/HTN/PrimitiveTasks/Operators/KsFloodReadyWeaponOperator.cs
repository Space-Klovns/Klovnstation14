using Content.Server.NPC;
using Content.Server._KS14.Flood.Npc.Weapons;
using Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators;

namespace Content.Server._KS14.Flood.Npc.HTN.PrimitiveTasks.Operators;

/// <summary>
/// Drops empty guns and makes the best held weapon active.
/// </summary>
public sealed partial class KsFloodReadyWeaponOperator : KsInstantOperator
{
    [Dependency] private KsFloodWeaponSystem _weaponSystem = default!;

    protected override void OnStartup(EntityUid ownerUid, NPCBlackboard blackboard)
    {
        _weaponSystem.ReadyBestWeapon(ownerUid);
    }
}
