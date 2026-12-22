using Content.Server._KS14.Flood.Biomass;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Flood.Npc.HTN;

/// <summary>
/// Converts a wall after 15 seconds of uninterrupted in-range work. Timing is per NPC,
/// never on the shared operator prototype, and replanning cancels unfinished work.
/// </summary>
public sealed partial class KsFloodConvertWallOperator : HTNOperator
{
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private KsFloodWallConversionSystem _conversion = default!;

    private const string TargetKey = "FloodWallTarget";
    private const string FinishKey = "FloodWallFinishAt";

    [DataField]
    public float Duration = 15f;

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);
        blackboard.SetValue(FinishKey, _timing.CurTime + TimeSpan.FromSeconds(Duration));
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var builder = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!blackboard.TryGetValue<EntityUid>(TargetKey, out var wall, _entityManager) ||
            !_conversion.CanWork(builder, wall) ||
            !blackboard.TryGetValue<TimeSpan>(FinishKey, out var finish, _entityManager))
            return HTNOperatorStatus.Failed;

        if (_timing.CurTime < finish)
            return HTNOperatorStatus.Continuing;

        return _conversion.TryConvert(builder, wall)
            ? HTNOperatorStatus.Finished
            : HTNOperatorStatus.Failed;
    }

    public override void TaskShutdown(NPCBlackboard blackboard, HTNOperatorStatus status)
    {
        base.TaskShutdown(blackboard, status);
        blackboard.Remove<TimeSpan>(FinishKey);
    }
}
