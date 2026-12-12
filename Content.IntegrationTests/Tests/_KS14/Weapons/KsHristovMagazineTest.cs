#nullable enable
using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Weapons.GunSmoke;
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
///     What feeds a gun, for the guns this fork re-fed: the Hristov takes a magazine and a chamber, and nothing else feeds it: one pull of the trigger is one round, for the
///         public rifle and for the private Field Commander's, which once carried a second ammo provider of its own.
/// </summary>
public sealed class KsHristovMagazineTest : GameTest
{
    private static readonly EntProtoId Human = "MobHuman";

    private static readonly EntProtoId AntiMaterielCartridge = "CartridgeAntiMateriel";
    private const string ChamberSlot = "gun_chamber";

    private static readonly EntProtoId Minigun = "WeaponMinigun";
    private static readonly EntProtoId BoxCartridge = "KsCartridgeHeavyRifle";
    private static readonly EntProtoId MinigunCartridge = "CartridgeMinigun";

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
            var chamber = SEntMan.SpawnEntity(AntiMaterielCartridge, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            Assert.That(SEntMan.System<ItemSlotsSystem>().TryInsert(gun, ChamberSlot, chamber, user: null),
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

    /// <summary>
    ///     The Hristov isn't a <c>BaseWeaponSniper</c> child any more, so it gets the smoke from its own base.
    /// </summary>
    [Test]
    public void HristovHasFiringSmoke()
    {
        Assert.That(SProtoMan.Index(new EntProtoId(PublicHristov)).TryGetComponent<KsGunFiringSmokeComponent>(out _, Server.EntMan.ComponentFactory));
    }

    /// <summary>
    ///     The .308 box's cartridge goes into the minigun, and fires the bullet its own belt does.
    /// </summary>
    [Test]
    public async Task HeavyRifleBoxFeedsTheMinigun()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var coordinates = new EntityCoordinates(testMap.Grid, 0.5f, 0.5f);
            var minigun = SEntMan.SpawnEntity(Minigun, coordinates);
            var boxCartridge = SEntMan.SpawnEntity(BoxCartridge, coordinates);
            var minigunCartridge = SEntMan.SpawnEntity(MinigunCartridge, coordinates);

            var provider = SEntMan.GetComponent<BallisticAmmoProviderComponent>(minigun);
            Assert.That(provider.Whitelist, Is.Not.Null, "A provider without a whitelist can't be refilled from a box.");

            var whitelistSystem = SEntMan.System<Content.Shared.Whitelist.EntityWhitelistSystem>();
            Assert.That(whitelistSystem.IsWhitelistPass(provider.Whitelist, boxCartridge), "The box's round doesn't fit.");
            Assert.That(whitelistSystem.IsWhitelistPass(provider.Whitelist, minigunCartridge), "The belt's own round doesn't fit.");

            Assert.That(SEntMan.GetComponent<CartridgeAmmoComponent>(boxCartridge).Prototype,
                Is.EqualTo(SEntMan.GetComponent<CartridgeAmmoComponent>(minigunCartridge).Prototype),
                "The box's round fires a different bullet from the minigun's own.");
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
