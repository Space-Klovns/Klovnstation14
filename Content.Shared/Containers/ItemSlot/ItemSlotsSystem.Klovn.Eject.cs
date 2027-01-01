using System.Diagnostics.CodeAnalysis;

namespace Content.Shared.Containers.ItemSlots;

public sealed partial class ItemSlotsSystem
{
    /// <summary>
    ///     Ejects an item that comes out by itself, as an emptied magazine does: nobody takes it, so nobody's being unable to
    ///         pick it up keeps it in.
    /// </summary>
    /// <param name="predictingUid">Whoever's client predicts this, and so plays the sound itself.</param>
    /// <returns>False if the id is not valid, the item slot is locked, or it has no item inserted.</returns>
    public bool KsTryEjectByItself(Entity<ItemSlotsComponent?> entity,
        string id,
        EntityUid? predictingUid,
        [NotNullWhen(true)] out EntityUid? itemUid)
    {
        itemUid = null;
        if (!Resolve(entity.Owner, ref entity.Comp) ||
            !entity.Comp.Slots.TryGetValue(id, out var slot) ||
            !CanEject(entity.Owner, user: null, slot))
            return false;

        itemUid = slot.Item;
        Eject(entity.Owner, slot, itemUid!.Value, user: null, ksPredictingUid: predictingUid);
        return true;
    }
}
