using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Server._KS14.Flood.Biomass;
using Content.Server._KS14.Flood.Npc.Abilities;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Flood.Npc.HTN.PrimitiveTasks.Operators;

/// <summary>
/// Converts a wall, window or door after <see cref="KsFloodWallConversionSystem.GetDuration"/> of uninterrupted in-range work. Timing is per NPC,
/// never on the shared operator prototype, and replanning cancels unfinished work.
/// </summary>
public sealed partial class KsFloodConvertWallOperator : HTNOperator
{
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private KsFloodReplacementSystem _replacementSystem = default!;
    [Dependency] private KsFloodWallConversionSystem _wallConversionSystem = default!;

    private const string FinishKey = "KsFloodWallFinishAt";

    /// <summary>
    /// Blackboard key holding the wall to convert.
    /// </summary>
    [DataField(required: true)]
    public string TargetKey = default!;

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);
        if (!blackboard.TryGetValue<EntityUid>(TargetKey, out var wallUid, _entityManager))
            return;

        // It is as near as it gets, so this wall would only be chosen and fail again.
        var builderUid = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!_wallConversionSystem.CanWork(builderUid, wallUid) ||
            !_wallConversionSystem.TryGetConversion(builderUid, wallUid, out var conversion))
        {
            _wallConversionSystem.IgnoreWall(builderUid, wallUid);
            return;
        }

        blackboard.SetValue(FinishKey, _gameTiming.CurTime + _wallConversionSystem.GetDuration(conversion));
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

        // Whoever is standing in a door has to leave it first, but a body may never do so.
        if (_replacementSystem.IsOccupied(wallUid))
        {
            if (_wallConversionSystem.WaitsForOccupant(builderUid, finishTime))
                return HTNOperatorStatus.Continuing;

            _wallConversionSystem.IgnoreWall(builderUid, wallUid);
            return HTNOperatorStatus.Failed;
        }

        return _wallConversionSystem.TryConvert(builderUid, wallUid)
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
