using Content.Server._KS14.NPC.Fairness;
using Content.Server.NPC;

namespace Content.Server._KS14.NPC.HTN.Preconditions.Fairness;

/// <summary>
///     Met while the owner is a solo NPC due to do <see cref="Action"/>: see <see cref="KsNpcSoloSystem.IsDue"/>.
/// </summary>
public sealed partial class SoloDuePrecondition : KsInvertiblePrecondition
{
    [Dependency] private KsNpcSoloSystem _ksNpcSoloSystem = default!;

    [DataField(required: true)]
    public KsNpcSoloAction Action;

    protected override bool IsMetRaw(NPCBlackboard blackboard)
    {
        return _ksNpcSoloSystem.IsDue(blackboard.GetOwner(), Action);
    }
}
