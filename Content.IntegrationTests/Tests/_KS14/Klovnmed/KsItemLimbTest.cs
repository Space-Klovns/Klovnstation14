#nullable enable
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Construction;
using Content.Shared._KS14.Klovnmed;
using Content.Shared._KS14.Klovnmed.Dismemberment;
using Content.Shared._KS14.Klovnmed.ItemLimb;
using Content.Shared._KS14.Klovnmed.MeleeDismemberment;
using Content.Shared.Administration.Systems;
using Content.Shared.Body;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Inventory;
using Content.Shared.Inventory.VirtualItem;
using Content.Shared.Movement.Components;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Content.Shared.Weapons.Melee;
using Content.Shared.Wieldable;
using Content.Shared.Wieldable.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Physics.Systems;

namespace Content.IntegrationTests.Tests._KS14.Klovnmed;

/// <summary>
///     A small food or weapon goes on in place of a missing hand or foot, and a spear in place of a hand or a whole leg,
///         by the same attachment a real limb takes.
/// </summary>
[TestOf(typeof(KsSharedItemLimbSystem))]
public sealed class KsItemLimbTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman"; // hands, a body, and able to eat

    private const string Patient = "MobHuman";
    private const string Blade = "KsItemLimbTestBlade";
    private const string BigBlade = "KsItemLimbTestBigBlade";
    private const string TinyBlade = "KsItemLimbTestTinyBlade";
    private const string Bun = "KsItemLimbTestBun";
    private const string Spear = "Spear";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: BaseItem
  id: KsItemLimbTestBlade
  components:
  - type: Item
    size: Small
  - type: MeleeWeapon
    damage:
      types:
        Slash: 5

- type: entity
  parent: KsItemLimbTestBlade
  id: KsItemLimbTestBigBlade
  components:
  - type: Item
    size: Normal

- type: entity
  parent: KsItemLimbTestBlade
  id: KsItemLimbTestTinyBlade
  components:
  - type: Item
    size: Tiny

- type: entity
  parent: FoodBakedBunHoney
  id: KsItemLimbTestBun
  components:
  - type: Item
    size: Small
  - type: Edible
    transferAmount: 1000 # one bite

- type: entity
  parent: BaseItem
  id: KsItemLimbTestChopper
  components:
  - type: Sharp
  - type: MeleeWeapon
    attackRate: 4
    damage:
      types:
        Slash: 20
";

    /// <summary>
    ///     An item can be hacked off like the limb it stands for, though it can't be damaged once it is an item again.
    /// </summary>
    [Test]
    public async Task AnItemLimbCanBeHackedOff()
    {
        var patient = await SpawnPatient();
        await RemoveOrgan(patient, "HandRight");
        var blade = await Attach(patient, Blade);
        var chopper = ToServer(await PlaceInHands("KsItemLimbTestChopper"));

        await Server.WaitAssertion(() =>
        {
            Assert.That(Organ(patient, "HandRight"), Is.EqualTo(blade), "precondition: the blade is the right hand");
            Assert.That(SEntMan.System<KsMeleeDismembermentSystem>().TryStartDismembering(ToServer(Player), patient, chopper, "HandRight"), "it starts");
        });

        for (var i = 0; i < 200 && Organ(patient, "HandRight") != null; i++)
        {
            await RunTicks(5);
        }

        await RunTicks(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Organ(patient, "HandRight"), Is.Null, "the blade never came off");
            Assert.That(SEntMan.EntityExists(blade), "the blade is left as an item");
            Assert.That(SEntMan.HasComponent<DamageableComponent>(blade), Is.False, "an item again, it kept being damageable");
        });
    }

    [Test]
    public async Task ASmallWeaponIsAHandThatAttacksWithIt()
    {
        var patient = await SpawnPatient();
        await RemoveOrgan(patient, "HandRight");

        var blade = await Attach(patient, Blade);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Organ(patient, "HandRight"), Is.EqualTo(blade), "the blade should be the right hand");
            Assert.That(HandSys.TryGetHeldItem(patient, "right", out var held), Is.True, "the blade should give a right hand");
            Assert.That(SEntMan.GetComponent<VirtualItemComponent>(held!.Value).BlockingEntity, Is.EqualTo(blade));

            var crowbar = SEntMan.SpawnEntity("Crowbar", SEntMan.GetComponent<TransformComponent>(patient).Coordinates);
            Assert.That(HandSys.TryPickup(patient, crowbar, "right", checkActionBlocker: false), Is.False, "the blade hand should hold nothing else");

            var gloves = SEntMan.SpawnEntity("ClothingHandsGlovesColorBlack", SEntMan.GetComponent<TransformComponent>(patient).Coordinates);
            Assert.That(SEntMan.System<InventorySystem>().TryEquip(patient, gloves, "gloves", silent: true), Is.False, "gloves shouldn't go on a blade");

            Assert.That(HandSys.SetActiveHand(patient, "right"), Is.True);
            Assert.That(SEntMan.System<SharedMeleeWeaponSystem>().TryGetWeapon(patient, out var weapon, out _), Is.True);
            Assert.That(weapon, Is.EqualTo(blade), "the right hand should attack with the blade");
        });

        // Off again, it is just a blade.
        await Server.WaitPost(() => SEntMan.System<DismembermentSystem>().DismemberPart(patient, blade));
        await RunTicks(2);

        await Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(HandSys.TryGetHand(patient, "right", out _), Is.False, "the hand should go with the blade");
                Assert.That(SEntMan.HasComponent<OrganComponent>(blade), Is.False);
                Assert.That(SEntMan.HasComponent<KsItemLimbComponent>(blade), Is.False);
            });
        });

        // A tiny one is a hand too.
        var secondPatient = await SpawnPatient();
        await RemoveOrgan(secondPatient, "HandRight");
        var tinyBlade = await Attach(secondPatient, TinyBlade);
        await Server.WaitAssertion(() => Assert.That(Organ(secondPatient, "HandRight"), Is.EqualTo(tinyBlade), "a tiny blade should be a hand too"));
    }

    [Test]
    public async Task ASpearHandIsWielded()
    {
        var patient = await SpawnPatient();
        await RemoveOrgan(patient, "HandLeft");

        var spear = await Attach(patient, Spear);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Organ(patient, "HandLeft"), Is.EqualTo(spear));
            Assert.That(SEntMan.GetComponent<WieldableComponent>(spear).Wielded, Is.True, "a spear for a hand should be wielded");

            var melee = SEntMan.System<SharedMeleeWeaponSystem>();
            var wielded = SEntMan.SpawnEntity(Spear, SEntMan.GetComponent<TransformComponent>(patient).Coordinates);
            SEntMan.System<SharedWieldableSystem>().KsSetWieldedUnsafe((wielded, SEntMan.GetComponent<WieldableComponent>(wielded)), true);
            Assert.That(melee.GetDamage(spear, patient).GetTotal(), Is.EqualTo(melee.GetDamage(wielded, patient).GetTotal()));
        });
    }

    /// <summary>
    ///     A chainsaw is an arm on either side, with the hand of that side, which attacks with it wielded.
    /// </summary>
    [Test]
    public async Task AChainsawIsALeftArmToo()
    {
        var patient = await SpawnPatient();
        await RemoveOrgan(patient, "ArmLeft");

        var chainsaw = await Attach(patient, "Chainsaw");

        await Server.WaitAssertion(() =>
        {
            Assert.That(Organ(patient, "ArmLeft"), Is.EqualTo(chainsaw), "a chainsaw should go on as the missing left arm");
            Assert.That(HandSys.TryGetHeldItem(patient, "left", out var held), Is.True, "the chainsaw arm should give a left hand");
            Assert.That(SEntMan.GetComponent<VirtualItemComponent>(held!.Value).BlockingEntity, Is.EqualTo(chainsaw));
            Assert.That(SEntMan.GetComponent<WieldableComponent>(chainsaw).Wielded, Is.True);

            Assert.That(HandSys.SetActiveHand(patient, "left"), Is.True);
            Assert.That(SEntMan.System<SharedMeleeWeaponSystem>().TryGetWeapon(patient, out var weapon, out _), Is.True);
            Assert.That(weapon, Is.EqualTo(chainsaw), "the left hand should attack with the chainsaw");
        });
    }

    [Test]
    public async Task ANormalSizeItemIsRefused()
    {
        var patient = await SpawnPatient();
        await RemoveOrgan(patient, "HandRight");

        var bigBlade = await PlaceInHands(BigBlade);
        await Interact(patient, SEntMan.GetComponent<TransformComponent>(patient).Coordinates);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<OrganComponent>(ToServer(bigBlade)), Is.False);
            Assert.That(HandSys.IsHolding(SPlayer, ToServer(bigBlade)), Is.True, "a normal-size blade shouldn't go on");
        });
    }

    [Test]
    public async Task AFoodHandIsEatenAndGoes()
    {
        // The player's own right hand is the bun.
        await RemoveOrgan(SPlayer, "HandRight");
        var bun = await Attach(SPlayer, Bun);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Organ(SPlayer, "HandRight"), Is.EqualTo(bun));
            Assert.That(SEntMan.System<ConstructionSystem>().EnumerateNearby(SPlayer), Has.No.Member(bun),
                "a hand shouldn't be a crafting ingredient");
        });

        // As pressing the hand: the virtual item in it is used.
        await Server.WaitPost(() =>
        {
            Assert.That(HandSys.SetActiveHand(SPlayer, "right"), Is.True);
            Assert.That(HandSys.TryUseItemInHand(SPlayer), Is.True, "using the bun hand should start eating it");
        });
        await RunTicks(1);
        await AwaitDoAfters();

        await Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(SEntMan.Deleted(bun), Is.True, "the bun should be eaten");
                Assert.That(HandSys.TryGetHand(SPlayer, "right", out _), Is.False, "the hand should go with the bun");
                Assert.That(Organ(SPlayer, "HandRight"), Is.Null);
            });
        });
    }

    [Test]
    public async Task AFoodHandFeedsSomeoneElse()
    {
        await RemoveOrgan(SPlayer, "HandRight");
        var bun = await Attach(SPlayer, Bun);
        var patient = await SpawnDummy(new Vector2(0.5f, 0f), down: false); // within feeding reach

        await Server.WaitPost(() => Assert.That(HandSys.SetActiveHand(SPlayer, "right"), Is.True));
        await Interact(patient, SEntMan.GetComponent<TransformComponent>(patient).Coordinates);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(bun), Is.True, "the bun should be fed to the patient");
            Assert.That(HandSys.TryGetHand(SPlayer, "right", out _), Is.False);
        });
    }

    /// <summary>
    ///     Measured against a twin losing the same feet and getting flesh ones back, as losing a limb slows by itself.
    /// </summary>
    [Test]
    public async Task ItemFeetSlowByAFlatThirty()
    {
        var patient = await SpawnDummy(new Vector2(1f, 0f), down: false);
        var twin = await SpawnDummy(new Vector2(-1f, 0f), down: false);

        await RemoveOrgan(patient, "FootRight");
        await RemoveOrgan(twin, "FootRight");
        var first = await Attach(patient, Blade);
        await Attach(twin, "OrganHumanFootRight");
        await StandUp(patient);
        await StandUp(twin);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Organ(patient, "FootRight"), Is.EqualTo(first), "with both hands, a blade should be a foot");
            Assert.That(WalkSpeed(patient), Is.EqualTo(WalkSpeed(twin) * 0.7f).Within(0.001f));

            var shoes = SEntMan.SpawnEntity("ClothingShoesColorBlack", SEntMan.GetComponent<TransformComponent>(patient).Coordinates);
            Assert.That(SEntMan.System<InventorySystem>().TryEquip(patient, shoes, "shoes", silent: true), Is.False, "shoes shouldn't go on a blade");
        });

        await RemoveOrgan(patient, "FootLeft");
        await RemoveOrgan(twin, "FootLeft");
        var second = await Attach(patient, Blade);
        await Attach(twin, "OrganHumanFootLeft");
        await StandUp(patient);
        await StandUp(twin);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Organ(patient, "FootLeft"), Is.EqualTo(second));
            Assert.That(WalkSpeed(patient), Is.EqualTo(WalkSpeed(twin) * 0.7f).Within(0.001f), "a second item foot shouldn't slow any more");
        });

        // Taken off, the blades leave nothing slowing the patient. The worm crawl from having no feet is not ours.
        await Server.WaitPost(() =>
        {
            var dismemberment = SEntMan.System<DismembermentSystem>();
            dismemberment.DismemberPart(patient, first);
            dismemberment.DismemberPart(patient, second);
        });
        await RunTicks(2);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<KsItemLimbBodyComponent>(patient), Is.False);
            Assert.That(SEntMan.HasComponent<OrganComponent>(first), Is.False, "a blade off the body should be just a blade");
            Assert.That(HandSys.TryPickup(SPlayer, first, checkActionBlocker: false), Is.True, "a blade off the body should be picked up");
        });
    }

    [Test]
    public async Task ASpearLegHurtsWhoeverItStepsOnOnce()
    {
        var patient = await SpawnPatient();
        await RemoveOrgan(patient, "LegRight");

        var spear = await Attach(patient, Spear);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Organ(patient, "LegRight"), Is.EqualTo(spear), "with both hands, a spear should be a leg");
            var shoes = SEntMan.SpawnEntity("ClothingShoesColorBlack", SEntMan.GetComponent<TransformComponent>(patient).Coordinates);
            Assert.That(SEntMan.System<InventorySystem>().TryEquip(patient, shoes, "shoes", silent: true), Is.False, "shoes shouldn't go on a spear leg");
        });
        await StandUp(patient);

        var lying = await SpawnDummy(new Vector2(2f, 0f), down: true);
        var standing = await SpawnDummy(new Vector2(-2f, 0f), down: false);

        await MoveTo(patient, new Vector2(2f, 0f));
        var once = Piercing(lying);
        Assert.That(once, Is.GreaterThan(0f), "stepping on someone lying down should hurt them");

        await RunTicks(30);
        Assert.That(Piercing(lying), Is.LessThanOrEqualTo(once), "staying on them shouldn't hurt them again");

        await MoveTo(patient, new Vector2(-2f, 0f));
        Assert.That(Piercing(standing), Is.Zero, "walking into someone standing shouldn't hurt them");
    }

    /// <summary>
    ///     Rejuvenating regrows what is missing, but not what an item limb stands in for, and nothing on the item.
    /// </summary>
    [Test]
    public async Task RejuvenatingLeavesItemLimbsAlone()
    {
        var patient = await SpawnPatient();
        await RemoveOrgan(patient, "LegRight");
        await RemoveOrgan(patient, "ArmLeft");

        var spear = await Attach(patient, Spear);
        var chainsaw = await Attach(patient, "Chainsaw");
        await RemoveOrgan(patient, "HandRight"); // after, or the spear would go on as this hand

        await Server.WaitPost(() => SEntMan.System<RejuvenateSystem>().PerformRejuvenate(patient));
        await RunTicks(2);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Organ(patient, "LegRight"), Is.EqualTo(spear), "the spear should stay the right leg");
            Assert.That(Organ(patient, "FootRight"), Is.Null, "no foot should grow on a spear leg");
            Assert.That(Organ(patient, "ArmLeft"), Is.EqualTo(chainsaw), "the chainsaw should stay the left arm");
            Assert.That(Organ(patient, "HandLeft"), Is.Null, "no hand should grow on a chainsaw arm");
            Assert.That(Organ(patient, "HandRight"), Is.Not.Null, "a hand missing from a real arm should grow back");
        });
    }

    private async Task<EntityUid> SpawnPatient()
    {
        var netPatient = await SpawnTarget(Patient);
        return ToServer(netPatient);
    }

    /// <summary>
    ///     Gets up a patient who went down while missing a foot, as a player would.
    /// </summary>
    private async Task StandUp(EntityUid uid)
    {
        await Server.WaitPost(() => SEntMan.RemoveComponent<KnockedDownComponent>(uid));
        await RunTicks(2);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<StandingStateSystem>().IsDown(uid), Is.False, "the patient should stand on the item limb"));
    }

    private async Task<EntityUid> SpawnDummy(Vector2 offset, bool down)
    {
        var uid = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            uid = SEntMan.SpawnEntity(Patient, new EntityCoordinates(MapData.Grid.Owner, SEntMan.GetCoordinates(PlayerCoords).Position + offset));
            if (down)
                SEntMan.System<StandingStateSystem>().Down(uid, playSound: false, dropHeldItems: false, force: true);
        });
        await RunTicks(2);
        return uid;
    }

    private async Task MoveTo(EntityUid uid, Vector2 offset)
    {
        await Server.WaitPost(() =>
        {
            SEntMan.System<SharedTransformSystem>().SetCoordinates(uid,
                new EntityCoordinates(MapData.Grid.Owner, SEntMan.GetCoordinates(PlayerCoords).Position + offset));
            SEntMan.System<SharedPhysicsSystem>().WakeBody(uid);
        });
        await RunTicks(5);
    }

    private float WalkSpeed(EntityUid uid)
    {
        return SEntMan.GetComponent<MovementSpeedModifierComponent>(uid).WalkSpeedModifier;
    }

    private float Piercing(EntityUid uid)
    {
        var damage = SEntMan.System<DamageableSystem>().GetAllDamage(uid);
        return damage.DamageDict.TryGetValue("Piercing", out var piercing) ? piercing.Float() : 0f;
    }

    /// <summary>
    ///     Takes an organ off a body for good.
    /// </summary>
    private async Task RemoveOrgan(EntityUid body, string category)
    {
        await Server.WaitPost(() =>
        {
            var organ = Organ(body, category);
            Assert.That(organ, Is.Not.Null, $"{category} to remove");
            SEntMan.System<DismembermentSystem>().DismemberPart(body, organ!.Value);
            SEntMan.DeleteEntity(organ.Value);
        });
        await RunTicks(2);
    }

    /// <summary>
    ///     Attaches a new <paramref name="prototype"/> to <paramref name="body"/> the way a player does: in hand, used on it.
    ///         It is surgery, so the body lies down for it, and gets back up after if it was standing.
    /// </summary>
    private async Task<EntityUid> Attach(EntityUid body, string prototype)
    {
        var standingStateSystem = SEntMan.System<StandingStateSystem>();
        var wasStanding = false;
        await Server.WaitPost(() =>
        {
            wasStanding = !standingStateSystem.IsDown(body);
            standingStateSystem.Down(body, playSound: false, dropHeldItems: false, force: true);
        });

        var item = ToServer(await PlaceInHands(prototype));
        await Interact(body, SEntMan.GetComponent<TransformComponent>(body).Coordinates);

        if (wasStanding)
        {
            await Server.WaitPost(() => standingStateSystem.Stand(body, force: true));
            await RunTicks(2);
        }

        return item;
    }

    private EntityUid? Organ(EntityUid body, string category)
    {
        return SEntMan.System<BodyHierarchySystem>().TryGetOrgan(body, category, out var organ) ? organ.Value.Owner : null;
    }
}
