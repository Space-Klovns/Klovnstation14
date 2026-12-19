#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Content.Server._KS14.Minigames;
using Content.Server._KS14.Minigames.Deathmatch;
using Content.Server._KS14.Minigames.Modifiers;
using Content.Server._KS14.Minigames.Modifiers.Effects;
using Content.Server.Explosion.EntitySystems;
using Content.IntegrationTests.Tests._KS14.Minigames.Deathmatch;
using Content.Shared._KS14.Minigames;
using Content.Shared._KS14.Minigames.Deathmatch;
using Content.Shared._KS14.Minigames.Modifiers;
using Content.Shared._KS14.Minigames.Modifiers.Effects;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Stunnable;
using Content.Shared.Weapons.Ranged.Components;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Minigames.Modifiers;

/// <summary>The health and death modifiers on a real clone or a test body.</summary>
[TestFixture]
[TestOf(typeof(KsModifierVitalsSystem))]
public sealed class KsModifierVitalsTest : KsDeathmatchModifierTestBase
{
    [Test]
    public async Task HealthMultipliesThresholds()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(1, map);

        EntityUid body = default;
        await Server.WaitPost(() =>
        {
            var host = fighters[0].Session;
            Assert.That(Lobbies.Create(host, DeathmatchType, out var lobby), Is.Null);
            Assert.That(Lobbies.SetSetting(host, KsDeathmatchSystem.MapOption, Arena), Is.Null);
            Assert.That(Lobbies.SetModifier(host, Health, true, 2f), Is.Null);

            body = SEntMan.SpawnAtPosition(ThresholdMob, map.GridCoords);
            Modifiers.ApplyToPlayer(lobby, body);
        });

        await Server.WaitAssertion(() =>
        {
            var thresholds = SEntMan.GetComponent<MobThresholdsComponent>(body);
            Assert.That(thresholds.Thresholds[FixedPoint2.New(200)], Is.EqualTo(MobState.Critical),
                "the old Dead threshold now reads Critical");
            Assert.That(thresholds.Thresholds[FixedPoint2.New(400)], Is.EqualTo(MobState.Dead),
                "the Dead threshold is doubled");
        });
    }

    [Test]
    public async Task TenacityNoCrit()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(1, map);

        EntityUid body = default;
        await Server.WaitPost(() =>
        {
            var host = fighters[0].Session;
            Assert.That(Lobbies.Create(host, DeathmatchType, out var lobby), Is.Null);
            Assert.That(Lobbies.SetSetting(host, KsDeathmatchSystem.MapOption, Arena), Is.Null);
            Assert.That(Lobbies.SetModifier(host, Tenacity, true, 1f), Is.Null);

            body = SEntMan.SpawnAtPosition(ThresholdMob, map.GridCoords);
            Modifiers.ApplyToPlayer(lobby, body);
        });

        await Server.WaitAssertion(() =>
        {
            var thresholds = SEntMan.GetComponent<MobThresholdsComponent>(body);
            Assert.That(thresholds.Thresholds[FixedPoint2.New(200)], Is.EqualTo(MobState.Dead),
                "the Critical threshold is set to the Dead threshold");
            Assert.That(SEntMan.HasComponent<SlowOnDamageComponent>(body), Is.False, "the pain slowdown is removed");
        });
    }

    [Test]
    public async Task NoKnockdownBlocksStun()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(2, map);
        await StartMatchWith(fighters, (NoKnockdown, 1f));

        await Server.WaitAssertion(() =>
        {
            var stun = SEntMan.System<SharedStunSystem>();
            Assert.That(stun.TryUpdateStunDuration(CloneOf(fighters[0]), TimeSpan.FromSeconds(2)), Is.False,
                "the stun is refused");
        });
    }

    [Test]
    public async Task ExplosiveDeathExplodes()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(2, map);
        await StartMatchWith(fighters, (ExplosiveDeath, 1f));

        var clone = CloneOf(fighters[0]);
        EntityUid neighbor = default;
        await Server.WaitPost(() =>
        {
            var coordinates = SEntMan.GetComponent<TransformComponent>(clone).Coordinates.Offset(new System.Numerics.Vector2(1f, 0f));
            neighbor = SEntMan.SpawnAtPosition(DamageableMob, coordinates);
        });

        await Kill(clone);
        await Pair.RunTicksSync(10);

        await Server.WaitAssertion(() =>
        {
            var damage = SEntMan.System<DamageableSystem>().GetTotalDamage(neighbor);
            Assert.That(damage, Is.GreaterThan(FixedPoint2.Zero), "the death explosion damages a neighbour");
        });
    }

    [Test]
    public async Task RegenHealsTheWoundTaken()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(1, map);

        const float rate = 2f;
        var wound = FixedPoint2.New(rate * 10);
        EntityUid body = default;
        var delay = System.TimeSpan.Zero;
        await Server.WaitPost(() =>
        {
            var host = fighters[0].Session;
            Assert.That(Lobbies.Create(host, DeathmatchType, out var lobby), Is.Null);
            Assert.That(Lobbies.SetModifier(host, Regen, true, rate), Is.Null);

            body = SEntMan.SpawnAtPosition(DamageableMob, map.GridCoords);
            Modifiers.ApplyToPlayer(lobby, body);
            delay = SEntMan.GetComponent<KsModifierRegenComponent>(body).Delay;

            // One damage type only, as a gunshot is: the whole heal must land on it.
            var piercing = new DamageSpecifier(SProtoMan.Index(Piercing), wound);
            Assert.That(SEntMan.System<DamageableSystem>().TryChangeDamage(body, piercing), Is.True, "the body is wounded");
        });

        // Past the delay, then at least one heal.
        await RunSeconds(delay.TotalSeconds + 1.5);

        await Server.WaitAssertion(() =>
        {
            var damage = SEntMan.System<DamageableSystem>().GetAllDamage(body).DamageDict[Piercing];
            Assert.That(wound - damage, Is.GreaterThanOrEqualTo(FixedPoint2.New(rate)),
                "each heal takes the full rate off the one damaged type, not a share of its group");
        });
    }

    private readonly ProtoId<DamageTypePrototype> Piercing = "Piercing";
}
