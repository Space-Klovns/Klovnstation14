using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Server._KS14.Flood.Npc.Weapons;

namespace Content.Server._KS14.Flood.Npc.HTN.PrimitiveTasks.Operators;

/// <summary>
/// Writes the grenade the form holds, in any hand, to a blackboard key.
/// </summary>
public sealed partial class KsFloodHeldGrenadeOperator : HTNOperator
{
    [Dependency] private KsFloodWeaponSystem _weaponSystem = default!;

    [DataField(required: true)]
    public string Key = default!;

    public override async Task<(bool Valid, Dictionary<string, object>? Effects)> Plan(NPCBlackboard blackboard, CancellationToken cancelToken)
        => _weaponSystem.TryGetHeldGrenade(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner), out var grenadeUid)
            ? (true, new Dictionary<string, object> { { Key, grenadeUid } })
            : (false, null);
}
