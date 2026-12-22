using Content.Server.NPC;
using Content.Server.NPC.Queries.Considerations;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared.Tag;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Flood.Npc.HTN;

/// <summary>
/// Accepts anchored windows that are not Flood biomass, for idle forms to hit.
/// </summary>
public sealed partial class KsFloodWindowCon : UtilityConsideration
{
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private TagSystem _tagSystem = default!;

    /// <summary>
    /// Tag that makes an entity count as a window.
    /// </summary>
    [DataField]
    public ProtoId<TagPrototype> WindowTag = "Window";

    public override float GetScore(NPCBlackboard blackboard, EntityUid ownerUid, EntityUid targetUid)
        => _entityManager.TryGetComponent<MetaDataComponent>(targetUid, out var metaDataComponent) &&
           metaDataComponent.EntityLifeStage < EntityLifeStage.Terminating && !_entityManager.IsQueuedForDeletion(targetUid) &&
           _entityManager.GetComponent<TransformComponent>(targetUid).Anchored && _tagSystem.HasTag(targetUid, WindowTag) &&
           !_entityManager.HasComponent<KsFloodBiomassComponent>(targetUid)
            ? 1f
            : 0f;
}
