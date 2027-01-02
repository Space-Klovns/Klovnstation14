#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._KS14.Weapons;

/// <summary>
///     A gun that is on no map, by itself or along with what it is attached to, does not fire. Something else can still pull its
///         trigger there: a tech anomaly's signal did, and spawning the bullet took the server's tick down.
/// </summary>
public sealed class KsShotOffTheMapTest : GameTest
{
    private const string Cannon = "KsShotOffTheMapTestCannon";

    [TestPrototypes]
    private const string Prototypes = $@"
- type: entity
  id: {Cannon}
  components:
  - type: Gun
    fireRate: 1
    selectedMode: SemiAuto
    availableModes: [ SemiAuto ]
  - type: BallisticAmmoProvider
    capacity: 1
    proto: KsShotOffTheMapTestCartridge
  - type: ContainerContainer
    containers:
      ballistic-ammo: !type:Container

- type: entity
  id: KsShotOffTheMapTestCartridge
  components:
  - type: CartridgeAmmo
    proto: KsShotOffTheMapTestBullet
    deleteOnSpawn: true

- type: entity
  id: KsShotOffTheMapTestBullet
  components:
  - type: Projectile
    damage:
      types:
        Blunt: 1
  - type: Physics
    bodyType: Dynamic
";

    [Test]
    public async Task TestFiresOnlyOnAMap()
    {
        var server = Pair.Server;
        var entManager = server.EntMan;
        var map = await Pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var gunSystem = entManager.System<SharedGunSystem>();
            var transformSystem = entManager.System<SharedTransformSystem>();

            bool Fire(EntityUid gunUid) => gunSystem.AttemptShoot((gunUid, entManager.GetComponent<GunComponent>(gunUid)));

            var looseUid = entManager.SpawnEntity(Cannon, MapCoordinates.Nullspace);
            Assert.That(Fire(looseUid), Is.False, "a gun on no map should not fire");

            var carrierUid = entManager.SpawnEntity(null, MapCoordinates.Nullspace);
            var carriedUid = entManager.SpawnEntity(Cannon, new EntityCoordinates(carrierUid, default));
            Assert.That(entManager.GetComponent<TransformComponent>(carriedUid).ParentUid, Is.EqualTo(carrierUid), "the test needs it attached");
            Assert.That(Fire(carriedUid), Is.False, "nor should one attached to something on no map");

            // Neither lost its shot: back on a map, each fires.
            foreach (var gunUid in new[] { looseUid, carriedUid })
            {
                transformSystem.SetCoordinates(gunUid, map.GridCoords);
                Assert.That(Fire(gunUid), Is.True, "on a map it should fire the shot it kept");
            }
        });
    }
}
