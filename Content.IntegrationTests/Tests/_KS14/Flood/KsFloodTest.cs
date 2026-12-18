using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Pair;
using Content.Server._KS14.Flood;
using Content.Server.NPC.HTN;
using Content.Shared._KS14.Flood;
using Content.Shared.Buckle;
using Content.Shared.CombatMode;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Weapons.Melee;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

[TestFixture]
[TestOf(typeof(KsFloodSystem))]
public sealed class KsFloodTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private static readonly EntProtoId Infector = "KsFloodInfector";
    private static readonly EntProtoId Human = "MobHuman";
    private static readonly EntProtoId Overseer = "KsFloodOverseer";
    private static readonly EntProtoId Constructor = "KsFloodConstructor";

    [Test]
    public async Task LivingHostCanShakeOffInfector()
    {
        var map = await Pair.CreateTestMap();
        EntityUid human = default;
        EntityUid infector = default;
        await Server.WaitAssertion(() =>
        {
            human = SSpawnAtPosition(Human, map.GridCoords.Offset(new Vector2(0.7f, 0.5f)));
            infector = SSpawnAtPosition(Infector, map.GridCoords.Offset(new Vector2(0.3f, 0.5f)));
            SEntMan.RemoveComponent<HTNComponent>(infector);
            SEntMan.System<SharedCombatModeSystem>().SetInCombatMode(infector, true);
            var weapon = SComp<MeleeWeaponComponent>(infector);
            Assert.That(SEntMan.System<SharedMeleeWeaponSystem>().AttemptLightAttack(
                infector, infector, weapon, human), Is.True);
            Assert.That(SEntMan.System<SharedBuckleSystem>().IsBuckled(infector), Is.True);
            Assert.That(SComp<KsFloodFormComponent>(infector).ConvertAt, Is.Null);
            Assert.That(SComp<KsFloodHostComponent>(human).ResistAction, Is.Not.Null);

            var resist = new KsFloodResistEvent { Performer = human };
            SEntMan.EventBus.RaiseLocalEvent(human, resist);
            Assert.That(resist.Handled, Is.True);
            Assert.That(SEntMan.System<SharedBuckleSystem>().IsBuckled(infector), Is.False);
        });

        await Pair.RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<KsFloodHostComponent>(human), Is.False);
            Assert.That(SComp<KsFloodFormComponent>(infector).Host, Is.Null);
        });
    }

    [Test]
    public async Task OverseerDeathBlocksNewlySpawnedSuccessor()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var overseer = SSpawnAtPosition(Overseer, map.GridCoords);
            var first = SSpawnAtPosition(Constructor, map.GridCoords);
            Assert.That(SComp<KsFloodFormComponent>(first).Silenced, Is.False);
            SEntMan.System<MobStateSystem>().ChangeMobState(overseer, MobState.Dead);
            Assert.That(SComp<KsFloodFormComponent>(first).Silenced, Is.True);

            var candidate = SSpawnAtPosition(Constructor, map.GridCoords);
            Assert.That(SComp<KsFloodFormComponent>(candidate).Silenced, Is.True);
            var promote = new KsFloodActionEvent { Performer = candidate, Ability = FloodAbility.Overseer };
            SEntMan.EventBus.RaiseLocalEvent(candidate, promote);
            Assert.That(promote.Handled, Is.False);
            Assert.That(SEntMan.IsQueuedForDeletion(candidate), Is.False);
        });
    }

    [Test]
    public async Task UnbucklingCancelsCorpseConversion()
    {
        var map = await Pair.CreateTestMap();
        EntityUid human = default;
        EntityUid infector = default;
        await Server.WaitPost(() =>
        {
            human = SSpawnAtPosition(Human, map.GridCoords.Offset(new Vector2(0.7f, 0.5f)));
            infector = SSpawnAtPosition(Infector, map.GridCoords.Offset(new Vector2(0.3f, 0.5f)));
            SEntMan.RemoveComponent<HTNComponent>(infector);
            SEntMan.System<MobStateSystem>().ChangeMobState(human, MobState.Dead);
        });

        await Pair.RunTicksSync(Server.Timing.TickRate);
        await Server.WaitAssertion(() =>
        {
            var parasite = SComp<KsFloodFormComponent>(infector);
            Assert.That(parasite.Host, Is.EqualTo(human));
            Assert.That(parasite.ConvertAt, Is.Not.Null);
            SEntMan.System<SharedBuckleSystem>().Unbuckle(infector, null);
            Assert.That(parasite.Host, Is.Null);
            Assert.That(parasite.ConvertAt, Is.Null);
        });

        await Pair.RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<KsFloodHostComponent>(human), Is.False);
            Assert.That(SEntMan.System<MobStateSystem>().IsDead(human), Is.True);
        });
    }

    [Test]
    public async Task SwarmPreservesWoundsAndLosesMembers()
    {
        var map = await Pair.CreateTestMap();
        EntityUid first = default;
        EntityUid second = default;
        FixedPoint2 unitHealth = default;
        var thresholds = SEntMan.System<MobThresholdSystem>();
        var damage = SEntMan.System<DamageableSystem>();
        await Server.WaitPost(() =>
        {
            first = SSpawnAtPosition(Infector, map.GridCoords.Offset(new Vector2(0.3f, 0.5f)));
            second = SSpawnAtPosition(Infector, map.GridCoords.Offset(new Vector2(0.7f, 0.5f)));
            SEntMan.RemoveComponent<HTNComponent>(first);
            SEntMan.RemoveComponent<HTNComponent>(second);
            SComp<KsFloodFormComponent>(first).NextMerge = TimeSpan.Zero;
            SComp<KsFloodFormComponent>(second).NextMerge = TimeSpan.Zero;
            unitHealth = thresholds.GetThresholdForState(first, MobState.Dead);
            damage.SetDamage(first, new DamageSpecifier { DamageDict = { ["Blunt"] = unitHealth * 0.4f } });
        });

        await Pair.RunTicksSync(Server.Timing.TickRate);
        EntityUid swarm = default;
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(first), Is.Not.EqualTo(SEntMan.EntityExists(second)));
            swarm = SEntMan.EntityExists(first) ? first : second;
            Assert.That(SComp<KsFloodFormComponent>(swarm).Members, Is.EqualTo(2));
            Assert.That(thresholds.GetThresholdForState(swarm, MobState.Dead), Is.EqualTo(unitHealth * 2));
            Assert.That(damage.GetTotalDamage(swarm), Is.EqualTo(unitHealth * 0.4f));
            damage.SetDamage(swarm, new DamageSpecifier { DamageDict = { ["Blunt"] = unitHealth } });
        });

        await Pair.RunTicksSync(Server.Timing.TickRate);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<KsFloodFormComponent>(swarm).Members, Is.EqualTo(1));
            Assert.That(thresholds.GetThresholdForState(swarm, MobState.Dead), Is.EqualTo(unitHealth));
            Assert.That(damage.GetTotalDamage(swarm), Is.EqualTo(FixedPoint2.Zero));
            Assert.That(SEntMan.System<MobStateSystem>().IsAlive(swarm), Is.True);
        });
    }
}
