using Content.Shared._KS14.Extraction.Deployment;
using Content.Shared._KS14.Extraction.Scoring;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Containers.ItemSlots;
using Robust.Shared.Containers;

namespace Content.Shared._KS14.Extraction.Exits;

/// <summary>
///     A crate pad turns away everyone until a manifest crate stamped in the raid it serves, and not delivered yet, sits
///         in its cradle, on both sides: the slot, the loot stamp, the crate's delivery and the pad's raid are
///         networked, so the client predicts the refusal. Shows the cradle loaded or empty. The server alone hands the
///         crate over, scores and marks it, and sets the pad's raid, in its own system.
/// </summary>
public abstract partial class KsSharedExtractionCratePadSystem : EntitySystem
{
    [Dependency] protected ItemSlotsSystem _itemSlotsSystem = default!;
    [Dependency] private KsSharedRaidLootSystem _lootSystem = default!;
    [Dependency] private SharedAppearanceSystem _appearanceSystem = default!;
    [Dependency] private SharedPointLightSystem _pointLightSystem = default!;
    [Dependency] private EntityQuery<KsRaidManifestCrateComponent> _crateQuery = default!;

    [SubscribeLocalEvent]
    private void OnCanExtract(Entity<KsExtractionCratePadComponent> entity, ref KsCanExtractEvent args)
    {
        if (_itemSlotsSystem.GetItemOrNull(entity.Owner, entity.Comp.SlotId) is not { } crateUid)
        {
            args.Refuse(KsPopupMessage.Create(entity.Comp.EmptyMessage), entity.Comp.RefuseSound, KsExtractRefusalRank.Cargo);
            return;
        }

        if (_lootSystem.GetLoot(crateUid) <= 0)
        {
            args.Refuse(KsPopupMessage.Create(entity.Comp.UnstampedMessage), entity.Comp.RefuseSound, KsExtractRefusalRank.Cargo);
            return;
        }

        if (entity.Comp.RaidStamp is { } raidStamp && _lootSystem.GetRaidStamp(crateUid) != raidStamp)
        {
            args.Refuse(KsPopupMessage.Create(entity.Comp.StaleMessage), entity.Comp.RefuseSound, KsExtractRefusalRank.Cargo);
            return;
        }

        if (_crateQuery.TryComp(crateUid, out var crateComponent) && crateComponent.Delivered)
            args.Refuse(KsPopupMessage.Create(entity.Comp.SpentMessage), entity.Comp.RefuseSound, KsExtractRefusalRank.Cargo);
    }

    /// <summary>
    ///     Sets the stamp of the raid the pad serves; a crate stamped in another is turned away from then on.
    /// </summary>
    public void SetRaidStamp(Entity<KsExtractionCratePadComponent> entity, int? raidStamp)
    {
        if (entity.Comp.RaidStamp == raidStamp)
            return;

        entity.Comp.RaidStamp = raidStamp;
        Dirty(entity);
    }

    /// <summary>
    ///     Marks the crate brought out: no pad takes it again.
    /// </summary>
    public void SetDelivered(Entity<KsRaidManifestCrateComponent> crate)
    {
        if (crate.Comp.Delivered)
            return;

        crate.Comp.Delivered = true;
        Dirty(crate);
    }

    [SubscribeLocalEvent]
    private void OnInserted(Entity<KsExtractionCratePadComponent> entity, ref EntInsertedIntoContainerMessage args)
    {
        if (args.Container.ID == entity.Comp.SlotId)
            SetLoaded(entity.Owner, true);
    }

    [SubscribeLocalEvent]
    private void OnRemoved(Entity<KsExtractionCratePadComponent> entity, ref EntRemovedFromContainerMessage args)
    {
        if (args.Container.ID == entity.Comp.SlotId)
            SetLoaded(entity.Owner, false);
    }

    /// <summary>
    ///     The pad's look follows its cradle: its sprite through the appearance, its light on while loaded.
    /// </summary>
    private void SetLoaded(EntityUid padUid, bool loaded)
    {
        _appearanceSystem.SetData(padUid, KsExtractionCratePadVisuals.Loaded, loaded);
        _pointLightSystem.SetEnabled(padUid, loaded);
    }
}
