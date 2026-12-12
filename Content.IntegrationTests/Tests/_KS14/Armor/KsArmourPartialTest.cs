#nullable enable
using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Armor;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Clothing;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Armor;

/// <summary>
///     The fork's armour balance lives in <c>Clothing/Armor/Partials/armour.yml</c>, merged into upstream's suits. A
///         partial that stopped applying looks exactly like the unmodified suit, so each case checks the fork's values
///         <i>and</i> what upstream's prototype keeps.
/// </summary>
public sealed class KsArmourPartialTest : GameTest
{
    private static readonly EntProtoId SalvageSuit = "ClothingOuterHardsuitSalvage";
    private static readonly EntProtoId GoliathSuit = "ClothingOuterHardsuitGoliath";
    private static readonly EntProtoId SantaSuit = "ClothingOuterHardsuitSanta";
    private static readonly EntProtoId BasicVest = "ClothingOuterArmorBasic";

    private static readonly ProtoId<DamageTypePrototype> Blunt = "Blunt";
    private static readonly ProtoId<DamageTypePrototype> Piercing = "Piercing";
    private static readonly ProtoId<DamageTypePrototype> Cold = "Cold";
    private static readonly ProtoId<DamageTypePrototype> Radiation = "Radiation";
    private static readonly ProtoId<DamageTypePrototype> Caustic = "Caustic";

    private ArmorComponent Armor(EntProtoId id)
    {
        Assert.That(SProtoMan.Index(id).TryComp<ArmorComponent>(out var armor, SEntMan.ComponentFactory), $"{id} has no Armor.");
        return armor!;
    }

    [Test]
    public async Task SalvageSuitMergesForkValuesIntoUpstreamsArmour()
    {
        await Pair.Server.WaitAssertion(() =>
        {
            var armor = Armor(SalvageSuit).Modifiers;
            var suit = SProtoMan.Index(SalvageSuit);
            Assert.That(suit.TryComp<ClothingSpeedModifierComponent>(out var speedModifier, SEntMan.ComponentFactory), "The suit lost its speed modifier.");

            using (Assert.EnterMultipleScope())
            {
                // The fork's: flats upstream has none of, a rebalanced coefficient, a softer slowdown.
                Assert.That(armor.FlatReductions.GetValueOrDefault(Blunt), Is.GreaterThan(0f), "The partial's flat reduction did not apply.");
                Assert.That(armor.FlatReductions.GetValueOrDefault(Radiation), Is.GreaterThan(0f), "The partial's flat reduction did not apply.");
                Assert.That(armor.Coefficients[Piercing], Is.EqualTo(0.65f), "The partial's coefficient did not apply.");
                Assert.That(speedModifier!.WalkModifier, Is.EqualTo(0.8f), "The partial's speed modifier did not apply.");

                // Upstream's, untouched by the partial.
                Assert.That(armor.Coefficients.GetValueOrDefault(Cold, 1f), Is.LessThan(1f), "The suit lost upstream's cold resistance.");
                Assert.That(armor.Coefficients.GetValueOrDefault(Radiation, 1f), Is.LessThan(1f), "The suit lost upstream's radiation resistance.");
            }
        });
    }

    [Test]
    public async Task PartialRemovesWhatTheForkDropped()
    {
        await Pair.Server.WaitAssertion(() =>
        {
            var goliath = Armor(GoliathSuit).Modifiers;
            var santa = Armor(SantaSuit).Modifiers;

            using (Assert.EnterMultipleScope())
            {
                Assert.That(goliath.Coefficients.ContainsKey(Caustic), Is.False, "Goliath keeps upstream's caustic coefficient the fork removed.");
                Assert.That(goliath.FlatReductions.GetValueOrDefault(Caustic), Is.GreaterThan(0f), "Goliath lost the fork's caustic flat.");

                Assert.That(santa.FlatReductions, Is.Empty, "Santa's suit keeps the flat the fork removed.");
                Assert.That(santa.Coefficients.GetValueOrDefault(Piercing, 1f), Is.LessThan(1f), "Santa's suit lost upstream's piercing coefficient.");
            }
        });
    }

    [Test]
    public async Task ChildrenInheritTheMergedArmour()
    {
        await Pair.Server.WaitAssertion(() =>
        {
            var child = Armor(BasicVest).Modifiers;

            using (Assert.EnterMultipleScope())
            {
                Assert.That(child.FlatReductions.GetValueOrDefault(Blunt), Is.GreaterThan(0f), "A child of the base vest does not inherit the partial's flats.");
                Assert.That(child.Coefficients.GetValueOrDefault(Blunt, 1f), Is.LessThan(1f), "A child of the base vest lost upstream's coefficients.");
            }
        });
    }
}
