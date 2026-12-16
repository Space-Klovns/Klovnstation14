using Content.Shared.Inventory;
using Content.Shared.Tag;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.ClownCar;

public sealed partial class KsClownCarSystem
{
    private static readonly string[] ClownAttireSlots = ["jumpsuit", "shoes", "mask"];
    private static readonly ProtoId<TagPrototype> ClownSuitTag = "ClownSuit";
    private static readonly ProtoId<TagPrototype> ClownShoesTag = "ClownShoes";
    private static readonly ProtoId<TagPrototype> ClownMaskTag = "ClownMask";
    private static readonly ProtoId<TagPrototype>[] ClownAttireTags = [ClownSuitTag, ClownShoesTag, ClownMaskTag];

    [Dependency] private InventorySystem _inventorySystem = default!;
    [Dependency] private TagSystem _tagSystem = default!;

    /// <summary>
    ///     Whether <paramref name="mob"/> is wearing enough clown attire to drive <paramref name="car"/>.
    /// </summary>
    public bool HasClownAttire(Entity<KsClownCarComponent> car, EntityUid mob)
    {
        var count = 0;
        foreach (var slot in ClownAttireSlots)
        {
            if (!_inventorySystem.TryGetSlotEntity(mob, slot, out var item))
                continue;

            foreach (var tag in ClownAttireTags)
            {
                if (!_tagSystem.HasTag(item.Value, tag))
                    continue;

                count++;
                break;
            }
        }

        return count >= car.Comp.RequiredClownAttire;
    }

    /// <summary>
    ///     Whether a self-entrant would become the driver of a driverless car without enough clown attire.
    /// </summary>
    private bool NeedsClownAttire(Entity<KsClownCarComponent> car, EntityUid entrant)
    {
        return car.Comp.Driver == null && !HasClownAttire(car, entrant);
    }
}
