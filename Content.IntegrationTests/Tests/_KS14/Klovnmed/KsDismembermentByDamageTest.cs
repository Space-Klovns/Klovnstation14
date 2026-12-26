#nullable enable
using System.Linq;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Klovnmed.DismembermentByDamage;
using Content.Shared.Body;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Klovnmed;

/// <summary>
///     Enough damage takes a limb off, whatever became of who dealt it.
/// </summary>
[TestOf(typeof(DismembermentByDamageSystem))]
public sealed class KsDismembermentByDamageTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private static readonly EntProtoId Human = "MobHuman";

    /// <summary>
    ///     Someone deleted while the spear they threw is still in the air is the origin of damage all the same.
    /// </summary>
    [Test]
    public async Task ADeletedAttackerStillTakesALimbOff()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var victimUid = SEntMan.SpawnEntity(Human, testMap.GridCoords);
            var attackerUid = SEntMan.SpawnEntity(null, testMap.GridCoords);
            SEntMan.DeleteEntity(attackerUid);

            var component = SEntMan.GetComponent<DismembermentByDamageComponent>(victimUid);
            var limbsBefore = LimbCount(victimUid, component);
            var damage = new DamageSpecifier();
            damage.DamageDict[component.DamageTypes.First()] = FixedPoint2.New(component.AccumulatedDamageThreshold + component.DeltaDamageThreshold);

            Assert.DoesNotThrow(() =>
                SEntMan.System<DamageableSystem>().ChangeDamage(victimUid, damage, ignoreResistances: true, origin: attackerUid),
                "damage from a deleted attacker must still be dealt");
            Assert.That(LimbCount(victimUid, component), Is.LessThan(limbsBefore), "and take a limb off");
        });
    }

    /// <summary>
    ///     A hit short of the threshold takes nothing off a fresh body, and a limb off a badly damaged one.
    /// </summary>
    [Test]
    public async Task ADamagedBodyLosesLimbsToSmallerHits()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var freshUid = SEntMan.SpawnEntity(Human, testMap.GridCoords);
            var weakenedUid = SEntMan.SpawnEntity(Human, testMap.GridCoords);
            var component = SEntMan.GetComponent<DismembermentByDamageComponent>(freshUid);
            var damageableSystem = SEntMan.System<DamageableSystem>();
            var dismembermentSystem = SEntMan.System<DismembermentByDamageSystem>();
            var limbs = LimbCount(freshUid, component);

            // Weakens, without building up towards a dismemberment itself.
            var weakening = new DamageSpecifier();
            weakening.DamageDict[component.WeakeningDamageTypes.Except(component.DamageTypes).First()] = FixedPoint2.New(component.WeakeningEnd);
            damageableSystem.ChangeDamage(weakenedUid, weakening, ignoreResistances: true);
            Assert.That(LimbCount(weakenedUid, component), Is.EqualTo(limbs), "precondition: weakening the body takes nothing off");
            Assert.That(dismembermentSystem.GetThresholdMultiplier(weakenedUid), Is.EqualTo(component.MinimumThresholdMultiplier));

            foreach (var type in component.DamageTypes)
            {
                var hit = new DamageSpecifier();
                hit.DamageDict[type] = FixedPoint2.New(component.AccumulatedDamageThreshold * (1f + component.MinimumThresholdMultiplier) / 2f);

                var hitFreshUid = SEntMan.SpawnEntity(Human, testMap.GridCoords);
                damageableSystem.ChangeDamage(hitFreshUid, hit, ignoreResistances: true);
                Assert.That(LimbCount(hitFreshUid, component), Is.EqualTo(limbs), $"{type} took a limb off a fresh body");
            }

            var weakenedHit = new DamageSpecifier();
            weakenedHit.DamageDict[component.DamageTypes.Last()] = FixedPoint2.New(component.AccumulatedDamageThreshold * (1f + component.MinimumThresholdMultiplier) / 2f);
            damageableSystem.ChangeDamage(weakenedUid, weakenedHit, ignoreResistances: true);
            Assert.That(LimbCount(weakenedUid, component), Is.LessThan(limbs), "the same hit left a weakened body whole");
        });
    }

    /// <summary>
    ///     The threshold holds up to where it starts to fall, never rises on the way down, and stops at its floor.
    /// </summary>
    [Test]
    public void ThresholdFallsAlongACurve()
    {
        var component = new DismembermentByDamageComponent();
        var previous = DismembermentByDamageSystem.EvaluateThresholdMultiplier(component, component.WeakeningStart);
        Assert.That(previous, Is.EqualTo(1f));

        const int steps = 20;
        for (var i = 1; i <= steps; i++)
        {
            var damage = component.WeakeningStart + (component.WeakeningEnd - component.WeakeningStart) * i / steps;
            var multiplier = DismembermentByDamageSystem.EvaluateThresholdMultiplier(component, damage);
            Assert.That(multiplier, Is.LessThan(previous), $"at {damage} damage");
            previous = multiplier;
        }

        Assert.That(previous, Is.EqualTo(component.MinimumThresholdMultiplier));
        Assert.That(DismembermentByDamageSystem.EvaluateThresholdMultiplier(component, component.WeakeningEnd * 2f), Is.EqualTo(previous));
    }

    private int LimbCount(EntityUid uid, DismembermentByDamageComponent component)
    {
        return SEntMan.GetComponent<BodyComponent>(uid).PresentOrganCategories.Keys.Count(component.OrganCategories.Contains);
    }
}
