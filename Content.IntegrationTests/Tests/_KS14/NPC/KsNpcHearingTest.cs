#nullable enable
using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.Components;
using Content.Server.Explosion.EntitySystems;
using Content.Shared._KS14.CCVar;
using Content.Shared.Explosion;
using Robust.Shared.Configuration;
using Content.Server._KS14.NPC.Hearing;
using Content.Server._KS14.NPC.Squad;
using Content.Server._KS14.NPC.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     <see cref="NpcHearingComponent"/>: how far an NPC hears a disturbance (a gunshot), through what, and how many squads
///         answer one. Heard is the disturbance waiting in its sensors, which is all that ever sends it anywhere: HTN is off,
///         so nothing takes it out again.
/// </summary>
[TestFixture]
[TestOf(typeof(NpcSensorSystem))]
public sealed class KsNpcHearingTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    // Not static: test prototypes, which the YAML linter does not know.
    private readonly EntProtoId _plainMob = "KsHearingTestMobPlain";
    private readonly EntProtoId _halfReachMob = "KsHearingTestMobHalfReach";
    private readonly EntProtoId _muffledMob = "KsHearingTestMobMuffled";
    private readonly EntProtoId _leashedMob = "KsHearingTestMobLeashed";
    private readonly EntProtoId _leashedHearingMob = "KsHearingTestMobLeashedHearing";
    private readonly EntProtoId _cappedLonerMob = "KsHearingTestMobCappedLoner";
    private readonly EntProtoId _cappedSquadMob = "KsHearingTestMobCappedSquad";
    private readonly EntProtoId _onePlaceMob = "KsHearingTestMobOnePlace";
    private readonly EntProtoId _hearingMob = "KsHearingTestMobHearing";
    private readonly ProtoId<ExplosionPrototype> _explosion = "KsHearingTestExplosion";
    private readonly EntProtoId _wall = TestWall;

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsSquadTestMobSyndicate
  id: KsHearingTestMobPlain
  components:
  - type: NpcSquadMember
    canLead: false

- type: entity
  parent: KsHearingTestMobPlain
  id: KsHearingTestMobHearing
  components:
  - type: NpcHearing

- type: explosion
  id: KsHearingTestExplosion
  damagePerIntensity:
    types:
      Heat: 1

- type: entity
  parent: KsHearingTestMobPlain
  id: KsHearingTestMobHalfReach
  components:
  - type: NpcHearing
    rangeFactor: 0.5

- type: entity
  parent: KsHearingTestMobPlain
  id: KsHearingTestMobMuffled
  components:
  - type: NpcHearing
    occludedRangeFactor: 0.5

- type: entity
  parent: KsHearingTestMobPlain
  id: KsHearingTestMobLeashed
  components:
  - type: NpcHome
    hearingLeash: 5

- type: entity
  parent: KsHearingTestMobLeashed
  id: KsHearingTestMobLeashedHearing
  components:
  - type: NpcHearing

- type: entity
  parent: KsHearingTestMobPlain
  id: KsHearingTestMobCappedLoner
  components:
  - type: NpcHearing
    maxRespondingSquads: 2
    claimTime: 1

- type: entity
  parent: KsHearingTestMobPlain
  id: KsHearingTestMobOnePlace
  components:
  - type: NpcHearing
    maxRespondingSquads: 1
    claimRadius: 10
    claimTime: 30

- type: entity
  parent: KsSquadTestMobSyndicate
  id: KsHearingTestMobCappedSquad
  components:
  - type: NpcHearing
    maxRespondingSquads: 1
";

    /// <summary>
    ///     Without <see cref="NpcHearingComponent"/> or a home, an NPC hears every disturbance within its range, walls or
    ///         not, as it always has: the Field Commander's operatives have neither.
    /// </summary>
    [Test]
    public async Task TestWithoutHearingAllInRangeIsHeardThroughWalls()
    {
        var scene = await SetUp();
        EntityUid insideUid = default;
        EntityUid outsideUid = default;

        await Pair.Server.WaitPost(() =>
        {
            WallColumn(scene, x: 2);
            insideUid = Spawn(scene, _plainMob, 14f, 0f);
            outsideUid = Spawn(scene, _plainMob, 16f, 0f);
        });

        await Pair.RunTicksSync(5);

        await Pair.Server.WaitAssertion(() =>
        {
            scene.SensorSystem.DoDisturbance(scene.Source, 15f);

            Assert.Multiple(() =>
            {
                Assert.That(Heard(scene, insideUid), "one without hearing of its own should hear a disturbance within its range, through a wall");
                Assert.That(Heard(scene, outsideUid), Is.False, "nor beyond it");
            });
        });
    }

    /// <summary>
    ///     An explosion queued is heard as a gunshot is: by one with hearing out of its sight, behind a wall, within the range
    ///         its intensity gives, and not by one beyond it.
    /// </summary>
    [Test]
    public async Task TestAQueuedExplosionIsHeardWithinItsRange()
    {
        var scene = await SetUp();
        EntityUid nearUid = default;
        EntityUid farUid = default;
        const float intensity = 10f;
        var configurationManager = Pair.Server.ResolveDependency<IConfigurationManager>();
        var range = System.Math.Min(
            configurationManager.GetCVar(KsCCVars.NpcExplosionHearingRange) +
            configurationManager.GetCVar(KsCCVars.NpcExplosionHearingRangePerIntensity) * intensity,
            configurationManager.GetCVar(KsCCVars.NpcExplosionHearingRangeMax));
        const float epicenterX = -18f;

        await Pair.Server.WaitPost(() =>
        {
            WallColumn(scene, x: -15);
            nearUid = Spawn(scene, _hearingMob, epicenterX + 6f, 0f);
            farUid = Spawn(scene, _hearingMob, 18f, 0f);
        });

        await Pair.RunTicksSync(5);

        await Pair.Server.WaitAssertion(() =>
        {
            Assert.That(range, Is.LessThan(18f - epicenterX), "the test's own setup: the far one is beyond the range");

            var epicenter = scene.TransformSystem.ToMapCoordinates(scene.At(epicenterX, 0f));
            scene.EntManager.System<ExplosionSystem>().QueueExplosion(epicenter, _explosion, intensity, slope: 1f, maxTileIntensity: 10f, cause: null);

            Assert.Multiple(() =>
            {
                Assert.That(Heard(scene, nearUid), "one behind a wall, within the range, should hear the explosion");
                Assert.That(Heard(scene, farUid), Is.False, "one beyond the range should not");
            });

            // On no map at all: nothing to hear, and nothing logged as an error.
            ClearHeard(scene, [nearUid, farUid]);
            scene.EntManager.System<ExplosionSystem>().QueueExplosion(MapCoordinates.Nullspace, _explosion, intensity, slope: 1f, maxTileIntensity: 10f, cause: null);
            Assert.That(Heard(scene, nearUid), Is.False, "an explosion on no map should be heard by nobody");
        });
    }

    /// <summary>
    ///     <see cref="NpcHearingComponent.RangeFactor"/>: it hears that share of a sound's range, and nothing further off.
    /// </summary>
    [Test]
    public async Task TestReachIsAShareOfTheRange()
    {
        var scene = await SetUp();
        EntityUid nearUid = default;
        EntityUid farUid = default;
        const float radius = 10f;
        float reach = default;

        await Pair.Server.WaitPost(() =>
        {
            nearUid = Spawn(scene, _halfReachMob, 0f, 2f);
            farUid = Spawn(scene, _halfReachMob, 0f, -2f);
            reach = radius * scene.EntManager.GetComponent<NpcHearingComponent>(nearUid).RangeFactor;

            scene.TransformSystem.SetCoordinates(nearUid, scene.At(reach - 0.5f, 0f));
            scene.TransformSystem.SetCoordinates(farUid, scene.At(-(reach + 0.5f), 0f));
        });

        await Pair.RunTicksSync(1);

        await Pair.Server.WaitAssertion(() =>
        {
            scene.SensorSystem.DoDisturbance(scene.Source, radius);

            Assert.Multiple(() =>
            {
                Assert.That(Heard(scene, nearUid), $"half a tile within its reach of {reach} tiles, it should hear");
                Assert.That(Heard(scene, farUid), Is.False, $"half a tile beyond its reach of {reach} tiles, it should not, though within the sound's {radius}");
            });
        });
    }

    /// <summary>
    ///     <see cref="NpcHearingComponent.OccludedRangeFactor"/>: with no line of sight to the sound, a wall in the way, it
    ///         hears only that share of its reach. A disturbance waiting for it from somewhere else does not let one through.
    /// </summary>
    [Test]
    public async Task TestWallsMuffle()
    {
        var scene = await SetUp();
        EntityUid openUid = default;
        EntityUid farBehindUid = default;
        EntityUid nearBehindUid = default;
        const float radius = 16f;

        await Pair.Server.WaitPost(() =>
        {
            WallColumn(scene, x: -2);
            openUid = Spawn(scene, _muffledMob, 12f, 0f);
            farBehindUid = Spawn(scene, _muffledMob, -12f, 0f);
            nearBehindUid = Spawn(scene, _muffledMob, -6f, 0f);
        });

        await Pair.RunTicksSync(5);

        await Pair.Server.WaitAssertion(() =>
        {
            var hearingComponent = scene.EntManager.GetComponent<NpcHearingComponent>(openUid);
            var occludedReach = radius * hearingComponent.RangeFactor * hearingComponent.OccludedRangeFactor;
            Assert.That(occludedReach, Is.InRange(6f, 12f), "the test's own setup: one behind the wall within it, one beyond");

            scene.SensorSystem.DoDisturbance(scene.Source, radius);

            Assert.Multiple(() =>
            {
                Assert.That(Heard(scene, openUid), "in the open, it should hear as far as its reach");
                Assert.That(Heard(scene, farBehindUid), Is.False, "behind a wall, as far off, it should not");
                Assert.That(Heard(scene, nearBehindUid), "behind a wall but near, it should");
            });

            // A shot heard a moment ago, from somewhere it could hear: no way through the wall for this one.
            var earlierCoordinates = scene.At(-12f, 3f);
            scene.SensorsOf(farBehindUid).AggregatedEffects[NpcSensorSystem.DisturbanceCoordinatesSensorKey] = earlierCoordinates;
            scene.SensorSystem.DoDisturbance(scene.Source, radius);

            Assert.That(scene.SensorsOf(farBehindUid).AggregatedEffects[NpcSensorSystem.DisturbanceCoordinatesSensorKey], Is.EqualTo(earlierCoordinates),
                "one waiting on a disturbance from elsewhere should still not hear this one through the wall");
        });
    }

    /// <summary>
    ///     <see cref="Content.Server._KS14.NPC.Home.NpcHomeComponent.HearingLeash"/>: nothing further than it from where the
    ///         NPC was posted is heard, with <see cref="NpcHearingComponent"/> or without.
    /// </summary>
    [Test]
    public async Task TestNothingHeardBeyondTheHearingLeash()
    {
        var scene = await SetUp();
        var listeners = new List<EntityUid>();
        EntityUid unleashedUid = default;

        await Pair.Server.WaitPost(() =>
        {
            listeners.Add(Spawn(scene, _leashedMob, 0f, 2f));
            listeners.Add(Spawn(scene, _leashedHearingMob, 0f, -2f));
            unleashedUid = Spawn(scene, _plainMob, 0f, 4f);
        });

        await Pair.RunTicksSync(1);

        await Pair.Server.WaitAssertion(() =>
        {
            // Seven tiles east is more than five from either home; two east is within it.
            scene.SensorSystem.DoDisturbance(scene.At(7f, 0f), 15f);

            Assert.Multiple(() =>
            {
                foreach (var listenerUid in listeners)
                {
                    Assert.That(Heard(scene, listenerUid), Is.False,
                        $"{scene.EntManager.ToPrettyString(listenerUid)} should not hear past its hearing leash");
                }

                Assert.That(Heard(scene, unleashedUid), "one with no leash hears it: the sound reaches");
            });

            ClearHeard(scene, listeners);
            scene.SensorSystem.DoDisturbance(scene.At(2f, 0f), 15f);

            Assert.Multiple(() =>
            {
                foreach (var listenerUid in listeners)
                {
                    Assert.That(Heard(scene, listenerUid), $"{scene.EntManager.ToPrettyString(listenerUid)} should hear within its hearing leash");
                }
            });
        });
    }

    /// <summary>
    ///     <see cref="NpcHearingComponent.MaxRespondingSquads"/>: one fight brings only that many groups, the nearest, and the
    ///         rest stay away for as long as the fight is answered. Once the answers run out, the next group may come.
    /// </summary>
    [Test]
    public async Task TestOnlyTheNearestGroupsAnswer()
    {
        var scene = await SetUp();
        var nearUids = new List<EntityUid>();
        EntityUid farUid = default;
        const float radius = 12f;

        await Pair.Server.WaitPost(() =>
        {
            nearUids.Add(Spawn(scene, _cappedLonerMob, 3f, 0f));
            nearUids.Add(Spawn(scene, _cappedLonerMob, 6f, 0f));
            farUid = Spawn(scene, _cappedLonerMob, 9f, 0f);
        });

        await Pair.RunTicksSync(5);

        var claimTime = System.TimeSpan.Zero;

        await Pair.Server.WaitAssertion(() =>
        {
            var hearingComponent = scene.EntManager.GetComponent<NpcHearingComponent>(farUid);
            claimTime = hearingComponent.ClaimTime;
            Assert.That(hearingComponent.MaxRespondingSquads, Is.EqualTo(nearUids.Count), "the test's own setup: as many places as near ones");

            for (var shot = 0; shot < 2; shot++)
            {
                scene.SensorSystem.DoDisturbance(scene.Source, radius);

                Assert.Multiple(() =>
                {
                    foreach (var nearUid in nearUids)
                    {
                        Assert.That(Heard(scene, nearUid), $"shot {shot}: the nearest should answer, and go on answering");
                    }

                    Assert.That(Heard(scene, farUid), Is.False, $"shot {shot}: with every place taken, the furthest should not");
                });

                ClearHeard(scene, nearUids);
            }

            // The near ones go out of earshot, so their answers are not renewed.
            for (var i = 0; i < nearUids.Count; i++)
            {
                scene.TransformSystem.SetCoordinates(nearUids[i], scene.At(-(radius + 3f), i * 2f));
            }
        });

        var tickRate = (float) Pair.Server.ResolveDependency<IGameTiming>().TickRate;
        await Pair.RunTicksSync((int) ((claimTime.TotalSeconds + 0.5) * tickRate));

        await Pair.Server.WaitAssertion(() =>
        {
            scene.SensorSystem.DoDisturbance(scene.Source, radius);
            Assert.That(Heard(scene, farUid), "once the answers have run out, the next nearest should answer");
        });
    }

    /// <summary>
    ///     A group answering one fight that hears another, more than <see cref="NpcHearingComponent.ClaimRadius"/> off,
    ///         goes on taking its place at the first rather than move it: the first fight still counts it, and one more
    ///         group than there are places does not come. All the claims are gone through once a disturbance, however
    ///         many hear it.
    /// </summary>
    [Test]
    public async Task TestAGroupAnsweringOneFightKeepsItsPlace()
    {
        var scene = await SetUp();
        EntityUid firstUid = default;
        EntityUid secondUid = default;

        await Pair.Server.WaitPost(() =>
        {
            firstUid = Spawn(scene, _onePlaceMob, -4f, 0f);
            secondUid = Spawn(scene, _onePlaceMob, 6f, 0f);
        });

        await Pair.RunTicksSync(5);

        await Pair.Server.WaitAssertion(() =>
        {
            var hearingComponent = scene.EntManager.GetComponent<NpcHearingComponent>(firstUid);
            var claimRadius = hearingComponent.ClaimRadius;
            Assert.That(hearingComponent.MaxRespondingSquads, Is.EqualTo(1), "the test's own setup: one place");

            // The fight, heard by the first only: it is 4 tiles off, the second 6.
            var sweepsBefore = scene.SensorSystem.ClaimSweeps;
            scene.SensorSystem.DoDisturbance(scene.Source, 5f);
            Assert.That(Heard(scene, firstUid), "the first should answer the fight");
            Assert.That(Heard(scene, secondUid), Is.False, "the test's own setup: the second is out of earshot");
            Assert.That(scene.SensorSystem.ClaimSweeps - sweepsBefore, Is.EqualTo(1), "the claims should be gone through once a disturbance");
            ClearHeard(scene, [firstUid, secondUid]);

            // Another fight, further than the claim radius from the first, heard by the first only.
            var otherFight = scene.At(-(claimRadius + 2f), 0f);
            scene.SensorSystem.DoDisturbance(otherFight, claimRadius - 1f);
            Assert.That(Heard(scene, firstUid), Is.False, "answering one fight, it should not answer another");
            ClearHeard(scene, [firstUid, secondUid]);

            // The first fight again, near the second this time and out of the first's earshot: its one place is taken.
            scene.SensorSystem.DoDisturbance(scene.At(3f, 0f), 4f);
            Assert.That(Heard(scene, firstUid), Is.False, "the test's own setup: the first is out of earshot");
            Assert.That(Heard(scene, secondUid), Is.False,
                "the first fight's one place is still taken by the first group, so the second should not answer");
        });
    }

    /// <summary>
    ///     Several hear one disturbance: the claims are still gone through once.
    /// </summary>
    [Test]
    public async Task TestClaimsAreGoneThroughOnceADisturbance()
    {
        var scene = await SetUp();
        var uids = new List<EntityUid>();

        await Pair.Server.WaitPost(() =>
        {
            for (var x = 2; x <= 6; x += 2)
            {
                uids.Add(Spawn(scene, _cappedLonerMob, x, 0f));
            }
        });

        await Pair.RunTicksSync(5);

        await Pair.Server.WaitAssertion(() =>
        {
            var sweepsBefore = scene.SensorSystem.ClaimSweeps;
            scene.SensorSystem.DoDisturbance(scene.Source, 8f);
            Assert.That(Heard(scene, uids[0]), "the test's own setup: the nearest hears it");
            Assert.That(scene.SensorSystem.ClaimSweeps - sweepsBefore, Is.EqualTo(1),
                $"{uids.Count} heard one disturbance, and the claims were gone through more than once");
        });
    }

    /// <summary>
    ///     A squad takes one place, however many of it hear: both members answer, and an NPC on its own further off, with
    ///         one place, does not.
    /// </summary>
    [Test]
    public async Task TestASquadTakesOnePlace()
    {
        var scene = await SetUp();
        EntityUid firstUid = default;
        EntityUid secondUid = default;
        EntityUid lonerUid = default;

        await Pair.Server.WaitPost(() =>
        {
            // The wall keeps the one further off out of the squad: a squad only takes in those it can see.
            WallColumn(scene, x: 1);
            firstUid = Spawn(scene, _cappedSquadMob, -3f, 0f);
            secondUid = Spawn(scene, _cappedSquadMob, -3f, 1f);
            lonerUid = Spawn(scene, _cappedSquadMob, 5f, 0f);
        });

        // Long enough for the navmesh to build and the squad to form.
        await Pair.RunTicksSync(150);

        await Pair.Server.WaitAssertion(() =>
        {
            var squadSystem = scene.EntManager.System<NpcSquadSystem>();
            Assert.That(squadSystem.TryGetSquad(firstUid, out var squadEntity) &&
                squadSystem.TryGetSquad(secondUid, out var secondSquadEntity) &&
                secondSquadEntity.Value.Owner == squadEntity.Value.Owner,
                "the two should form a squad");
            Assert.That(squadSystem.TryGetSquad(lonerUid, out var lonerSquadEntity) && lonerSquadEntity.Value.Owner == squadEntity!.Value.Owner, Is.False,
                "the one behind the wall should not be in it");
            Assert.That(scene.EntManager.GetComponent<NpcHearingComponent>(lonerUid).MaxRespondingSquads, Is.EqualTo(1),
                "the test's own setup: one place");

            for (var shot = 0; shot < 2; shot++)
            {
                scene.SensorSystem.DoDisturbance(scene.Source, 12f);

                Assert.Multiple(() =>
                {
                    Assert.That(Heard(scene, firstUid) && Heard(scene, secondUid), $"shot {shot}: the nearest squad should answer whole");
                    Assert.That(Heard(scene, lonerUid), Is.False, $"shot {shot}: with the one place taken, the one further off should not");
                });

                ClearHeard(scene, [firstUid, secondUid, lonerUid]);
            }
        });
    }

    private sealed record Scene(
        IEntityManager EntManager,
        NpcSensorSystem SensorSystem,
        SharedTransformSystem TransformSystem,
        EntityUid GridUid)
    {
        /// <summary>
        ///     The middle of tile (0, 0), where every disturbance is but one.
        /// </summary>
        public EntityCoordinates Source => At(0f, 0f);

        public EntityCoordinates At(float x, float y)
        {
            return new EntityCoordinates(GridUid, new Vector2(x + 0.5f, y + 0.5f));
        }

        public NpcSensorsComponent SensorsOf(EntityUid uid)
        {
            return EntManager.GetComponent<NpcSensorsComponent>(uid);
        }
    }

    private async Task<Scene> SetUp()
    {
        var entManager = Pair.Server.ResolveDependency<IEntityManager>();
        var tileDefinitionManager = Pair.Server.ResolveDependency<ITileDefinitionManager>();
        var map = await Pair.CreateTestMap();
        EntityUid gridUid = default;

        await Pair.Server.WaitPost(() =>
        {
            gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-20, -6), new Vector2i(20, 6)).Owner;
        });

        return new Scene(entManager, entManager.System<NpcSensorSystem>(), entManager.System<SharedTransformSystem>(), gridUid);
    }

    private static EntityUid Spawn(Scene scene, EntProtoId prototype, float x, float y)
    {
        return scene.EntManager.SpawnAttachedTo(prototype, scene.At(x, y));
    }

    /// <summary>
    ///     A wall across the whole grid at <paramref name="x"/>.
    /// </summary>
    private void WallColumn(Scene scene, int x)
    {
        for (var y = -6; y <= 6; y++)
        {
            SpawnAt(scene.EntManager, _wall, scene.GridUid, x, y);
        }
    }

    private static bool Heard(Scene scene, EntityUid uid)
    {
        return scene.SensorsOf(uid).AggregatedEffects.ContainsKey(NpcSensorSystem.DisturbanceCoordinatesSensorKey);
    }

    private static void ClearHeard(Scene scene, List<EntityUid> uids)
    {
        foreach (var uid in uids)
        {
            scene.SensorsOf(uid).AggregatedEffects.Remove(NpcSensorSystem.DisturbanceCoordinatesSensorKey);
        }
    }
}
