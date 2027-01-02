#nullable enable
using Content.Client._KS14.Weapons.Ranged.AmmoHud;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._KS14.Weapons;

/// <summary>
///     Eyewear that counts its wearer's rounds beside the crosshair.
/// </summary>
[TestOf(typeof(KsAmmoHudSystem))]
public sealed class KsAmmoHudTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman"; // combat mode, hands and an eyewear slot

    private const string TestGun = "KsAmmoHudTestGun";
    private const string TestUncountedGun = "KsAmmoHudTestUncountedGun";
    private const string TestRevolver = "KsAmmoHudTestRevolver";
    private const string TestGlasses = "KsAmmoHudTestGlasses";
    private const string EyesSlot = "eyes";

    private const int Capacity = 12;
    private const int Loaded = 9;

    [TestPrototypes]
    private static readonly string Prototypes = $@"
- type: entity
  id: {TestUncountedGun}
  components:
  - type: Item
  - type: Gun
    fireRate: 4
    selectedMode: FullAuto
    availableModes:
    - FullAuto
  - type: BasicEntityAmmoProvider
    proto: CartridgePistol
    capacity: {Capacity}
    count: {Loaded}

- type: entity
  parent: {TestUncountedGun}
  id: {TestGun}
  components:
  - type: AmmoCounter

- type: entity
  id: {TestRevolver}
  components:
  - type: Item
  - type: Gun
    fireRate: 4
  - type: RevolverAmmoProvider
    capacity: 3
    chambers: [ True, True, True ]
    ammoSlots: [ null, null, null ]
    proto: CartridgePistol
  - type: ContainerContainer
    containers:
      revolver-ammo: !type:Container
  - type: AmmoCounter

- type: entity
  id: {TestGlasses}
  components:
  - type: Item
  - type: Clothing
    slots: [ EYES ]
  - type: KsShowAmmoHud
";

    private async Task<(int Count, int Capacity)?> Shown()
    {
        (int, int)? ammo = null;
        await RunTicks(5);
        await Client.WaitPost(() =>
        {
            var ammoHudSystem = CEntMan.System<KsAmmoHudSystem>();
            ammoHudSystem.FrameUpdate(0.01f);
            ammo = ammoHudSystem.Ammo;
        });
        return ammo;
    }

    /// <summary>
    ///     The rounds are shown, and follow the gun, only while the eyewear is worn and combat mode is on.
    /// </summary>
    [Test]
    public async Task RoundsAreShownWhileWorn()
    {
        var gunNetEntity = await PlaceInHands(TestGun);
        await SetCombatMode(true);
        await RunSeconds(2f); // the pickup cooldown
        Assert.That(await Shown(), Is.Null, "rounds are counted with no eyewear to do it");

        await Server.WaitAssertion(() =>
        {
            var glassesUid = SEntMan.SpawnEntity(TestGlasses, SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates);
            Assert.That(SEntMan.System<InventorySystem>().TryEquip(SPlayer, glassesUid, EyesSlot, silent: true, force: true));
        });
        Assert.That(await Shown(), Is.EqualTo((Loaded, Capacity)));

        await Client.WaitPost(() => CEntMan.RaisePredictiveEvent(new RequestShootEvent
        {
            Gun = gunNetEntity,
            Coordinates = SEntMan.GetNetCoordinates(new EntityCoordinates(MapData.MapUid, 40f, 0f)),
        }));
        Assert.That(await Shown(), Is.EqualTo((Loaded - 1, Capacity)), "a round fired was not taken off");

        await SetCombatMode(false);
        Assert.That(await Shown(), Is.Null, "rounds are counted out of combat mode, with no crosshair to be beside");

        await SetCombatMode(true);
        Assert.That(await Shown(), Is.Not.Null);
        await Server.WaitAssertion(() => Assert.That(SEntMan.System<InventorySystem>().TryUnequip(SPlayer, EyesSlot, silent: true, force: true)));
        Assert.That(await Shown(), Is.Null, "rounds are still counted with the eyewear off");
    }

    /// <summary>
    ///     A round that has been fired is not one left, though its case is still in the gun.
    /// </summary>
    [Test]
    public async Task SpentRoundsAreNotCounted()
    {
        var gunNetEntity = await PlaceInHands(TestRevolver);
        await SetCombatMode(true);
        await RunSeconds(2f); // the pickup cooldown
        await Server.WaitAssertion(() =>
        {
            var glassesUid = SEntMan.SpawnEntity(TestGlasses, SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates);
            Assert.That(SEntMan.System<InventorySystem>().TryEquip(SPlayer, glassesUid, EyesSlot, silent: true, force: true));
        });
        Assert.That(await Shown(), Is.EqualTo((3, 3)));

        await Client.WaitPost(() => CEntMan.RaisePredictiveEvent(new RequestShootEvent
        {
            Gun = gunNetEntity,
            Coordinates = SEntMan.GetNetCoordinates(new EntityCoordinates(MapData.MapUid, 40f, 0f)),
        }));
        await RunSeconds(1f);
        Assert.That(await Shown(), Is.EqualTo((2, 3)), "the case of a fired round counts as a round");
    }

    /// <summary>
    ///     A gun that does not say how many rounds it has left does not say it here either.
    /// </summary>
    [Test]
    public async Task UncountedGunShowsNothing()
    {
        await PlaceInHands(TestUncountedGun);
        await SetCombatMode(true);
        await Server.WaitAssertion(() =>
        {
            var glassesUid = SEntMan.SpawnEntity(TestGlasses, SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates);
            Assert.That(SEntMan.System<InventorySystem>().TryEquip(SPlayer, glassesUid, EyesSlot, silent: true, force: true));
        });
        Assert.That(await Shown(), Is.Null);
    }
}
