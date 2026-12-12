using Content.Shared._KS14.Extraction.Deployment;
using Content.Shared._KS14.Extraction.Scoring;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Containers.ItemSlots;
using Robust.Shared.Containers;

namespace Content.Shared._KS14.Extraction.Exits;

/// <summary>
///     A crate pad turns away everyone until a manifest crate stamped in the raid it serves sits in its cradle, on both
///         sides: the slot, the loot stamp and the pad's raid are networked, so the client predicts the refusal. Shows
///         the cradle loaded or empty. The server alone hands the crate over, scores it, and sets the pad's raid when
///         it opens, in its own system.
/// </summary>
public abstract partial class SharedKsExtractionCratePadSystem : EntitySystem
{
    [Dependency] protected ItemSlotsSystem _itemSlotsSystem = default!;
    [Dependency] private SharedKsRaidLootSystem _lootSystem = default!;
    [Dependency] private SharedAppearanceSystem _appearanceSystem = default!;

    [SubscribeLocalEvent]
    private void OnCanExtract(Entity<KsExtractionCratePadComponent> entity, ref KsCanExtractEvent args)
    {
        if (_itemSlotsSystem.GetItemOrNull(entity.Owner, entity.Comp.SlotId) is not { } crateUid)
        {
            args.Refuse(KsPopupMessage.Create(entity.Comp.EmptyMessage), entity.Comp.RefuseSound);
            return;
        }

        if (_lootSystem.GetLoot(crateUid) <= 0)
        {
            args.Refuse(KsPopupMessage.Create(entity.Comp.UnstampedMessage), entity.Comp.RefuseSound);
            return;
        }

        if (entity.Comp.RaidIndex is { } raidIndex && _lootSystem.GetRaidIndex(crateUid) != raidIndex)
            args.Refuse(KsPopupMessage.Create(entity.Comp.StaleMessage), entity.Comp.RefuseSound);
    }

    /// <summary>
    ///     Sets the raid the pad serves; a crate stamped in another is turned away from then on.
    /// </summary>
    public void SetRaidIndex(Entity<KsExtractionCratePadComponent> entity, int? raidIndex)
    {
        if (entity.Comp.RaidIndex == raidIndex)
            return;

        entity.Comp.RaidIndex = raidIndex;
        Dirty(entity);
    }

    [SubscribeLocalEvent]
    private void OnInserted(Entity<KsExtractionCratePadComponent> entity, ref EntInsertedIntoContainerMessage args)
    {
        if (args.Container.ID == entity.Comp.SlotId)
            _appearanceSystem.SetData(entity.Owner, KsExtractionCratePadVisuals.Loaded, true);
    }

    [SubscribeLocalEvent]
    private void OnRemoved(Entity<KsExtractionCratePadComponent> entity, ref EntRemovedFromContainerMessage args)
    {
        if (args.Container.ID == entity.Comp.SlotId)
            _appearanceSystem.SetData(entity.Owner, KsExtractionCratePadVisuals.Loaded, false);
    }
}
