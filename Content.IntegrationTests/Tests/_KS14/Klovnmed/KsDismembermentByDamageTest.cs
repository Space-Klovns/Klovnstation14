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
            damage.DamageDict[component.DamageProtoId] = FixedPoint2.New(component.AccumulatedDamageThreshold + component.DeltaDamageThreshold);

            Assert.DoesNotThrow(() =>
                SEntMan.System<DamageableSystem>().ChangeDamage(victimUid, damage, ignoreResistances: true, origin: attackerUid),
                "damage from a deleted attacker must still be dealt");
            Assert.That(LimbCount(victimUid, component), Is.LessThan(limbsBefore), "and take a limb off");
        });
    }

    private int LimbCount(EntityUid uid, DismembermentByDamageComponent component)
    {
        return SEntMan.GetComponent<BodyComponent>(uid).PresentOrganCategories.Keys.Count(component.OrganCategories.Contains);
    }
}
