#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.EntityEffects.Effects;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Chemistry.EntitySystems;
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

    private static readonly ProtoId<DamageTypePrototype>[] DamageTypes = ["Blunt", "Asphyxiation", "Poison"];

    [Test]
    public async Task RandomEffectAppliesExactlyOne()
    {
        var map = await Pair.CreateTestMap();

        await Server.WaitAssertion(() =>
        {
            var effect = new KsRandomEffect
            {
                Effects = DamageTypes.Select(type => (EntityEffect) new HealthChange
                {
                    Damage = new() { DamageDict = { [type] = FixedPoint2.New(2) } },
                }).ToArray(),
            };

            var damageable = Server.System<DamageableSystem>();
            var seen = new HashSet<string>();
            for (var i = 0; i < 20; i++)
            {
                var human = SEntMan.SpawnEntity("MobHuman", map.GridCoords);
                Server.System<SharedEntityEffectsSystem>().ApplyEffect(human, effect);

                var damaged = DamageTypes.Where(type => damageable.GetAllDamage((human, SComp<DamageableComponent>(human))).DamageDict.GetValueOrDefault(type) > 0).ToList();
                Assert.That(damaged, Has.Count.EqualTo(1), "A random effect must apply exactly one of its effects.");
                seen.Add(damaged[0]);
            }

            // Twenty picks from three always differ in practice; one type every time means it isn't picking.
            Assert.That(seen, Has.Count.GreaterThan(1), "A random effect must not always pick the same effect.");
        });
    }

    [Test]
    public async Task HemorrhinolStaysInTheBloodWhileBleedingDoublesLoss()
    {
        var map = await Pair.CreateTestMap();
        EntityUid human = default;

        await Server.WaitAssertion(() =>
        {
            human = SEntMan.SpawnEntity("MobHuman", map.GridCoords);
            var bloodstream = SComp<BloodstreamComponent>(human);
            var solutions = Server.System<SharedSolutionContainerSystem>();
            Assert.That(solutions.TryGetSolution(human, bloodstream.BloodSolutionName, out var blood, out var bloodSolution), Is.True);
            Assert.That(solutions.TryAddReagent(blood!.Value, "Hemorrhinol", FixedPoint2.New(10)), Is.True);
            var volumeBefore = bloodSolution!.Volume;

            Assert.That(Server.System<SharedBloodstreamSystem>().TryBleedOut((human, bloodstream), FixedPoint2.New(100)), Is.True);

            Assert.That(bloodSolution.Volume, Is.LessThan(volumeBefore), "Bleeding must still take blood.");
            Assert.That(bloodSolution.GetTotalPrototypeQuantity("Hemorrhinol"), Is.EqualTo(FixedPoint2.New(10)),
                "Bleeding must not take hemorrhinol out of the blood.");
        });

        await Pair.RunTicksSync(2 * Server.ResolveDependency<IGameTiming>().TickRate);

        await Server.WaitAssertion(() =>
            Assert.That(Server.System<StatusEffectsSystem>().HasStatusEffect(human, "KsStatusEffectHemorrhageSevere"), Is.True,
                "Hemorrhinol in the blood must double blood loss."));
    }
}
