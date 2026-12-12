using Content.IntegrationTests.Fixtures;
using Content.Shared.Lathe;
using Content.Shared.Materials.OreSilo;
using Content.Shared.Lathe.Prototypes;
using Content.Shared.Research.Prototypes;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Lathe;

/// <summary>
///     The fork adds recipes to upstream's lathe packs with partials (Prototypes/_KS14/Recipes/Lathes/Partials). A pack must
///         keep upstream's recipes and gain ours: a partial that stopped applying looks like the unmodified pack.
/// </summary>
public sealed class KsLathePackPartialsTest : GameTest
{
    private static readonly ProtoId<LatheRecipePackPrototype> SecurityAmmoStatic = "SecurityAmmoStatic";
    private static readonly ProtoId<LatheRecipePackPrototype> SyndicateAmmoStatic = "SyndicateAmmoStatic";
    private static readonly ProtoId<LatheRecipePackPrototype> ScienceWeapons = "ScienceWeapons";

    private static readonly ProtoId<LatheRecipePackPrototype> AutolatheAmmoStatic = "KsAutolatheAmmoStatic";
    private static readonly ProtoId<LatheRecipePrototype> LaserCarbine = "WeaponLaserCarbineProjectile";
    private static readonly ProtoId<LatheRecipePrototype> KsHeavyRifleBoxRecipe = "KsMagazineBoxHeavyRifle";
    private static readonly EntProtoId Autolathe = "Autolathe";

    private static readonly ProtoId<LatheRecipePrototype> UpstreamSecurityRecipe = "MagazineBoxPistol";
    private static readonly ProtoId<LatheRecipePrototype> KsSecurityRecipe = "KsMagazineBox57x28";
    private static readonly ProtoId<LatheRecipePrototype> UpstreamSyndicateRecipe = "MagazineBoxAntiMateriel";
    private static readonly ProtoId<LatheRecipePrototype> KsSyndicateRecipe = "KsMagazineAntiMateriel";
    private static readonly ProtoId<LatheRecipePrototype> UpstreamScienceRecipe = "WeaponForceGun";
    private static readonly ProtoId<LatheRecipePrototype> KsScienceRecipe = "WeaponTemperatureGun";

    [Test]
    public void PacksKeepUpstreamRecipesAndGainOurs()
    {
        // The client builds the lathe UI from the pack, so both sides.
        foreach (var protoMan in new[] { SProtoMan, CProtoMan })
        {
            Assert.Multiple(() =>
            {
                AssertPack(protoMan, SecurityAmmoStatic, UpstreamSecurityRecipe, KsSecurityRecipe);
                AssertPack(protoMan, SecurityAmmoStatic, UpstreamSecurityRecipe, KsHeavyRifleBoxRecipe);
                AssertPack(protoMan, SyndicateAmmoStatic, UpstreamSyndicateRecipe, KsSyndicateRecipe);
                AssertPack(protoMan, ScienceWeapons, UpstreamScienceRecipe, KsScienceRecipe);

                // Science gets the temperature gun only: the lethal lasers stay on the secfab.
                Assert.That(protoMan.Index(ScienceWeapons).Recipes, Does.Not.Contain(LaserCarbine));
            });
        }
    }

    /// <summary>
    ///     The autolathe keeps its ore silo link, and prints loose rounds only once emagged.
    /// </summary>
    [Test]
    public void AutolatheKeepsSiloAndLooseRoundsAreEmagOnly()
    {
        var autolathe = SProtoMan.Index(Autolathe);
        Assert.That(autolathe.TryGetComponent<OreSiloClientComponent>(out _, Server.EntMan.ComponentFactory), "Lost its silo link.");
        Assert.That(autolathe.TryGetComponent<LatheComponent>(out var lathe, Server.EntMan.ComponentFactory));
        Assert.That(autolathe.TryGetComponent<EmagLatheRecipesComponent>(out var emag, Server.EntMan.ComponentFactory));

        Assert.That(lathe!.StaticPacks, Does.Not.Contain(AutolatheAmmoStatic), "Loose rounds are on the unemagged autolathe.");
        Assert.That(emag!.EmagStaticPacks, Does.Contain(AutolatheAmmoStatic), "Loose rounds are not on the emagged autolathe.");
        Assert.That(emag.EmagStaticPacks, Does.Contain(SecurityAmmoStatic), "Lost upstream's emag packs.");
    }

    private static void AssertPack(IPrototypeManager protoMan,
        ProtoId<LatheRecipePackPrototype> pack,
        ProtoId<LatheRecipePrototype> upstream,
        ProtoId<LatheRecipePrototype> ours)
    {
        var recipes = protoMan.Index(pack).Recipes;
        Assert.That(recipes, Does.Contain(upstream), $"{pack} lost an upstream recipe");
        Assert.That(recipes, Does.Contain(ours), $"{pack} didn't gain ours");
    }
}
