#nullable enable
using System.Linq;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Klovnmed.DismembermentByDamage;
using Content.Shared.Body;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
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
    private static readonly ProtoId<DamageTypePrototype> Heat = "Heat";
    private static readonly ProtoId<DamageTypePrototype> Piercing = "Piercing";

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
            Assert.That(component.DamageTypes, Does.Not.Contain(Heat), "precondition: heat only weakens");

            // Weakens, without building up towards a dismemberment itself.
            var weakening = new DamageSpecifier();
            weakening.DamageDict[Heat] = FixedPoint2.New(component.AccumulatedWeakening.End);
            damageableSystem.ChangeDamage(weakenedUid, weakening, ignoreResistances: true);
            Assert.That(LimbCount(weakenedUid, component), Is.EqualTo(limbs), "precondition: weakening the body takes nothing off");
            Assert.That(dismembermentSystem.GetWeakeningDamage(weakenedUid), Is.GreaterThanOrEqualTo(component.AccumulatedWeakening.End), "precondition: it is fully weakened");
            Assert.That(SEntMan.IsQueuedForDeletion(weakenedUid), Is.False, "precondition: it is still in one piece");

            foreach (var type in component.DamageTypes)
            {
                var hit = new DamageSpecifier();
                hit.DamageDict[type] = FixedPoint2.New(component.AccumulatedDamageThreshold * (1f + component.AccumulatedWeakening.MinimumMultiplier) / 2f);

                var hitFreshUid = SEntMan.SpawnEntity(Human, testMap.GridCoords);
                damageableSystem.ChangeDamage(hitFreshUid, hit, ignoreResistances: true);
                Assert.That(LimbCount(hitFreshUid, component), Is.EqualTo(limbs), $"{type} took a limb off a fresh body");
            }

            var weakenedHit = new DamageSpecifier();
            weakenedHit.DamageDict[component.DamageTypes.Last()] = FixedPoint2.New(component.AccumulatedDamageThreshold * (1f + component.AccumulatedWeakening.MinimumMultiplier) / 2f);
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
        var weakening = new KsDismembermentWeakening();
        var previous = weakening.Evaluate(weakening.Start);
        Assert.That(previous, Is.EqualTo(1f));

        const int steps = 20;
        for (var i = 1; i <= steps; i++)
        {
            var damage = weakening.Start + (weakening.End - weakening.Start) * i / steps;
            var multiplier = weakening.Evaluate(damage);
            Assert.That(multiplier, Is.LessThan(previous), $"at {damage} damage");
            previous = multiplier;
        }

        Assert.That(previous, Is.EqualTo(weakening.MinimumMultiplier));
        Assert.That(weakening.Evaluate(weakening.End * 2f), Is.EqualTo(previous));
    }

    /// <summary>
    ///     However fast the bullets come, someone unarmoured is dead well before they lose a limb to them.
    /// </summary>
    [Test]
    public async Task BeingShotDeadCostsNoLimb()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var victimUid = SEntMan.SpawnEntity(Human, testMap.GridCoords);
            var component = SEntMan.GetComponent<DismembermentByDamageComponent>(victimUid);
            var limbs = LimbCount(victimUid, component);
            var lethalDamage = (float)SEntMan.System<MobThresholdSystem>().GetThresholdForState(victimUid, MobState.Dead);

            // All in one tick, so nothing decays; each hit is one that counts. A quarter over, as nobody stops on the last bullet.
            var bullet = new DamageSpecifier();
            bullet.DamageDict[Piercing] = FixedPoint2.New(component.DeltaDamageThreshold + 5f);
            for (var dealt = 0f; dealt < lethalDamage * 1.25f; dealt += component.DeltaDamageThreshold + 5f)
            {
                SEntMan.System<DamageableSystem>().ChangeDamage(victimUid, bullet, ignoreResistances: true);
            }

            Assert.That(SEntMan.System<MobStateSystem>().IsDead(victimUid), "precondition: it kills");
            Assert.That(LimbCount(victimUid, component), Is.EqualTo(limbs), "it took a limb off too");
        });
    }

    /// <summary>
    ///     Hits that together take a limb off don't when there is time between them.
    /// </summary>
    [Test]
    public async Task HitsSpacedApartDontAddUp()
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid quickUid = default;
        EntityUid slowUid = default;
        DismembermentByDamageComponent component = default!;
        var hit = new DamageSpecifier();
        var limbs = 0;

        await Server.WaitAssertion(() =>
        {
            quickUid = SEntMan.SpawnEntity(Human, testMap.GridCoords);
            slowUid = SEntMan.SpawnEntity(Human, testMap.GridCoords);
            component = SEntMan.GetComponent<DismembermentByDamageComponent>(slowUid);
            limbs = LimbCount(slowUid, component);
            hit.DamageDict[Piercing] = FixedPoint2.New(component.AccumulatedDamageThreshold * 0.6f);

            Hit(quickUid);
            Hit(quickUid);
            Hit(slowUid);
            Assert.That(LimbCount(quickUid, component), Is.LessThan(limbs), "two at once should be enough");
        });

        await RunSeconds(5f);
        await Server.WaitAssertion(() =>
        {
            Hit(slowUid);
            Assert.That(LimbCount(slowUid, component), Is.EqualTo(limbs), "the first hit should have faded");
        });

        void Hit(EntityUid uid) => SEntMan.System<DamageableSystem>().ChangeDamage(uid, hit, ignoreResistances: true);
    }

    /// <summary>
    ///     A body weak enough to have its parts hacked off easily is no weaker against ordinary hits yet.
    /// </summary>
    [Test]
    public async Task OrdinaryHitsHaveACurveOfTheirOwn()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var victimUid = SEntMan.SpawnEntity(Human, testMap.GridCoords);
            var component = SEntMan.GetComponent<DismembermentByDamageComponent>(victimUid);
            var limbs = LimbCount(victimUid, component);
            var hitDamage = component.AccumulatedDamageThreshold * component.Weakening.MinimumMultiplier + component.DeltaDamageThreshold;

            var weakening = new DamageSpecifier();
            weakening.DamageDict[Heat] = FixedPoint2.New(component.Weakening.End);
            var hit = new DamageSpecifier();
            hit.DamageDict[Piercing] = FixedPoint2.New(hitDamage);
            SEntMan.System<DamageableSystem>().ChangeDamage(victimUid, weakening, ignoreResistances: true);
            SEntMan.System<DamageableSystem>().ChangeDamage(victimUid, hit, ignoreResistances: true);

            Assert.That(SEntMan.System<DismembermentByDamageSystem>().GetThresholdMultiplier(victimUid), Is.EqualTo(component.Weakening.MinimumMultiplier), "precondition: its parts are at their easiest to hack off");
            Assert.That(LimbCount(victimUid, component), Is.EqualTo(limbs), "an ordinary hit went by the wrong curve");
        });
    }

    private int LimbCount(EntityUid uid, DismembermentByDamageComponent component)
    {
        return SEntMan.GetComponent<BodyComponent>(uid).PresentOrganCategories.Keys.Count(component.OrganCategories.Contains);
    }
}
