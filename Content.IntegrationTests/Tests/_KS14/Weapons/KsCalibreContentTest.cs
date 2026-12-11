#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Weapons.GunSmoke;
using Content.Shared.Lathe;
using Content.Shared.Lathe.Prototypes;
using Content.Shared.Research.Prototypes;
using Content.Shared.Store;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared.FixedPoint;
using Robust.Shared.Map;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Weapons;

/// <summary>
///     That the content of the calibre work is set up: the partials keep upstream's data and add ours, and the .308 box
///         feeds the minigun. These test live prototypes on purpose: the prototypes are what is under test.
/// </summary>
public sealed class KsCalibreContentTest : GameTest
{
    private static readonly ProtoId<LatheRecipePackPrototype> SecurityAmmo = "SecurityAmmoStatic";
    private static readonly ProtoId<LatheRecipePackPrototype> SyndicateAmmo = "SyndicateAmmoStatic";
    private static readonly ProtoId<LatheRecipePackPrototype> ScienceWeapons = "ScienceWeapons";
    private static readonly ProtoId<LatheRecipePackPrototype> AutolatheAmmo = "KsAutolatheAmmoStatic";
    private static readonly ProtoId<ListingPrototype> DeagleListing = "UplinkKsPistolDeagle";
    private static readonly ProtoId<LatheRecipePrototype> TemperatureGun = "WeaponTemperatureGun";
    private static readonly ProtoId<LatheRecipePrototype> LaserCarbine = "WeaponLaserCarbineProjectile";
    private static readonly ProtoId<LatheRecipePrototype> UpstreamSecurityRecipe = "MagazineBoxRifle";
    private static readonly ProtoId<LatheRecipePrototype> UpstreamSyndicateRecipe = "MagazineBoxAntiMateriel";
    private static readonly ProtoId<LatheRecipePrototype> UpstreamScienceRecipe = "WeaponForceGun";
    private static readonly ProtoId<LatheRecipePrototype> OurSecurityRecipe = "KsMagazineBoxHeavyRifle";
    private static readonly ProtoId<LatheRecipePrototype> OurSyndicateRecipe = "KsMagazineAntiMateriel";

    private static readonly EntProtoId Autolathe = "Autolathe";
    private static readonly EntProtoId Hristov = "WeaponSniperHristov";
    private static readonly EntProtoId Minigun = "WeaponMinigun";
    private static readonly EntProtoId BoxCartridge = "KsCartridgeHeavyRifle";
    private static readonly EntProtoId MinigunCartridge = "CartridgeMinigun";

    [Test]
    public void LathePacksKeepUpstreamRecipesAndAddOurs()
    {
        foreach (var protoMan in new[] { SProtoMan, CProtoMan })
        {
            Assert.Multiple(() =>
            {
                Assert.That(protoMan.Index(SecurityAmmo).Recipes, Does.Contain(UpstreamSecurityRecipe.Id).And.Contain(OurSecurityRecipe.Id));
                Assert.That(protoMan.Index(SyndicateAmmo).Recipes, Does.Contain(UpstreamSyndicateRecipe.Id).And.Contain(OurSyndicateRecipe.Id));

                // Science: the temperature gun only. The lethal lasers stay on the secfab.
                var science = protoMan.Index(ScienceWeapons).Recipes;
                Assert.That(science, Does.Contain(UpstreamScienceRecipe.Id).And.Contain(TemperatureGun.Id));
                Assert.That(science, Does.Not.Contain(LaserCarbine.Id));
            });
        }
    }

    /// <summary>
    ///     The autolathe stays on the ore silo, and prints loose rounds only once emagged.
    /// </summary>
    [Test]
    public void AutolatheKeepsSiloAndLooseRoundsAreEmagOnly()
    {
        var autolathe = SProtoMan.Index(Autolathe);
        Assert.That(autolathe.TryGetComponent<Content.Shared.Materials.OreSilo.OreSiloClientComponent>(out _, Server.EntMan.ComponentFactory), "Lost its silo link.");
        Assert.That(autolathe.TryGetComponent<LatheComponent>(out var lathe, Server.EntMan.ComponentFactory));
        Assert.That(autolathe.TryGetComponent<EmagLatheRecipesComponent>(out var emag, Server.EntMan.ComponentFactory));

        Assert.That(lathe!.StaticPacks, Does.Not.Contain(AutolatheAmmo), "Loose rounds are on the unemagged autolathe.");
        Assert.That(emag!.EmagStaticPacks, Does.Contain(AutolatheAmmo), "Loose rounds are not on the emagged autolathe.");
    }

    [Test]
    public void DeagleIsAThirtySixTelecrystalRareDiscount()
    {
        var listing = SProtoMan.Index(DeagleListing);
        Assert.Multiple(() =>
        {
            Assert.That(listing.Cost.Values.Single(), Is.EqualTo(FixedPoint2.New(36)));
            Assert.That(listing.DiscountCategory?.Id, Is.EqualTo("rareDiscounts"));
        });
    }

    /// <summary>
    ///     The Hristov isn't a <c>BaseWeaponSniper</c> child any more, so the smoke partial names it.
    /// </summary>
    [Test]
    public void HristovHasFiringSmoke()
    {
        Assert.That(SProtoMan.Index(Hristov).TryGetComponent<KsGunFiringSmokeComponent>(out _, Server.EntMan.ComponentFactory));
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
}
