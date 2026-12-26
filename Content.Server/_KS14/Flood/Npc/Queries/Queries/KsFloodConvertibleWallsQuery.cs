using Content.Server.NPC;
using Content.Server.NPC.Queries.Queries;
using Content.Server._KS14.Flood.Npc.Abilities;

namespace Content.Server._KS14.Flood.Npc.Queries.Queries;

/// <summary>
/// The walls and windows that the constructor can convert now and has not given up on. A query of its own, as what those
/// are is listed on its <see cref="KsFloodWallConverterComponent"/>.
/// </summary>
public sealed partial class KsFloodConvertibleWallsQuery : UtilityQuery
{
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private KsFloodWallConversionSystem _wallConversionSystem = default!;

    public override void AddEntities(NPCBlackboard blackboard, EntityUid ownerUid, HashSet<EntityUid> entities)
    {
        var range = blackboard.GetValueOrDefault<float>(blackboard.GetVisionRadiusKey(_entityManager), _entityManager);
        _wallConversionSystem.GetWorthConverting(ownerUid, range, entities);
    }
}
