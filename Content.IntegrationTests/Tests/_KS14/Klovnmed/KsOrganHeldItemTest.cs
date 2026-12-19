#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Klovnmed;
using Content.Shared._KS14.Klovnmed.Dismemberment;
using Content.Shared._KS14.Klovnmed.ItemLimb;
using Content.Shared._KS14.Klovnmed.OrganHeldItem;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction.Components;
using Content.Shared.Inventory;
using Content.Shared.Inventory.VirtualItem;
using Content.Shared.Weapons.Melee;
using Content.Shared.Wieldable;
using Content.Shared.Wieldable.Components;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Klovnmed;

/// <summary>
///     A chainsaw attached in place of a right arm gives its body a right hand that attacks with it, wielded, and holds
///         nothing else; taken off, it is an ordinary chainsaw again, and the hand goes with it.
/// </summary>
[TestFixture]
[TestOf(typeof(KsOrganHeldItemSystem))]
public sealed class KsOrganHeldItemTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Dirty = true };

    private static readonly EntProtoId ChainsawHuman = "KsMobHumanChainsaw";
    private static readonly EntProtoId Chainsaw = "Chainsaw";
    private static readonly EntProtoId Gloves = "ClothingHandsGlovesColorBlack";
    private const string Hand = "right";

    [Test]
    public async Task ChainsawArmAttacksAsAWieldedChainsaw()
    {
        var map = await Pair.CreateTestMap();
        var hands = Server.System<SharedHandsSystem>();
        var melee = Server.System<SharedMeleeWeaponSystem>();
        var bodyHierarchy = Server.System<BodyHierarchySystem>();
        var inventory = Server.System<InventorySystem>();

        await Server.WaitAssertion(() =>
        {
            var human = SEntMan.SpawnEntity(ChainsawHuman, map.GridCoords);
            Assert.That(bodyHierarchy.TryGetOrgan(human, "ArmRight", out var arm), Is.True);
            var chainsaw = arm!.Value.Owner;
            Assert.That(SEntMan.GetComponent<MetaDataComponent>(chainsaw).EntityPrototype?.ID, Is.EqualTo(Chainsaw.Id));

            // The hand holds only what stands for the chainsaw.
            Assert.That(hands.TryGetHeldItem(human, Hand, out var held), Is.True, "the chainsaw arm should give a right hand");
            Assert.Multiple(() =>
            {
                Assert.That(SEntMan.GetComponent<VirtualItemComponent>(held!.Value).BlockingEntity, Is.EqualTo(chainsaw));
                Assert.That(SEntMan.HasComponent<UnremoveableComponent>(held.Value), Is.True);
            });
            var other = SEntMan.SpawnEntity("Crowbar", map.GridCoords);
            Assert.That(hands.TryPickup(human, other, Hand, checkActionBlocker: false), Is.False, "the chainsaw hand should hold nothing else");

            // No hand to wear gloves on.
            var gloves = SEntMan.SpawnEntity(Gloves, map.GridCoords);
            Assert.That(inventory.TryEquip(human, gloves, "gloves", silent: true), Is.False, "gloves shouldn't go on a chainsaw arm");

            // The right hand attacks with it, as hard as with a chainsaw wielded in two.
            Assert.That(hands.SetActiveHand(human, Hand), Is.True);
            Assert.That(melee.TryGetWeapon(human, out var weapon, out _), Is.True);
            Assert.That(weapon, Is.EqualTo(chainsaw));
            Assert.That(SEntMan.GetComponent<WieldableComponent>(chainsaw).Wielded, Is.True);

            var wielded = SEntMan.SpawnEntity(Chainsaw, map.GridCoords);
            Server.System<SharedWieldableSystem>().KsSetWieldedUnsafe((wielded, SEntMan.GetComponent<WieldableComponent>(wielded)), true);
            Assert.That(melee.GetDamage(chainsaw, human).GetTotal(), Is.EqualTo(melee.GetDamage(wielded, human).GetTotal()));

            // The left hand doesn't.
            Assert.That(hands.SetActiveHand(human, "left"), Is.True);
            Assert.That(melee.TryGetWeapon(human, out weapon, out _) && weapon == chainsaw, Is.False);

            // Taken off, it is a chainsaw lying about, and the hand is gone.
            Server.System<DismembermentSystem>().DismemberPart(human, chainsaw);
            Assert.Multiple(() =>
            {
                Assert.That(hands.TryGetHand(human, Hand, out _), Is.False, "the right hand should go with the chainsaw");
                Assert.That(SEntMan.GetComponent<WieldableComponent>(chainsaw).Wielded, Is.False);
                Assert.That(Server.System<SharedContainerSystem>().IsEntityInContainer(chainsaw), Is.False);
            });
            Assert.That(inventory.TryEquip(human, gloves, "gloves", silent: true), Is.True, "gloves should go on once the chainsaw is off");

            // Put back, it is the right hand's weapon again, and the gloves come off.
            Assert.That(Server.System<KsSharedItemLimbSystem>().TryMakeLimb(chainsaw, human, "ArmRight"), Is.True);
            var bodyContainer = Server.System<SharedContainerSystem>().GetContainer(human, BodyHierarchySystem.ConstContainerId);
            Assert.That(Server.System<SharedContainerSystem>().Insert(chainsaw, bodyContainer), Is.True);
            Assert.That(inventory.TryGetSlotEntity(human, "gloves", out _), Is.False, "attaching the chainsaw should take the gloves off");
            Assert.That(hands.SetActiveHand(human, Hand), Is.True);
            Assert.That(melee.TryGetWeapon(human, out weapon, out _), Is.True);
            Assert.That(weapon, Is.EqualTo(chainsaw));
        });
    }
}
