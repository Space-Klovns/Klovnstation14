#nullable enable
using System;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators.Actions;
using Content.Server.NPC;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN.PrimitiveTasks.Operators.Combat;
using Content.Shared.Weapons.Ranged;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     What makes operatives more aggressive and harder to pin down: the stand-off a ranged NPC keeps can be capped,
///         and a dive gets an NPC into cover without hurling it into a wall.
/// </summary>
public sealed class KsNpcCombatTuningTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private const string Diver = "KsCombatTuningTestDiver";
    private const string DiveAction = "KsCombatTuningTestDiveAction";
    private const string Shooter = "KsCombatTuningTestShooter";
    private const string AccurateGun = "KsCombatTuningTestGun";

    private const string MaxFiringDistanceKey = "MaxFiringDistance";
    private const float MaxFiringDistance = 6f;
    private const int TargetDistance = 10;

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsSquadTestMobSyndicate
  id: KsCombatTuningTestDiver
  components:
  - type: Actions
  - type: JumpAbility
    action: KsCombatTuningTestDiveAction
    canCollide: false
    punishKnockdown: null

- type: entity
  parent: BaseAction
  id: KsCombatTuningTestDiveAction
  components:
  - type: Action
    useDelay: 6
  - type: TargetAction
  - type: WorldTargetAction
    event: !type:KsGravityJumpWorldEvent

- type: entity
  parent: KsSquadTestMobSyndicate
  id: KsCombatTuningTestShooter
  components:
  - type: InputMover
  - type: MobMover
  - type: MovementSpeedModifier
  - type: Hands
  - type: CombatMode

# Accurate enough to suit a distance of dozens of tiles.
- type: entity
  id: KsCombatTuningTestGun
  components:
  - type: Item
  - type: Gun
    fireRate: 4
    minAngle: 0
    maxAngle: 2
    selectedMode: SemiAuto
    availableModes:
    - SemiAuto
  - type: BasicEntityAmmoProvider
    proto: KsNpcTestCartridge
";

    /// <summary>
    ///     An NPC with an accurate gun and a target ten tiles off closes in to the cap on its firing distance, given one;
    ///         without one it backs off towards the far longer distance its gun suits.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task TestJukeCapsFiringDistance(bool capped)
    {
        var (entManager, shooterUid, targetUid) = await SetUpShooter(new JukeOperator
        {
            JukeType = JukeType.Away,
            MaxFiringDistanceKey = capped ? MaxFiringDistanceKey : null,
        });
        var transformSystem = entManager.System<SharedTransformSystem>();
        var nearest = float.MaxValue;
        var furthest = 0f;

        // Until it has clearly gone one way or the other, whichever it should have been.
        for (var i = 0; i < 100 && nearest > MaxFiringDistance + 0.5f && furthest < TargetDistance + 2f; i++)
        {
            await Pair.RunTicksSync(5);
            await Pair.Server.WaitPost(() =>
            {
                var distance = (transformSystem.GetWorldPosition(shooterUid) - transformSystem.GetWorldPosition(targetUid)).Length();
                nearest = MathF.Min(nearest, distance);
                furthest = MathF.Max(furthest, distance);
            });
        }

        if (capped)
        {
            Assert.That(nearest, Is.LessThanOrEqualTo(MaxFiringDistance + 0.5f), "an NPC with a cap on its firing distance should have closed in to it");
        }
        else
        {
            Assert.That(furthest, Is.GreaterThanOrEqualTo(TargetDistance + 2f), "an NPC without a cap should have backed off, as its gun is good for much further");
            Assert.That(nearest, Is.GreaterThan(TargetDistance - 1f), "an NPC without a cap should not have come closer first");
        }
    }

    /// <summary>
    ///     A ranged NPC far enough from its target not to back off sidesteps across its line of fire when told to
    ///         strafe, and stands still to shoot when not.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task TestStrafesAcrossLineOfFire(bool strafe)
    {
        // Ten tiles off, past the six it would back off to: nothing to back away from.
        var (entManager, shooterUid, _) = await SetUpShooter(new JukeOperator
        {
            JukeType = JukeType.Away,
            MaxFiringDistanceKey = MaxFiringDistanceKey,
            StrafeDuration = strafe ? 0.6f : null,
        });

        var furthestAcross = 0f;
        for (var i = 0; i < 20; i++)
        {
            await Pair.RunTicksSync(5);
            await Pair.Server.WaitPost(() =>
            {
                var position = entManager.GetComponent<TransformComponent>(shooterUid).LocalPosition;
                furthestAcross = MathF.Max(furthestAcross, MathF.Abs(position.Y - 0.5f));
            });
        }

        if (strafe)
            Assert.That(furthestAcross, Is.GreaterThan(0.3f), "a strafing NPC should have stepped across its line of fire");
        else
            Assert.That(furthestAcross, Is.LessThan(0.1f), "an NPC told not to strafe should stand and shoot");
    }

    /// <summary>
    ///     An NPC with an accurate gun in hand, shooting at a target that cannot die <see cref="TargetDistance"/> tiles off,
    ///         steering to where it already stands, as when it has closed in and is shooting, and juking as
    ///         <paramref name="jukeOperator"/> has it. Its cap on the firing distance is on its blackboard.
    /// </summary>
    private async Task<(IEntityManager EntManager, EntityUid ShooterUid, EntityUid TargetUid)> SetUpShooter(JukeOperator jukeOperator)
    {
        var (entManager, gridUid) = await SetUpOpenGrid();
        EntityUid shooterUid = default, targetUid = default;

        await Pair.Server.WaitAssertion(() =>
        {
            entManager.EntitySysManager.DependencyCollection.InjectDependencies(jukeOperator, oneOff: true);

            shooterUid = SpawnAt(entManager, Shooter, gridUid, 0, 0);
            targetUid = SpawnAt(entManager, NanoTrasenMob, gridUid, TargetDistance, 0);
            entManager.System<Content.Shared.Damage.Systems.SharedGodmodeSystem>().EnableGodmode(targetUid);

            var shooterCoordinates = entManager.GetComponent<TransformComponent>(shooterUid).Coordinates;
            var handsSystem = entManager.System<Content.Shared.Hands.EntitySystems.SharedHandsSystem>();
            handsSystem.AddHand(shooterUid, "right", Content.Shared.Hands.Components.HandLocation.Right);
            Assert.That(handsSystem.TryPickup(shooterUid, entManager.SpawnEntity(AccurateGun, shooterCoordinates), "right"), "it should take the gun");
            entManager.EnsureComponent<NPCRangedCombatComponent>(shooterUid).Target = targetUid;

            var blackboard = new NPCBlackboard();
            blackboard.SetValue(NPCBlackboard.Owner, shooterUid);
            blackboard.SetValue(MaxFiringDistanceKey, MaxFiringDistance);
            jukeOperator.Startup(blackboard);

            entManager.System<Content.Server.NPC.Systems.NPCSteeringSystem>().Register(shooterUid, shooterCoordinates).Range = 0.75f;
            entManager.System<Content.Server.NPC.Systems.NPCSystem>().WakeNPC(shooterUid);
        });

        return (entManager, shooterUid, targetUid);
    }

    /// <summary>
    ///     A time set with an offset and jitter lands anywhere within the jitter of the offset, and not at the same
    ///         point every time - so NPCs that set it together do not all come due together.
    /// </summary>
    [Test]
    public async Task TestSetTimeJitters()
    {
        var (entManager, gridUid) = await SetUpOpenGrid();
        var setTimeOperator = new Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators.Time.SetTimeOperator
        {
            Key = "KsTestDueAt",
            Offset = System.TimeSpan.FromSeconds(4),
            Jitter = System.TimeSpan.FromSeconds(1),
        };

        await Pair.Server.WaitAssertion(() =>
        {
            entManager.EntitySysManager.DependencyCollection.InjectDependencies(setTimeOperator, oneOff: true);
            var now = Pair.Server.ResolveDependency<Robust.Shared.Timing.IGameTiming>().CurTime;

            var blackboard = new NPCBlackboard();
            blackboard.SetValue(NPCBlackboard.Owner, SpawnAt(entManager, SyndicateMob, gridUid, 0, 0));

            var times = new System.Collections.Generic.HashSet<System.TimeSpan>();
            for (var i = 0; i < 50; i++)
            {
                setTimeOperator.Update(blackboard, 0f);
                var time = blackboard.GetValue<System.TimeSpan>("KsTestDueAt");
                Assert.That(time, Is.InRange(now + System.TimeSpan.FromSeconds(3), now + System.TimeSpan.FromSeconds(5)));
                times.Add(time);
            }

            Assert.That(times, Has.Count.GreaterThan(10), "the times should be spread out, not one value");
        });
    }

    /// <summary>
    ///     A dive goes towards where the NPC is heading, no further than it can jump, and stops short of anything in
    ///         the way. With a wall too close to get anywhere, or no dive to do, it does not dive at all.
    /// </summary>
    [TestCase(null, 3.5f, Description = "open floor: as far as a dive goes")]
    [TestCase(3, 1.9f, Description = "a wall three tiles off: short of it")]
    [TestCase(1, null, Description = "a wall right there: no dive")]
    public async Task TestDiveStopsShortOfWalls(int? wallTiles, float? expectedDistance)
    {
        var (entManager, gridUid) = await SetUpOpenGrid();
        var diveOperator = new DiveOperator { Id = DiveAction };
        EntityUid diverUid = default;

        await Pair.Server.WaitPost(() =>
        {
            diverUid = SpawnAt(entManager, Diver, gridUid, 0, 0);
            if (wallTiles is { } distance)
                SpawnAt(entManager, "WallSolid", gridUid, distance, 0);
        });

        await Pair.RunTicksSync(5);

        await Pair.Server.WaitAssertion(() =>
        {
            entManager.EntitySysManager.DependencyCollection.InjectDependencies(diveOperator, oneOff: true);

            var blackboard = new NPCBlackboard();
            blackboard.SetValue(NPCBlackboard.Owner, diverUid);
            blackboard.SetValue(diveOperator.DestinationKey, new EntityCoordinates(gridUid, new Vector2(10.5f, 0.5f)));

#pragma warning disable RA0004 // completes synchronously
            var (valid, effects) = diveOperator.Plan(blackboard, default).Result;
#pragma warning restore RA0004

            if (expectedDistance is not { } expected)
            {
                Assert.That(valid, Is.False, "with nowhere to dive to, it should not dive");
                return;
            }

            Assert.That(valid, "it should dive");
            var diveCoordinates = (EntityCoordinates) effects![diveOperator.Key];
            var diverCoordinates = entManager.GetComponent<TransformComponent>(diverUid).Coordinates;
            Assert.That(diveCoordinates.TryDistance(entManager, entManager.System<SharedTransformSystem>(), diverCoordinates, out var dived));
            Assert.That(dived, Is.EqualTo(expected).Within(0.1f));
        });
    }

    /// <summary>
    ///     A dive never crosses a friend's line of fire: with one firing across the way straight ahead, the dive turns off to
    ///         the side that is clear of it. Firing up and to the left from 6,-3, across the way east at 3.5,0: a dive turned
    ///         left still crosses it, one turned right does not.
    /// </summary>
    [Test]
    public async Task TestDiveTurnsAsideFromFriendlyFire()
    {
        var (entManager, gridUid) = await SetUpOpenGrid();
        var diveOperator = new DiveOperator { Id = DiveAction };
        EntityUid diverUid = default, friendUid = default;

        await Pair.Server.WaitPost(() =>
        {
            diverUid = SpawnAt(entManager, Diver, gridUid, 0, 0);
            friendUid = SpawnAt(entManager, SyndicateMob, gridUid, 6, -3);
        });

        await Pair.RunTicksSync(5);

        await Pair.Server.WaitAssertion(() =>
        {
            entManager.EntitySysManager.DependencyCollection.InjectDependencies(diveOperator, oneOff: true);

            var shot = new GunShotEvent(friendUid,
                new System.Collections.Generic.List<(EntityUid?, IShootable)>(),
                new EntityCoordinates(gridUid, new Vector2(6.5f, -2.5f)),
                new EntityCoordinates(gridUid, new Vector2(2.5f, 1.5f)));
            entManager.EventBus.RaiseEvent(EventSource.Local, ref shot);

            var blackboard = new NPCBlackboard();
            blackboard.SetValue(NPCBlackboard.Owner, diverUid);
            blackboard.SetValue(diveOperator.DestinationKey, new EntityCoordinates(gridUid, new Vector2(10.5f, 0.5f)));

#pragma warning disable RA0004 // completes synchronously
            var (valid, effects) = diveOperator.Plan(blackboard, default).Result;
#pragma warning restore RA0004

            Assert.That(valid, "a way clear of the fire should be found");
            var diveCoordinates = (EntityCoordinates) effects![diveOperator.Key];
            Assert.That(diveCoordinates.Position.Y, Is.LessThan(0f), "turned off to the right, away from the fire");
            Assert.That(diveCoordinates.Position.X, Is.GreaterThan(1.5f), "still towards where it was going");
        });
    }

    /// <summary>
    ///     An NPC that cannot dive - no dive action at all - does not plan one, so a dive in a shared retreat is
    ///         skipped by everyone but the NPCs given the action.
    /// </summary>
    [Test]
    public async Task TestNpcWithoutDiveDoesNotDive()
    {
        var (entManager, gridUid) = await SetUpOpenGrid();
        var diveOperator = new DiveOperator { Id = DiveAction };

        await Pair.Server.WaitAssertion(() =>
        {
            entManager.EntitySysManager.DependencyCollection.InjectDependencies(diveOperator, oneOff: true);
            var npcUid = SpawnAt(entManager, SyndicateMob, gridUid, 0, 0);

            var blackboard = new NPCBlackboard();
            blackboard.SetValue(NPCBlackboard.Owner, npcUid);
            blackboard.SetValue(diveOperator.DestinationKey, new EntityCoordinates(gridUid, new Vector2(10.5f, 0.5f)));

#pragma warning disable RA0004 // completes synchronously
            Assert.That(diveOperator.Plan(blackboard, default).Result.Valid, Is.False);
#pragma warning restore RA0004
        });
    }

    private async Task<(IEntityManager EntManager, EntityUid GridUid)> SetUpOpenGrid()
    {
        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var tileDefinitionManager = server.ResolveDependency<ITileDefinitionManager>();
        var map = await Pair.CreateTestMap();
        EntityUid gridUid = default;

        await server.WaitPost(() =>
        {
            gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-5, -5), new Vector2i(12, 5)).Owner;
        });

        return (entManager, gridUid);
    }
}
