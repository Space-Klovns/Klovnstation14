using Content.Server._KS14.NPC.Repair;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators.Repair;

/// <summary>
///     Does the next act of the NPC's repair job where it stands, and waits for it to be done. Fails if it is hurt or
///         moved in the meantime, or is not in reach; a dropped task stops the act.
///         See <see cref="KsNpcRepairCrewSystem.BeginStep"/>.
/// </summary>
public sealed partial class KsRepairStepOperator : HTNOperator
{
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private KsNpcRepairCrewSystem _repairCrewSystem = default!;

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);
        _repairCrewSystem.BeginStep(blackboard.GetOwner());
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        if (!_entityManager.TryGetComponent<KsNpcRepairCrewComponent>(blackboard.GetOwner(), out var crewComponent))
            return HTNOperatorStatus.Failed;

        return crewComponent.StepState switch
        {
            KsRepairStepState.Running => HTNOperatorStatus.Continuing,
            KsRepairStepState.Done => HTNOperatorStatus.Finished,
            _ => HTNOperatorStatus.Failed,
        };
    }

    public override void TaskShutdown(NPCBlackboard blackboard, HTNOperatorStatus status)
    {
        base.TaskShutdown(blackboard, status);
        _repairCrewSystem.AbandonStep(blackboard.GetOwner());
    }
}
