using Content.Server._KS14.NPC.Fairness;
using Content.Server.NPC;

namespace Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators.Fairness;

/// <summary>
///     Starts the owner's hold of a corner, alone (see <see cref="KsNpcLoneSurvivorSystem"/>). Goes after the move to cover, so a
///         plan cut short before that starts nothing; with no cover to go to, it holds where it stands.
/// </summary>
public sealed partial class StartLoneHoldOperator : KsInstantOperator
{
    [Dependency] private KsNpcLoneSurvivorSystem _ksNpcLoneSurvivorSystem = default!;

    protected override void OnStartup(EntityUid ownerUid, NPCBlackboard blackboard)
    {
        _ksNpcLoneSurvivorSystem.StartLoneHold(ownerUid);
    }
}
