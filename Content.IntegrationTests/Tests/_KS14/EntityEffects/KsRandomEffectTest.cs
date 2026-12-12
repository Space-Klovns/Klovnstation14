#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.EntityEffects.Effects;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.EntityEffects;
using Content.Shared.EntityEffects.Effects.Damage;
using Content.Shared.FixedPoint;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.EntityEffects;

/// <summary>
///     A random effect applies exactly one of its effects.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRandomEffect))]
public sealed class KsRandomEffectTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Dirty = true };

    private static readonly ProtoId<DamageTypePrototype>[] DamageTypes = ["Blunt", "Asphyxiation", "Poison"];
    private static readonly ProtoId<DamageTypePrototype>[] FirstPickTypes = ["Blunt", "Slash"];
    private static readonly ProtoId<DamageTypePrototype>[] SecondPickTypes = ["Heat", "Cold"];
    private static readonly EntProtoId HumanPrototype = "MobHuman";

    private static KsRandomEffect RandomDamage(IEnumerable<ProtoId<DamageTypePrototype>> types, int seed)
    {
        return new KsRandomEffect
        {
            Seed = seed,
            Effects = types.Select(type => (EntityEffect) new HealthChange
            {
                Damage = new() { DamageDict = { [type] = FixedPoint2.New(2) } },
            }).ToArray(),
        };
    }

    [Test]
    public async Task RandomEffectAppliesExactlyOne()
    {
        var map = await Pair.CreateTestMap();

        await Server.WaitAssertion(() =>
        {
            var effect = RandomDamage(DamageTypes, seed: 0);

            var damageable = Server.System<DamageableSystem>();
            var seen = new HashSet<string>();
            for (var i = 0; i < 20; i++)
            {
                var human = SEntMan.SpawnEntity(HumanPrototype, map.GridCoords);
                Server.System<SharedEntityEffectsSystem>().ApplyEffect(human, effect);

                var damaged = DamageTypes.Where(type => damageable.GetAllDamage((human, SComp<DamageableComponent>(human))).DamageDict.GetValueOrDefault(type) > 0).ToList();
                Assert.That(damaged, Has.Count.EqualTo(1), "A random effect must apply exactly one of its effects.");
                seen.Add(damaged[0]);
            }

            // Twenty picks from three always differ in practice; one type every time means it isn't picking.
            Assert.That(seen, Has.Count.GreaterThan(1), "A random effect must not always pick the same effect.");
        });
    }

    /// <summary>
    ///     Two random effects on one body in one tick pick independently when their seeds differ, and alike when they
    ///         don't, so the seed is what tells them apart.
    /// </summary>
    [Test]
    public async Task RandomEffectsWithDifferentSeedsPickApart()
    {
        var map = await Pair.CreateTestMap();

        await Server.WaitAssertion(() =>
        {
            var damageable = Server.System<DamageableSystem>();
            var effects = Server.System<SharedEntityEffectsSystem>();

            // Which of its two effects each applied, 0 or 1, on a fresh body each time.
            (int First, int Second) Picks(int firstSeed, int secondSeed)
            {
                var human = SEntMan.SpawnEntity(HumanPrototype, map.GridCoords);
                effects.ApplyEffect(human, RandomDamage(FirstPickTypes, firstSeed));
                effects.ApplyEffect(human, RandomDamage(SecondPickTypes, secondSeed));
                var damage = damageable.GetAllDamage((human, SComp<DamageableComponent>(human))).DamageDict;
                return (damage.GetValueOrDefault(FirstPickTypes[1]) > 0 ? 1 : 0, damage.GetValueOrDefault(SecondPickTypes[1]) > 0 ? 1 : 0);
            }

            var differed = false;
            for (var i = 0; i < 20; i++)
            {
                var same = Picks(1, 1);
                Assert.That(same.First, Is.EqualTo(same.Second), "Random effects with the same seed pick alike in one tick.");
                var apart = Picks(1, 2);
                differed |= apart.First != apart.Second;
            }

            Assert.That(differed, Is.True, "Random effects with different seeds must not always pick alike.");
        });
    }
}
