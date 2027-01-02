#nullable enable
using System.Collections.Generic;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.FixedPoint;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Weapons;

/// <summary>
///     A cartridge that carries a reagent (<see cref="ChemicalAmmoSystem"/>) shares all of it out between what it fires.
/// </summary>
[TestFixture]
[TestOf(typeof(ChemicalAmmoSystem))]
public sealed class KsChemicalAmmoTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private const string SolutionName = "ammo";
    private const string ReagentAmount = "6";
    private const string SpreadPelletCount = "3";

    private readonly EntProtoId _shooter = "KsChemicalAmmoTestShooter";
    private readonly EntProtoId _gun = "KsChemicalAmmoTestGun";
    private readonly EntProtoId _cartridge = "KsChemicalAmmoTestCartridge";
    private readonly EntProtoId _plainCartridge = "KsChemicalAmmoTestCartridgePlain";

    [TestPrototypes]
    private const string Prototypes = $@"
- type: entity
  id: KsChemicalAmmoTestShooter

- type: entity
  parent: [ BaseBullet, SolutionAmmo ]
  id: KsChemicalAmmoTestPellet
  components:
  - type: Solution
    solution:
      maxVol: 20

- type: entity
  parent: KsChemicalAmmoTestPellet
  id: KsChemicalAmmoTestPelletSpread
  components:
  - type: ProjectileSpread
    proto: KsChemicalAmmoTestPellet
    count: {SpreadPelletCount}

- type: entity
  parent: SolutionAmmo
  id: KsChemicalAmmoTestCartridgePlain
  components:
  - type: Item
  - type: CartridgeAmmo
    proto: KsChemicalAmmoTestPellet
  - type: ChemicalAmmo
  - type: Solution
    solution:
      maxVol: 20

- type: entity
  parent: KsChemicalAmmoTestCartridgePlain
  id: KsChemicalAmmoTestCartridge
  components:
  - type: Solution
    solution:
      maxVol: 20
      reagents:
      - ReagentId: Water
        Quantity: {ReagentAmount}

- type: entity
  parent: KsChemicalAmmoTestCartridge
  id: KsChemicalAmmoTestCartridgeSpread
  components:
  - type: CartridgeAmmo
    proto: KsChemicalAmmoTestPelletSpread

- type: entity
  id: KsChemicalAmmoTestGun
  components:
  - type: Gun
    selectedMode: SemiAuto
    availableModes:
    - SemiAuto
  - type: BasicEntityAmmoProvider
    proto: KsChemicalAmmoTestCartridge
    capacity: 1
    count: 1

- type: entity
  parent: KsChemicalAmmoTestGun
  id: KsChemicalAmmoTestGunSpread
  components:
  - type: BasicEntityAmmoProvider
    proto: KsChemicalAmmoTestCartridgeSpread
    capacity: 1
    count: 1
";

    [TestCase("KsChemicalAmmoTestGun", 1)]
    [TestCase("KsChemicalAmmoTestGunSpread", 3)]
    public async Task CartridgeSharesItsReagentBetweenItsPellets(string gunPrototype, int pelletCount)
    {
        var testMap = await Pair.CreateTestMap();

        await Server.WaitAssertion(() =>
        {
            var coordinates = new EntityCoordinates(testMap.Grid, 0.5f, 0.5f);
            var shooterUid = SEntMan.SpawnEntity(_shooter, coordinates);
            var gunUid = SEntMan.SpawnEntity(gunPrototype, coordinates);
            Entity<GunComponent> gunEntity = (gunUid, SEntMan.GetComponent<GunComponent>(gunUid));

            Assert.That(SEntMan.System<SharedGunSystem>().AttemptShoot(shooterUid, gunEntity, new EntityCoordinates(testMap.Grid, 10f, 0.5f)),
                "precondition: the gun fires");

            var volumes = PelletVolumes();
            Assert.That(volumes, Has.Count.EqualTo(pelletCount), "precondition: the cartridge fires this many pellets");
            Assert.That(volumes, Is.All.EqualTo(FixedPoint2.New(int.Parse(ReagentAmount)) / pelletCount),
                "each pellet holds an even share of the cartridge's reagent");
        });
    }

    /// <summary>
    ///     A gun that fires several cartridges at once: each is told of what it fired itself, not of what those before it did.
    /// </summary>
    [Test]
    public async Task CartridgesFiredTogetherKeepTheirReagentToThemselves()
    {
        var testMap = await Pair.CreateTestMap();

        await Server.WaitAssertion(() =>
        {
            var coordinates = new EntityCoordinates(testMap.Grid, 0.5f, 0.5f);
            var shooterUid = SEntMan.SpawnEntity(_shooter, coordinates);
            var gunUid = SEntMan.SpawnEntity(_gun, coordinates);
            var gunSystem = SEntMan.System<SharedGunSystem>();

            var ammo = new List<(EntityUid? Entity, IShootable Shootable)>();
            foreach (var cartridge in new[] { _plainCartridge, _cartridge })
            {
                var cartridgeUid = SEntMan.SpawnEntity(cartridge, coordinates);
                ammo.Add((cartridgeUid, SEntMan.GetComponent<CartridgeAmmoComponent>(cartridgeUid)));
            }

            gunSystem.Shoot((gunUid, SEntMan.GetComponent<GunComponent>(gunUid)), ammo, coordinates, new EntityCoordinates(testMap.Grid, 10f, 0.5f), out _, shooterUid);

            Assert.That(PelletVolumes(), Is.EquivalentTo(new[] { FixedPoint2.Zero, FixedPoint2.New(int.Parse(ReagentAmount)) }),
                "the pellet of the cartridge without a reagent was given a share of the other cartridge's");
        });
    }

    private List<FixedPoint2> PelletVolumes()
    {
        var solutionContainerSystem = SEntMan.System<SharedSolutionContainerSystem>();
        var volumes = new List<FixedPoint2>();

        var enumerator = SEntMan.AllEntityQueryEnumerator<ProjectileComponent>();
        while (enumerator.MoveNext(out var uid, out _))
        {
            if (solutionContainerSystem.TryGetSolution(uid, SolutionName, out _, out var solution))
                volumes.Add(solution.Volume);
        }

        return volumes;
    }
}
