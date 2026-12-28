#nullable enable
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Damage.SelfHealing;
using Content.Shared._KS14.Damage.SelfHealing;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Damage;

/// <summary>
///     Something that heals itself does so at its rate, whatever the types, until nothing is left.
/// </summary>
[TestOf(typeof(KsSelfHealingSystem))]
public sealed class KsSelfHealingTest : GameTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestNotSelfHealing
  components:
  - type: Damageable
  - type: Injurable

- type: entity
  id: KsTestSelfHealing
  parent: KsTestNotSelfHealing
  components:
  - type: KsSelfHealing
    healPerSecond: 4
";

    private static readonly ProtoId<DamageTypePrototype> Slash = "Slash";
    private static readonly ProtoId<DamageTypePrototype> Heat = "Heat";

    private readonly EntProtoId _notHealing = "KsTestNotSelfHealing";
    private readonly EntProtoId _healing = "KsTestSelfHealing";

    [Test]
    public async Task HealsAtItsRateUntilNothingIsLeft()
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid healingUid = default;
        EntityUid controlUid = default;

        await Server.WaitPost(() =>
        {
            healingUid = SEntMan.SpawnEntity(_healing, testMap.GridCoords);
            controlUid = SEntMan.SpawnEntity(_notHealing, testMap.GridCoords);
            Hurt(healingUid);
            Hurt(controlUid);
        });

        await RunSeconds(2.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Total(healingUid), Is.EqualTo(FixedPoint2.New(12)), "two seconds' worth should have healed");
            Assert.That(Total(controlUid), Is.EqualTo(FixedPoint2.New(20)), "without the component nothing heals");
        });

        await RunSeconds(4f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Total(healingUid), Is.EqualTo(FixedPoint2.Zero), "it should have healed fully");
            Assert.That(SEntMan.HasComponent<KsActiveSelfHealingComponent>(healingUid), Is.False, "it is still being updated with nothing to heal");
            Hurt(healingUid);
        });

        await RunSeconds(1.5f);
        await Server.WaitAssertion(() => Assert.That(Total(healingUid), Is.EqualTo(FixedPoint2.New(16)), "it should heal again when hurt again"));
    }

    /// <summary>
    ///     Given it while already hurt, something heals without having to be hurt again.
    /// </summary>
    [Test]
    public async Task HealsWhatWasAlreadyHurt()
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid uid = default;
        await Server.WaitPost(() =>
        {
            uid = SEntMan.SpawnEntity(_notHealing, testMap.GridCoords);
            Hurt(uid);
            SEntMan.AddComponent<KsSelfHealingComponent>(uid);
        });

        await RunSeconds(2.5f);
        await Server.WaitAssertion(() => Assert.That(Total(uid), Is.LessThan(FixedPoint2.New(20)), "it never started healing"));
    }

    private void Hurt(EntityUid uid)
    {
        var damage = new DamageSpecifier();
        damage.DamageDict[Slash] = 5;
        damage.DamageDict[Heat] = 15;
        SEntMan.System<DamageableSystem>().ChangeDamage(uid, damage, ignoreResistances: true);
    }

    private FixedPoint2 Total(EntityUid uid) => SEntMan.System<DamageableSystem>().GetTotalDamage(uid);
}
