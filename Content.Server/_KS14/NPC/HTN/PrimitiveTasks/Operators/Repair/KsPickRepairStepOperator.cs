using System.Threading;
using System.Threading.Tasks;
using Content.Server._KS14.NPC.Repair;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators.Repair;

/// <summary>
///     Picks where the NPC goes to do the next act of its repair job, and how close it must get. Fails when it has no job
///         or nothing left to do. See <see cref="KsNpcRepairCrewSystem.TryGetNextStep(Entity{KsNpcRepairCrewComponent?}, out KsRepairStep)"/>.
/// </summary>
public sealed partial class KsPickRepairStepOperator : HTNOperator
{
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private KsNpcRepairCrewSystem _repairCrewSystem = default!;

    /// <summary>
    ///     Key the coordinates to walk to are written to.
    /// </summary>
    [DataField]
    public string TargetKey = "RepairCoordinates";

    /// <summary>
    ///     Key the range to close to is written to.
    /// </summary>
    [DataField]
    public string RangeKey = "RepairRange";

    public override async Task<(bool Valid, Dictionary<string, object>? Effects)> Plan(NPCBlackboard blackboard, CancellationToken cancelToken)
    {
        var owner = blackboard.GetOwner();
        if (!_entityManager.TryGetComponent<KsNpcRepairCrewComponent>(owner, out var crewComponent) ||
            !_repairCrewSystem.TryGetNextStep((owner, crewComponent), out var step))
            return (false, null);

        return (true, new Dictionary<string, object>
        {
            { TargetKey, step.Coordinates },
            { RangeKey, crewComponent.WalkRange },
        });
    }
}
