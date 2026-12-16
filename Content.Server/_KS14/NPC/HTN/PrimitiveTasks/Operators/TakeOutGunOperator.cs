using System.Threading;
using System.Threading.Tasks;
using Content.Server._KS14.NPC.Doors;
using Content.Server._KS14.NPC.Hands;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators;

/// <summary>
///     Takes the gun at <see cref="TargetKey"/> - one it carries, in a worn slot or in something worn - into a free hand and
///         makes that hand active, and leaves it there (<see cref="NpcHandsSystem.TryTakeOut"/>, without putting it back):
///         the wield branch above takes it from there. Whatever was in the hand is stowed or dropped.
/// </summary>
/// <remarks>
///     Not while forcing a door (<see cref="NpcDoorSystem.IsBreaching(EntityUid)"/>), as <see cref="TakeUpGunOperator"/>:
///         the tool in hand would be dropped and the breach ended.
/// </remarks>
public sealed partial class TakeOutGunOperator : HTNOperator
{
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private NpcDoorSystem _npcDoorSystem = default!;
    [Dependency] private NpcHandsSystem _npcHandsSystem = default!;

    [DataField]
    public string TargetKey = "Target";

    public override async Task<(bool Valid, Dictionary<string, object>? Effects)> Plan(NPCBlackboard blackboard, CancellationToken cancelToken)
    {
        if (!blackboard.TryGetOwner(_entityManager, out var ownerUid) ||
            !blackboard.TryGetEntity(TargetKey, _entityManager, out var gunUid) ||
            _npcDoorSystem.IsBreaching(ownerUid) ||
            !_npcHandsSystem.CanTakeOut(ownerUid, gunUid))
            return (false, null);

        return (true, null);
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var ownerUid = blackboard.GetOwner();

        if (!blackboard.TryGetEntity(TargetKey, _entityManager, out var gunUid) ||
            _npcDoorSystem.IsBreaching(ownerUid) ||
            !_npcHandsSystem.TryTakeOut(ownerUid, gunUid, out _))
            return HTNOperatorStatus.Failed;

        return HTNOperatorStatus.Finished;
    }
}
