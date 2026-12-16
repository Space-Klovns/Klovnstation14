#nullable enable
using Content.Shared.Inventory;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.ClownCar;

/// <summary>
///     Test-only clown attire pieces, so tests exercising the live car's attire requirement own their data instead of
///         depending on upstream clothing prototypes.
/// </summary>
internal static class KsClownCarTestAttire
{
    public static readonly EntProtoId Suit = "KsClownCarTestClownSuit";
    public static readonly EntProtoId Shoes = "KsClownCarTestClownShoes";
    public static readonly EntProtoId Mask = "KsClownCarTestClownMask";
    public static readonly EntProtoId WrongSuit = "KsClownCarTestClownSuitWrongTag";
    public static readonly EntProtoId WrongShoes = "KsClownCarTestClownShoesWrongTag";
    public static readonly EntProtoId WrongMask = "KsClownCarTestClownMaskWrongTag";

    private static readonly (EntProtoId Proto, string Slot)[] MismatchedPieces =
    {
        (WrongSuit, "jumpsuit"),
        (WrongShoes, "shoes"),
        (WrongMask, "mask"),
    };

    private static readonly (EntProtoId Proto, string Slot)[] Pieces =
    {
        (Suit, "jumpsuit"),
        (Shoes, "shoes"),
        (Mask, "mask"),
    };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: ClothingUniformBase
  id: KsClownCarTestClownSuit
  components:
  - type: Sprite
    sprite: Clothing/Uniforms/Jumpsuit/clown.rsi
  - type: Clothing
    slots: [innerclothing]
  - type: Tag
    tags:
    - ClownSuit

- type: entity
  parent: ClothingShoesBase
  id: KsClownCarTestClownShoes
  components:
  - type: Sprite
    sprite: Clothing/Shoes/Specific/clown.rsi
  - type: Clothing
    slots: [FEET]
  - type: Tag
    tags:
    - ClownShoes

- type: entity
  parent: ClothingMaskBase
  id: KsClownCarTestClownMask
  components:
  - type: Sprite
    sprite: Clothing/Mask/clown.rsi
  - type: Clothing
    slots: [mask]
  - type: Tag
    tags:
    - ClownMask

- type: entity
  parent: ClothingUniformBase
  id: KsClownCarTestClownSuitWrongTag
  components:
  - type: Sprite
    sprite: Clothing/Uniforms/Jumpsuit/clown.rsi
  - type: Clothing
    slots: [innerclothing]
  - type: Tag
    tags:
    - ClownShoes

- type: entity
  parent: ClothingShoesBase
  id: KsClownCarTestClownShoesWrongTag
  components:
  - type: Sprite
    sprite: Clothing/Shoes/Specific/clown.rsi
  - type: Clothing
    slots: [FEET]
  - type: Tag
    tags:
    - ClownMask

- type: entity
  parent: ClothingMaskBase
  id: KsClownCarTestClownMaskWrongTag
  components:
  - type: Sprite
    sprite: Clothing/Mask/clown.rsi
  - type: Clothing
    slots: [mask]
  - type: Tag
    tags:
    - ClownSuit
";

    /// <summary>
    ///     Equips <paramref name="mob"/> with three pieces whose clown tags are in the wrong slots.
    /// </summary>
    public static void EquipMismatched(IEntityManager entMan, EntityUid mob)
    {
        var inventory = entMan.System<InventorySystem>();
        var coordinates = entMan.GetComponent<TransformComponent>(mob).Coordinates;
        foreach (var (prototype, slot) in MismatchedPieces)
        {
            var item = entMan.SpawnEntity(prototype, coordinates);
            Assert.That(inventory.TryEquip(mob, item, slot, silent: true, force: true),
                $"mismatched test attire {prototype} equips in slot {slot}");
        }
    }

    /// <summary>
    ///     Equips <paramref name="mob"/> with <paramref name="required"/> tag-matching attire pieces in their slots.
    /// </summary>
    public static void Equip(IEntityManager entMan, EntityUid mob, int required)
    {
        if (required <= 0)
            return;

        Assert.That(required, Is.LessThanOrEqualTo(Pieces.Length), "test data has enough attire pieces");
        var inventory = entMan.System<InventorySystem>();
        var coordinates = entMan.GetComponent<TransformComponent>(mob).Coordinates;
        for (var index = 0; index < required; index++)
        {
            var (prototype, slot) = Pieces[index];
            var item = entMan.SpawnEntity(prototype, coordinates);
            Assert.That(inventory.TryEquip(mob, item, slot, silent: true, force: true),
                $"test attire {prototype} equips in slot {slot}");
        }
    }
}
