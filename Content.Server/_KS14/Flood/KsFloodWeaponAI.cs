using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.Preconditions;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Server.NPC.Queries.Considerations;
using Robust.Shared.Random;

namespace Content.Server._KS14.Flood;

public sealed partial class KsFloodWeaponCon : UtilityConsideration
{
    [Dependency] private KsFloodSystem _flood = default!;

    public override float GetScore(NPCBlackboard blackboard, EntityUid ownerUid, EntityUid targetUid)
        => _flood.WeaponUpgradeScore(ownerUid, targetUid);
}

public sealed partial class KsFloodWeaponPrecondition : HTNPrecondition
{
    [Dependency] private KsFloodSystem _flood = default!;
    [DataField] public int Minimum;
    [DataField] public bool Invert;

    public override bool IsMet(NPCBlackboard blackboard)
        => (_flood.HeldWeaponRank(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)) >= Minimum) != Invert;
}

public sealed partial class KsFloodPickupOperator : HTNOperator
{
    [Dependency] private IEntityManager _entities = default!;
    [Dependency] private KsFloodSystem _flood = default!;

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
        => blackboard.TryGetValue<EntityUid>("FloodWeapon", out var weapon, _entities) &&
           _flood.TryPickupUpgrade(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner), weapon)
            ? HTNOperatorStatus.Finished
            : HTNOperatorStatus.Failed;
}

public sealed partial class KsFloodIdleWindowPrecondition : HTNPrecondition
{
    [Dependency] private IRobustRandom _random = default!;

    public override bool IsMet(NPCBlackboard blackboard) => _random.Prob(0.25f);
}

public sealed partial class KsFloodWindowCon : UtilityConsideration
{
    [Dependency] private KsFloodSystem _flood = default!;

    public override float GetScore(NPCBlackboard blackboard, EntityUid ownerUid, EntityUid targetUid)
        => _flood.IsIdleWindow(targetUid) ? 1f : 0f;
}
