using Content.Shared._KS14.MysteryBox;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._KS14.MysteryBox;

/// <summary>
///     The server's part of the mystery box: rolls the prize from the box's pool and puts it in the claimer's hands. The
///         state machine is shared and predicted (<see cref="KsSharedMysteryBoxSystem"/>).
/// </summary>
public sealed partial class KsMysteryBoxSystem : KsSharedMysteryBoxSystem
{
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private SharedHandsSystem _handsSystem = default!;
    [Dependency] private ItemSlotsSystem _itemSlotsSystem = default!;

    protected override bool RollPrizes(Entity<KsMysteryBoxComponent> entity)
    {
        var pool = GetPool(entity);
        if (pool.Count == 0)
        {
            Log.Error($"Mystery box {ToPrettyString(entity)} has an empty prize pool.");
            return false;
        }

        var rolls = new List<EntProtoId>();
        foreach (var _ in GetRollTimes(entity.Comp.ChooseDuration))
            rolls.Add(_random.Pick(pool));

        entity.Comp.Rolls = rolls;
        return true;
    }

    protected override void GivePrize(Entity<KsMysteryBoxComponent> entity, EntityUid user)
    {
        var coordinates = Transform(entity.Owner).Coordinates;
        var prize = SpawnAtPosition(entity.Comp.Rolls[^1], coordinates);
        _handsSystem.PickupOrDrop(user, prize, dropNear: true);

        if (entity.Comp.GrantExtraMagazine
            && HasComp<ItemSlotsComponent>(prize)
            && _itemSlotsSystem.TryGetSlot(prize, SharedGunSystem.MagazineSlot, out var slot)
            && slot.StartingItem is { } magazine)
        {
            var spare = SpawnAtPosition(magazine, coordinates);
            _handsSystem.PickupOrDrop(user, spare, dropNear: true);
        }
    }
}
