#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Accessories;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Nutrition.Components;
using Content.Shared.Prototypes;
using Content.Shared.Strip.Components;
using Content.Shared.Verbs;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Accessories;

/// <summary>
///     <see cref="KsAccessorySystem"/>: attaching to, detaching from and losing accessories with a jumpsuit.
/// </summary>
[TestFixture]
[TestOf(typeof(KsAccessorySystem))]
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
    stripDelay: 3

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
        SEntMan.System<KsAccessorySystem>().GetAccessories(uniform).ToList();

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
            var system = SEntMan.System<KsAccessorySystem>();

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
            var system = SEntMan.System<KsAccessorySystem>();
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

    private string VerbText(string id, EntityUid accessory)
    {
        var name = SEntMan.System<KsAccessorySystem>().GetAccessoryName(accessory);
        return Server.ResolveDependency<ILocalizationManager>().GetString(id, ("accessory", name));
    }

    private void RunDetachVerb(EntityUid user, EntityUid uniform, EntityUid accessory)
    {
        var expected = VerbText("ks-accessory-detach-verb", accessory);
        var verbs = SEntMan.System<SharedVerbSystem>().GetLocalVerbs(uniform, user, typeof(Verb), force: true);
        var verb = verbs.FirstOrDefault(v => v.Text == expected);
        Assert.That(verb, Is.Not.Null, "detach verb present");
        verb!.Act!();
    }

    private EntityUid SpawnStripper(MapCoordinates coordinates)
    {
        var stripper = SEntMan.SpawnEntity(_mob, coordinates);
        SEntMan.System<SharedHandsSystem>().AddHand(stripper, "right", HandLocation.Right);
        return stripper;
    }

    private void RunStripVerb(EntityUid stripper, EntityUid uniform, EntityUid accessory, string verbId)
    {
        var expected = VerbText(verbId, accessory);
        var verbs = SEntMan.System<SharedVerbSystem>().GetLocalVerbs(uniform, stripper, typeof(EquipmentVerb), force: true);
        var verb = verbs.FirstOrDefault(v => v.Text == expected);
        Assert.That(verb, Is.Not.Null, "equipment verb present");
        verb!.Act!();
    }

    private int TicksFor(TimeSpan duration) => (int) Math.Ceiling(duration.TotalSeconds * Server.Timing.TickRate);

    private TimeSpan StripDelayOf(EntityUid accessory) => SEntMan.GetComponent<KsAccessoryComponent>(accessory).StripDelay;

    /// <summary>
    ///     Waits for something that should take <paramref name="delay"/>: it must not have happened a little before
    ///     that, and must have happened within a generous multiple of it.
    /// </summary>
    private async Task AssertHappensAfter(TimeSpan delay, Func<bool> happened, string what)
    {
        await Pair.RunTicksSync(Math.Max(1, TicksFor(delay) - 3));
        var early = false;
        await Server.WaitPost(() => early = happened());
        Assert.That(early, Is.False, $"{what} too early, the delay was not waited for");

        var cap = TicksFor(delay) * 4 + 20;
        var done = false;
        for (var i = 0; i < cap && !done; i++)
        {
            await Pair.RunTicksSync(1);
            await Server.WaitPost(() => done = happened());
        }

        Assert.That(done, Is.True, $"{what} never happened");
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
            Assert.That(SEntMan.System<KsAccessorySystem>().TryAttach(mob, uniform, armband));
            RunStripVerb(stripper, uniform, armband, "ks-accessory-detach-verb");
            Assert.That(Attached(uniform), Is.EquivalentTo(new[] { armband }), "not instant");
        });
        await AssertHappensAfter(StripDelayOf(armband), () => Attached(uniform).Count == 0, "detaching");
        await Server.WaitAssertion(() =>
        {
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
            RunStripVerb(stripper, uniform, armband, "ks-accessory-attach-verb");
            Assert.That(Attached(uniform), Is.Empty, "not instant");
        });
        await AssertHappensAfter(StripDelayOf(armband), () => Attached(uniform).Count == 1, "attaching");
        await Server.WaitAssertion(() =>
        {
            Assert.That(Attached(uniform), Is.EquivalentTo(new[] { armband }), "attached");
        });
    }

    [Test]
    public async Task AttachingToAnotherPersonNeedsTheAccessoryInTheActiveHand()
    {
        var (mob, uniform, coordinates) = await Setup();
        await Server.WaitAssertion(() =>
        {
            var hands = SEntMan.System<SharedHandsSystem>();
            var stripper = SEntMan.SpawnEntity(_mob, coordinates);
            hands.AddHand(stripper, "right", HandLocation.Right);
            hands.AddHand(stripper, "left", HandLocation.Left);
            var armband = Spawn(_armband, coordinates);
            Assert.That(hands.TryPickup(stripper, armband, "left"));
            hands.TrySetActiveHand(stripper, "right");
            Assert.That(hands.IsHolding(stripper, armband) && hands.GetActiveItem(stripper) != armband, "held, but in the other hand");

            SendStripMessage(mob, stripper, null);
            Assert.That(SEntMan.GetComponent<DoAfterComponent>(stripper).DoAfters, Is.Empty, "no do-after started");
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
            Assert.That(SEntMan.System<KsAccessorySystem>().TryAttach(mob, uniform, armband));
            SendStripMessage(mob, stripper, armband);
        });
        await AssertHappensAfter(StripDelayOf(armband), () => Attached(uniform).Count == 0, "detaching");
        await Server.WaitPost(() =>
        {
            // One hand: the stripper let go of the armband to hold the pin.
            var hands = SEntMan.System<SharedHandsSystem>();
            hands.TryDrop(stripper, armband, checkActionBlocker: false);
            hands.TryPickupAnyHand(stripper, pin);
            SendStripMessage(mob, stripper, null);
        });
        await AssertHappensAfter(StripDelayOf(pin), () => Attached(uniform).Count == 1, "attaching");
        await Server.WaitAssertion(() =>
        {
            Assert.That(Attached(uniform), Is.EquivalentTo(new[] { pin }), "armband off, pin on");
        });
    }

    [Test]
    public async Task OwnStripWindowCannotPullAnAccessoryFromElsewhere()
    {
        var (mob, uniform, coordinates) = await Setup();
        await Server.WaitAssertion(() =>
        {
            var system = SEntMan.System<KsAccessorySystem>();
            var otherUniform = Spawn(_uniform, coordinates);
            var onSomeoneElse = Spawn(_armband, coordinates);
            Assert.That(system.TryAttach(null, otherUniform, onSomeoneElse));
            var onFloor = Spawn(_armband, coordinates);

            // The messages come from the client, which can name any entity it can guess the id of, or send the
            // attach message with nothing in its hands.
            SendStripMessage(mob, mob, onSomeoneElse);
            SendStripMessage(mob, mob, onFloor);
            SendStripMessage(mob, mob, null);

            Assert.That(Attached(uniform), Is.Empty, "nothing pulled onto the sender's own jumpsuit");
            Assert.That(Attached(otherUniform), Is.EquivalentTo(new[] { onSomeoneElse }), "still on the other jumpsuit");
        });
    }

    // What the strip window sends: the accessory to take off, or none to put on what the actor holds.
    private void SendStripMessage(EntityUid target, EntityUid actor, EntityUid? accessory)
    {
        var message = new KsStripAccessoryButtonPressed(accessory == null ? null : SEntMan.GetNetEntity(accessory.Value)) { Actor = actor };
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
            Assert.That(SEntMan.System<KsAccessorySystem>().TryAttach(mob, uniform, armband));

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
            Assert.That(SEntMan.System<KsAccessorySystem>().TryAttach(mob, uniform, armband));
            SEntMan.DeleteEntity(uniform);
        });
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(armband), "survives");
            Assert.That(SEntMan.System<SharedContainerSystem>().IsEntityInContainer(armband), Is.False, "on the floor");
        });
    }

    [Test]
    public async Task DeletingTheWearerDeletesAccessories()
    {
        var (mob, uniform, coordinates) = await Setup();
        EntityUid armband = default;
        await Server.WaitAssertion(() =>
        {
            armband = Spawn(_armband, coordinates);
            Assert.That(SEntMan.System<KsAccessorySystem>().TryAttach(mob, uniform, armband));
            SEntMan.DeleteEntity(mob);
        });
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(uniform), "the uniform went with the mob");
            Assert.That(SEntMan.Deleted(armband), "and the armband with it, not left on the floor");
        });
    }

    [Test]
    public async Task RemovingTheHolderFromALivingUniformDropsAccessories()
    {
        var (mob, uniform, coordinates) = await Setup();
        await Server.WaitAssertion(() =>
        {
            var armband = Spawn(_armband, coordinates);
            Assert.That(SEntMan.System<KsAccessorySystem>().TryAttach(mob, uniform, armband));
            SEntMan.RemoveComponent<KsAccessoryHolderComponent>(uniform);

            Assert.That(SEntMan.EntityExists(armband), "survives");
            Assert.That(SEntMan.System<SharedContainerSystem>().IsEntityInContainer(armband), Is.False, "not stranded in the uniform");
        });
    }

    [Test]
    public async Task ExamineListsAccessoriesAndHintsAtTheJumpsuit()
    {
        var (mob, uniform, coordinates) = await Setup();
        await Server.WaitAssertion(() =>
        {
            var system = SEntMan.System<KsAccessorySystem>();
            var examine = SEntMan.System<ExamineSystemShared>();
            var armband = Spawn(_armband, coordinates);

            var hint = Server.ResolveDependency<ILocalizationManager>().GetString("ks-accessory-examine-hint");
            Assert.That(examine.GetExamineText(armband, mob).ToMarkup(), Does.Contain(hint), "the accessory says what it is for");

            Assert.That(system.TryAttach(mob, uniform, armband));
            Assert.That(examine.GetExamineText(uniform, mob).ToMarkup(), Does.Contain(FormattedMessage.EscapeText(system.GetAccessoryName(armband))),
                "the jumpsuit lists what is on it");
        });
    }

    [Test]
    public void UniformPrototypeGetsHolderFromPartial()
    {
        // The base is abstract, so look at a jumpsuit that inherits from it.
        var proto = SProtoMan.Index(GreyJumpsuit);
        var factory = SEntMan.ComponentFactory;
        Assert.That(proto.HasComponent<KsAccessoryHolderComponent>(factory), "holder added");
        Assert.That(proto.HasComponent<ButcherableComponent>(factory), "upstream data kept");
        Assert.That(proto.TryGetComponent<ContainerManagerComponent>(out var containers, factory), "containers added");
        Assert.That(containers!.Containers.Keys, Has.Member(new KsAccessoryHolderComponent().ContainerId), "the partial's container");
    }
}
