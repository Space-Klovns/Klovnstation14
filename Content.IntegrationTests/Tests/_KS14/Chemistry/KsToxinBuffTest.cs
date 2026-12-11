#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.EntityEffects.Effects;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.EntityEffects;
using Content.Shared.EntityEffects.Effects.Damage;
using Content.Shared.FixedPoint;
using Content.Shared.StatusEffectNew;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._KS14.Chemistry;

/// <summary>
///     A random effect applies exactly one of its effects. A reagent that stays in the blood isn't lost by bleeding, and
///         hemorrhinol keeps its blood loss doubled while it lasts.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRandomEffect))]
public sealed class KsToxinBuffTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: reagent
  id: KsTestStaysInBloodReagent
  name: reagent-name-nothing
  desc: reagent-desc-nothing
  physicalDesc: reagent-physical-desc-nothing
  ksStaysInBlood: true

- type: reagent
  id: KsTestBledReagent
  name: reagent-name-nothing
  desc: reagent-desc-nothing
  physicalDesc: reagent-physical-desc-nothing
";

    private static readonly ProtoId<DamageTypePrototype>[] DamageTypes = ["Blunt", "Asphyxiation", "Poison"];
    private static readonly ProtoId<DamageTypePrototype>[] FirstPickTypes = ["Blunt", "Slash"];
    private static readonly ProtoId<DamageTypePrototype>[] SecondPickTypes = ["Heat", "Cold"];
    private static readonly EntProtoId HumanPrototype = "MobHuman";
    private static readonly ProtoId<ReagentPrototype> HemorrhinolReagent = "Hemorrhinol";
    private static readonly EntProtoId SevereHemorrhageStatusEffect = "KsStatusEffectHemorrhageSevere";
    private readonly ProtoId<ReagentPrototype> _staysInBloodReagent = "KsTestStaysInBloodReagent";
    private readonly ProtoId<ReagentPrototype> _bledReagent = "KsTestBledReagent";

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

    [Test]
    public async Task ReagentThatStaysInTheBloodIsNotBledOut()
    {
        var map = await Pair.CreateTestMap();

        await Server.WaitAssertion(() =>
        {
            var human = SEntMan.SpawnEntity(HumanPrototype, map.GridCoords);
            var bloodstream = SComp<BloodstreamComponent>(human);
            var solutions = Server.System<SharedSolutionContainerSystem>();
            Assert.That(solutions.TryGetSolution(human, bloodstream.BloodSolutionName, out var blood, out var bloodSolution), Is.True);
            Assert.That(solutions.TryAddReagent(blood!.Value, _staysInBloodReagent, FixedPoint2.New(10)), Is.True);
            Assert.That(solutions.TryAddReagent(blood.Value, _bledReagent, FixedPoint2.New(10)), Is.True);
            var volumeBefore = bloodSolution!.Volume;

            Assert.That(Server.System<SharedBloodstreamSystem>().TryBleedOut((human, bloodstream), FixedPoint2.New(100)), Is.True);

            Assert.That(bloodSolution.Volume, Is.LessThan(volumeBefore), "Bleeding must still take blood.");
            Assert.That(bloodSolution.GetTotalPrototypeQuantity(_bledReagent), Is.LessThan(FixedPoint2.New(10)),
                "Bleeding takes other reagents with the blood.");
            Assert.That(bloodSolution.GetTotalPrototypeQuantity(_staysInBloodReagent), Is.EqualTo(FixedPoint2.New(10)),
                "Bleeding must not take a reagent that stays in the blood.");
        });
    }

    /// <summary>
    ///     Hemorrhinol, as set up in its prototype: it stays in the blood, and doubles blood loss while it is there.
    /// </summary>
    [Test]
    public async Task HemorrhinolStaysInTheBloodAndDoublesLoss()
    {
        var map = await Pair.CreateTestMap();
        EntityUid human = default;

        await Server.WaitAssertion(() =>
        {
            human = SEntMan.SpawnEntity(HumanPrototype, map.GridCoords);
            var bloodstream = SComp<BloodstreamComponent>(human);
            var solutions = Server.System<SharedSolutionContainerSystem>();
            Assert.That(solutions.TryGetSolution(human, bloodstream.BloodSolutionName, out var blood, out var bloodSolution), Is.True);
            Assert.That(solutions.TryAddReagent(blood!.Value, HemorrhinolReagent, FixedPoint2.New(10)), Is.True);

            Assert.That(Server.System<SharedBloodstreamSystem>().TryBleedOut((human, bloodstream), FixedPoint2.New(100)), Is.True);
            Assert.That(bloodSolution!.GetTotalPrototypeQuantity(HemorrhinolReagent), Is.EqualTo(FixedPoint2.New(10)),
                "Bleeding must not take hemorrhinol out of the blood.");
        });

        await Pair.RunTicksSync(2 * Server.ResolveDependency<IGameTiming>().TickRate);

        await Server.WaitAssertion(() =>
            Assert.That(Server.System<StatusEffectsSystem>().HasStatusEffect(human, SevereHemorrhageStatusEffect), Is.True,
                "Hemorrhinol in the blood must double blood loss."));
    }
}
