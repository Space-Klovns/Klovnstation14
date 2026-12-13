using Content.Server._KS14.NPC.Fairness;
using Content.Server.NPC;

namespace Content.Server._KS14.NPC.HTN.Preconditions.Fairness;

/// <summary>
///     Met while the owner, alone in its fight, should get to cover and hold a corner, and may: see
///         <see cref="KsNpcLoneSurvivorSystem.IsLoneRetreatDue"/>. Never met for an NPC without
///         <see cref="KsNpcSurviveSettings.AloneRange"/>.
/// </summary>
public sealed partial class LoneRetreatDuePrecondition : KsInvertiblePrecondition
{
    [Dependency] private KsNpcLoneSurvivorSystem _ksNpcLoneSurvivorSystem = default!;

    protected override bool IsMetRaw(NPCBlackboard blackboard)
    {
        return _ksNpcLoneSurvivorSystem.IsLoneRetreatDue(blackboard.GetOwner());
    }
}
