using Content.IntegrationTests.Fixtures;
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
                AssertPack(protoMan, SyndicateAmmoStatic, UpstreamSyndicateRecipe, KsSyndicateRecipe);
                AssertPack(protoMan, ScienceWeapons, UpstreamScienceRecipe, KsScienceRecipe);
            });
        }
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
