using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;
using Robust.Shared.Random;

namespace Content.Server._KS14.Flood.Npc.HTN;

/// <summary>
/// Rolls whether an idle form bothers with a window this time it plans.
/// </summary>
public sealed partial class KsFloodIdleWindowPrecondition : HTNPrecondition
{
    [Dependency] private IRobustRandom _random = default!;

    [DataField]
    public float Probability = 0.25f;

    public override bool IsMet(NPCBlackboard blackboard) => _random.Prob(Probability);
}
