#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.Doors;
using Content.Server.NPC;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Content.Shared.DoAfter;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Prying.Systems;
using Content.Shared.Storage.EntitySystems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     An airlock and a firelock on one tile (<see cref="NpcDoorSystem"/>, steering's door handling): the NPC deals with
///         both, and does not swap its gun and its jaws of life every tick at the one it cannot open by hand.
/// </summary>
public sealed class KsNpcDoorFirelockTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private const string Firelock = "KsDoorFirelockTestFirelock";
    private const string Walker = "KsDoorFirelockTestMobWalker";
    private const string FirelockPrier = "KsDoorFirelockTestMobFirelockPrier";
    private const string CounterWindoor = "Windoor";
    private const string CounterTable = "TableReinforced";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: Firelock
  id: KsDoorFirelockTestFirelock

- type: entity
  parent: KsSquadTestMobSyndicate
  id: KsDoorFirelockTestMobWalker
  components:
  - type: Hands
  - type: Inventory
    templateId: human
  - type: ContainerContainer
  - type: DoAfter
  - type: Climbing
  - type: InputMover
  - type: MobMover
  - type: MovementSpeedModifier
  - type: NpcDoorUser
    breachWhenBlocked: true
    maxDetourExtraDistance: 0

- type: entity
  parent: KsDoorFirelockTestMobWalker
  id: KsDoorFirelockTestMobFirelockPrier
  components:
  - type: NpcDoorUser
    priesLockedFirelocks: true
";

    private sealed class Scene
    {
        public IEntityManager EntManager = default!;
        public EntityUid GridUid;
        public EntityUid AirlockUid;
        public EntityUid FirelockUid;
        public EntityUid WalkerUid;
        public EntityUid GunUid;
        public EntityUid JawsUid;
        public EntityUid BeltUid;
    }

    /// <summary>
    ///     A wall across the whole grid at x = 2 with an airlock and a firelock on its one gap, a walker holding a pistol
    ///         with jaws of life on its belt, and the navmesh settled. The airlock can be another door, set across the way
    ///         through (<paramref name="airlockRotation"/>), and there can be a table on the tile too, put there before the
    ///         doors or after them.
    /// </summary>
    private async Task<Scene> SetUp(
        bool lockedFirelock,
        bool airlockFirst,
        string airlock = TestAirlock,
        Angle airlockRotation = default,
        string? table = null,
        bool tableFirst = true,
        bool firelockPowered = true,
        string walker = FirelockPrier)
    {
        var server = Pair.Server;
        var scene = new Scene { EntManager = server.ResolveDependency<IEntityManager>() };
        var entManager = scene.EntManager;
        var tileDefinitionManager = server.ResolveDependency<ITileDefinitionManager>();
        var map = await Pair.CreateTestMap();

        await server.WaitPost(() =>
        {
            scene.GridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-6, -6), new Vector2i(6, 6)).Owner;
            GiveGravity(entManager, scene.GridUid);

            for (var y = -6; y <= 6; y++)
            {
                if (y != 0)
                    SpawnAt(entManager, TestWall, scene.GridUid, 2, y);
            }

            SpawnDoors(scene, airlockFirst, airlock, airlockRotation, table, tableFirst, firelockPowered);

            // Firelocks start open: shut it, as one that has come down on an alarm is.
            var doorSystem = entManager.System<SharedDoorSystem>();
            doorSystem.StartClosing(scene.FirelockUid);
            var firelockComponent = entManager.GetComponent<FirelockComponent>(scene.FirelockUid);
            firelockComponent.Pressure = lockedFirelock;

            // The firelock system reads the pressure back from the air on every update of a shut firelock, and
            //      would put the staged value right: without its airtight body, it leaves the firelock alone.
            entManager.RemoveComponent<Content.Server.Atmos.Components.AirtightComponent>(scene.FirelockUid);

            SpawnWalker(scene, walker);
        });

        await Pair.RunTicksSync(120);
        await WaitForNavmeshSettled(Pair, scene.GridUid);
        Assert.That(entManager.GetComponent<DoorComponent>(scene.FirelockUid).State, Is.EqualTo(DoorState.Closed), "the firelock should be shut");
        return scene;
    }

    /// <summary>
    ///     The airlock and the firelock on the gap, in the order asked for, with the table on the tile if any.
    /// </summary>
    private static void SpawnDoors(Scene scene,
        bool airlockFirst,
        string airlock,
        Angle airlockRotation,
        string? table,
        bool tableFirst,
        bool firelockPowered)
    {
        var entManager = scene.EntManager;

        if (table != null && tableFirst)
            SpawnAt(entManager, table, scene.GridUid, 2, 0);

        if (airlockFirst)
            scene.AirlockUid = SpawnPoweredDoorAt(entManager, airlock, scene.GridUid, 2, 0);

        scene.FirelockUid = firelockPowered
            ? SpawnPoweredDoorAt(entManager, Firelock, scene.GridUid, 2, 0)
            : SpawnAt(entManager, Firelock, scene.GridUid, 2, 0);

        if (!airlockFirst)
            scene.AirlockUid = SpawnPoweredDoorAt(entManager, airlock, scene.GridUid, 2, 0);

        entManager.System<SharedTransformSystem>().SetLocalRotation(scene.AirlockUid, airlockRotation);

        if (table != null && !tableFirst)
            SpawnAt(entManager, table, scene.GridUid, 2, 0);
    }

    /// <summary>
    ///     The walker, holding a pistol, with jaws of life on its belt.
    /// </summary>
    private static void SpawnWalker(Scene scene, string walker)
    {
        var entManager = scene.EntManager;

        scene.WalkerUid = SpawnAt(entManager, walker, scene.GridUid, 0, 0);

        var handsSystem = entManager.System<SharedHandsSystem>();
        handsSystem.AddHand(scene.WalkerUid, "right", HandLocation.Right);
        handsSystem.AddHand(scene.WalkerUid, "left", HandLocation.Left);
        var coordinates = entManager.GetComponent<TransformComponent>(scene.WalkerUid).Coordinates;
        scene.GunUid = entManager.SpawnEntity(TestPistol, coordinates);
        Assert.That(handsSystem.TryPickup(scene.WalkerUid, scene.GunUid, "right"));
        scene.BeltUid = entManager.SpawnEntity(TestBelt, coordinates);
        Assert.That(entManager.System<Content.Shared.Inventory.InventorySystem>().TryEquip(scene.WalkerUid, scene.BeltUid, "belt", silent: true, force: true), "the belt should be worn");
        scene.JawsUid = entManager.SpawnEntity(TestJawsOfLife, coordinates);
        Assert.That(entManager.System<SharedStorageSystem>().Insert(scene.BeltUid, scene.JawsUid, out _, playSound: false));
        handsSystem.TrySetActiveHand(scene.WalkerUid, "right");
    }

    private async Task SendWalker(Scene scene, bool climbs = false, bool pries = false)
    {
        var entManager = scene.EntManager;

        await Pair.Server.WaitPost(() =>
        {
            var htnComponent = entManager.GetComponent<HTNComponent>(scene.WalkerUid);
            htnComponent.Blackboard.SetValue(NPCBlackboard.NavInteract, true);
            htnComponent.Blackboard.SetValue(NPCBlackboard.NavClimb, climbs);
            htnComponent.Blackboard.SetValue(NPCBlackboard.NavPry, pries);
            entManager.System<NPCSteeringSystem>().Register(scene.WalkerUid, new EntityCoordinates(scene.GridUid, new Vector2(4.5f, 0.5f)));
            entManager.System<NPCSystem>().WakeNPC(scene.WalkerUid, htnComponent);
        });
    }

    /// <summary>
    ///     Runs <paramref name="ticks"/> ticks, one at a time, and counts how often the active hand changes and how often
    ///         a breach starts, with a note of what happened each time.
    /// </summary>
    private async Task<(int HandChanges, int BreachStarts, string Log)> Watch(Scene scene, int ticks)
    {
        var entManager = scene.EntManager;
        var handsSystem = entManager.System<SharedHandsSystem>();
        string? lastHand = null;
        var wasBreaching = false;
        var handChanges = 0;
        var breachStarts = 0;
        var log = new StringBuilder();

        for (var i = 0; i < ticks; i++)
        {
            await Pair.RunTicksSync(1);
            await Pair.Server.WaitPost(() =>
            {
                var hand = handsSystem.GetActiveHand(scene.WalkerUid);
                if (lastHand != null && hand != lastHand)
                {
                    handChanges++;
                    log.Append($"[t{i} hand {lastHand}->{hand}]");
                }

                lastHand = hand;

                var breaching = entManager.HasComponent<NpcBreachingComponent>(scene.WalkerUid);
                if (breaching && !wasBreaching)
                {
                    breachStarts++;
                    log.Append($"[t{i} breach]");
                }

                wasBreaching = breaching;
            });
        }

        return (handChanges, breachStarts, log.ToString());
    }

    /// <summary>
    ///     A locked firelock behind (or in front of) an airlock on the same tile: the NPC takes the jaws out once and
    ///         pries, rather than swapping hands every tick, and gets through.
    /// </summary>
    [TestCase(true, false)]
    [TestCase(false, false)]
    [TestCase(true, true)]
    [TestCase(false, true)]
    public async Task TestLockedFirelockIsPriedWithoutSwapping(bool airlockFirst, bool airlockLockedToo)
    {
        var scene = await SetUp(lockedFirelock: true, airlockFirst, airlockLockedToo ? TestSecurityAirlock : TestAirlock);
        var entManager = scene.EntManager;
        await SendWalker(scene);

        var tickRate = (int) Pair.Server.ResolveDependency<Robust.Shared.Timing.IGameTiming>().TickRate;
        var (handChanges, breachStarts, log) = await Watch(scene, 3 * tickRate);

        Assert.Multiple(() =>
        {
            Assert.That(handChanges, Is.LessThanOrEqualTo(airlockLockedToo ? 4 : 2), $"the hand should change only to the jaws and back, once per door: {log}");
            Assert.That(breachStarts, Is.LessThanOrEqualTo(airlockLockedToo ? 2 : 1), $"one breach per door, not one a tick: {log}");
        });

        var transformSystem = entManager.System<SharedTransformSystem>();
        for (var i = 0; i < 120 && transformSystem.GetWorldPosition(scene.WalkerUid).X <= 3f; i++)
        {
            await Pair.RunTicksSync(tickRate);
        }

        Assert.That(transformSystem.GetWorldPosition(scene.WalkerUid).X, Is.GreaterThan(3f), "it should have got through");
    }

    /// <summary>
    ///     A locked firelock is left shut by one that is not set to pry them, jaws of life or not: it does not so much as take them
    ///         out, and its move ends rather than go on at the door for good.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task TestLockedFirelockIsLeftShut(bool airlockFirst)
    {
        var scene = await SetUp(lockedFirelock: true, airlockFirst, walker: Walker);
        var entManager = scene.EntManager;
        await SendWalker(scene);

        var tickRate = (int) Pair.Server.ResolveDependency<Robust.Shared.Timing.IGameTiming>().TickRate;
        var (handChanges, breachStarts, log) = await Watch(scene, 10 * tickRate);

        Assert.Multiple(() =>
        {
            Assert.That(breachStarts, Is.Zero, $"it should not force a firelock its lights warn it off: {log}");
            Assert.That(handChanges, Is.Zero, $"nor take anything out for it: {log}");
            Assert.That(entManager.GetComponent<DoorComponent>(scene.FirelockUid).State, Is.EqualTo(DoorState.Closed), "the firelock should still be shut");
            Assert.That(entManager.GetComponent<NPCSteeringComponent>(scene.WalkerUid).Status, Is.EqualTo(SteeringStatus.NoPath), "it should have given the move up");
        });
    }

    /// <summary>
    ///     With another way, much longer than walking through the firelock is, one that leaves locked firelocks shut takes it,
    ///         and one that pries them and goes on no detours does not.
    /// </summary>
    [Test]
    public async Task TestPathsGoRoundALockedFirelockForThoseThatLeaveItShut([Values] bool pries)
    {
        var scene = await SetUp(lockedFirelock: true, airlockFirst: true, walker: pries ? FirelockPrier : Walker);
        var entManager = scene.EntManager;
        await Pair.Server.WaitPost(() => OpenALongWayRound(scene));
        await WaitForNavmeshSettled(Pair, scene.GridUid);

        var tickRate = (int) Pair.Server.ResolveDependency<Robust.Shared.Timing.IGameTiming>().TickRate;
        var transformSystem = entManager.System<SharedTransformSystem>();
        var breachStarts = 0;

        // Sent again whenever it gives up, as a plan would.
        for (var i = 0; i < 90 && transformSystem.GetWorldPosition(scene.WalkerUid).X <= 3f; i++)
        {
            if (!entManager.TryGetComponent<NPCSteeringComponent>(scene.WalkerUid, out var steeringComponent) || steeringComponent.Status == SteeringStatus.NoPath)
            {
                await Pair.Server.WaitPost(() => entManager.System<NPCSteeringSystem>().Unregister(scene.WalkerUid));
                await SendWalker(scene);
            }

            breachStarts += (await Watch(scene, tickRate)).BreachStarts;
        }

        Assert.Multiple(() =>
        {
            Assert.That(transformSystem.GetWorldPosition(scene.WalkerUid).X, Is.GreaterThan(3f), "it should have got to the other side");
            Assert.That(breachStarts > 0, Is.EqualTo(pries), "only one that pries locked firelocks goes through it");
        });
    }

    /// <summary>
    ///     Opens the top end of the wall, with a wall along the way there to go to the far end of first, and another beyond it.
    /// </summary>
    private static void OpenALongWayRound(Scene scene)
    {
        var entManager = scene.EntManager;
        var topOfWall = new EntityCoordinates(scene.GridUid, new Vector2(2.5f, 6.5f));

        foreach (var uid in entManager.System<EntityLookupSystem>().GetEntitiesInRange(topOfWall, 0.1f))
        {
            if (uid != scene.GridUid)
                entManager.DeleteEntity(uid);
        }

        for (var x = -5; x <= 5; x++)
        {
            if (x != 2)
                SpawnAt(entManager, TestWall, scene.GridUid, x, 3);
        }
    }

    /// <summary>
    ///     Not locked, the firelock opens by hand like the airlock: no tool is drawn.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task TestUnlockedFirelockIsOpenedByHand(bool airlockFirst)
    {
        var scene = await SetUp(lockedFirelock: false, airlockFirst);
        var entManager = scene.EntManager;
        await SendWalker(scene);

        var tickRate = (int) Pair.Server.ResolveDependency<Robust.Shared.Timing.IGameTiming>().TickRate;
        var (handChanges, breachStarts, log) = await Watch(scene, 10 * tickRate);

        var transformSystem = entManager.System<SharedTransformSystem>();
        Assert.Multiple(() =>
        {
            Assert.That(transformSystem.GetWorldPosition(scene.WalkerUid).X, Is.GreaterThan(3f), $"it should have got through: {log}");
            Assert.That(handChanges, Is.Zero, $"no tool should be drawn: {log}");
            Assert.That(breachStarts, Is.Zero, $"nothing to force: {log}");
        });
    }

    /// <summary>
    ///     A shut firelock and a windoor over a table, as on a counter: it opens the doors, or forces the one it has to, and
    ///         then climbs the table. The table does not hide the doors from it, nor the doors the table: one that will not
    ///         climb goes nowhere. Whichever was built first.
    /// </summary>
    [TestCase(false, true, true)]
    [TestCase(false, false, true)]
    [TestCase(true, true, true)]
    [TestCase(true, false, true)]
    [TestCase(false, true, false)]
    [TestCase(false, true, true, true)] // one that pries doors for itself climbs what they stood over, too
    public async Task TestDoorsOverATableAreOpenedThenClimbed(bool lockedFirelock, bool tableFirst, bool climbs, bool pries = false)
    {
        var scene = await SetUp(lockedFirelock, airlockFirst: false, CounterWindoor, Angle.FromDegrees(-90), CounterTable, tableFirst);
        await SendWalker(scene, climbs, pries);

        var transformSystem = scene.EntManager.System<SharedTransformSystem>();
        var tickRate = (int) Pair.Server.ResolveDependency<Robust.Shared.Timing.IGameTiming>().TickRate;

        // Prying and climbing take a few seconds; this is several times that.
        for (var i = 0; i < 30 && transformSystem.GetWorldPosition(scene.WalkerUid).X <= 3f; i++)
        {
            await Pair.RunTicksSync(tickRate);
        }

        Assert.That(transformSystem.GetWorldPosition(scene.WalkerUid).X > 3f, Is.EqualTo(climbs), "only one that climbs gets over the counter");
    }

    /// <summary>
    ///     A firelock without power opens by hand for nobody, whatever holds it back: the NPC sees that it is dark and
    ///         forces it, rather than trying the handle for ever.
    /// </summary>
    [Test]
    public async Task TestUnpoweredFirelockIsForced()
    {
        var scene = await SetUp(lockedFirelock: false, airlockFirst: true, firelockPowered: false);
        var entManager = scene.EntManager;

        await Pair.Server.WaitAssertion(() =>
            Assert.That(entManager.System<NpcDoorSystem>().GetDoorAccess(scene.WalkerUid, scene.FirelockUid), Is.EqualTo(NpcDoorAccess.Locked)));

        await SendWalker(scene);

        var transformSystem = entManager.System<SharedTransformSystem>();
        var tickRate = (int) Pair.Server.ResolveDependency<Robust.Shared.Timing.IGameTiming>().TickRate;

        for (var i = 0; i < 60 && transformSystem.GetWorldPosition(scene.WalkerUid).X <= 3f; i++)
        {
            await Pair.RunTicksSync(tickRate);
        }

        Assert.That(transformSystem.GetWorldPosition(scene.WalkerUid).X, Is.GreaterThan(3f), "it should have forced the firelock");
    }

    /// <summary>
    ///     A pry that starts nothing is not a breach: with the same pry already on the clock (a duplicate do-after is
    ///         refused, though the prying system still reports the attempt as made), starting one is refused, and leaves
    ///         no breach and the weapon in hand. A door steering failed to start forcing like that is left alone for a
    ///         while: no new try (and no swap of hands) each tick.
    /// </summary>
    [Test]
    public async Task TestRefusedPryIsNoBreach()
    {
        var scene = await SetUp(lockedFirelock: true, airlockFirst: true);
        var entManager = scene.EntManager;
        var doorSystem = entManager.System<NpcDoorSystem>();
        var doAfterSystem = entManager.System<SharedDoAfterSystem>();
        var retryDelay = TimeSpan.Zero;

        await Pair.Server.WaitAssertion(() =>
        {
            StartPry();
            Assert.That(doorSystem.TryStartBreach(scene.WalkerUid, scene.FirelockUid, scene.JawsUid, NpcDoorSystem.DefaultBreachTimeout, fromSteering: false),
                Is.False, "a pry that could not start should not count as a breach");
            Assert.That(entManager.HasComponent<NpcBreachingComponent>(scene.WalkerUid), Is.False, "and leaves no breach behind");
            Assert.That(entManager.System<SharedHandsSystem>().GetActiveHand(scene.WalkerUid), Is.EqualTo("right"), "with the weapon still in hand");
            Assert.That(doorSystem.IsBreachRetryPending(scene.WalkerUid, scene.FirelockUid), Is.False, "a breach steering did not ask for should not hold it off the door");

            // The refused one also ended the pry it was a duplicate of. Steering's does too, so its second try is up against nothing but the wait.
            var steeringPryId = StartPry();
            Assert.That(doorSystem.TryBreachBlockingDoor(scene.WalkerUid, scene.FirelockUid), Is.False, "steering's start should fail while the other pry runs");
            Assert.That(doAfterSystem.GetStatus(steeringPryId), Is.Not.EqualTo(DoAfterStatus.Running), "precondition: no pry is left to refuse the next as a duplicate");
            Assert.That(doorSystem.TryBreachBlockingDoor(scene.WalkerUid, scene.FirelockUid), Is.False, "and steering should not try again straight away");
            retryDelay = entManager.GetComponent<NpcDoorUserComponent>(scene.WalkerUid).BreachRetryDelay;
        });

        // Only the wait held it back: with that over, the same start works.
        await Pair.RunTicksSync((int) ((retryDelay.TotalSeconds + 0.5) * Pair.Server.ResolveDependency<Robust.Shared.Timing.IGameTiming>().TickRate));
        await Pair.Server.WaitAssertion(() =>
            Assert.That(doorSystem.TryBreachBlockingDoor(scene.WalkerUid, scene.FirelockUid), "a while later steering should force the door"));

        DoAfterId? StartPry()
        {
            Assert.That(entManager.System<PryingSystem>().TryPry(scene.FirelockUid, scene.WalkerUid, out var pryId, scene.JawsUid) && pryId != null,
                "the pry that is already under way should start");
            return pryId;
        }
    }

    /// <summary>
    ///     Ending a breach part way ends the pry it started, rather than leave it running to refuse the next one.
    /// </summary>
    [Test]
    public async Task TestStoppedBreachEndsItsPry()
    {
        var scene = await SetUp(lockedFirelock: true, airlockFirst: true);
        var entManager = scene.EntManager;
        var doorSystem = entManager.System<NpcDoorSystem>();
        var doAfterSystem = entManager.System<SharedDoAfterSystem>();
        var running = true;
        var secondStarted = false;

        await Pair.Server.WaitPost(() =>
        {
            Assert.That(doorSystem.TryStartBreach(scene.WalkerUid, scene.FirelockUid, scene.JawsUid, NpcDoorSystem.DefaultBreachTimeout, fromSteering: false),
                "the first breach should start");
            var doAfterId = entManager.GetComponent<NpcBreachingComponent>(scene.WalkerUid).DoAfterId;
            doorSystem.StopBreach(scene.WalkerUid);
            running = doAfterSystem.GetStatus(doAfterId) == DoAfterStatus.Running;

            secondStarted = doorSystem.TryStartBreach(scene.WalkerUid, scene.FirelockUid, scene.JawsUid, NpcDoorSystem.DefaultBreachTimeout, fromSteering: false);
        });

        Assert.Multiple(() =>
        {
            Assert.That(running, Is.False, "the pry should not outlive the breach");
            Assert.That(secondStarted, "so the next breach on the same door starts");
        });
    }

    /// <summary>
    ///     A firelock holding back pressure shows it, so an NPC without the access to override it believes it locked
    ///         (and goes round or forces it, instead of trying it and being reported as refused); one let through by its
    ///         access, or a firelock that is not holding anything back, is believed openable.
    /// </summary>
    [TestCase(true, NpcDoorAccess.Locked)]
    [TestCase(false, NpcDoorAccess.Openable)]
    public async Task TestLockedFirelockIsBelievedLocked(bool locked, NpcDoorAccess expected)
    {
        var scene = await SetUp(lockedFirelock: locked, airlockFirst: true);
        var entManager = scene.EntManager;
        var access = NpcDoorAccess.Open;

        await Pair.Server.WaitPost(() => access = entManager.System<NpcDoorSystem>().GetDoorAccess(scene.WalkerUid, scene.FirelockUid));

        Assert.That(access, Is.EqualTo(expected));
    }
}
