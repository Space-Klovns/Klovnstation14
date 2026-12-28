#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Power.Components;
using Content.Shared.Power.EntitySystems;
using Content.Shared.PowerCell.Components;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._KS14.Weapons;

/// <summary>
///     The pulse mag is a battery but not a power cell: it goes in the AR2 and in weapon rechargers, and in no power cell
///         slot.
/// </summary>
public sealed class KsPulseMagTest : GameTest
{
    private static readonly EntProtoId PulseMag = "KsPulseMag";
    private static readonly EntProtoId PulseRifle = "WeaponRifleAR2";
    private static readonly EntProtoId EmptyPulseRifle = "WeaponRifleAR2Empty";
    private static readonly EntProtoId Human = "MobHuman";

    /// <summary>
    ///     A real device whose power cell slot has no whitelist, so only being a power cell or not decides what goes in.
    /// </summary>
    private static readonly EntProtoId Flashlight = "FlashlightLantern";

    private const string WeaponRecharger = "KsPulseMagTestRecharger";
    private const string TurboRecharger = "KsPulseMagTestTurboRecharger";
    private const string WallRecharger = "KsPulseMagTestWallRecharger";

    // Portable: charges without being anchored to a powered grid.
    [TestPrototypes]
    private const string Prototypes = $@"
- type: entity
  parent: WeaponCapacitorRecharger
  id: {WeaponRecharger}
  components:
  - type: Charger
    portable: true

- type: entity
  parent: TurboItemRecharger
  id: {TurboRecharger}
  components:
  - type: Charger
    portable: true

- type: entity
  parent: WallWeaponCapacitorRecharger
  id: {WallRecharger}
  components:
  - type: Charger
    portable: true
";

    [Test]
    public async Task FitsNoPowerCellSlot()
    {
        var testMap = await Pair.CreateTestMap();

        await Server.WaitAssertion(() =>
        {
            var itemSlotsSystem = SEntMan.System<ItemSlotsSystem>();
            var coordinates = new EntityCoordinates(testMap.Grid, 0.5f, 0.5f);
            var flashlightUid = SEntMan.SpawnEntity(Flashlight, coordinates);
            var pulseMagUid = SEntMan.SpawnEntity(PulseMag, coordinates);
            var slotId = SEntMan.GetComponent<PowerCellSlotComponent>(flashlightUid).CellSlotId;

            Assert.That(itemSlotsSystem.TryEject(flashlightUid, slotId, null, out var cellUid), "the flashlight should start with a cell");
            Assert.That(itemSlotsSystem.TryInsert(flashlightUid, slotId, pulseMagUid, user: null), Is.False,
                "a pulse mag should not go into a power cell slot");
            Assert.That(itemSlotsSystem.TryInsert(flashlightUid, slotId, cellUid!.Value, user: null),
                "control: the slot should still take its own cell");
        });
    }

    [Test]
    public async Task GoesIntoThePulseRifle()
    {
        var testMap = await Pair.CreateTestMap();

        await Server.WaitAssertion(() =>
        {
            var coordinates = new EntityCoordinates(testMap.Grid, 0.5f, 0.5f);
            var rifleUid = SEntMan.SpawnEntity(EmptyPulseRifle, coordinates);
            var pulseMagUid = SEntMan.SpawnEntity(PulseMag, coordinates);

            Assert.That(SEntMan.System<ItemSlotsSystem>().TryInsert(rifleUid, SharedGunSystem.MagazineSlot, pulseMagUid, user: null),
                "the AR2 should take a pulse mag");
        });
    }

    [TestCase(WeaponRecharger)]
    [TestCase(TurboRecharger)]
    [TestCase(WallRecharger)]
    public async Task ChargesInAWeaponRecharger(string rechargerPrototype)
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid pulseMagUid = default;

        await Server.WaitAssertion(() =>
        {
            var coordinates = new EntityCoordinates(testMap.Grid, 0.5f, 0.5f);
            var rechargerUid = SEntMan.SpawnEntity(rechargerPrototype, coordinates);
            pulseMagUid = SEntMan.SpawnEntity(PulseMag, coordinates);
            SEntMan.System<SharedBatterySystem>().SetCharge(pulseMagUid, 0f);

            var slotId = SEntMan.GetComponent<ChargerComponent>(rechargerUid).SlotId;
            Assert.That(SEntMan.System<ItemSlotsSystem>().TryInsert(rechargerUid, slotId, pulseMagUid, user: null),
                "the recharger should take a pulse mag");
        });

        var tickRate = (int)Server.ResolveDependency<IGameTiming>().TickRate;
        await Pair.RunTicksSync(tickRate);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<SharedBatterySystem>().GetCharge(pulseMagUid), Is.GreaterThan(0f),
                "the pulse mag's charge should rise in the recharger");
        });
    }

    [Test]
    public async Task FiringThePulseRifleDrainsIt()
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid shooterUid = default, rifleUid = default;

        await Server.WaitPost(() =>
        {
            var coordinates = new EntityCoordinates(testMap.Grid, 0.5f, 0.5f);
            shooterUid = SEntMan.SpawnEntity(Human, coordinates);
            rifleUid = SEntMan.SpawnEntity(PulseRifle, coordinates);
        });
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            var batterySystem = SEntMan.System<SharedBatterySystem>();
            var container = SEntMan.System<Robust.Shared.Containers.SharedContainerSystem>()
                .GetContainer(rifleUid, SharedGunSystem.MagazineSlot);
            Assert.That(container.ContainedEntities, Has.Count.EqualTo(1), "the AR2 should start loaded");
            var pulseMagUid = container.ContainedEntities[0];

            var chargeBefore = batterySystem.GetCharge(pulseMagUid);
            var fireCost = SEntMan.GetComponent<BatteryAmmoProviderComponent>(pulseMagUid).FireCost;
            var projectilesBefore = CountProjectiles();

            var rifleEntity = (rifleUid, SEntMan.GetComponent<GunComponent>(rifleUid));
            Assert.That(SEntMan.System<SharedGunSystem>().AttemptShoot(shooterUid, rifleEntity, new EntityCoordinates(testMap.Grid, 10.5f, 0.5f)),
                "the AR2 didn't fire");

            var shots = CountProjectiles() - projectilesBefore;
            Assert.That(shots, Is.GreaterThan(0));
            Assert.That(batterySystem.GetCharge(pulseMagUid), Is.EqualTo(chargeBefore - shots * fireCost).Within(0.01f),
                "each shot should take its cost from the pulse mag");
        });
    }

    private int CountProjectiles()
    {
        var count = 0;
        var query = SEntMan.AllEntityQueryEnumerator<ProjectileComponent>();
        while (query.MoveNext(out _, out _))
            count++;

        return count;
    }
}
