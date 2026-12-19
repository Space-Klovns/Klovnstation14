using Content.Server._KS14.NPC.Fairness;
using Content.Server.NPC;

namespace Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators.Fairness;

/// <summary>
///     Starts the owner's watch of the way in (<see cref="KsNpcSoloSystem.StartAmbush"/>). Goes after the move to the watching
///         spot and the turn to face where the hostile was, so a plan cut short before that starts nothing.
/// </summary>
public sealed partial class StartSoloAmbushOperator : KsInstantOperator
{
    [Dependency] private KsNpcSoloSystem _ksNpcSoloSystem = default!;

    protected override void OnStartup(EntityUid ownerUid, NPCBlackboard blackboard)
    {
        _ksNpcSoloSystem.StartAmbush(ownerUid);
    }
}
