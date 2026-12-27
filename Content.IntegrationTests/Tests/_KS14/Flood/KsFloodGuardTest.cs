#pragma warning disable RA0002 // The hive's settings are only ever set by its prototype.
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Pair;
using Content.Server._KS14.Flood.Hive;
using Content.Server._KS14.Flood.Npc.Coordination;
using Content.Server.Gravity;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Gravity;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

/// <summary>
/// How the hive guards its nests: who is called, from where, where they stand, and what draws them off.
/// </summary>
[TestOf(typeof(KsFloodCoordinationSystem))]
public sealed class KsFloodGuardTest : GameTest
{
    // Dirty: the hive is in nullspace, and only recycling the pair clears it for the next test.
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private const int Guards = 2;
    private const int AlarmedGuards = 4;
    private const int PostRange = 5;
    private const float ChaseRange = 10f;
    private const float AlarmedChaseRange = 14f;

    [TestPrototypes]
    private static readonly string Prototypes = $@"
- type: entity
  abstract: true
  parent: KsFloodGrowth
  id: KsTestFloodBaseNest
  components:
  - type: KsFloodGrowth
    spawnInterval: 10000
    carpetLaying:
      interval: 10000
      tiles: 1
      limit: 1
      range: 1
  - type: KsFloodGasEmitter
    emissions: []

- type: entity
  parent: KsTestFloodBaseNest
  id: KsTestFloodNest
  components:
  - type: KsFloodNest
    importance: 1
    guards: {Guards}
    alarmedGuards: {AlarmedGuards}
    postRange: {PostRange}
    approachRange: 14
    recruitRange: 40
    chaseRange: {ChaseRange}
    alarmedChaseRange: {AlarmedChaseRange}
    alarmDuration: 60
    alertDuration: 15
    recruitInterval: 1

- type: entity
  parent: KsTestFloodNest
  id: KsTestFloodCalmNest
  components:
  - type: KsFloodNest
    alarmDuration: 2
    alertDuration: 1

- type: entity
  parent: KsTestFloodNest
  id: KsTestFloodGreatNest
  components:
  - type: KsFloodNest
    importance: 10
    guards: 1

- type: entity
  parent: {KsFloodAiTest.CombatId}
  id: KsTestFloodLeavingFighter
  components:
  - type: KsFloodAssignment
    foraging:
      crowdLimit: 1
      groupSize: 1
      minDistance: 12
      maxDistance: 16
";

    private readonly EntProtoId _nest = "KsTestFloodNest";
    private readonly EntProtoId _greatNest = "KsTestFloodGreatNest";
    private readonly EntProtoId _calmNest = "KsTestFloodCalmNest";
    private readonly EntProtoId _fighter = KsFloodAiTest.CombatId;
    private readonly EntProtoId _leavingFighter = "KsTestFloodLeavingFighter";
    private readonly EntProtoId _human = KsFloodAiTest.HumanId;
    private static readonly EntProtoId Wall = "WallSolid";
    private static readonly ProtoId<DamageTypePrototype> Blunt = "Blunt";

    [Test]
    public async Task OnlyPartOfTheFightersGuard()
    {
        var map = await CreateRoom(31, 31);
        await Server.WaitAssertion(() =>
        {
            // More is asked for than there may be.
            for (var i = 0; i < 4; i++)
                SSpawnAtPosition(_nest, At(map, 5 + i * 7, 15));

            var fighters = SpawnFighters(map, _fighter, 7, 15, 10);
            SetGuardShare(0.4f);
            Coordinate(20);
            Assert.That(fighters.Count(uid => Nest(uid) != null), Is.EqualTo(3), "The share of the fighters, rounded up, should guard.");

            var posts = fighters.Where(uid => Nest(uid) != null).Select(uid => Assignment(uid).GuardPosition).ToList();
            Assert.That(posts, Has.None.Null.And.Unique, "Each guard should have a post of its own.");
        });
    }

    [Test]
    public async Task GuardsMoveToWhereTheyMatterMost()
    {
        var map = await CreateRoom(31, 15);
        await Server.WaitAssertion(() =>
        {
            SetGuardShare(0.5f);
            var nest = SSpawnAtPosition(_nest, At(map, 5, 7));
            var fighters = SpawnFighters(map, _fighter, 2, 7, 7);
            Coordinate(5);
            Assert.That(fighters.Count(uid => Nest(uid) == nest), Is.EqualTo(1));

            var greatNest = SSpawnAtPosition(_greatNest, At(map, 25, 7));
            Coordinate(5);
            Assert.That(fighters.Count(uid => Nest(uid) == greatNest), Is.EqualTo(1), "The only guard should go where it matters most.");
            Assert.That(fighters.Count(uid => Nest(uid) == nest), Is.EqualTo(0), "Nobody was spare for the other nest.");
        });
    }

    [Test]
    public async Task GuardsAreCalledByTheWayThere()
    {
        // The nest's side is reached around the top of a wall. One fighter is just behind the wall, another nearer by foot,
        // and one is walled in right beside the nest.
        var map = await CreateRoom(31, 21);
        await Server.WaitPost(() =>
        {
            for (var y = 0; y < 18; y++)
                SSpawnAtPosition(Wall, At(map, 10, y));

            for (var x = 3; x <= 5; x++)
            for (var y = 0; y <= 2; y++)
            {
                if (x != 4 || y != 1)
                    SSpawnAtPosition(Wall, At(map, x, y));
            }
        });
        await Settle();

        EntityUid nearByFoot = default;
        await Server.WaitAssertion(() =>
        {
            SetGuardShare(0.3f);
            SSpawnAtPosition(_nest, At(map, 7, 2));
            var walledIn = SSpawnAtPosition(_fighter, At(map, 4, 1));
            var behindWall = SSpawnAtPosition(_fighter, At(map, 12, 2));
            nearByFoot = SSpawnAtPosition(_fighter, At(map, 13, 19));
            Coordinate(3);
            Assert.That(Nest(nearByFoot), Is.Not.Null, "The one with the shortest way should be called.");
            Assert.That(Nest(behindWall), Is.Null);
            Assert.That(Nest(walledIn), Is.Null);
        });

        await RunUntil(20, () => IsAtPost(nearByFoot));
        await Server.WaitAssertion(() => Assert.That(IsAtPost(nearByFoot), Is.True, "It should walk to its post."));
    }

    [Test]
    [TestCase(false)]
    [TestCase(true)]
    public async Task PostsCoverTheWaysIn(bool openLeft)
    {
        // A closed room with a way in at the left and right, in a larger one. A left side that is open altogether must not
        // take every guard.
        const int left = 10;
        const int right = 20;
        const int bottom = 6;
        const int top = 14;
        const int middle = 10;
        var map = await CreateRoom(31, 21);
        await Server.WaitPost(() =>
        {
            for (var x = left; x <= right; x++)
            for (var y = bottom; y <= top; y++)
            {
                if ((x == left && !openLeft || x == right || y == bottom || y == top) && y != middle)
                    SSpawnAtPosition(Wall, At(map, x, y));
            }

            // The right is then the end of a narrow corridor.
            for (var x = right + 1; openLeft && x < 31; x++)
            {
                SSpawnAtPosition(Wall, At(map, x, middle - 1));
                SSpawnAtPosition(Wall, At(map, x, middle + 1));
            }
        });
        await Settle();
        await Server.WaitAssertion(() =>
        {
            var nest = SSpawnAtPosition(_nest, At(map, 15, middle));
            SetGuardShare(0.5f);
            // All on one side, which used to decide where they stood.
            var fighters = SpawnFighters(map, _fighter, 4, 2, middle);
            Coordinate(5);

            var posts = fighters.Where(uid => Nest(uid) == nest).Select(uid => Tile(map, Assignment(uid).GuardPosition!.Value)).ToList();
            Assert.That(posts, Has.Count.EqualTo(Guards));
            Assert.That(posts, Is.All.Matches<Vector2i>(tile => (openLeft || tile.X > left) && tile.X < right && tile.Y > bottom && tile.Y < top),
                "Guards should stand inside the room.");
            Assert.That(posts.Min(tile => (tile - new Vector2i(right, middle)).Length), Is.LessThanOrEqualTo(2f), "Nobody covers the way in at the right.");
            if (openLeft)
                Assert.That(posts.Min(tile => tile.X), Is.LessThan(15), "Nobody covers the left.");
            else
                Assert.That(posts.Min(tile => (tile - new Vector2i(left, middle)).Length), Is.LessThanOrEqualTo(2f), "Nobody covers the way in at the left.");
        });
    }

    [Test]
    public async Task AnAttackOnANestSendsAGuardAndLeavesOne()
    {
        var map = await CreateRoom(31, 15);
        await Server.WaitPost(() =>
        {
            // The attacker is out of sight behind this.
            for (var y = 0; y < 8; y++)
                SSpawnAtPosition(Wall, At(map, 13, y));
        });
        await Settle();
        EntityUid nest = default;
        EntityUid attacker = default;
        var guards = new List<EntityUid>();
        await Server.WaitAssertion(() =>
        {
            SetGuardShare(1f);
            nest = SSpawnAtPosition(_nest, At(map, 7, 3));
            attacker = SSpawnAtPosition(_human, At(map, 16, 2));
            SEntMan.EnsureComponent<GodmodeComponent>(attacker);
            guards = SpawnFighters(map, _fighter, Guards, 6, 4);
            Coordinate(3);
            Assert.That(guards.Select(Nest), Is.All.EqualTo(nest));
            Assert.That(guards.Select(uid => Assignment(uid).AlertPosition), Is.All.Null, "Nothing has happened yet.");

            Hurt(nest, attacker);
            Coordinate(1);
            Assert.That(guards.Count(uid => Assignment(uid).AlertPosition != null), Is.EqualTo(Guards - 1), "All but one should go.");
        });

        await RunUntil(15, () => guards.Any(uid => Assignment(uid).Focus == attacker));
        await Server.WaitAssertion(() =>
            Assert.That(guards.Count(uid => Assignment(uid).Focus == attacker), Is.EqualTo(1), "One guard should have found the attacker."));
    }

    [Test]
    public async Task AnAlarmedNestGetsMoreGuards()
    {
        var map = await CreateRoom(21, 21);
        await Server.WaitAssertion(() =>
        {
            SetGuardShare(1f);
            var nest = SSpawnAtPosition(_nest, At(map, 10, 10));
            var fighters = SpawnFighters(map, _fighter, AlarmedGuards + 1, 10, 13);
            Coordinate(5);
            Assert.That(fighters.Count(uid => Nest(uid) == nest), Is.EqualTo(Guards));

            // The hive's own clumsiness is no alarm.
            Hurt(nest, fighters[0]);
            Coordinate(2);
            Assert.That(fighters.Count(uid => Nest(uid) == nest), Is.EqualTo(Guards));

            // Fire has no origin.
            Hurt(nest, null);
            Coordinate(2);
            Assert.That(fighters.Count(uid => Nest(uid) == nest), Is.EqualTo(AlarmedGuards));
        });
    }

    [Test]
    public async Task SeeingAnEnemyDrawsOffNobodyAndKeepsThePost()
    {
        var map = await CreateRoom(31, 15);
        await Server.WaitPost(() =>
        {
            for (var y = 0; y < 13; y++)
                SSpawnAtPosition(Wall, At(map, 13, y));
        });
        await Settle();
        await Server.WaitAssertion(() =>
        {
            SetGuardShare(1f);
            var nest = SSpawnAtPosition(_nest, At(map, 10, 3));
            // One more than it wants, who should stay out of it.
            var fighters = SpawnFighters(map, _fighter, Guards + 1, 9, 3);
            Coordinate(3);
            var guards = fighters.Where(uid => Nest(uid) == nest).ToList();
            var spare = fighters.Single(uid => Nest(uid) == null);
            var posts = guards.Select(uid => Assignment(uid).GuardPosition).ToList();
            Assert.That(posts, Has.None.Null);

            // One is on the other side of the wall, where the enemy is.
            SEntMan.System<SharedTransformSystem>().SetCoordinates(guards[0], At(map, 15, 3));
            SSpawnAtPosition(_human, At(map, 17, 3));
            Coordinate(2);
            Assert.That(Assignment(guards[0]).Focus, Is.Not.Null, "It should have seen the enemy.");
            Assert.That(Nest(guards[0]), Is.EqualTo(nest), "A guard should keep its nest through a fight.");
            Assert.That(guards.Select(uid => Assignment(uid).GuardPosition), Is.EqualTo(posts), "And its post.");
            Assert.That(Assignment(guards[1]).AlertPosition, Is.Null, "A mere sighting should not draw off the others.");
            Assert.That(Nest(spare), Is.Null, "Nor call more.");
        });
    }

    [Test]
    public async Task AGuardLedTooFarGoesBack()
    {
        var map = await CreateRoom(41, 9);
        EntityUid nest = default;
        EntityUid guard = default;
        EntityUid bait = default;
        await Server.WaitAssertion(() =>
        {
            SetGuardShare(1f);
            nest = SSpawnAtPosition(_nest, At(map, 6, 4));
            guard = SSpawnAtPosition(_fighter, At(map, 8, 4));
            Coordinate(3);
            Assert.That(Nest(guard), Is.EqualTo(nest));

            bait = SSpawnAtPosition(_human, At(map, 14, 4));
            SEntMan.EnsureComponent<GodmodeComponent>(bait);
        });

        // Always a few tiles ahead of it.
        var furthest = 0f;
        var chased = false;
        var back = false;
        await RunUntil(40, () =>
        {
            var transformSystem = SEntMan.System<SharedTransformSystem>();
            var x = SComp<TransformComponent>(guard).LocalPosition.X;
            transformSystem.SetCoordinates(bait, At(map, (int)MathF.Min(x + 5f, 39f), 4));
            var distance = Distance(guard, nest);
            furthest = MathF.Max(furthest, distance);
            chased |= distance > ChaseRange;
            back |= chased && distance <= ChaseRange * 0.6f;
            return back;
        });
        await Server.WaitAssertion(() =>
        {
            Assert.That(chased, Is.True, "It never chased the bait, so this test shows nothing.");
            Assert.That(back, Is.True, "It should have gone back to its nest.");
            Assert.That(furthest, Is.LessThan(ChaseRange + 5f), "It should have broken off soon after its leash ran out.");
        });
    }

    [Test]
    public async Task AGuardOnItsWayToItsNestIsNotSentBack()
    {
        var map = await CreateRoom(41, 9);
        await Server.WaitAssertion(() =>
        {
            SetGuardShare(1f);
            SSpawnAtPosition(_nest, At(map, 3, 4));
            var guard = SSpawnAtPosition(_fighter, At(map, 30, 4));
            Coordinate(3);
            Assert.That(Nest(guard), Is.Not.Null);

            SSpawnAtPosition(_human, At(map, 34, 4));
            Coordinate(2);
            Assert.That(Assignment(guard).ReturnPosition, Is.Null, "It was not led away from anything yet.");
        });
    }

    [Test]
    public async Task APostWithNoWayToItIsLeftToOthers()
    {
        var map = await CreateRoom(31, 11);
        EntityUid guard = default;
        await Server.WaitAssertion(() =>
        {
            SetGuardShare(1f);
            SSpawnAtPosition(_nest, At(map, 5, 5));
            guard = SSpawnAtPosition(_fighter, At(map, 25, 5));
            Coordinate(3);
            Assert.That(Nest(guard), Is.Not.Null);
            for (var y = 0; y < 11; y++)
                SSpawnAtPosition(Wall, At(map, 20, y));
        });

        await RunUntil(15, () => Nest(guard) == null);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Nest(guard), Is.Null, "It should give up a post it can't reach.");
            Assert.That(Assignment(guard).NextGuard, Is.GreaterThan(Server.Timing.CurTime), "It should not be called again at once.");

            // Rested, and with the wall gone, so that only having failed before keeps it away.
            Assignment(guard).NextGuard = TimeSpan.Zero;
            foreach (var uid in SEntMan.System<EntityLookupSystem>().GetEntitiesInRange(At(map, 20, 5), 6f).ToList())
            {
                if (SComp<MetaDataComponent>(uid).EntityPrototype?.ID == Wall.Id)
                    SEntMan.DeleteEntity(uid);
            }
        });
        await RunUntil(4, () => Nest(guard) != null);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Nest(guard), Is.Null, "The nest it found no way to called it straight back.");
            Assignment(guard).UnreachableNests.Clear();
        });
        await RunUntil(4, () => Nest(guard) != null);
        await Server.WaitAssertion(() => Assert.That(Nest(guard), Is.Not.Null, "Nothing else should have kept it away."));
    }

    [Test]
    public async Task EachGridSharesOutItsOwnGuards()
    {
        var map = await CreateRoom(15, 15);
        await Server.WaitPost(() =>
        {
            // Great enough to be given every guard there is, though nobody can come.
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var otherGrid = mapSystem.CreateGridEntity(map.MapId);
            SEntMan.System<SharedTransformSystem>().SetWorldPosition(otherGrid, new Vector2(100f, 0f));
            for (var x = 0; x < 9; x++)
            for (var y = 0; y < 9; y++)
                mapSystem.SetTile(otherGrid, new Vector2i(x, y), map.Tile.Tile);

            SSpawnAtPosition(_greatNest, mapSystem.GridTileToLocal(otherGrid, otherGrid.Comp, new Vector2i(4, 4)));

            // They can't get here either, so they must not raise the number of guards here.
            for (var i = 0; i < 6; i++)
                SSpawnAtPosition(_fighter, mapSystem.GridTileToLocal(otherGrid, otherGrid.Comp, new Vector2i(1 + i, 1)));
        });
        await Settle();
        await Server.WaitAssertion(() =>
        {
            SetGuardShare(0.5f);
            var nest = SSpawnAtPosition(_nest, At(map, 7, 7));
            var fighters = SpawnFighters(map, _fighter, 2, 7, 10);
            Coordinate(5);
            Assert.That(fighters.Count(uid => Nest(uid) == nest), Is.EqualTo(1), "Half of the two on its grid should guard it.");
        });
    }

    [Test]
    public async Task ANestNobodyCanReachLeavesOthersTheirGuards()
    {
        var map = await CreateRoom(31, 15);
        await Server.WaitPost(() =>
        {
            // Room for a guard inside, but no way in.
            for (var x = 0; x <= 8; x++)
            for (var y = 0; y <= 8; y++)
            {
                if (x == 8 || y == 8)
                    SSpawnAtPosition(Wall, At(map, x, y));
            }
        });
        await Settle();
        EntityUid guard = default;
        await Server.WaitAssertion(() =>
        {
            SetGuardShare(0.5f);
            var nest = SSpawnAtPosition(_nest, At(map, 20, 7));
            var fighters = SpawnFighters(map, _fighter, 2, 20, 10);
            Coordinate(5);
            guard = fighters.Single(uid => Nest(uid) == nest);
            SSpawnAtPosition(_greatNest, At(map, 3, 3));
        });

        // Long enough for it to look for somebody several times.
        var left = false;
        await RunUntil(5, () => left |= Nest(guard) == null);
        await Server.WaitAssertion(() => Assert.That(left, Is.False, "The guard was sent away for a nest it can't get to."));
    }

    [Test]
    public async Task TheSameGuardStaysThroughoutAnAlert()
    {
        var map = await CreateRoom(31, 15);
        await Server.WaitAssertion(() =>
        {
            SetGuardShare(1f);
            var nest = SSpawnAtPosition(_nest, At(map, 7, 7));
            var guards = SpawnFighters(map, _fighter, Guards, 6, 9);
            Coordinate(3);
            var attacker = SSpawnAtPosition(_human, At(map, 19, 7));
            Hurt(nest, attacker);
            Coordinate(1);
            var responder = guards.Single(uid => Assignment(uid).AlertPosition != null);

            // The way there may lead away from it at first, until the other one is nearer.
            SEntMan.System<SharedTransformSystem>().SetCoordinates(responder, At(map, 2, 7));
            Hurt(nest, attacker);
            Coordinate(2);
            Assert.That(guards.Where(uid => Assignment(uid).AlertPosition != null), Is.EqualTo(new[] { responder }),
                "The guards changed places halfway.");
        });
    }

    [Test]
    public async Task HarmToAGuardAlarmsItsNestForAWhile()
    {
        var map = await CreateRoom(21, 21);
        var fighters = new List<EntityUid>();
        EntityUid nest = default;
        await Server.WaitAssertion(() =>
        {
            SetGuardShare(1f);
            nest = SSpawnAtPosition(_calmNest, At(map, 10, 10));
            fighters = SpawnFighters(map, _fighter, AlarmedGuards + 1, 10, 13);
            Coordinate(5);
            // Not in sight, or they would be busy with it.
            var attacker = SSpawnAtPosition(_human, At(map, 1, 1));
            Hurt(fighters.First(uid => Nest(uid) == nest), attacker);
            Coordinate(2);
            Assert.That(fighters.Count(uid => Nest(uid) == nest), Is.EqualTo(AlarmedGuards));
            Assert.That(fighters.Count(uid => Assignment(uid).AlertPosition != null), Is.EqualTo(Guards - 1), "Only those who were there should go and look.");
            SEntMan.DeleteEntity(attacker);
        });
        await RunUntil(3, () => false);
        await Server.WaitAssertion(() =>
        {
            Coordinate(1);
            Assert.That(fighters.Select(uid => Assignment(uid).AlertPosition), Is.All.Null, "They should have stopped looking.");
            Assert.That(fighters.Count(uid => Nest(uid) == nest), Is.EqualTo(Guards), "The rest should be free again.");
        });
    }

    [TestCase("KsFloodGrowth")]
    [TestCase("KsFloodOverseer")]
    public async Task TheHivesOwnNestsAreGuarded(string prototype)
    {
        var map = await CreateRoom(21, 21);
        await Server.WaitAssertion(() =>
        {
            SetGuardShare(1f);
            var nest = SSpawnAtPosition(prototype, At(map, 10, 10));
            var fighters = SpawnFighters(map, _fighter, 6, 10, 13);
            Coordinate(5);
            var guards = fighters.Where(uid => Nest(uid) == nest).ToList();
            Assert.That(guards, Has.Count.EqualTo(SComp<KsFloodNestComponent>(nest).Guards).And.Not.Empty);
            Assert.That(guards.Select(uid => Assignment(uid).GuardPosition), Has.None.Null);

            // What is dead needs no guard.
            SEntMan.DeleteEntity(nest);
            Coordinate(1);
            Assert.That(fighters.Select(Nest), Is.All.Null);
        });
    }

    [Test]
    public async Task AGuardIsNotLedAwayAgainAtOnce()
    {
        var map = await CreateRoom(31, 9);
        await Server.WaitAssertion(() =>
        {
            SetGuardShare(1f);
            var transformSystem = SEntMan.System<SharedTransformSystem>();
            const int nestX = 3;
            SSpawnAtPosition(_nest, At(map, nestX, 4));
            var guard = SSpawnAtPosition(_fighter, At(map, nestX + 2, 4));
            Coordinate(3);
            Assert.That(Nest(guard), Is.Not.Null);

            var bait = SSpawnAtPosition(_human, At(map, nestX + (int)ChaseRange + 5, 4));
            transformSystem.SetCoordinates(guard, At(map, nestX + (int)ChaseRange + 1, 4));
            Coordinate(1);
            Assert.That(Assignment(guard).ReturnPosition, Is.Not.Null, "It was led too far.");

            // Back, with the bait still in sight just outside of its reach.
            transformSystem.SetCoordinates(guard, At(map, nestX + 4, 4));
            transformSystem.SetCoordinates(bait, At(map, nestX + (int)ChaseRange + 1, 4));
            Coordinate(1);
            Assert.That(Assignment(guard).Focus, Is.EqualTo(bait), "It should see the bait, or this test shows nothing.");
            Assert.That(Assignment(guard).ReturnPosition, Is.Not.Null, "It fell for the same bait again.");

            transformSystem.SetCoordinates(bait, At(map, nestX + (int)ChaseRange - 1, 4));
            Coordinate(1);
            Assert.That(Assignment(guard).ReturnPosition, Is.Null, "It should fight what comes near its nest.");
        });
    }

    // Whichever of them is judged first, which goes by age.
    [TestCase(false)]
    [TestCase(true)]
    public async Task FightersNotNeededAtANestLeaveIt(bool nearestLast)
    {
        var map = await CreateRoom(41, 41);
        await Server.WaitAssertion(() =>
        {
            SetGuardShare(0.5f);
            SSpawnAtPosition(_nest, At(map, 20, 20));
            var fighters = new List<EntityUid>();
            for (var i = 0; i < 4; i++)
                fighters.Add(SSpawnAtPosition(_leavingFighter, At(map, 20, 20 - 2 - (nearestLast ? 3 - i : i))));

            Coordinate(8);
            Assert.That(fighters.Count(uid => Nest(uid) != null), Is.EqualTo(2));
            foreach (var uid in fighters)
            {
                Assert.That(Assignment(uid).ForagePosition != null, Is.EqualTo(Nest(uid) == null),
                    "Guards should stay, and the others leave.");
            }
        });
    }

    private void SetGuardShare(float share)
        => SEntMan.System<KsFloodHiveSystem>().EnsureHive().Comp.MaxGuardShare = share;

    private void Hurt(EntityUid uid, EntityUid? originUid)
    {
        var damage = new DamageSpecifier(Server.ProtoMan.Index(Blunt), 1);
        Assert.That(SEntMan.System<DamageableSystem>().TryChangeDamage(uid, damage, ignoreResistances: true, origin: originUid), Is.True);
    }

    private KsFloodAssignmentComponent Assignment(EntityUid uid)
        => SComp<KsFloodAssignmentComponent>(uid);

    private EntityUid? Nest(EntityUid uid)
        => Assignment(uid).Nest;

    private bool IsAtPost(EntityUid uid)
        => Assignment(uid).GuardPosition is { } position &&
           Vector2.Distance(SComp<TransformComponent>(uid).LocalPosition, position.Position) < 0.5f;

    private float Distance(EntityUid uid, EntityUid otherUid)
        => Vector2.Distance(SComp<TransformComponent>(uid).LocalPosition, SComp<TransformComponent>(otherUid).LocalPosition);

    private List<EntityUid> SpawnFighters(TestMapData map, EntProtoId prototype, int count, int x, int y)
    {
        var fighters = new List<EntityUid>();
        for (var i = 0; i < count; i++)
            fighters.Add(SSpawnAtPosition(prototype, At(map, x + i % 3, y + i / 3)));

        return fighters;
    }

    // Each pass lays out one nest and calls guards for one, so everything takes a few.
    private void Coordinate(int passes)
    {
        for (var i = 0; i < passes; i++)
            SEntMan.System<KsFloodCoordinationSystem>().CoordinateHive();
    }

    private EntityCoordinates At(TestMapData map, int x, int y)
        => SEntMan.System<SharedMapSystem>().GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(x, y));

    private Vector2i Tile(TestMapData map, EntityCoordinates coordinates)
        => SEntMan.System<SharedMapSystem>().TileIndicesFor(map.Grid, map.Grid.Comp, coordinates);

    private async Task RunUntil(int seconds, Func<bool> condition)
    {
        var met = false;
        for (var tick = 0; tick < seconds * Server.Timing.TickRate && !met; tick++)
        {
            await Server.WaitRunTicks(1);
            await Server.WaitPost(() => met = condition());
        }
    }

    // The navmesh takes a moment to catch up with floors and walls.
    private Task Settle()
        => Server.WaitRunTicks(Server.Timing.TickRate * 2);

    private async Task<TestMapData> CreateRoom(int width, int height)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            for (var x = 0; x < width; x++)
            for (var y = 0; y < height; y++)
                mapSystem.SetTile(map.Grid, new Vector2i(x, y), map.Tile.Tile);

            var gravityComponent = SEntMan.EnsureComponent<GravityComponent>(map.Grid.Owner);
            SEntMan.System<GravitySystem>().EnableGravity(map.Grid.Owner, gravityComponent);
        });
        await Settle();
        return map;
    }
}
