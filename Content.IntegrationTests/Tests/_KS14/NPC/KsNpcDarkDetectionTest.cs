#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Systems;
using Content.Server.NPC;
using Content.Server.NPC.Systems;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.NPC;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Systems;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     The darkness knobs raid NPCs are set with, on test data: the least light an idle NPC needs to detect a hostile from afar
///         (<c>minimumLightLevel</c>), the longest it follows a moving one into the dark (<c>maxDarkTrackTime</c>), and a
///         scavenger-style NPC that picks its targets by light (<c>TargetVisibleInLightCon</c>) and shoots badly in the dark.
///         The test map's ambient light is black, so anything away from a lamp is fully dark.
/// </summary>
public sealed class KsNpcDarkDetectionTest : GameTest
{
    public override PoolSettings PoolSettings => new() { ServerLightTree = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsDarkDetectionTestLamp
  components:
  - type: PointLight
    radius: 4
    energy: 5

# Dim all the way out: somewhere along its reach is light between the stock minimum (0.03) and the dark aim level (0.10).
- type: entity
  id: KsDarkDetectionTestDimLamp
  components:
  - type: PointLight
    radius: 14
    energy: 1

# Sees a hostile from afar only if it is lit well enough to aim at, and tracks a moving one in the dark for 4s at most.
- type: entity
  parent: KsSquadTestMobLoner
  id: KsDarkDetectionTestStrict
  components:
  - type: NpcPerception
    minimumLightLevel: 0.1
    maxDarkTrackTime: 4s

# Tracks a moving hostile in the dark without end, as every NPC does by default.
- type: entity
  parent: KsSquadTestMobLoner
  id: KsDarkDetectionTestLoose
  components:
  - type: NpcPerception

# A raid scavenger's way of seeing: no sight of its own, the target queries do it, and the dark aim penalty applies at any range.
- type: entity
  parent: KsSquadTestMobLoner
  id: KsDarkDetectionTestScavenger
  components:
  - type: NpcPerception
    proximityRange: 0
    minimumLightLevel: 0.1

- type: utilityQuery
  id: KsDarkDetectionTestLitTargets
  query:
  - !type:NearbyHostilesQuery
  considerations:
  - !type:TargetIsAliveCon
    curve: !type:BoolCurve
  - !type:TargetVisibleInLightCon
    minimumLightLevel: 0.1
    proximityRange: 0
    curve: !type:BoolCurve

# Control: the stock reach of the consideration, as the operatives have it.
- type: utilityQuery
  id: KsDarkDetectionTestLitOrCloseTargets
  query:
  - !type:NearbyHostilesQuery
  considerations:
  - !type:TargetIsAliveCon
    curve: !type:BoolCurve
  - !type:TargetVisibleInLightCon
    curve: !type:BoolCurve

# Control: what a scavenger picks from today.
- type: utilityQuery
  id: KsDarkDetectionTestAnyTargets
  query:
  - !type:NearbyHostilesQuery
  considerations:
  - !type:TargetIsAliveCon
    curve: !type:BoolCurve
";

    private static EntityUid SpawnAtX(IEntityManager entManager, string prototype, EntityUid gridUid, float x, float y)
    {
        return entManager.SpawnEntity(prototype, new EntityCoordinates(gridUid, new Vector2(x, y)));
    }

    private sealed record Scene(
        EntityUid LitTargetUid,
        EntityUid DarkTargetUid,
        EntityUid StrictUid,
        EntityUid LooseUid,
        EntityUid FarScavengerUid,
        EntityUid DarkReachScavengerUid,
        EntityUid LitReachScavengerUid);

    /// <summary>
    ///     An idle NPC that needs more light than the stock minimum does not detect a hostile standing or walking in light between
    ///         the two; a lit hostile it does, and one that needs no more than the stock minimum detects the dim one.
    /// </summary>
    [Test]
    public async Task TestMinimumLightLevelIsPerNpc()
    {
        await OverrideCVar(Side.Server, KsCCVars.NpcLightDetection, true);
        var scene = await SetUp(dim: true);
        var perception = SEntMan.System<NpcPerceptionSystem>();
        var physics = SEntMan.System<SharedPhysicsSystem>();
        var light = SEntMan.System<NpcLightDetectionSystem>();

        await Server.WaitAssertion(() =>
        {
            var level = light.GetLightLevel(scene.DarkTargetUid);
            Assert.That(level, Is.GreaterThanOrEqualTo(0.03f).And.LessThan(0.1f), "the target is in dim light, between the two thresholds");

            bool Sees(EntityUid observer, EntityUid target, float speed)
            {
                perception.ForgetContact(observer, target);
                physics.SetLinearVelocity(target, new Vector2(0f, speed)); // for the look only, so it does not walk off
                perception.UpdateNow(observer);
                physics.SetLinearVelocity(target, Vector2.Zero);
                return perception.TryGetContact(observer, target, out var contact) && contact.State == NpcContactState.Visible;
            }

            Assert.Multiple(() =>
            {
                Assert.That(Sees(scene.StrictUid, scene.DarkTargetUid, 0f), Is.False, "standing in dim light, below its minimum");
                Assert.That(Sees(scene.StrictUid, scene.DarkTargetUid, 2.5f), Is.False, "walking in dim light, below its minimum");
                Assert.That(Sees(scene.StrictUid, scene.LitTargetUid, 0f), "a lit hostile is seen");
                Assert.That(Sees(scene.LooseUid, scene.DarkTargetUid, 0f), "control: with the stock minimum, the dim hostile is seen");
            });
        });
    }

    /// <summary>
    ///     A hostile followed into the dark by its movement is lost after the NPC's cap on that, though it keeps moving; with no
    ///         cap, as by default, it is followed for as long as it moves.
    /// </summary>
    [Test]
    public async Task TestDarkTrackingOfAMovingTargetIsCapped()
    {
        await OverrideCVar(Side.Server, KsCCVars.NpcLightDetection, true);
        var scene = await SetUp(dim: false);
        var perception = SEntMan.System<NpcPerceptionSystem>();
        var physics = SEntMan.System<SharedPhysicsSystem>();
        var transform = SEntMan.System<SharedTransformSystem>();

        // Both watch the lit one for a while first.
        for (var i = 0; i < 3; i++)
        {
            await Server.WaitPost(() =>
            {
                perception.UpdateNow(scene.StrictUid);
                perception.UpdateNow(scene.LooseUid);
            });
            await Pair.RunTicksSync(9);
        }

        // Into the dark, in sight of both, from where it was last seen.
        await Server.WaitPost(() =>
            transform.SetCoordinates(scene.LitTargetUid, SEntMan.GetComponent<TransformComponent>(scene.DarkTargetUid).Coordinates.Offset(new Vector2(0f, 1f))));
        await Pair.RunTicksSync(1);

        NpcContactState StateOf(EntityUid observer) =>
            perception.TryGetContact(observer, scene.LitTargetUid, out var contact) ? contact.State : NpcContactState.Lost;

        // Looks every half second, at a walk, for 5.5s: past the cap of 4s, past the 2.5s that standing still gets.
        for (var look = 1; look <= 11; look++)
        {
            await Pair.RunTicksSync(15);
            NpcContactState strict = default, loose = default;
            await Server.WaitPost(() =>
            {
                physics.SetLinearVelocity(scene.LitTargetUid, new Vector2(0f, 2f));
                perception.UpdateNow(scene.StrictUid);
                perception.UpdateNow(scene.LooseUid);
                physics.SetLinearVelocity(scene.LitTargetUid, Vector2.Zero);
                strict = StateOf(scene.StrictUid);
                loose = StateOf(scene.LooseUid);
            });

            var seconds = look * 0.5f;
            Assert.That(loose, Is.EqualTo(NpcContactState.Visible), $"{seconds}s: with no cap, a moving hostile in the dark stays tracked");

            if (look == 5) // 2.5s: past standing still's limit, inside the cap
                Assert.That(strict, Is.EqualTo(NpcContactState.Visible), $"{seconds}s: moving in the dark is still followed inside the cap");

            if (look == 11)
                Assert.That(strict, Is.EqualTo(NpcContactState.Lost), $"{seconds}s: past the cap it is lost though it keeps moving");
        }
    }

    /// <summary>
    ///     A scavenger-style NPC does not pick a target in the dark, from afar or in melee reach, and does pick a lit one; it
    ///         shoots badly at the dark one, at any range.
    /// </summary>
    [Test]
    public async Task TestScavengerNeedsLightToPickATarget()
    {
        await OverrideCVar(Side.Server, KsCCVars.NpcLightDetection, true);
        var scene = await SetUp(dim: false);
        var combat = SEntMan.System<NPCCombatSystem>();

        await Server.WaitAssertion(() =>
        {
            HashSet<EntityUid> Picks(EntityUid owner, string query)
            {
                var blackboard = new NPCBlackboard();
                blackboard.SetValue(NPCBlackboard.Owner, owner);
                return SEntMan.System<NPCUtilitySystem>().GetEntities(blackboard, query, bestOnly: false).Entities
                    .Where(pair => pair.Value > 0f).Select(pair => pair.Key).ToHashSet();
            }

            var distanceToReach = (SEntMan.GetComponent<TransformComponent>(scene.DarkReachScavengerUid).LocalPosition
                - SEntMan.GetComponent<TransformComponent>(scene.DarkTargetUid).LocalPosition).Length();
            Assert.That(distanceToReach, Is.LessThan(1.5f), "setup: the scavenger stands in melee reach of the dark target");

            Assert.Multiple(() =>
            {
                Assert.That(Picks(scene.FarScavengerUid, "KsDarkDetectionTestAnyTargets"), Does.Contain(scene.DarkTargetUid),
                    "control: without light in the query, it picks the dark target from afar");
                Assert.That(Picks(scene.FarScavengerUid, "KsDarkDetectionTestLitTargets"), Does.Not.Contain(scene.DarkTargetUid),
                    "an unlit target at range is not picked");
                Assert.That(Picks(scene.FarScavengerUid, "KsDarkDetectionTestLitTargets"), Does.Contain(scene.LitTargetUid),
                    "a lit one is");

                Assert.That(Picks(scene.DarkReachScavengerUid, "KsDarkDetectionTestLitOrCloseTargets"), Does.Contain(scene.DarkTargetUid),
                    "control: with the operatives' proximity range, an unlit target in reach is seen");
                Assert.That(Picks(scene.DarkReachScavengerUid, "KsDarkDetectionTestLitTargets"), Does.Not.Contain(scene.DarkTargetUid),
                    "an unlit target in melee reach is not picked");
                Assert.That(Picks(scene.LitReachScavengerUid, "KsDarkDetectionTestLitTargets"), Does.Contain(scene.LitTargetUid),
                    "a lit one in melee reach is");

                Assert.That(combat.GetDarkAimSpread(scene.FarScavengerUid, scene.DarkTargetUid), Is.Not.Null, "it shoots badly at the dark one at range");
                Assert.That(combat.GetDarkAimSpread(scene.DarkReachScavengerUid, scene.DarkTargetUid), Is.Not.Null, "and in reach");
                Assert.That(combat.GetDarkAimSpread(scene.FarScavengerUid, scene.LitTargetUid), Is.Null, "not at a lit one");
            });
        });
    }

    /// <summary>
    ///     Lamp at 0,0 with a hostile beside it at 1,0; a hostile in the dark at 15,0 (or, with <paramref name="dim"/>, in the
    ///         dim reach of a lamp further along the row); observers 8 tiles from it; a scavenger one tile from each hostile.
    /// </summary>
    private async Task<Scene> SetUp(bool dim)
    {
        var tileDefinitionManager = Server.ResolveDependency<ITileDefinitionManager>();
        var light = SEntMan.System<NpcLightDetectionSystem>();
        var map = await Pair.CreateTestMap();
        EntityUid gridUid = default;

        await Server.WaitPost(() =>
        {
            gridUid = MakeGrid(SEntMan, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-10, -10), new Vector2i(50, 10)).Owner;
            SpawnAtX(SEntMan, "KsDarkDetectionTestLamp", gridUid, 0.5f, 0.5f);

            if (dim)
                SpawnAtX(SEntMan, "KsDarkDetectionTestDimLamp", gridUid, 30.5f, 0.5f);
        });

        await Pair.RunTicksSync(10);

        var darkX = 15.5f;
        if (dim)
        {
            // Where along the dim lamp's reach the light is between the stock minimum and the dark aim level: probes, each new so none
            //      has a cached level.
            var found = new List<string>();
            float? best = null;
            await Server.WaitPost(() =>
            {
                for (var x = 16f; x <= 44f; x += 0.25f)
                {
                    var probeUid = SpawnAtX(SEntMan, NanoTrasenMob, gridUid, x, 0.5f);
                    var level = light.GetLightLevel(probeUid);
                    SEntMan.DeleteEntity(probeUid);
                    found.Add($"{x}:{level:0.000}");
                    if (level is >= 0.045f and <= 0.085f && best == null)
                        best = x;
                }
            });

            Assert.That(best, Is.Not.Null, $"no spot in dim light along the lamp's reach: {string.Join(" ", found)}");
            darkX = best!.Value;
        }

        Scene scene = default!;
        await Server.WaitPost(() =>
        {
            // With the dark target far down the row, the lit one gets a lamp of its own within the observers' sight.
            var litTargetUid = dim
                ? SpawnAtX(SEntMan, NanoTrasenMob, gridUid, darkX - 4f, 8.5f)
                : SpawnAtX(SEntMan, NanoTrasenMob, gridUid, 1.5f, 0.5f);
            if (dim)
                SpawnAtX(SEntMan, "KsDarkDetectionTestLamp", gridUid, darkX - 4f, 9f);
            var darkTargetUid = SpawnAtX(SEntMan, NanoTrasenMob, gridUid, darkX, 0.5f);
            scene = new Scene(
                litTargetUid,
                darkTargetUid,
                SpawnAtX(SEntMan, "KsDarkDetectionTestStrict", gridUid, darkX - 8f, 3.5f),
                SpawnAtX(SEntMan, "KsDarkDetectionTestLoose", gridUid, darkX - 8f, -2.5f),
                SpawnAtX(SEntMan, "KsDarkDetectionTestScavenger", gridUid, darkX - 8f, 5.5f),
                SpawnAtX(SEntMan, "KsDarkDetectionTestScavenger", gridUid, darkX + 1f, 0.5f),
                SpawnAtX(SEntMan, "KsDarkDetectionTestScavenger", gridUid, 2.5f, 0.5f));
        });

        await Pair.RunTicksSync(10);

        // Asleep, so only UpdateNow moves their perception along.
        await Server.WaitPost(() =>
        {
            var npcSystem = SEntMan.System<NPCSystem>();
            foreach (var uid in new[] { scene.StrictUid, scene.LooseUid, scene.FarScavengerUid, scene.DarkReachScavengerUid, scene.LitReachScavengerUid })
            {
                npcSystem.SleepNPC(uid);
            }
        });

        return scene;
    }
}
