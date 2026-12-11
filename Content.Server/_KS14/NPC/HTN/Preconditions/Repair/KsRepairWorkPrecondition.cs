using Content.Server._KS14.NPC.HTN.Preconditions;
using Content.Server._KS14.NPC.Repair;
using Content.Server.NPC;

namespace Content.Server._KS14.NPC.HTN.Preconditions.Repair;

/// <summary>
///     Met while the NPC has a repair job with something left it can do.
/// </summary>
public sealed partial class KsRepairWorkPrecondition : KsInvertiblePrecondition
{
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private KsNpcRepairCrewSystem _repairCrewSystem = default!;

    protected override bool IsMetRaw(NPCBlackboard blackboard)
    {
        return blackboard.TryGetOwner(_entityManager, out var ownerUid) &&
            _repairCrewSystem.TryGetNextStep(ownerUid, out _);
    }
}
