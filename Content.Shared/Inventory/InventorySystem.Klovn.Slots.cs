using System.Diagnostics.CodeAnalysis;

namespace Content.Shared.Inventory;

public partial class InventorySystem
{
    /// <summary>
    ///     The first thing worn in any of <paramref name="slots"/>, in their order, as the suit in the way of surgery.
    /// </summary>
    public bool KsTryGetFirstInSlots(EntityUid uid, IEnumerable<string> slots, [NotNullWhen(true)] out EntityUid? itemUid)
    {
        foreach (var slot in slots)
        {
            if (TryGetSlotEntity(uid, slot, out itemUid))
                return true;
        }

        itemUid = null;
        return false;
    }
}
