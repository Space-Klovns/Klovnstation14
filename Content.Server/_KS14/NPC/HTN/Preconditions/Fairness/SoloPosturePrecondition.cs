using Content.Server._KS14.NPC.Fairness;
using Content.Server.NPC;

namespace Content.Server._KS14.NPC.HTN.Preconditions.Fairness;

/// <summary>
///     Met while the owner is a solo NPC with company nowhere near (<see cref="KsNpcSoloSystem.IsSolo"/>): it holds a
///         spot with a line of fire rather than closing in. Never met for an NPC without
///         <see cref="KsNpcFairnessComponent.Solo"/>.
/// </summary>
public sealed partial class SoloPosturePrecondition : KsInvertiblePrecondition
{
    [Dependency] private KsNpcSoloSystem _ksNpcSoloSystem = default!;

    protected override bool IsMetRaw(NPCBlackboard blackboard)
    {
        return _ksNpcSoloSystem.IsSolo(blackboard.GetOwner());
    }
}
