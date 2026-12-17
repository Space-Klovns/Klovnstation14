using Content.Server._KS14.NPC.Fairness;
using Content.Server.NPC;

namespace Content.Server._KS14.NPC.HTN.Preconditions.Fairness;

/// <summary>
///     Met while the owner is alone in its fight: a lone survivor, or a solo NPC with no company near (see
///         <see cref="KsNpcLoneSurvivorSystem.IsAloneInFight"/>). Never met for an NPC with neither
///         <see cref="KsNpcSurviveSettings.AloneRange"/> nor <see cref="KsNpcFairnessComponent.Solo"/> settings, nor for one
///         that was always on its own without solo settings, so <c>invert: true</c> gates something "not when alone" and
///         leaves every other NPC as it was.
/// </summary>
public sealed partial class AloneInFightPrecondition : KsInvertiblePrecondition
{
    [Dependency] private KsNpcLoneSurvivorSystem _ksNpcLoneSurvivorSystem = default!;

    protected override bool IsMetRaw(NPCBlackboard blackboard)
    {
        return _ksNpcLoneSurvivorSystem.IsAloneInFight(blackboard.GetOwner());
    }
}
