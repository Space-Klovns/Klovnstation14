#nullable enable
using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators;
using Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators.Squad;
using Content.Server._KS14.NPC.Squad;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Systems;
using Content.Server.NPC;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared._KS14.NPC;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     Reaction time (see <see cref="NpcPerceptionSystem"/>), squad contact, virtual markers, and the firing distance
///         NPCs keep with pellet weapons.
/// </summary>
public sealed class KsNpcCombatReactionTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    public static PoolSettings NoLightTree => new() { Connected = false, ServerLightTree = false };

    private const string SingleGun = "KsCombatReactionTestSingleGun";
    private const string PelletGun = "KsCombatReactionTestPelletGun";
    private const double GunDegrees = 2;
    private const double PelletDegrees = 20;
    private const int PelletCount = 6;

    // Two guns alike in all but their round.
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsCombatReactionTestSingleGun
  components:
  - type: Item
  - type: Gun
    minAngle: 2
    maxAngle: 2
  - type: BasicEntityAmmoProvider
    proto: KsNpcTestCartridge

- type: entity
  parent: KsCombatReactionTestSingleGun
  id: KsCombatReactionTestPelletGun
  components:
  - type: BasicEntityAmmoProvider
    proto: KsCombatReactionTestPelletCartridge

- type: entity
  parent: KsNpcTestCartridge
  id: KsCombatReactionTestPelletCartridge
  components:
  - type: CartridgeAmmo
    proto: KsCombatReactionTestPellets

- type: entity
  parent: KsNpcTestBullet
  id: KsCombatReactionTestPellets
  components:
  - type: ProjectileSpread
    proto: KsNpcTestBullet
    count: 6
    spread: 20
";

    /// <summary>
    ///     A calm NPC holds fire on a target it has only just seen, and reacts once its reaction time (0.6s on the
    ///         test mob) has passed. An alert one - already in combat - reacts at once.
    /// </summary>
    [Test]
    public async Task TestReactionTimeDelaysFirstReaction()
    {
        var (entManager, npcUid, targetUid) = await SetUpLoner();
        var perceptionSystem = entManager.System<NpcPerceptionSystem>();

        await Pair.Server.WaitAssertion(() =>
        {
            perceptionSystem.UpdateNow(npcUid);
            Assert.That(perceptionSystem.TryGetContact(npcUid, targetUid, out var contact) && contact.State == NpcContactState.Visible,
                "the target should be in sight");
            Assert.That(contact.Reacted, Is.False, "a target seen for the first time should not be reacted to yet");

            // The same first look at the same target, by one that is already in combat.
            var alertUid = SpawnAt(entManager, LonerMob, entManager.GetComponent<TransformComponent>(npcUid).GridUid!.Value, 0, 1);
            entManager.System<NPCSystem>().SleepNPC(alertUid);
            entManager.GetComponent<HTNComponent>(alertUid).Blackboard
                .SetValue(EnsureVirtualMarkerOperator.MarkerSet, new HashSet<string> { "OpInCombat" });

            perceptionSystem.UpdateNow(alertUid);
            Assert.That(perceptionSystem.TryGetContact(alertUid, targetUid, out var alertContact) && alertContact.State == NpcContactState.Visible,
                "the target should be in sight of the alert NPC");
            Assert.That(alertContact.Reacted, "an NPC already in combat should react at once");
        });

        await Pair.RunTicksSync(24); // 0.8s

        await Pair.Server.WaitAssertion(() =>
        {
            perceptionSystem.UpdateNow(npcUid);
            perceptionSystem.TryGetContact(npcUid, targetUid, out var contact);
            Assert.That(contact.Reacted, "a target in sight for longer than the reaction time should be reacted to");
        });
    }

    /// <summary>
    ///     Reaction time is how long the NPC takes to react to what it noticed, not how long it has to keep looking:
    ///         a target glimpsed for a single update, then gone, is still reacted to once the reaction time is up -
    ///         to where it was seen, since it is out of sight by then.
    /// </summary>
    [Test]
    public async Task TestGlimpseIsReactedToAfterReactionTime()
    {
        var (entManager, npcUid, targetUid) = await SetUpLoner();
        var perceptionSystem = entManager.System<NpcPerceptionSystem>();
        var transformSystem = entManager.System<SharedTransformSystem>();

        await Pair.Server.WaitAssertion(() =>
        {
            perceptionSystem.UpdateNow(npcUid);
            Assert.That(perceptionSystem.TryGetContact(npcUid, targetUid, out var contact) && contact is { State: NpcContactState.Visible, Reacted: false },
                "the target should be noticed, and not reacted to yet");

            // Out of range: gone again before the NPC got round to reacting.
            transformSystem.SetCoordinates(targetUid, entManager.GetComponent<TransformComponent>(targetUid).Coordinates.Offset(new System.Numerics.Vector2(0f, 20f)));
            perceptionSystem.UpdateNow(npcUid);
            perceptionSystem.TryGetContact(npcUid, targetUid, out contact);
            Assert.That(contact is { State: NpcContactState.Lost, Reacted: false }, $"the target should be lost, and still not reacted to, but is {contact}");
        });

        await Pair.RunTicksSync(24); // 0.8s, past the 0.6s reaction time

        await Pair.Server.WaitAssertion(() =>
        {
            perceptionSystem.UpdateNow(npcUid);
            perceptionSystem.TryGetContact(npcUid, targetUid, out var contact);
            Assert.That(contact.State, Is.EqualTo(NpcContactState.Lost), "the target is still out of sight");
            Assert.That(contact.Reacted, "a glimpsed target should be reacted to once the reaction time is up, seen or not");
        });
    }

    /// <summary>
    ///     A reaction that comes due while the target is out of sight is called out to the squad all the same:
    ///         otherwise a target that ducks away fast enough is never reported at all.
    /// </summary>
    [Test]
    public async Task TestReactionOutOfSightIsCalledOut()
    {
        var (entManager, npcUid, targetUid) = await SetUpPair();
        var perceptionSystem = entManager.System<NpcPerceptionSystem>();
        var transformSystem = entManager.System<SharedTransformSystem>();
        var squadSystem = entManager.System<NpcSquadSystem>();
        EntityUid squadmateUid = default;

        await Pair.Server.WaitAssertion(() =>
        {
            Assert.That(squadSystem.TryGetSquad(npcUid, out var squadEntity), "the NPC should be in a squad");
            foreach (var memberUid in squadEntity!.Value.Comp.Members)
            {
                if (memberUid != npcUid)
                    squadmateUid = memberUid;
            }

            Assert.That(squadmateUid, Is.Not.EqualTo(EntityUid.Invalid), "the NPC should have a squadmate");

            perceptionSystem.UpdateNow(npcUid);
            transformSystem.SetCoordinates(targetUid, entManager.GetComponent<TransformComponent>(targetUid).Coordinates.Offset(new System.Numerics.Vector2(0f, 20f)));
            perceptionSystem.UpdateNow(npcUid);

            Assert.That(perceptionSystem.TryGetContact(squadmateUid, targetUid, out _), Is.False,
                "nothing has been reacted to yet, so nothing should have been called out");
        });

        await Pair.RunTicksSync(24);

        await Pair.Server.WaitAssertion(() =>
        {
            perceptionSystem.UpdateNow(npcUid);
            Assert.That(perceptionSystem.TryGetContact(squadmateUid, targetUid, out var heard) && heard.State == NpcContactState.Reported,
                "the reaction coming due should call the target out to the squad");
        });
    }

    /// <summary>
    ///     Whether the NPC was going somewhere when it lost sight of a target is remembered with it: one on the move
    ///         carries on after it, one holding still waits for it to show itself again. One juking about in a firefight is
    ///         holding, however it moves, unless it has had no shot yet: then it is on its way to one.
    /// </summary>
    [TestCase(true, true)]
    [TestCase(false, false)]
    [TestCase(true, false, true)]
    [TestCase(true, false, true, true, true)]
    [TestCase(true, true, true, true)]
    [TestCase(false, false, true, true)]
    public async Task TestLosingSightRecordsWhetherObserverWasMoving(bool moving, bool recordsMoving, bool juking = false, bool shooting = false, bool hasHadShot = false)
    {
        var (entManager, npcUid, targetUid) = await SetUpLoner();
        var perceptionSystem = entManager.System<NpcPerceptionSystem>();
        var transformSystem = entManager.System<SharedTransformSystem>();

        await Pair.Server.WaitAssertion(() =>
        {
            perceptionSystem.UpdateNow(npcUid);

            // Steering towards somewhere, which a moving NPC is and a holding one is not.
            if (moving)
                entManager.EnsureComponent<NPCSteeringComponent>(npcUid);

            if (juking)
                entManager.EnsureComponent<NPCJukeComponent>(npcUid);

            if (shooting)
            {
                var rangedComponent = entManager.EnsureComponent<NPCRangedCombatComponent>(npcUid);
                rangedComponent.Target = targetUid;
                rangedComponent.KsLastTargetInLos = hasHadShot ? targetUid : null;
            }

            transformSystem.SetCoordinates(targetUid, entManager.GetComponent<TransformComponent>(targetUid).Coordinates.Offset(new System.Numerics.Vector2(0f, 20f)));
            perceptionSystem.UpdateNow(npcUid);

            perceptionSystem.TryGetContact(npcUid, targetUid, out var contact);
            Assert.That(contact.State, Is.EqualTo(NpcContactState.Lost));
            Assert.That(contact.ObserverWasMoving, Is.EqualTo(recordsMoving));
        });
    }

    /// <summary>
    ///     A target out of sight for a moment is still reacted to when it comes back; one out of sight for longer
    ///         than the reaction forget time (2s) needs a fresh reaction.
    /// </summary>
    [Test]
    public async Task TestTargetOutOfSightIsForgotten()
    {
        var (entManager, npcUid, targetUid) = await SetUpLoner();
        var perceptionSystem = entManager.System<NpcPerceptionSystem>();
        var transformSystem = entManager.System<SharedTransformSystem>();
        EntityCoordinates inSight = default;

        await Pair.Server.WaitPost(() =>
        {
            inSight = entManager.GetComponent<TransformComponent>(targetUid).Coordinates;
            perceptionSystem.UpdateNow(npcUid);
        });
        await Pair.RunTicksSync(24);

        // Reacted to, then out of sight - out of range - for 1s, then back.
        await Pair.Server.WaitPost(() =>
        {
            perceptionSystem.UpdateNow(npcUid);
            transformSystem.SetCoordinates(targetUid, inSight.Offset(new System.Numerics.Vector2(0f, 20f)));
            perceptionSystem.UpdateNow(npcUid);
        });
        await Pair.RunTicksSync(30);

        await Pair.Server.WaitAssertion(() =>
        {
            transformSystem.SetCoordinates(targetUid, inSight);
            perceptionSystem.UpdateNow(npcUid);
            perceptionSystem.TryGetContact(npcUid, targetUid, out var contact);
            Assert.That(contact.Reacted, "a target out of sight for a moment should still be reacted to");

            transformSystem.SetCoordinates(targetUid, inSight.Offset(new System.Numerics.Vector2(0f, 20f)));
            perceptionSystem.UpdateNow(npcUid);
        });

        await Pair.RunTicksSync(90); // 3s unseen, past the 2s reaction forget time

        await Pair.Server.WaitAssertion(() =>
        {
            transformSystem.SetCoordinates(targetUid, inSight);
            perceptionSystem.UpdateNow(npcUid);
            perceptionSystem.TryGetContact(npcUid, targetUid, out var contact);
            Assert.That(contact.Reacted, Is.False, "a target lost for longer than the forget time should need a fresh reaction");
        });
    }

    /// <summary>
    ///     Contact makes the whole squad engaged, and clearing the threat ends it.
    /// </summary>
    [Test]
    public async Task TestSquadContactEngagesSquad()
    {
        var (entManager, npcUid, targetUid) = await SetUpPair();
        var squadSystem = entManager.System<NpcSquadSystem>();
        var window = System.TimeSpan.FromSeconds(20);

        await Pair.Server.WaitAssertion(() =>
        {
            Assert.That(squadSystem.IsEngaged(npcUid, window), Is.False, "a squad that has seen nothing is not engaged");

            squadSystem.ReportContact(npcUid, entManager.GetComponent<TransformComponent>(targetUid).Coordinates);
            Assert.That(squadSystem.IsEngaged(npcUid, window), "contact should engage the squad");

            squadSystem.ClearThreat(npcUid);
            Assert.That(squadSystem.IsEngaged(npcUid, window), Is.False, "a cleared threat should end the engagement");
        });
    }

    /// <summary>
    ///     A marker can be added to a set that already holds others, and removed again. Adding used to clone the
    ///         existing set without the new marker in it.
    /// </summary>
    [Test]
    public async Task TestVirtualMarkersAddAndRemove()
    {
        var (entManager, npcUid, _) = await SetUpPair();
        var ensure = new EnsureVirtualMarkerOperator { Id = "KsTestMarker" };
        var remove = new RemoveVirtualMarkerOperator { Id = "KsTestMarker" };

        await Pair.Server.WaitAssertion(() =>
        {
            IoCManager.InjectDependencies(ensure);
            IoCManager.InjectDependencies(remove);

            var blackboard = new NPCBlackboard();
            blackboard.SetValue(NPCBlackboard.Owner, npcUid);
            blackboard.SetValue(EnsureVirtualMarkerOperator.MarkerSet, new HashSet<string> { "KsOtherMarker" });

            // Both complete synchronously; there is nothing to wait on.
#pragma warning disable RA0004
            ApplyEffects(blackboard, ensure.Plan(blackboard, default).Result.Effects);
            var markers = blackboard.GetValue<HashSet<string>>(EnsureVirtualMarkerOperator.MarkerSet);
            Assert.That(markers, Is.EquivalentTo(new[] { "KsOtherMarker", "KsTestMarker" }));

            ApplyEffects(blackboard, remove.Plan(blackboard, default).Result.Effects);
#pragma warning restore RA0004
            markers = blackboard.GetValue<HashSet<string>>(EnsureVirtualMarkerOperator.MarkerSet);
            Assert.That(markers, Is.EquivalentTo(new[] { "KsOtherMarker" }));
        });
    }

    /// <summary>
    ///     A gun that fires pellets counts their spread on top of its own, so the NPC's preferred firing distance is close,
    ///         not the dozens of tiles the same gun gets with a single projectile.
    /// </summary>
    [Test]
    public async Task TestShotgunFiringDistanceCountsPellets()
    {
        var (entManager, npcUid, targetUid) = await SetUpPair();
        var jukeSystem = entManager.System<NPCJukeSystem>();
        var gunSystem = entManager.System<GunSystem>();

        await Pair.Server.WaitAssertion(() =>
        {
            var coordinates = entManager.GetComponent<TransformComponent>(npcUid).Coordinates;
            Assert.That(gunSystem.TryGetGun(entManager.SpawnEntity(SingleGun, coordinates), out var singleGun), "the single-shot gun should be a gun");
            Assert.That(gunSystem.TryGetGun(entManager.SpawnEntity(PelletGun, coordinates), out var pelletGun), "the pellet gun should be a gun");

            var (singleSpread, singleProjectiles) = jukeSystem.GetShotSpread(singleGun);
            var (pelletSpread, pelletProjectiles) = jukeSystem.GetShotSpread(pelletGun);

            Assert.Multiple(() =>
            {
                Assert.That(singleProjectiles, Is.EqualTo(1), "a plain cartridge fires one projectile");
                Assert.That(singleSpread.Degrees, Is.EqualTo(GunDegrees).Within(0.01), "with one projectile the spread is the gun's own");
                Assert.That(pelletProjectiles, Is.EqualTo(PelletCount), "every pellet counts");
                Assert.That(pelletSpread.Degrees, Is.EqualTo(GunDegrees + PelletDegrees).Within(0.01), "the pellet spread should widen the gun's own");
                Assert.That(jukeSystem.GetDesiredFiringDistance(targetUid, singleSpread, 1.8f), Is.GreaterThan(10f),
                    "with one projectile the same gun should be good at a long range");
                Assert.That(jukeSystem.GetDesiredFiringDistance(targetUid, pelletSpread, 1.8f), Is.InRange(0.5f, 5f),
                    "a gun firing pellets should be good at close range");
            });
        });
    }

    /// <summary>
    ///     An NPC with no squad heads for the threat it knows of when it has nowhere better to hold, rather than
    ///         staying where it is.
    /// </summary>
    [Test]
    public async Task TestSquadlessNpcAnchorsOnItsThreat()
    {
        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var tileDefinitionManager = server.ResolveDependency<ITileDefinitionManager>();
        var map = await Pair.CreateTestMap();
        var anchorOperator = new GetSquadHoldAnchorOperator();

        EntityUid gridUid = default;
        EntityUid followerUid = default;

        await server.WaitPost(() =>
        {
            gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-5, -5), new Vector2i(10, 5)).Owner;
            followerUid = SpawnAt(entManager, FollowerMob, gridUid, 0, 0);
        });

        await Pair.RunTicksSync(90);

        await server.WaitAssertion(() =>
        {
            entManager.EntitySysManager.DependencyCollection.InjectDependencies(anchorOperator, oneOff: true);

            var threatCoordinates = new EntityCoordinates(gridUid, new System.Numerics.Vector2(8.5f, 0.5f));
            var blackboard = new NPCBlackboard();
            blackboard.SetValue(NPCBlackboard.Owner, followerUid);
            blackboard.SetValue(anchorOperator.ThreatKey, threatCoordinates);

#pragma warning disable RA0004 // completes synchronously
            var effects = anchorOperator.Plan(blackboard, default).Result.Effects!;
#pragma warning restore RA0004

            Assert.That(entManager.GetComponent<NpcSquadMemberComponent>(followerUid).Squad, Is.Null,
                "a follower on its own should have no squad");
            Assert.That(effects[anchorOperator.Key], Is.EqualTo(threatCoordinates),
                "a squadless NPC should hold around the threat it knows of");
        });
    }

    /// <summary>
    ///     Light detection switched on without a server light tree does not
    ///         hide anyone: every target counts as lit. Nor does turning the light tree cvar on mid-round: that builds no
    ///         tree, being only read at startup, so light detection must not believe there is one.
    /// </summary>
    [Test]
    [PairConfig(nameof(NoLightTree))]
    public async Task TestLightDetectionWithoutLightTreeTreatsTargetsAsLit()
    {
        await OverrideCVar(Content.IntegrationTests.Fixtures.Attributes.Side.Server, Content.Shared._KS14.CCVar.KsCCVars.NpcLightDetection, true);
        var (entManager, npcUid, targetUid) = await SetUpPair();
        var lightDetectionSystem = entManager.System<NpcLightDetectionSystem>();

        await Pair.Server.WaitAssertion(() =>
        {
            AssertNoLightTree(entManager, targetUid);
            Assert.That(lightDetectionSystem.GetLightLevel(targetUid), Is.EqualTo(1f),
                "with no light tree to compute from, a target should count as lit");
            Assert.That(entManager.HasComponent<Content.Server._KS14.NPC.Components.NpcLightLevelCacheComponent>(targetUid), "light detection should be on, and have worked the level out");
        });

        await OverrideCVar(Content.IntegrationTests.Fixtures.Attributes.Side.Server, Robust.Shared.CVars.LookupEnableServerLightTree, true);

        // On the map there was, and on one made since. Not the same target: its level is worked out once a tick and kept.
        var (_, _, laterTargetUid) = await SetUpPair();
        await Pair.Server.WaitAssertion(() =>
        {
            AssertNoLightTree(entManager, npcUid);
            Assert.That(lightDetectionSystem.GetLightLevel(npcUid), Is.EqualTo(1f),
                "with the light tree cvar turned on and still no tree, a target should count as lit");

            AssertNoLightTree(entManager, laterTargetUid);
            Assert.That(lightDetectionSystem.GetLightLevel(laterTargetUid), Is.EqualTo(1f),
                "nor should a target on a map made with the cvar on be in the dark");
        });
    }

    private static void AssertNoLightTree(IEntityManager entManager, EntityUid uid)
    {
        var mapUid = entManager.GetComponent<TransformComponent>(uid).MapUid!.Value;
        Assert.That(entManager.HasComponent<Robust.Shared.ComponentTrees.LightTreeComponent>(mapUid), Is.False,
            "this test server should have no light tree");
    }

    private static void ApplyEffects(NPCBlackboard blackboard, Dictionary<string, object>? effects)
    {
        if (effects == null)
            return;

        foreach (var (key, value) in effects)
        {
            blackboard.SetValue(key, value);
        }
    }

    /// <summary>
    ///     A squadless NPC - so nothing makes it alert but itself - asleep, so only <c>UpdateNow</c> moves its
    ///         perception along, and a target that has only just appeared six tiles away.
    /// </summary>
    private async Task<(IEntityManager EntManager, EntityUid NpcUid, EntityUid TargetUid)> SetUpLoner()
    {
        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var tileDefinitionManager = server.ResolveDependency<ITileDefinitionManager>();
        var map = await Pair.CreateTestMap();

        EntityUid gridUid = default;
        EntityUid npcUid = default;
        EntityUid targetUid = default;

        await server.WaitPost(() =>
        {
            gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-5, -5), new Vector2i(10, 5)).Owner;
            npcUid = SpawnAt(entManager, LonerMob, gridUid, 0, 0);
        });

        await Pair.RunTicksSync(10);

        await server.WaitPost(() =>
        {
            entManager.System<NPCSystem>().SleepNPC(npcUid);
            targetUid = SpawnAt(entManager, NanoTrasenMob, gridUid, 6, 0);
        });

        return (entManager, npcUid, targetUid);
    }

    /// <summary>
    ///     A squad NPC and a squadmate behind it, both asleep, and a target to look at, on an open grid, with the
    ///         squad formed.
    /// </summary>
    private async Task<(IEntityManager EntManager, EntityUid NpcUid, EntityUid TargetUid)> SetUpPair()
    {
        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var tileDefinitionManager = server.ResolveDependency<ITileDefinitionManager>();
        var map = await Pair.CreateTestMap();

        EntityUid npcUid = default;
        EntityUid squadmateUid = default;
        EntityUid targetUid = default;

        EntityUid gridUid = default;

        await server.WaitPost(() =>
        {
            gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-5, -5), new Vector2i(10, 5)).Owner;
            npcUid = SpawnAt(entManager, SyndicateMob, gridUid, 0, 0);
            squadmateUid = SpawnAt(entManager, SyndicateMob, gridUid, -3, 0);
        });

        await Pair.RunTicksSync(90);

        // Asleep before the target appears: an awake one would spot it, call it out, and engage its squad on its own.
        await server.WaitPost(() =>
        {
            entManager.System<NPCSystem>().SleepNPC(npcUid);
            entManager.System<NPCSystem>().SleepNPC(squadmateUid);
            targetUid = SpawnAt(entManager, NanoTrasenMob, gridUid, 6, 0);
        });

        return (entManager, npcUid, targetUid);
    }
}
