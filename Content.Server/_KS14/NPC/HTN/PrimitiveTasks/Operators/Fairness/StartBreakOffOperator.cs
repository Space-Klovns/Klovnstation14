using Content.Server._KS14.NPC.Fairness;
using Content.Server.NPC;

namespace Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators.Fairness;

/// <summary>
///     Starts the owner's hold after breaking off hurt (see <see cref="KsNpcSurviveSystem"/>). Goes after the move to cover, so
///         a plan cut short before that starts nothing.
/// </summary>
public sealed partial class StartBreakOffOperator : KsInstantOperator
{
    [Dependency] private KsNpcSurviveSystem _ksNpcSurviveSystem = default!;

    protected override void OnStartup(EntityUid ownerUid, NPCBlackboard blackboard)
    {
        _ksNpcSurviveSystem.StartBreakOff(ownerUid);
    }
}
