#nullable enable
using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Weapons;

/// <summary>
///     The Hristov takes a magazine and a chamber, and nothing else feeds it: one pull of the trigger is one round, for the
///         public rifle and for the private Field Commander's, which once carried a second ammo provider of its own.
/// </summary>
public sealed class KsHristovMagazineTest : GameTest
{
    private static readonly EntProtoId Human = "MobHuman";

    private const string PublicHristov = "WeaponSniperHristov";
    private const string FieldCommanderHristov = "KsWeaponSniperHristovFieldCommander";

    [TestCase(PublicHristov)]
    [TestCase(FieldCommanderHristov)]
    public async Task OnePullFiresOneProjectile(string gunPrototype)
    {
        // The Field Commander's gun is private: opt in when the module is there, as FieldCommanderBotGunsOptIn does.
        if (!SProtoMan.HasIndex(new EntProtoId(gunPrototype)))
            Assert.Ignore("_KsModule prototypes are not present.");

        var testMap = await Pair.CreateTestMap();
        EntityUid shooter = default, gun = default;

        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            for (var x = -1; x < 12; x++)
            {
                mapSystem.SetTile(testMap.Grid.Owner, testMap.Grid.Comp, new Vector2i(x, 0), testMap.Tile.Tile);
            }

            shooter = SEntMan.SpawnEntity(Human, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            gun = SEntMan.SpawnEntity(gunPrototype, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));

            // The shooter doesn't wield it: this is about what feeds it, not the wield rule.
            SEntMan.RemoveComponent<GunRequiresWieldComponent>(gun);

            // Put a round in the chamber and close the bolt, as an operative who has racked it has.
            var chamber = SEntMan.SpawnEntity("CartridgeAntiMateriel", new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            Assert.That(SEntMan.System<ItemSlotsSystem>().TryInsert(gun, "gun_chamber", chamber, user: null),
                "The chamber took no round.");
            SEntMan.System<SharedGunSystem>().SetBoltClosed(gun, SEntMan.GetComponent<ChamberMagazineAmmoProviderComponent>(gun), true);
        });
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            var before = CountProjectiles();
            var toCoordinates = new EntityCoordinates(testMap.Grid, 10.5f, 0.5f);
            Assert.That(SEntMan.System<SharedGunSystem>().AttemptShoot(shooter, (gun, SEntMan.GetComponent<GunComponent>(gun)), toCoordinates),
                "The Hristov didn't fire.");

            Assert.That(CountProjectiles() - before, Is.EqualTo(1), "One pull of the trigger must fire exactly one round.");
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
