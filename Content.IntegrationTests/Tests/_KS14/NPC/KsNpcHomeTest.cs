#nullable enable
using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators;
using Content.Server._KS14.NPC.Home;
using Content.Server._KS14.NPC.Meters;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Squad.Tactics.Hunt;
using Content.Server._KS14.NPC.Squad.Tactics;
using Content.Server._KS14.NPC.Squad.Tactics.Orders;
using Content.Server.Atmos.EntitySystems;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Content.Shared._KS14.NPC;
using Content.Shared.Atmos;
using Content.Shared.NPC;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     <see cref="NpcHomeComponent"/>: where an NPC was posted, how far from there it hunts and chases, and walking back
///         once things are quiet. One without it goes wherever a fight takes it, as ever.
/// </summary>
/// <remarks>
///     The tactics tests drive <see cref="NpcSquadTacticsSystem.UpdateNow()"/> with the system paused, and stage beliefs with
///         <see cref="NpcPerceptionSystem.SetContact"/>. Every NPC here is on its own, so it walks for itself.
/// </remarks>
[TestFixture]
[TestOf(typeof(NpcHomeSystem))]
public sealed class KsNpcHomeTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    // Not static: test prototypes, which the YAML linter does not know.
    private readonly EntProtoId _freeMob = "KsHomeTestMobFree";
    private readonly EntProtoId _leashedMob = "KsHomeTestMobLeashed";
    private readonly EntProtoId _walker = "KsHomeTestWalker";
    private readonly ProtoId<NpcMeterPrototype> _caution = "KsHomeTestCaution";

    [TestPrototypes]
    private const string Prototypes = @"
- type: npcMeter
  id: KsHomeTestCaution
  max: 100
  decayPerSecond: 0

# On its own, cautious enough to hunt a disturbance once its caution is up, and a long watch, so a hunt for a hostile
#   stays in it: out in the open, a search would be over at once, with everything in sight.
- type: entity
  parent: KsSquadTestMobSyndicate
  id: KsHomeTestMobFree
  components:
  - type: NpcSquadMember
    canLead: false
    tactics:
      watchTime: 30
      cautionMeter: KsHomeTestCaution
      cautiousHuntThreshold: 30

- type: entity
  parent: KsHomeTestMobFree
  id: KsHomeTestMobLeashed
  components:
  - type: NpcHome
    hearingLeash: 4
    chaseLeash: 8
    returnDistance: 3
    combatMarker: KsHomeTestInCombat

# A real body to walk with, as where it stops is the point.
- type: entity
  parent: MobHuman
  id: KsHomeTestWalker
  components:
  - type: NpcHome
    chaseLeash: 5
";

    /// <summary>
    ///     A hostile lost beyond the chase leash is let go of; one lost within it is hunted, and given up on once where it
    ///         should be by now goes past the leash. One with no home hunts it however far off.
    /// </summary>
    [Test]
    public async Task TestNothingHuntedBeyondTheChaseLeash()
    {
        var scene = await SetUpTactics();
        EntityUid leashedUid = default;
        EntityUid freeUid = default;

        await Pair.Server.WaitPost(() =>
        {
            leashedUid = SpawnAt(scene.EntManager, _leashedMob, scene.GridUid, 0, 0);
            freeUid = SpawnAt(scene.EntManager, _freeMob, scene.GridUid, 0, 4);
        });

        await Wake(scene, leashedUid, freeUid);

        await Pair.Server.WaitAssertion(() =>
        {
            var chaseLeash = scene.EntManager.GetComponent<NpcHomeComponent>(leashedUid).ChaseLeash;
            var beyond = scene.At(chaseLeash + 4f, 0f);

            var beyondTargetUid = StageLost(scene, leashedUid, beyond);
            StageLost(scene, freeUid, beyond);
            scene.TacticsSystem.UpdateNow();

            Assert.Multiple(() =>
            {
                Assert.That(scene.TacticsSystem.GetHunt(leashedUid), Is.Null, "a hostile lost beyond its chase leash should be let go of");
                Assert.That(scene.TacticsSystem.GetHunt(freeUid), Is.Not.Null, "one with no home should hunt it");
            });

            scene.PerceptionSystem.ForgetContact(leashedUid, beyondTargetUid);
            StageLost(scene, leashedUid, scene.At(chaseLeash - 3f, 0f));
            scene.TacticsSystem.UpdateNow();

            var hunt = scene.TacticsSystem.GetHunt(leashedUid);
            Assert.That(hunt, Is.Not.Null, "one lost within its chase leash should be hunted");
            Assert.That(hunt!.Phase, Is.Not.EqualTo(NpcHuntPhase.Exhausted), "and not given up on yet");

            // Where it should be by now has gone out past the leash.
            hunt.PredictedCoordinates = beyond;
            scene.TacticsSystem.UpdateNow();

            Assert.That(hunt.Phase, Is.EqualTo(NpcHuntPhase.Exhausted), "a hunt whose hostile has gone past the chase leash should be given up");
        });
    }

    /// <summary>
    ///     A disturbance beyond the hearing leash, passed on by someone posted further out, is not looked into, however
    ///         cautious; one within it is.
    /// </summary>
    [Test]
    public async Task TestNoDisturbanceHuntedBeyondTheHearingLeash()
    {
        var scene = await SetUpTactics();
        EntityUid leashedUid = default;

        await Pair.Server.WaitPost(() => leashedUid = SpawnAt(scene.EntManager, _leashedMob, scene.GridUid, 0, 0));
        await Wake(scene, leashedUid);

        await Pair.Server.WaitAssertion(() =>
        {
            scene.EntManager.System<NpcMeterSystem>().Set(leashedUid, _caution, 100f);
            var hearingLeash = scene.EntManager.GetComponent<NpcHomeComponent>(leashedUid).HearingLeash;

            scene.TacticsSystem.NoteDisturbance(leashedUid, scene.At(hearingLeash + 3f, 0f));
            scene.TacticsSystem.UpdateNow();

            Assert.Multiple(() =>
            {
                Assert.That(scene.TacticsSystem.GetHunt(leashedUid), Is.Null, "a disturbance beyond the hearing leash should not be hunted");
                Assert.That(scene.EntManager.HasComponent<NpcPendingDisturbanceComponent>(leashedUid), Is.False,
                    "nor kept, to be asked about again every update");
            });

            scene.TacticsSystem.NoteDisturbance(leashedUid, scene.At(hearingLeash - 2f, 0f));
            scene.TacticsSystem.UpdateNow();

            Assert.That(scene.TacticsSystem.GetHunt(leashedUid), Is.Not.Null, "one within it should be");
        });
    }

    /// <summary>
    ///     Posted where it was spawned. Away from there, once it has stood down and nothing is going on, it is sent back,
    ///         all the way; not while it has a hostile in sight or has not stood down from a fight, and never without a home.
    /// </summary>
    [Test]
    public async Task TestWalksBackToItsPostOnceQuiet()
    {
        var scene = await SetUpTactics();
        EntityUid leashedUid = default;
        EntityUid freeUid = default;
        EntityUid targetUid = default;
        var post = default(EntityCoordinates);

        var otherMap = await Pair.CreateTestMap();

        await Pair.Server.WaitPost(() =>
        {
            post = scene.At(0f, 0f);
            leashedUid = scene.EntManager.SpawnAttachedTo(_leashedMob, post);
            freeUid = SpawnAt(scene.EntManager, _freeMob, scene.GridUid, 0, 4);
            targetUid = scene.EntManager.SpawnAttachedTo(NanoTrasenMob, new EntityCoordinates(otherMap.Grid, Vector2.Zero));
        });

        await Wake(scene, leashedUid, freeUid);

        await Pair.Server.WaitAssertion(() =>
        {
            var homeSystem = scene.EntManager.System<NpcHomeSystem>();
            Assert.That(homeSystem.TryGetHome(leashedUid, out var home) &&
                home.TryDistance(scene.EntManager, scene.TransformSystem, post, out var homeDistance) && homeDistance < 0.01f,
                "its post should be where it was spawned");

            var returnDistance = scene.EntManager.GetComponent<NpcHomeComponent>(leashedUid).ReturnDistance;
            var away = scene.At(returnDistance + 3f, 0f);

            scene.TacticsSystem.UpdateNow();
            Assert.That(scene.OrderSystem.TryGetOrder(leashedUid, out _), Is.False, "at its post, it has nowhere to go");

            scene.TransformSystem.SetCoordinates(leashedUid, away);
            scene.TransformSystem.SetCoordinates(freeUid, scene.At(returnDistance + 3f, 4f));

            // Not stood down from a fight: stays.
            var htnComponent = scene.EntManager.GetComponent<HTNComponent>(leashedUid);
            var combatMarker = scene.EntManager.GetComponent<NpcHomeComponent>(leashedUid).CombatMarker;
            htnComponent.Blackboard.SetValue(EnsureVirtualMarkerOperator.MarkerSet, new HashSet<string> { combatMarker });
            scene.TacticsSystem.UpdateNow();
            Assert.That(scene.OrderSystem.TryGetOrder(leashedUid, out _), Is.False, "one that has not stood down from a fight should stay");
            htnComponent.Blackboard.Remove<HashSet<string>>(EnsureVirtualMarkerOperator.MarkerSet);

            // A hostile in sight: it fights on from where it is.
            var now = IoCManager.Resolve<IGameTiming>().CurTime;
            scene.PerceptionSystem.SetContact(leashedUid, targetUid, new NpcContact(NpcContactState.Visible,
                now, now, now, scene.At(-6f, 0f), default, null, Reacted: true, ReactAt: now));
            scene.TacticsSystem.UpdateNow();
            Assert.That(scene.OrderSystem.TryGetOrder(leashedUid, out var fightingOrder) && fightingOrder.Kind == NpcOrderKind.Regroup, Is.False,
                "one with a hostile in sight should not be sent back");
            scene.PerceptionSystem.ForgetContact(leashedUid, targetUid);

            // Quiet: back it goes.
            scene.TacticsSystem.UpdateNow();
            Assert.Multiple(() =>
            {
                Assert.That(scene.OrderSystem.TryGetOrder(leashedUid, out var order) && order.Kind == NpcOrderKind.Regroup,
                    $"stood down, with nothing going on, it should be sent back to its post, but has {order.Kind}");
                Assert.That(order.Coordinates.TryDistance(scene.EntManager, scene.TransformSystem, post, out var orderDistance) && orderDistance < 0.01f,
                    "to its post");
                Assert.That(scene.OrderSystem.TryGetOrder(freeUid, out _), Is.False, "one with no post stays where it ends up");
            });

            // Within the distance it would set off from, but not there yet: it keeps going.
            scene.TransformSystem.SetCoordinates(leashedUid, scene.At(returnDistance - 1f, 0f));
            scene.TacticsSystem.UpdateNow();
            Assert.That(scene.OrderSystem.TryGetOrder(leashedUid, out var nearOrder) && nearOrder.Kind == NpcOrderKind.Regroup,
                "once on its way, it should go all the way back");

            scene.TransformSystem.SetCoordinates(leashedUid, post);
            scene.TacticsSystem.UpdateNow();
            Assert.That(scene.OrderSystem.TryGetOrder(leashedUid, out _), Is.False, "back at its post, the order is done");
        });
    }

    /// <summary>
    ///     Walking out, it stops at the edge of its chase leash and holds there, whatever it was sent after; sent back in, it
    ///         walks.
    /// </summary>
    [Test]
    public async Task TestHoldsAtTheEdgeOfTheChaseLeash()
    {
        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var tileDefinitionManager = server.ResolveDependency<ITileDefinitionManager>();
        var map = await Pair.CreateTestMap();
        var min = new Vector2i(-4, -4);
        var max = new Vector2i(20, 4);
        EntityUid gridUid = default;

        await server.WaitPost(() =>
        {
            gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, min, max).Owner;

            // Weightless, it would drift on past wherever it stopped walking.
            GiveGravity(entManager, gridUid);

            // Air to breathe, so that nothing but the walking slows it.
            var moles = new float[Atmospherics.AdjustedNumberOfGases];
            moles[(int) Gas.Oxygen] = 21.824779f;
            moles[(int) Gas.Nitrogen] = 82.10312f;
            entManager.System<AtmosphereSystem>().SetMapAtmosphere(map.MapUid, space: false, new GasMixture(moles, Atmospherics.T20C));
        });

        await WaitForNavmesh(Pair, gridUid, min, max);

        EntityUid walkerUid = default;
        var chaseLeash = 0f;

        await server.WaitPost(() =>
        {
            walkerUid = SpawnAt(entManager, _walker, gridUid, 0, 0);
            chaseLeash = entManager.GetComponent<NpcHomeComponent>(walkerUid).ChaseLeash;
            entManager.EnsureComponent<ActiveNPCComponent>(walkerUid);
            entManager.System<NPCSteeringSystem>().Register(walkerUid, new EntityCoordinates(gridUid, new Vector2(chaseLeash + 10.5f, 0.5f))).Range = 0.8f;
        });

        // Ten tiles past the edge would be a few seconds' walk: it gets to the edge well within that, and goes no further.
        var tickRate = (float) server.ResolveDependency<IGameTiming>().TickRate;
        await Pair.RunTicksSync((int) (8f * tickRate));

        var heldX = 0f;
        await server.WaitAssertion(() =>
        {
            heldX = entManager.GetComponent<TransformComponent>(walkerUid).LocalPosition.X - 0.5f;
            Assert.That(heldX, Is.InRange(chaseLeash - 1.5f, chaseLeash + 0.75f),
                $"it should have walked out to the edge of its {chaseLeash}-tile chase leash and held there, but is {heldX} tiles out");
        });

        await server.WaitPost(() =>
            entManager.System<NPCSteeringSystem>().Register(walkerUid, new EntityCoordinates(gridUid, new Vector2(0.5f, 0.5f))).Range = 0.8f);

        await Pair.RunTicksSync((int) (4f * tickRate));

        await server.WaitAssertion(() =>
        {
            var x = entManager.GetComponent<TransformComponent>(walkerUid).LocalPosition.X - 0.5f;
            Assert.That(x, Is.LessThan(heldX - 2f), $"sent back in, it should walk, but is {x} tiles out from {heldX}");
        });
    }

    private sealed record Scene(
        IEntityManager EntManager,
        NpcSquadTacticsSystem TacticsSystem,
        NpcPerceptionSystem PerceptionSystem,
        SharedTransformSystem TransformSystem,
        EntityUid GridUid)
    {
        public NpcSquadOrderSystem OrderSystem => EntManager.System<NpcSquadOrderSystem>();

        public EntityCoordinates At(float x, float y)
        {
            return new EntityCoordinates(GridUid, new Vector2(x + 0.5f, y + 0.5f));
        }
    }

    /// <summary>
    ///     An open floor and the tactics system paused.
    /// </summary>
    private async Task<Scene> SetUpTactics()
    {
        var entManager = Pair.Server.ResolveDependency<IEntityManager>();
        var tileDefinitionManager = Pair.Server.ResolveDependency<ITileDefinitionManager>();
        var tacticsSystem = entManager.System<NpcSquadTacticsSystem>();
        var map = await Pair.CreateTestMap();
        var min = new Vector2i(-16, -8);
        var max = new Vector2i(16, 8);
        EntityUid gridUid = default;

        await Pair.Server.WaitPost(() =>
        {
            tacticsSystem.UpdatesPaused = true;
            gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, min, max).Owner;
        });

        await WaitForNavmesh(Pair, gridUid, min, max);

        return new Scene(entManager, tacticsSystem, entManager.System<NpcPerceptionSystem>(), entManager.System<SharedTransformSystem>(), gridUid);
    }

    /// <summary>
    ///     An NPC on its own only gets tactics while awake; and it only believes what the test tells it.
    /// </summary>
    private async Task Wake(Scene scene, params EntityUid[] uids)
    {
        await Pair.RunTicksSync(5);
        await Pair.Server.WaitPost(() =>
        {
            foreach (var uid in uids)
            {
                scene.EntManager.System<NPCSystem>().WakeNPC(uid);
                scene.PerceptionSystem.HoldUpdates(uid);
            }
        });
    }

    /// <summary>
    ///     Gives <paramref name="uid"/> a hostile it lost just now at <paramref name="coordinates"/>.
    /// </summary>
    private static EntityUid StageLost(Scene scene, EntityUid uid, EntityCoordinates coordinates)
    {
        var now = IoCManager.Resolve<IGameTiming>().CurTime;

        // Nothing to see, in a corner of the test's own grid, so it goes with the grid: perception is held anyway.
        var targetUid = scene.EntManager.SpawnAttachedTo(null, scene.At(16f, 8f));
        scene.PerceptionSystem.SetContact(uid, targetUid, new NpcContact(NpcContactState.Lost,
            now, now, now, coordinates, default, null, Reacted: true, ReactAt: now));
        return targetUid;
    }
}
