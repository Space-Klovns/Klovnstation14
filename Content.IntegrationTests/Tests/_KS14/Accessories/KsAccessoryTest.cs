#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Accessories;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Strip.Components;
using Content.Shared.Verbs;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Accessories;

/// <summary>
///     <see cref="KsSharedAccessorySystem"/>: attaching to, detaching from and losing accessories with a jumpsuit.
/// </summary>
[TestFixture]
[TestOf(typeof(KsSharedAccessorySystem))]
public sealed class KsAccessoryTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private const string Slot = "jumpsuit";
    private static readonly EntProtoId GreyJumpsuit = "ClothingUniformJumpsuitColorGrey";

    private readonly EntProtoId _mob = "KsAccessoryTestMob";
    private readonly EntProtoId _uniform = "KsAccessoryTestUniform";
    private readonly EntProtoId _armband = "KsAccessoryTestArmband";
    private readonly EntProtoId _pin = "KsAccessoryTestPin";
    private readonly EntProtoId _medal = "KsAccessoryTestMedal";
    private readonly EntProtoId _junk = "KsAccessoryTestJunk";

    [TestPrototypes]
    private const string Prototypes = @"
- type: ksAccessoryCategory
  id: KsTestPin
  name: ks-accessory-category-armband

- type: ksAccessoryCategory
  id: KsTestMedal
  name: ks-accessory-category-armband

- type: entity
  id: KsAccessoryTestMob
  components:
  - type: Hands
  - type: ComplexInteraction
  - type: DoAfter
  - type: Strippable
  - type: Inventory
    templateId: human
  - type: ContainerContainer
  - type: Physics
    bodyType: KinematicController

- type: entity
  id: KsAccessoryTestUniform
  components:
  - type: Item
  - type: Clothing
    slots: [innerclothing]
  - type: KsAccessoryHolder
    slots:
      Armband: 1
      KsTestPin: 2
    maxAccessories: 2
  - type: ContainerContainer
    containers:
      ks_accessories: !type:Container

- type: entity
  id: KsAccessoryTestArmband
  components:
  - type: Item
  - type: KsAccessory
    category: Armband

- type: entity
  id: KsAccessoryTestPin
  components:
  - type: Item
  - type: KsAccessory
    category: KsTestPin

- type: entity
  id: KsAccessoryTestMedal
  components:
  - type: Item
  - type: KsAccessory
    category: KsTestMedal

- type: entity
  id: KsAccessoryTestJunk
  components:
  - type: Item
";

    private async Task<(EntityUid Mob, EntityUid Uniform, MapCoordinates Coordinates)> Setup()
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid mob = default, uniform = default;
        var coordinates = new MapCoordinates(0.5f, 0.5f, testMap.MapId);
        await Server.WaitPost(() =>
        {
            mob = SEntMan.SpawnEntity(_mob, coordinates);
            var hands = SEntMan.System<SharedHandsSystem>();
            hands.AddHand(mob, "right", HandLocation.Right);
            hands.AddHand(mob, "left", HandLocation.Left);
            uniform = SEntMan.SpawnEntity(_uniform, coordinates);
            Assert.That(SEntMan.System<InventorySystem>().TryEquip(mob, uniform, Slot, silent: true, force: true));
        });
        return (mob, uniform, coordinates);
    }

    private EntityUid Spawn(EntProtoId id, MapCoordinates coordinates)
    {
        return SEntMan.SpawnEntity(id, coordinates);
    }

    private bool Use(EntityUid user, EntityUid used, EntityUid target)
    {
        var hands = SEntMan.System<SharedHandsSystem>();
        hands.TryPickupAnyHand(user, used);
        return SEntMan.System<SharedInteractionSystem>().InteractUsing(user, used, target, new EntityCoordinates(target, default), checkCanInteract: false);
    }

    private IReadOnlyList<EntityUid> Attached(EntityUid uniform) =>
        SEntMan.System<KsSharedAccessorySystem>().GetAccessories(uniform).ToList();

    [Test]
    public async Task AttachThroughInteractUsing()
    {
        var (mob, uniform, coordinates) = await Setup();
        await Server.WaitAssertion(() =>
        {
            var armband = Spawn(_armband, coordinates);
            Use(mob, armband, uniform);
            Assert.That(Attached(uniform), Is.EquivalentTo(new[] { armband }), "attached");
            Assert.That(SEntMan.System<SharedHandsSystem>().GetActiveItem(mob), Is.Null, "hand empty");
            Assert.That(SEntMan.System<InventorySystem>().TryGetSlotEntity(mob, "neck", out _), Is.False, "neck untouched");
        });
    }

    [Test]
    public async Task LimitsAreEnforced()
    {
        var (mob, uniform, coordinates) = await Setup();
        await Server.WaitAssertion(() =>
        {
            var armband = Spawn(_armband, coordinates);
            var secondArmband = Spawn(_armband, coordinates);
            var pin = Spawn(_pin, coordinates);
            var secondPin = Spawn(_pin, coordinates);
            var medal = Spawn(_medal, coordinates);
            var system = SEntMan.System<KsSharedAccessorySystem>();

            Assert.That(system.TryAttach(mob, uniform, armband), "first armband");
            Assert.That(system.TryAttach(mob, uniform, secondArmband), Is.False, "category full");
            Assert.That(system.TryAttach(mob, uniform, medal), Is.False, "category the holder has no slot for");
            Assert.That(system.TryAttach(mob, uniform, pin), "pin, second accessory");
            Assert.That(system.TryAttach(mob, uniform, secondPin), Is.False, "max accessories");
            Assert.That(Attached(uniform), Is.EquivalentTo(new[] { armband, pin }));
        });
    }

    [Test]
    public async Task DetachVerbReturnsToHandsOrFloor()
    {
        var (mob, uniform, coordinates) = await Setup();
        await Server.WaitAssertion(() =>
        {
            var system = SEntMan.System<KsSharedAccessorySystem>();
            var hands = SEntMan.System<SharedHandsSystem>();
            var armband = Spawn(_armband, coordinates);
            var pin = Spawn(_pin, coordinates);
            Assert.That(system.TryAttach(mob, uniform, armband));
            Assert.That(system.TryAttach(mob, uniform, pin));

            RunDetachVerb(mob, uniform, armband);
            Assert.That(hands.GetActiveItem(mob), Is.EqualTo(armband), "in hand");
            Assert.That(Attached(uniform), Is.EquivalentTo(new[] { pin }));

            // Fill the other hand: the pin has nowhere to go but the floor.
            hands.TryPickupAnyHand(mob, Spawn(_junk, coordinates));
            RunDetachVerb(mob, uniform, pin);
            Assert.That(Attached(uniform), Is.Empty);
            Assert.That(hands.IsHolding(mob, pin), Is.False, "full hands");
            Assert.That(SEntMan.System<SharedContainerSystem>().IsEntityInContainer(pin), Is.False, "dropped");
        });
    }

    private void RunDetachVerb(EntityUid user, EntityUid uniform, EntityUid accessory)
    {
        var verbs = SEntMan.System<SharedVerbSystem>().GetLocalVerbs(uniform, user, typeof(Verb), force: true);
        var verb = verbs.FirstOrDefault(v => v.Text.Contains(SEntMan.GetComponent<MetaDataComponent>(accessory).EntityName)
                                             || v.Priority == 1);
        Assert.That(verb, Is.Not.Null, "detach verb present");
        verb!.Act!();
    }

    private EntityUid SpawnStripper(MapCoordinates coordinates)
    {
        var stripper = SEntMan.SpawnEntity(_mob, coordinates);
        SEntMan.System<SharedHandsSystem>().AddHand(stripper, "right", HandLocation.Right);
        return stripper;
    }

    private void RunStripVerb(EntityUid stripper, EntityUid uniform, EntityUid accessory)
    {
        var name = SEntMan.GetComponent<MetaDataComponent>(accessory).EntityName;
        var verbs = SEntMan.System<SharedVerbSystem>().GetLocalVerbs(uniform, stripper, typeof(EquipmentVerb), force: true);
        var verb = verbs.FirstOrDefault(v => v.Text.Contains(name));
        Assert.That(verb, Is.Not.Null, "equipment verb present");
        verb!.Act!();
    }

    [Test]
    public async Task StrippingAccessoryOffAnotherPersonWaitsForDoAfter()
    {
        var (mob, uniform, coordinates) = await Setup();
        EntityUid stripper = default, armband = default;
        await Server.WaitPost(() =>
        {
            stripper = SpawnStripper(coordinates);
            armband = Spawn(_armband, coordinates);
            Assert.That(SEntMan.System<KsSharedAccessorySystem>().TryAttach(mob, uniform, armband));
            RunStripVerb(stripper, uniform, armband);
            Assert.That(Attached(uniform), Is.EquivalentTo(new[] { armband }), "not instant");
        });
        await Pair.RunSeconds(10);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Attached(uniform), Is.Empty, "detached");
            Assert.That(SEntMan.System<SharedHandsSystem>().GetActiveItem(stripper), Is.EqualTo(armband), "in the stripper's hand");
        });
    }

    [Test]
    public async Task AttachingAccessoryOnAnotherPersonWaitsForDoAfter()
    {
        var (_, uniform, coordinates) = await Setup();
        EntityUid stripper = default, armband = default;
        await Server.WaitPost(() =>
        {
            stripper = SpawnStripper(coordinates);
            armband = Spawn(_armband, coordinates);
            SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(stripper, armband);
            RunStripVerb(stripper, uniform, armband);
            Assert.That(Attached(uniform), Is.Empty, "not instant");
        });
        await Pair.RunSeconds(10);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Attached(uniform), Is.EquivalentTo(new[] { armband }), "attached");
        });
    }

    [Test]
    public async Task StripWindowMessageDetachesAndAttaches()
    {
        var (mob, uniform, coordinates) = await Setup();
        EntityUid stripper = default, armband = default, pin = default;
        await Server.WaitPost(() =>
        {
            stripper = SpawnStripper(coordinates);
            armband = Spawn(_armband, coordinates);
            pin = Spawn(_pin, coordinates);
            Assert.That(SEntMan.System<KsSharedAccessorySystem>().TryAttach(mob, uniform, armband));
            SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(stripper, pin);
            SendStripMessage(mob, stripper, armband, attach: false);
            SendStripMessage(mob, stripper, pin, attach: true);
        });
        await Pair.RunSeconds(10);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Attached(uniform), Is.EquivalentTo(new[] { pin }), "armband off, pin on");
        });
    }

    private void SendStripMessage(EntityUid target, EntityUid actor, EntityUid accessory, bool attach)
    {
        var message = new KsStripAccessoryButtonPressed(SEntMan.GetNetEntity(accessory), attach) { Actor = actor };
        SEntMan.EventBus.RaiseLocalEvent(target, (object) message, broadcast: false);
    }

    [Test]
    public async Task AccessoriesTravelWithTheUniform()
    {
        var (mob, uniform, coordinates) = await Setup();
        await Server.WaitAssertion(() =>
        {
            var inventory = SEntMan.System<InventorySystem>();
            var armband = Spawn(_armband, coordinates);
            Assert.That(SEntMan.System<KsSharedAccessorySystem>().TryAttach(mob, uniform, armband));

            Assert.That(inventory.TryUnequip(mob, Slot, force: true));
            Assert.That(Attached(uniform), Is.EquivalentTo(new[] { armband }), "stays in the unequipped uniform");

            var otherMob = SEntMan.SpawnEntity(_mob, coordinates);
            Assert.That(inventory.TryEquip(otherMob, uniform, Slot, silent: true, force: true));
            Assert.That(Attached(uniform), Is.EquivalentTo(new[] { armband }), "still there on the next wearer");
        });
    }

    [Test]
    public async Task DeletingTheUniformDropsAccessories()
    {
        var (mob, uniform, coordinates) = await Setup();
        EntityUid armband = default;
        await Server.WaitAssertion(() =>
        {
            armband = Spawn(_armband, coordinates);
            Assert.That(SEntMan.System<KsSharedAccessorySystem>().TryAttach(mob, uniform, armband));
            SEntMan.DeleteEntity(uniform);
        });
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(armband), "survives");
            Assert.That(SEntMan.System<SharedContainerSystem>().IsEntityInContainer(armband), Is.False, "on the floor");
        });
    }

    [Test]
    public async Task UniformPrototypeGetsHolderFromPartial()
    {
        // The base is abstract, so look at a jumpsuit that inherits from it.
        var proto = Server.ProtoMan.Index(GreyJumpsuit);
        Assert.That(proto.Components.ContainsKey("KsAccessoryHolder"), "holder added");
        Assert.That(proto.Components.ContainsKey("Butcherable"), "upstream data kept");
        await Task.CompletedTask;
    }
}
