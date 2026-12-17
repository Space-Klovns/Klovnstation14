using Content.Shared.Construction;
using Content.Shared.Examine;
using Content.Shared.Inventory;

namespace Content.Server._KS14.Construction.Conditions;

/// <summary>
///     Nothing is worn in any of <see cref="Slots"/>, as no suit over a patient being cut open, or no gloves on a hand
///         being taken off.
/// </summary>
[DataDefinition]
public sealed partial class KsSlotsEmpty : IGraphCondition
{
    [DataField(required: true)]
    public List<string> Slots = new();

    /// <summary>
    ///     Said of the first thing in the way when examined; takes <c>target</c> and <c>item</c>.
    /// </summary>
    [DataField]
    public LocId Message = "ks-construction-condition-slot-empty";

    public bool Condition(EntityUid uid, IEntityManager entityManager)
    {
        return GetBlocking(uid, entityManager) == null;
    }

    public bool DoExamine(ExaminedEvent args)
    {
        if (GetBlocking(args.Examined, IoCManager.Resolve<IEntityManager>()) is not { } itemUid)
            return false;

        args.PushMarkup(Loc.GetString(Message, ("target", args.Examined), ("item", itemUid)));
        return true;
    }

    /// <summary>
    ///     The first thing worn in one of <see cref="Slots"/>, if any.
    /// </summary>
    private EntityUid? GetBlocking(EntityUid uid, IEntityManager entityManager)
    {
        var inventorySystem = entityManager.System<InventorySystem>();
        foreach (var slot in Slots)
        {
            if (inventorySystem.TryGetSlotEntity(uid, slot, out var itemUid))
                return itemUid;
        }

        return null;
    }

    public IEnumerable<ConstructionGuideEntry> GenerateGuideEntry()
    {
        yield break;
    }
}
