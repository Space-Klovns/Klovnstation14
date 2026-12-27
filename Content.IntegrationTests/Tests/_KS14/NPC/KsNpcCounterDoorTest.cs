#nullable enable
using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.Doors;
using Content.Server.NPC;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Pathfinding;
using Content.Server.NPC.Systems;
using Content.Shared.Access;
using Content.Shared.Access.Systems;
using Content.Shared.Climbing.Components;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Content.Shared.Tools.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     A counter in a wall that is the only way across, with doors that stay shut over it: an NPC opens, pries or smashes
///         what it can, and at anything else gives up as at any blocked door, from the floor or from on top of the counter.
/// </summary>
public sealed class KsNpcCounterDoorTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private const string Climber = "KsCounterDoorTestMobClimber";
    private const string Prier = "KsCounterDoorTestMobPrier";
    private const string Smasher = "KsCounterDoorTestMobSmasher";
    private const string WeakSmasher = "KsCounterDoorTestMobWeakSmasher";
    private const string Wall = "KsDoorTestUnbreakableWall";
    private const string Counter = "TableReinforced";
    private const string PublicWindoor = "Windoor";
    private const string LockedWindoor = "WindoorHydroponicsLocked";
    private const string FullTileDoor = "Firelock";
    private const string LockedAirlock = "AirlockCommandLocked";
    private const string Barricade = "BarricadeBlock";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsSquadTestMobSyndicate
  id: KsCounterDoorTestMobClimber
  components:
  - type: DoAfter
  - type: Climbing
  - type: InputMover
  - type: MobMover
  - type: MovementSpeedModifier

- type: entity
  parent: KsCounterDoorTestMobClimber
  id: KsCounterDoorTestMobPrier
  components:
  - type: Prying
    pryPowered: true
    force: true

- type: entity
  parent: KsCounterDoorTestMobPrier
  id: KsCounterDoorTestMobSmasher
  components:
  - type: CombatMode
  - type: MeleeWeapon
    attackRate: 2
    damage:
      types:
        Structural: 200

# Hits, and does nothing to anything
- type: entity
  parent: KsCounterDoorTestMobSmasher
  id: KsCounterDoorTestMobWeakSmasher
  components:
  - type: MeleeWeapon
    attackRate: 2
    damage:
      types:
        Structural: 0
";

    private readonly ProtoId<AccessLevelPrototype> _otherAccess = "Command";

    private sealed class Scene
    {
        public IEntityManager EntManager = default!;
        public EntityUid GridUid;
        public EntityUid WalkerUid;

        /// <summary>
        ///     The doors over the counter, in the order they were asked for.
        /// </summary>
        public readonly List<EntityUid> DoorUids = new();

        public bool IsAcross => EntManager.GetComponent<TransformComponent>(WalkerUid).LocalPosition.X > 3.2f;

        public string Describe()
        {
            return $"it is at {EntManager.GetComponent<TransformComponent>(WalkerUid).LocalPosition}, steering {EntManager.GetComponentOrNull<NPCSteeringComponent>(WalkerUid)?.Status}";
        }
    }

    /// <summary>
    ///     A wall across the whole grid at x = 2 with a counter in its one gap and <paramref name="doors"/> over it, turned
    ///         as given, and <paramref name="walker"/> beside it at x = 1. Full tile doors are shut first.
    /// </summary>
    private async Task<Scene> SetUp(string walker, params (string Door, float Degrees)[] doors)
    {
        var server = Pair.Server;
        var scene = new Scene { EntManager = server.ResolveDependency<IEntityManager>() };
        var entManager = scene.EntManager;
        var map = await Pair.CreateTestMap();

        await server.WaitPost(() =>
        {
            scene.GridUid = MakeGrid(entManager, server.ResolveDependency<ITileDefinitionManager>(), map.MapId, map.Grid, new Vector2i(-4, -4), new Vector2i(6, 4)).Owner;
            GiveGravity(entManager, scene.GridUid);

            for (var y = -4; y <= 4; y++)
            {
                SpawnAt(entManager, y == 0 ? Counter : Wall, scene.GridUid, 2, y);
            }

            foreach (var (door, degrees) in doors)
            {
                var doorUid = SpawnPoweredDoorAt(entManager, door, scene.GridUid, 2, 0);
                entManager.System<SharedTransformSystem>().SetLocalRotation(doorUid, Angle.FromDegrees(degrees));
                scene.DoorUids.Add(doorUid);

                if (door != FullTileDoor)
                    continue;

                // Nothing but the test opens or shuts it, whatever the air does.
                entManager.System<SharedDoorSystem>().StartClosing(doorUid);
                entManager.RemoveComponent<Content.Server.Atmos.Components.AirtightComponent>(doorUid);
            }

            scene.WalkerUid = SpawnAt(entManager, walker, scene.GridUid, 1, 0);
        });

        await Pair.RunSeconds(3f);
        await WaitForNavmeshSettled(Pair, scene.GridUid);

        await server.WaitAssertion(() =>
        {
            foreach (var doorUid in scene.DoorUids)
            {
                Assert.That(entManager.GetComponent<DoorComponent>(doorUid).State, Is.EqualTo(DoorState.Closed), "every door should be shut to begin with");
            }
        });

        return scene;
    }

    /// <summary>
    ///     Sends the walker across, able to do whatever its components are for.
    /// </summary>
    private void Send(Scene scene, bool pries = false, bool smashes = false)
    {
        var entManager = scene.EntManager;
        var htnComponent = entManager.GetComponent<HTNComponent>(scene.WalkerUid);
        htnComponent.Blackboard.SetValue(NPCBlackboard.NavInteract, true);
        htnComponent.Blackboard.SetValue(NPCBlackboard.NavClimb, true);
        htnComponent.Blackboard.SetValue(NPCBlackboard.NavPry, pries);
        htnComponent.Blackboard.SetValue(NPCBlackboard.NavSmash, smashes);

        var steeringComponent = entManager.System<NPCSteeringSystem>().Register(scene.WalkerUid, new EntityCoordinates(scene.GridUid, new Vector2(4.5f, 0.5f)));
        steeringComponent.Flags = entManager.System<PathfindingSystem>().GetFlags(scene.WalkerUid);
        entManager.System<NPCSystem>().WakeNPC(scene.WalkerUid, htnComponent);
    }

    /// <summary>
    ///     Opens a door for good and waits until nothing collides with it, without waiting for the navmesh.
    /// </summary>
    private async Task OpenForGood(Scene scene, EntityUid doorUid)
    {
        var entManager = scene.EntManager;
        await Pair.Server.WaitPost(() =>
        {
            // What shuts it again by itself.
            entManager.RemoveComponent<AirlockComponent>(doorUid);
            entManager.System<SharedDoorSystem>().StartOpening(doorUid);
        });

        // Before it is all the way open, and at once: the navmesh is rebuilt a moment after.
        Assert.That(await WaitUntil(() => !entManager.GetComponent<PhysicsComponent>(doorUid).CanCollide, 5f), "the door should open");
    }

    /// <summary>
    ///     Runs until <paramref name="condition"/>, looked at on every tick, or for <paramref name="seconds"/>.
    /// </summary>
    private async Task<bool> WaitUntil(Func<bool> condition, float seconds)
    {
        var tickRate = Pair.Server.ResolveDependency<Robust.Shared.Timing.IGameTiming>().TickRate;
        var met = false;

        for (var i = 0; i < seconds * tickRate && !met; i++)
        {
            await Pair.RunTicksSync(1);
            await Pair.Server.WaitPost(() => met = condition());
        }

        return met;
    }

    /// <summary>
    ///     Waits for the walker to give up, and checks that it has not got across and that its paths go round
    ///         <paramref name="doorUid"/> from now on.
    /// </summary>
    private async Task AssertGivesUpAt(Scene scene, EntityUid doorUid)
    {
        var entManager = scene.EntManager;
        var gaveUp = await WaitUntil(() => entManager.GetComponent<NPCSteeringComponent>(scene.WalkerUid).Status == SteeringStatus.NoPath, 20f);

        await Pair.Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(gaveUp, $"it should give up; {scene.Describe()}");
                Assert.That(scene.IsAcross, Is.False, "nothing should have let it across");
                Assert.That(entManager.System<NpcDoorSystem>().IsBlocked(scene.WalkerUid, doorUid), "its next path should go round the door that stopped it");
            });
        });
    }

    /// <summary>
    ///     The doors it can see are open, so it climbs up, and a locked windoor on the far edge of the counter is then in its
    ///         way: it pries that from where it is, or gives up at it, and does not push at it for ever.
    /// </summary>
    [TestCase(true, true)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(false, false)]
    public async Task TestLockedWindoorBeyondTheTable(bool pries, bool nearDoor)
    {
        var scene = nearDoor
            ? await SetUp(Prier, (LockedWindoor, 90f), (PublicWindoor, -90f))
            : await SetUp(Prier, (LockedWindoor, 90f));

        if (nearDoor)
        {
            await OpenForGood(scene, scene.DoorUids[1]);
            await Pair.RunSeconds(1f);
            await WaitForNavmeshSettled(Pair, scene.GridUid);
        }

        await Pair.Server.WaitPost(() => Send(scene, pries: pries));

        if (pries)
            Assert.That(await WaitUntil(() => scene.IsAcross, 30f), $"it should pry the far windoor and get across; {scene.Describe()}");
        else
            await AssertGivesUpAt(scene, scene.DoorUids[0]);
    }

    /// <summary>
    ///     A door stands open, though the navmesh does not know yet, and the one behind it refuses it: it does not climb the
    ///         counter towards a door that is shut to it.
    /// </summary>
    [Test]
    public async Task TestNoClimbTowardsAShutDoor()
    {
        var scene = await SetUp(Climber, (FullTileDoor, 0f), (PublicWindoor, 90f));
        var entManager = scene.EntManager;

        await Pair.Server.WaitPost(() =>
        {
            // Behind its back, so that it is refused rather than knowing better.
            var accessReaderSystem = entManager.System<AccessReaderSystem>();
            Assert.That(accessReaderSystem.GetMainAccessReader(scene.DoorUids[1], out var readerEntity));
            accessReaderSystem.TrySetAccesses(readerEntity!.Value, new List<ProtoId<AccessLevelPrototype>> { _otherAccess });
        });

        await OpenForGood(scene, scene.DoorUids[0]);

        var climbed = false;
        await Pair.Server.WaitPost(() => Send(scene));
        var gaveUp = await WaitUntil(() =>
        {
            climbed |= entManager.GetComponent<ClimbingComponent>(scene.WalkerUid).IsClimbing;
            return entManager.GetComponent<NPCSteeringComponent>(scene.WalkerUid).Status == SteeringStatus.NoPath;
        }, 20f);

        Assert.That(gaveUp, $"it should give up; {scene.Describe()}");
        Assert.That(climbed, Is.False, "it should not climb towards a door that is shut to it");
        await AssertGivesUpAt(scene, scene.DoorUids[1]);
    }

    /// <summary>
    ///     A welded door pries for nobody: one that also smashes hits it until it gives way, not once, and then climbs
    ///         what it stood over.
    /// </summary>
    [Test]
    public async Task TestWeldedDoorOverATableIsSmashed()
    {
        var scene = await SetUp(Smasher, (FullTileDoor, 0f));
        await Weld(scene, scene.DoorUids[0]);
        await Pair.RunSeconds(1f);
        await WaitForNavmeshSettled(Pair, scene.GridUid);

        await Pair.Server.WaitPost(() => Send(scene, pries: true, smashes: true));

        Assert.That(await WaitUntil(() => scene.IsAcross, 30f), $"it should smash the door and get across; {scene.Describe()}");
    }

    /// <summary>
    ///     A shut firelock takes every blow meant for an airlock on its tile: it hits the door it can reach, whichever of
    ///         them it tried to open first, until both are gone.
    /// </summary>
    [Test]
    public async Task TestTwoShutDoorsAreBothSmashed([Values] bool airlockFirst)
    {
        var scene = airlockFirst
            ? await SetUp(Smasher, (LockedAirlock, 0f), (FullTileDoor, 0f))
            : await SetUp(Smasher, (FullTileDoor, 0f), (LockedAirlock, 0f));
        await Weld(scene, scene.DoorUids[airlockFirst ? 1 : 0]);
        await Pair.RunSeconds(1f);
        await WaitForNavmeshSettled(Pair, scene.GridUid);

        await Pair.Server.WaitPost(() => Send(scene, smashes: true));

        Assert.That(await WaitUntil(() => scene.IsAcross, 25f), $"it should smash both doors and get across; {scene.Describe()}");
    }

    /// <summary>
    ///     A barricade across a shut door is no door, and nothing gets at the door past it: it goes first.
    /// </summary>
    [Test]
    public async Task TestBarricadedDoorIsSmashed()
    {
        var scene = await SetUp(Smasher, (LockedAirlock, 0f));
        await Pair.Server.WaitPost(() => SpawnAt(scene.EntManager, Barricade, scene.GridUid, 2, 0));
        await Pair.RunSeconds(1f);
        await WaitForNavmeshSettled(Pair, scene.GridUid);

        await Pair.Server.WaitPost(() => Send(scene, smashes: true));

        Assert.That(await WaitUntil(() => scene.IsAcross, 25f), $"it should smash the barricade and the door and get across; {scene.Describe()}");
    }

    /// <summary>
    ///     One whose blows do nothing to the door gives up at it rather than hit it for ever.
    /// </summary>
    [Test]
    public async Task TestBlowsThatDoNothingStop()
    {
        var scene = await SetUp(WeakSmasher, (FullTileDoor, 0f));
        await Weld(scene, scene.DoorUids[0]);
        await Pair.RunSeconds(1f);
        await WaitForNavmeshSettled(Pair, scene.GridUid);

        await Pair.Server.WaitPost(() => Send(scene, pries: true, smashes: true));
        await AssertGivesUpAt(scene, scene.DoorUids[0]);
    }

    /// <summary>
    ///     A door welded after its path was made stops one that only pries, for all that prying never says no.
    /// </summary>
    [Test]
    public async Task TestWeldedDoorStopsOneThatOnlyPries()
    {
        var scene = await SetUp(Prier, (FullTileDoor, 0f));
        var entManager = scene.EntManager;

        await Pair.Server.WaitPost(() =>
        {
            // Just out of reach of the door when it has a path, and there before the navmesh shows the weld and it has none.
            entManager.System<SharedTransformSystem>().SetCoordinates(scene.WalkerUid, new EntityCoordinates(scene.GridUid, new Vector2(0.75f, 0.5f)));

            // Power gone, so that it does not open by hand in the meantime.
            entManager.System<Content.Shared.Power.EntitySystems.SharedPowerReceiverSystem>().SetNeedsPower(scene.DoorUids[0], true);
            Send(scene, pries: true);
        });

        Assert.That(await WaitUntil(() => entManager.GetComponent<NPCSteeringComponent>(scene.WalkerUid).CurrentPath.Count > 0, 5f), "the test needs it to have a path");
        await Weld(scene, scene.DoorUids[0]);
        await AssertGivesUpAt(scene, scene.DoorUids[0]);
    }

    private async Task Weld(Scene scene, EntityUid doorUid)
    {
        await Pair.Server.WaitAssertion(() =>
        {
            scene.EntManager.System<WeldableSystem>().SetWeldedState(doorUid, true);
            Assert.That(scene.EntManager.GetComponent<DoorComponent>(doorUid).State, Is.EqualTo(DoorState.Welded), "the test needs it welded");
        });
    }
}
