using Content.Shared.Containers.ItemSlots;
using Content.Shared.Labels.EntitySystems;

namespace Content.Shared._KS14.Labels;

/// <summary>
///     Handles <see cref="KsSlotLabelerSetLabelMessage"/>. Shared, so a predicted message relabels at once.
/// </summary>
public sealed partial class KsSlotLabelerSystem : EntitySystem
{
    [Dependency] private ItemSlotsSystem _itemSlotsSystem = default!;
    [Dependency] private LabelSystem _labelSystem = default!;

    [SubscribeLocalEvent]
    private void OnSetLabel(Entity<KsSlotLabelerComponent> entity, ref KsSlotLabelerSetLabelMessage args)
    {
        var label = string.IsNullOrWhiteSpace(args.Label) ? null : args.Label.Trim();
        if (label?.Length > entity.Comp.MaxLength)
            return;

        if (_itemSlotsSystem.GetItemOrNull(entity.Owner, entity.Comp.Slot) is not { } item)
            return;

        _labelSystem.Label(item, label);

        var ev = new KsSlotLabelChangedEvent(item);
        RaiseLocalEvent(entity.Owner, ref ev);
    }
}
