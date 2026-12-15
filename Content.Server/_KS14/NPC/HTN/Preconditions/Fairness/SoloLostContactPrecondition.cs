using Content.Server._KS14.NPC.Fairness;
using Content.Server.NPC;

namespace Content.Server._KS14.NPC.HTN.Preconditions.Fairness;

/// <summary>
///     Met while the owner is a solo NPC that lost sight of a hostile last seen farther than
///         <see cref="KsNpcSoloSettings.CheckRange"/> from it (<see cref="Far"/>), or no farther: see
///         <see cref="KsNpcSoloSystem.IsLostContactFar"/>. Inverted with <see cref="Far"/>, it is met for an NPC that is not solo,
///         so the stock search of an NPC in company is unchanged.
/// </summary>
public sealed partial class SoloLostContactPrecondition : KsInvertiblePrecondition
{
    [Dependency] private KsNpcSoloSystem _ksNpcSoloSystem = default!;

    [DataField]
    public bool Far = true;

    protected override bool IsMetRaw(NPCBlackboard blackboard)
    {
        return _ksNpcSoloSystem.IsLostContactFar(blackboard.GetOwner(), far: Far);
    }
}
