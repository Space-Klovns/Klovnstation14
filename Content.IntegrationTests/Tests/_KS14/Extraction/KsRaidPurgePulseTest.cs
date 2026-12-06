#nullable enable
using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Hazards;
using Content.Server._KS14.Extraction.Purge;
using Content.Server._KS14.Extraction.Rule;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Purge;
using Content.Shared._KS14.Light;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Mobs.Systems;
using NUnit.Framework;
using Robust.Server.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The server's side of the purge (mechanism tests, on a sequence and a rule of their own): the pulse's damage
///         spreads from the origin at the sequence's speed, and the bus lights take each lead-up stage's look, and give
///         it back, as the end time moves.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidPurgeLightsSystem))]
public sealed class KsRaidPurgePulseTest : GameTest
{
    private readonly EntProtoId _rule = "KsTestExtractionRulePurgeWave";
    private readonly EntProtoId _mob = KsRaidTestPrototypes.Ids.MobId;
    private readonly EntProtoId _busLight = "KsTestRaidBusLight";
    private readonly ProtoId<DamageTypePrototype> _purgeDamageType = "Heat";

    private const float GenerationCapSeconds = 120f;
    private const float WaitCapSeconds = 40f;

    // A mob walking or being moved between a hit and the check.
    private const float Slack = 1f;

    public override PoolSettings PoolSettings => new() { DummyTicker = false, Dirty = true };

    // The purge is slow (4 tiles/s) and long (30 s), and each hit kills, so who dies when says where the front was. Its
    //     damage is a type nothing else on the raid map deals.
    [TestPrototypes]
    private const string Prototypes = @"
- type: ksRaidPurgeSequence
  id: KsTestRaidPurgeWaveSequence
  stages:
  - remaining: 8
    lights:
      pulse:
        period: 1
        minimum: 0.5
  - remaining: 4
    lights:
      color: '#ff0000'
      energyFactor: 2
  pulse:
    speed: 4
    waveColor: '#ff4020a0'
    waveWidth: 3
    waveDistortion: 0.4
    flashColor: '#ffffffc0'
    flashTime: 0.8
    passKick: 1.5
    passSound:
      path: /Audio/Effects/radpulse1.ogg
    passStaticIntensity: 1

- type: entity
  parent: BaseGameRule
  id: KsTestExtractionRulePurgeWave
  components:
  - type: KsExtractionRule
    firstRaidDelay: 0
    collapseGrace: 30
    purgeDamage:
      types:
        Heat: 200
    purgeDamageInterval: 0.25
    roundEndCountdown: 600
    extractionPoint: KsTestRaidBeacon
    raids:
    - duration: 600
      themes:
      - KsTestRaidTheme
  - type: KsRaidPurgePresentation
    sequence: KsTestRaidPurgeWaveSequence
";

    private async Task<(EntityUid RuleUid, EntityUid RaidMapUid)> EnterRaid()
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);
        var raidMapUid = SComp<KsExtractionRuleComponent>(ruleUid).RaidMapUid!.Value;
        await Server.WaitPost(() => KsRaidTestHelpers.SleepNpcs(Pair, raidMapUid));
        return (ruleUid, raidMapUid);
    }

    private async Task SetTimeRemaining(EntityUid ruleUid, TimeSpan remaining)
    {
        await Server.WaitPost(() => Assert.That(
            Server.System<KsExtractionRuleSystem>().TrySetTimeRemaining((ruleUid, SComp<KsExtractionRuleComponent>(ruleUid)), remaining), Is.True));
        await Pair.RunTicksSync(2);
    }

    [Test]
    public async Task DamageFollowsTheFront()
    {
        var (ruleUid, raidMapUid) = await EnterRaid();
        var purgeSystem = Server.System<KsRaidPurgeSystem>();
        var mobStateSystem = Server.System<MobStateSystem>();
        var timing = Server.ResolveDependency<IGameTiming>();

        EntityUid nearUid = default, farUid = default, outerUid = default;
        float farDistance = 0f, reach = 0f;
        await Server.WaitPost(() =>
        {
            var clock = SComp<KsRaidPurgeClockComponent>(raidMapUid);
            var origin = purgeSystem.GetOrigin(clock).Position;
            reach = clock.Reach;
            Assert.That(reach, Is.GreaterThan(8f), "precondition: the facility should be big enough to tell near from far");
            farDistance = reach * 0.75f;
            nearUid = SEntMan.SpawnEntity(_mob, new MapCoordinates(origin + new Vector2(1f, 0f), SComp<TransformComponent>(raidMapUid).MapID));
            farUid = SEntMan.SpawnEntity(_mob, new MapCoordinates(origin + new Vector2(farDistance, 0f), SComp<TransformComponent>(raidMapUid).MapID));
            // Out in space past the facility's far corner: reached when the front has covered the facility.
            outerUid = SEntMan.SpawnEntity(_mob, new MapCoordinates(origin + new Vector2(0f, reach * 3f), SComp<TransformComponent>(raidMapUid).MapID));
        });

        await SetTimeRemaining(ruleUid, TimeSpan.Zero);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Collapsing, WaitCapSeconds);

        // Only the purge's own damage type: the theme's decoherence hurts a mob far out too.
        bool Hurt(EntityUid uid) => Server.System<DamageableSystem>().GetAllDamage(uid).DamageDict.GetValueOrDefault(_purgeDamageType) > 0;
        float DistanceFromOrigin(EntityUid uid) => (Server.System<TransformSystem>().GetWorldPosition(uid) - purgeSystem.GetOrigin(SComp<KsRaidPurgeClockComponent>(raidMapUid)).Position).Length();
        float Radius() => purgeSystem.GetFrontRadius(SComp<KsRaidPurgeClockComponent>(raidMapUid), timing.CurTime) ?? 0f;

        var tickCap = KsRaidTestHelpers.SecondsToTicks(Pair, WaitCapSeconds);
        var nearDiedFirst = false;
        for (var tick = 0; tick < tickCap && !(mobStateSystem.IsDead(farUid) && mobStateSystem.IsDead(outerUid)); tick++)
        {
            await Pair.RunTicksSync(1);
            await Server.WaitAssertion(() =>
            {
                var radius = Radius();
                // Where the mob is now: the theme's decoherence can relocate a mob, so its spawn point says nothing.
                if (Hurt(farUid))
                    Assert.That(DistanceFromOrigin(farUid), Is.LessThanOrEqualTo(radius + Slack), "the far mob should be unharmed until the front reaches it");
                if (Hurt(outerUid))
                    Assert.That(DistanceFromOrigin(outerUid), Is.LessThanOrEqualTo(radius + Slack), "a mob past the facility's far corner should be unharmed until the front has covered the facility");
                if (mobStateSystem.IsDead(nearUid) && !Hurt(farUid))
                    nearDiedFirst = true;
            });
        }

        Assert.Multiple(() =>
        {
            Assert.That(nearDiedFirst, Is.True, "the mob near the origin should die while the far one is still unharmed");
            Assert.That(mobStateSystem.IsDead(farUid), Is.True, "the front should reach the far mob");
            Assert.That(mobStateSystem.IsDead(outerUid), Is.True, "once the front has covered the facility, everything on the map is in it");
        });
    }

    [Test]
    public async Task LightsFollowTheEndTime()
    {
        var (ruleUid, raidMapUid) = await EnterRaid();

        EntityUid lightUid = default;
        Color ownColor = default;
        float ownEnergy = 0f;
        bool ownEnabled = false;
        await Server.WaitPost(() =>
        {
            var origin = Server.System<KsRaidPurgeSystem>().GetOrigin(SComp<KsRaidPurgeClockComponent>(raidMapUid));
            lightUid = SEntMan.SpawnEntity(_busLight, origin);
            var light = SComp<PointLightComponent>(lightUid);
            ownColor = light.Color;
            ownEnergy = light.Energy;
            ownEnabled = light.Enabled;
        });
        await Pair.RunTicksSync(2);

        // Before every stage: as it is.
        await AssertLight("before the lead-up", pulsing: false, ownColor, ownEnergy);

        await SetTimeRemaining(ruleUid, TimeSpan.FromSeconds(6));
        await AssertLight("in the pulsing stage", pulsing: true, ownColor, ownEnergy);

        await SetTimeRemaining(ruleUid, TimeSpan.FromSeconds(3));
        await AssertLight("in the red stage", pulsing: false, Color.Red, ownEnergy * 2f);

        // Moved back out of every stage (an abort): its own look again, nothing latched.
        await SetTimeRemaining(ruleUid, TimeSpan.FromSeconds(100));
        await AssertLight("after the end moved back out", pulsing: false, ownColor, ownEnergy);
        Assert.That(SEntMan.HasComponent<KsAlarmLitComponent>(lightUid), Is.False, "nothing should hold the light any more");

        async Task AssertLight(string when, bool pulsing, Color color, float energy)
        {
            await Server.WaitAssertion(() =>
            {
                var light = SComp<PointLightComponent>(lightUid);
                Assert.Multiple(() =>
                {
                    Assert.That(SEntMan.HasComponent<KsPulsingLightComponent>(lightUid), Is.EqualTo(pulsing), $"pulsing {when}");
                    Assert.That(light.Color, Is.EqualTo(color), $"colour {when}");
                    Assert.That(light.Energy, Is.EqualTo(energy).Within(0.001f), $"energy {when}");
                    Assert.That(light.Enabled, Is.EqualTo(ownEnabled), $"a light that is out should stay out, and one on stay on, {when}");
                });
            });
        }
    }
}
