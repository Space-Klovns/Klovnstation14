using Content.Server._KS14.NPC.Fairness;
using Content.Server.NPC;

namespace Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators.Fairness;

/// <summary>
///     First task of a solo NPC's search for cover (<see cref="KsNpcSoloSystem.RecordAttempt"/>): records that it looked when
///         the plan starts, found or not. The search after it is optional, so a search that finds no spot still plans and runs
///         this, and is not repeated on every replan; a plan that loses to the running one records nothing.
/// </summary>
public sealed partial class RecordSoloAttemptOperator : KsInstantOperator
{
    [Dependency] private KsNpcSoloSystem _ksNpcSoloSystem = default!;

    [DataField(required: true)]
    public KsNpcSoloAction Action;

    protected override void OnStartup(EntityUid ownerUid, NPCBlackboard blackboard)
    {
        _ksNpcSoloSystem.RecordAttempt(ownerUid, Action);
    }
}
