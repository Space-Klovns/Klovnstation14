using Content.Server.NPC;
using Content.Server.NPC.Queries.Queries;
using Content.Server._KS14.Flood.Npc.Weapons;

namespace Content.Server._KS14.Flood.Npc.Queries.Queries;

/// <summary>
/// Weapons lying about that are better than any the form holds. A query of its own, as what it holds and whether it is
/// in a fight are worked out once rather than per item.
/// </summary>
public sealed partial class KsFloodWeaponUpgradesQuery : UtilityQuery
{
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private KsFloodWeaponSystem _weaponSystem = default!;

    public override void AddEntities(NPCBlackboard blackboard, EntityUid ownerUid, HashSet<EntityUid> entities)
    {
        var range = blackboard.GetValueOrDefault<float>(blackboard.GetVisionRadiusKey(_entityManager), _entityManager);
        _weaponSystem.GetUpgrades(ownerUid, range, entities);
    }
}
