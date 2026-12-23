using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Server._KS14.Flood.Npc.Abilities;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Flood.Npc.HTN.PrimitiveTasks.Operators;

/// <summary>
/// Converts a wall or window after <see cref="Duration"/> of uninterrupted in-range work. Timing is per NPC,
/// never on the shared operator prototype, and replanning cancels unfinished work.
/// </summary>
public sealed partial class KsFloodConvertWallOperator : HTNOperator
{
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private KsFloodWallConversionSystem _wallConversionSystem = default!;

    private const string FinishKey = "FloodWallFinishAt";

    /// <summary>
    /// Blackboard key holding the wall to convert.
    /// </summary>
    [DataField(required: true)]
    public string TargetKey = default!;

    /// <summary>
    /// What the wall is replaced with.
    /// </summary>
    [DataField(required: true)]
    public EntProtoId Replacement;

    /// <summary>
    /// What a window is replaced with.
    /// </summary>
    [DataField(required: true)]
    public EntProtoId WindowReplacement;

    /// <summary>
    /// What a reinforced wall is replaced with.
    /// </summary>
    [DataField(required: true)]
    public EntProtoId ReinforcedReplacement;

    /// <summary>
    /// How long the work on a reinforced wall takes.
    /// </summary>
    [DataField]
    public TimeSpan ReinforcedDuration = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How long the work on a wall takes.
    /// </summary>
    [DataField]
    public TimeSpan Duration = TimeSpan.FromSeconds(15);

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);
        if (!blackboard.TryGetValue<EntityUid>(TargetKey, out var wallUid, _entityManager))
            return;

        // It is as near as it gets, so this wall would only be chosen and fail again.
        var builderUid = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!_wallConversionSystem.CanWork(builderUid, wallUid))
        {
            _wallConversionSystem.IgnoreWall(builderUid, wallUid);
            return;
        }

        var duration = _wallConversionSystem.IsReinforcedWall(wallUid) ? ReinforcedDuration : Duration;
        blackboard.SetValue(FinishKey, _gameTiming.CurTime + duration);
        _wallConversionSystem.Claim(builderUid, wallUid);
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var builderUid = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!blackboard.TryGetValue<EntityUid>(TargetKey, out var wallUid, _entityManager) ||
            !_wallConversionSystem.CanWork(builderUid, wallUid) ||
            _wallConversionSystem.IsClaimedByAnother(builderUid, wallUid) ||
            !blackboard.TryGetValue<TimeSpan>(FinishKey, out var finishTime, _entityManager))
            return HTNOperatorStatus.Failed;

        if (_gameTiming.CurTime < finishTime)
            return HTNOperatorStatus.Continuing;

        var replacement = _wallConversionSystem.IsOrdinaryWindow(wallUid) ? WindowReplacement
            : _wallConversionSystem.IsReinforcedWall(wallUid) ? ReinforcedReplacement
            : Replacement;
        return _wallConversionSystem.TryConvert(builderUid, wallUid, replacement)
            ? HTNOperatorStatus.Finished
            : HTNOperatorStatus.Failed;
    }

    public override void TaskShutdown(NPCBlackboard blackboard, HTNOperatorStatus status)
    {
        base.TaskShutdown(blackboard, status);
        blackboard.Remove<TimeSpan>(FinishKey);
        if (blackboard.TryGetValue<EntityUid>(TargetKey, out var wallUid, _entityManager))
            _wallConversionSystem.Release(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner), wallUid);
    }
}
