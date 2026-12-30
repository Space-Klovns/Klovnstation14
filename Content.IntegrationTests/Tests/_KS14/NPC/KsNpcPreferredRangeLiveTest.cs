#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.LineOfFire;
using Content.Server.NPC;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks.Operators.Combat;
using Content.Server.NPC.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     A preferred range, live: the ranged juke holds anywhere in the band and backs off only inside its near edge
///         (<c>JukeOperator.MinFiringDistanceKey</c>), and an operative on the real root with the band's keys backs off from
///         a hostile that comes too near, and still closes in and fights down a corridor with no corners.
///         The pieces each test on their own are in <see cref="KsNpcPreferredRangeTest"/>.
/// </summary>
public sealed class KsNpcPreferredRangeLiveTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsSquadTestMobSyndicate
  id: KsPreferredRangeLiveTestMob
  components:
  - type: Hands
  - type: CombatMode
  - type: InputMover
  - type: MobMover
  - type: MovementSpeedModifier
";

    private readonly ProtoId<HTNCompoundPrototype> _operativeRoot = "KsOperativeCombatCompound";
    private const string TestMob = "KsPreferredRangeLiveTestMob";

    // The band the test mob keeps, as the raid's NT keep theirs: what is asserted is read back from these.
    private const float BandMin = 5f;
    private const float BandMax = 7f;
    private const float BandHardMin = 4f;
    private const float RangedRange = 8f;
    private const float CrowdedDistance = 2f;

    // How near its spot it stops: a spot just beyond the hard minimum may leave it this much inside.
    private const float CampingRange = 0.75f;

    private const string MinKey = "PreferredRangeMin";
    private const string MaxKey = "PreferredRangeMax";
    private const string HardMinKey = "PreferredRangeHardMin";
    private const string MaxFiringDistanceKey = "MaxFiringDistance";

    /// <summary>
    ///     The ranged juke, given the band's near edge: with the target 6 tiles off, inside the band, it holds where it
    ///         stands, where without the near edge it backs off to the far one as it always has; with the target 2.5 tiles
    ///         off it backs off past the hard minimum.
    /// </summary>
    [TestCase(true, 6f)]
    [TestCase(false, 6f)]
    [TestCase(true, 2.5f)]
    public async Task TestTheJukeHoldsInsideTheBand(bool banded, float targetDistance)
    {
        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var tileDefinitionManager = server.ResolveDependency<ITileDefinitionManager>();
        var transformSystem = entManager.System<SharedTransformSystem>();
        var map = await Pair.CreateTestMap();
        var jukeOperator = new JukeOperator
        {
            JukeType = JukeType.Away,
            MaxFiringDistanceKey = MaxFiringDistanceKey,
            MinFiringDistanceKey = banded ? MinKey : null,
        };
        EntityUid shooterUid = default, targetUid = default;

        await server.WaitPost(() =>
        {
            var gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-12, -5), new Vector2i(12, 5)).Owner;
            GiveGravity(entManager, gridUid);
            entManager.EntitySysManager.DependencyCollection.InjectDependencies(jukeOperator, oneOff: true);

            shooterUid = entManager.SpawnEntity(TestMob, new EntityCoordinates(gridUid, new Vector2(0.5f, 0.5f)));
            targetUid = entManager.SpawnEntity(NanoTrasenMob, new EntityCoordinates(gridUid, new Vector2(0.5f + targetDistance, 0.5f)));
            entManager.System<Content.Shared.Damage.Systems.SharedGodmodeSystem>().EnableGodmode(targetUid);
            StageGun(entManager, shooterUid);

            entManager.EnsureComponent<NPCRangedCombatComponent>(shooterUid).Target = targetUid;

            var blackboard = new NPCBlackboard();
            blackboard.SetValue(NPCBlackboard.Owner, shooterUid);
            blackboard.SetValue(MaxFiringDistanceKey, BandMax);
            blackboard.SetValue(MinKey, BandMin);
            jukeOperator.Startup(blackboard);

            // Steering to where it already stands, as when it has reached its spot and is shooting.
            entManager.System<NPCSteeringSystem>().Register(shooterUid, entManager.GetComponent<TransformComponent>(shooterUid).Coordinates).Range = 0.75f;
            entManager.System<NPCSystem>().WakeNPC(shooterUid);
        });

        var start = 0f;
        await server.WaitPost(() => start = Distance(transformSystem, shooterUid, targetUid));
        var samples = new List<float>();
        for (var tick = 0; tick < 150; tick += 5)
        {
            await Pair.RunTicksSync(5);
            await server.WaitPost(() => samples.Add(Distance(transformSystem, shooterUid, targetUid)));
        }

        var trace = string.Join(" ", samples.Select(sample => sample.ToString("0.00")));
        if (targetDistance < BandHardMin)
        {
            Assert.That(samples.Max(), Is.GreaterThanOrEqualTo(BandHardMin),
                $"with the target {targetDistance} tiles off, inside the band's near edge {BandMin}, it should back off past {BandHardMin}: {trace}");
            return;
        }

        var furthestMove = samples.Max(sample => System.MathF.Abs(sample - start));
        if (banded)
        {
            Assert.That(furthestMove, Is.LessThan(0.5f),
                $"inside the band ({BandMin} to {BandMax}) the juke should neither pull it in nor push it out: {trace}");
        }
        else
        {
            Assert.That(samples.Last() - start, Is.GreaterThan(0.5f),
                $"control: without the band's near edge the juke should back it off towards {BandMax}, as it always has: {trace}");
        }
    }

    /// <summary>
    ///     An operative keeping a band, in a fight, with the hostile suddenly 2 tiles off: it gets out to the hard minimum,
    ///         or into cover from it.
    /// </summary>
    [Test]
    public async Task TestACrowdedOperativeBacksOff()
    {
        var scene = await SetUpOpenRoom(banded: true);
        var log = new StringBuilder();
        var samples = await Sample(scene, ticks: 300, fromTick: 270, log);
        Assert.That(scene.Fired, $"the premise: it should be shooting at the hostile:\n{log}");
        Assert.That(samples.Last(), Is.GreaterThanOrEqualTo(BandHardMin - CampingRange), $"the premise: it should be fighting from a spot beyond the hard minimum:\n{log}");

        var transformSystem = scene.EntManager.System<SharedTransformSystem>();
        var lineOfFireSystem = scene.EntManager.System<NpcLineOfFireSystem>();
        var deadline = 0;
        await Pair.Server.WaitPost(() =>
        {
            // Whatever it fired must not be lying about where it stands: test rounds that stayed at its feet put steering
            //      danger on every side of it (NPCSteeringSystem.CollisionAvoidance looks about 0.6 tiles out), and it
            //      stood still, crowded, until it ran dry.
            var hardProjectiles = CountHardProjectilesNear(scene, range: 1f);
            Assert.That(hardProjectiles, Is.Zero, $"the premise: nothing it shot should be left in its way, {hardProjectiles} rounds are:\n{log}");

            var ownerPosition = transformSystem.GetWorldPosition(scene.MobUid);
            var towards = transformSystem.GetWorldPosition(scene.HostileUid) - ownerPosition;
            transformSystem.SetWorldPosition(scene.HostileUid, ownerPosition + Vector2.Normalize(towards) * CrowdedDistance);

            // Walking out past the hard minimum takes (hard minimum - crowded distance) / sprint speed; four times that,
            //      plus a second for the replan and the steering to turn, is generous.
            var sprintSpeed = scene.EntManager.GetComponent<Content.Shared.Movement.Components.MovementSpeedModifierComponent>(scene.MobUid).CurrentSprintSpeed;
            var seconds = 4f * (BandHardMin - CrowdedDistance) / sprintSpeed + 1f;
            deadline = (int) System.MathF.Ceiling(seconds * Pair.Server.Timing.TickRate);
        });

        var clear = false;
        var tick = 0;
        while (tick < deadline && !clear)
        {
            await Pair.RunTicksSync(5);
            tick += 5;
            await Pair.Server.WaitPost(() =>
            {
                KeepLoaded(scene.EntManager, scene.MobUid); // the test is about backing off: running dry ends a fight for reasons of its own
                var distance = Distance(transformSystem, scene.MobUid, scene.HostileUid);
                clear = distance >= BandHardMin || !lineOfFireSystem.HasLineOfFire(scene.HostileUid, scene.MobUid, range: 64f);
                log.AppendLine($"crowded +{tick}: {distance:0.0} tiles, {Branches(scene)}");
            });
        }

        Assert.That(clear, $"crowded {CrowdedDistance} tiles off, it should back off past {BandHardMin} or get into cover within {deadline} ticks:\n{log}");
    }

    /// <summary>
    ///     How many projectiles with a hard fixture lie within <paramref name="range"/> of the operative.
    /// </summary>
    private static int CountHardProjectilesNear(Scene scene, float range)
    {
        var nearby = new HashSet<Entity<Content.Shared.Projectiles.ProjectileComponent>>();
        scene.EntManager.System<EntityLookupSystem>().GetEntitiesInRange(scene.EntManager.GetComponent<TransformComponent>(scene.MobUid).Coordinates, range, nearby);
        return nearby.Count(projectile =>
            scene.EntManager.TryGetComponent<Robust.Shared.Physics.Components.PhysicsComponent>(projectile, out var physicsComponent) && physicsComponent.Hard);
    }

    /// <summary>
    ///     A corridor 3 tiles wide with no corners, and the hostile 14 tiles down it: whatever the band rules out, the
    ///         operative still closes in and shoots at it, and from a spot no nearer than the hard minimum.
    /// </summary>
    [Test]
    public async Task TestACorridorFightStillEngages()
    {
        if (!Pair.Server.ProtoMan.HasIndex(_operativeRoot))
            Assert.Ignore("the operative HTN is in the private _KsModule submodule, which is not present");

        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var tileDefinitionManager = server.ResolveDependency<ITileDefinitionManager>();
        var transformSystem = entManager.System<SharedTransformSystem>();
        var map = await Pair.CreateTestMap();
        EntityUid mobUid = default, hostileUid = default;

        await server.WaitPost(() =>
        {
            var gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-1, -2), new Vector2i(25, 2)).Owner;
            GiveGravity(entManager, gridUid);
            for (var x = -1; x <= 25; x++)
            {
                SpawnAt(entManager, TestWall, gridUid, x, -2);
                SpawnAt(entManager, TestWall, gridUid, x, 2);
            }

            SpawnAt(entManager, TestWall, gridUid, -1, -1);
            SpawnAt(entManager, TestWall, gridUid, -1, 0);
            SpawnAt(entManager, TestWall, gridUid, -1, 1);
            SpawnAt(entManager, TestWall, gridUid, 25, -1);
            SpawnAt(entManager, TestWall, gridUid, 25, 0);
            SpawnAt(entManager, TestWall, gridUid, 25, 1);

            mobUid = SpawnAt(entManager, TestMob, gridUid, 1, 0);
            hostileUid = SpawnAt(entManager, NanoTrasenMob, gridUid, 15, 0);
            entManager.System<Content.Shared.Damage.Systems.SharedGodmodeSystem>().EnableGodmode(hostileUid); // a fight that lasts
        });

        await StartFighting(entManager, mobUid, banded: true);

        var log = new StringBuilder();
        var hit = false;
        var distance = 0f;
        for (var tick = 0; tick < 600; tick += 10)
        {
            await Pair.RunTicksSync(10);
            await server.WaitPost(() =>
            {
                hit |= KeepLoaded(entManager, mobUid);
                distance = Distance(transformSystem, mobUid, hostileUid);
                if (tick % 30 == 0)
                    log.AppendLine($"+{tick}: {distance:0.0} tiles, {Branches(new Scene(entManager, mobUid, hostileUid))}");
            });
        }

        Assert.Multiple(() =>
        {
            Assert.That(hit, $"it should close in and shoot at the hostile down the corridor:\n{log}");
            Assert.That(distance, Is.InRange(BandHardMin - CampingRange, RangedRange + 1f), $"it should end up at a spot between {BandHardMin} and {RangedRange} tiles off, where it closes in to:\n{log}");
        });
    }

    private sealed record Scene(IEntityManager EntManager, EntityUid MobUid, EntityUid HostileUid)
    {
        /// <summary>
        ///     Whether the operative has shot since the scene was set up: its magazine has needed topping up.
        /// </summary>
        public bool Fired;
    }

    /// <summary>
    ///     A 26 by 16 open room, the hostile still at its middle with a short wall beside it, two more 6 tiles off,
    ///         and the operative 11 tiles west of the hostile, in plain sight, fighting on the real root.
    /// </summary>
    private async Task<Scene> SetUpOpenRoom(bool banded)
    {
        if (!Pair.Server.ProtoMan.HasIndex(_operativeRoot))
            Assert.Ignore("the operative HTN is in the private _KsModule submodule, which is not present");

        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var tileDefinitionManager = server.ResolveDependency<ITileDefinitionManager>();
        var map = await Pair.CreateTestMap();
        EntityUid mobUid = default, hostileUid = default;

        await server.WaitPost(() =>
        {
            var gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-14, -8), new Vector2i(12, 8)).Owner;
            GiveGravity(entManager, gridUid);

            // Cover beside the hostile, whose corners see it from 2 to 4 tiles off, and cover further out, whose corners see
            //      it from the band.
            for (var x = -2; x <= 0; x++)
            {
                SpawnAt(entManager, TestWall, gridUid, x, 2);
            }

            for (var y = 2; y <= 4; y++)
            {
                SpawnAt(entManager, TestWall, gridUid, -6, y);
                SpawnAt(entManager, TestWall, gridUid, -6, -y);
            }

            hostileUid = SpawnAt(entManager, NanoTrasenMob, gridUid, 0, 0);
            entManager.System<Content.Shared.Damage.Systems.SharedGodmodeSystem>().EnableGodmode(hostileUid); // a fight that lasts
            mobUid = SpawnAt(entManager, TestMob, gridUid, -11, 0);
        });

        await StartFighting(entManager, mobUid, banded);
        return new Scene(entManager, mobUid, hostileUid);
    }

    /// <summary>
    ///     Arms the operative, gives it the blackboard a raid regular fights with (the band's keys only if
    ///         <paramref name="banded"/>), and starts it on the real root.
    /// </summary>
    private async Task StartFighting(IEntityManager entManager, EntityUid mobUid, bool banded)
    {
        await Pair.RunTicksSync(60); // the navmesh

        await Pair.Server.WaitPost(() =>
        {
            StageGun(entManager, mobUid);
            entManager.System<Content.Shared.Damage.Systems.SharedGodmodeSystem>().EnableGodmode(mobUid); // no air on a test map

            var htnComponent = entManager.GetComponent<HTNComponent>(mobUid);
            var blackboard = htnComponent.Blackboard;
            blackboard.SetValue("VisionRadius", 17.5f);
            blackboard.SetValue("AggroVisionRadius", 25f);
            blackboard.SetValue("RangedRange", RangedRange);
            blackboard.SetValue(MaxFiringDistanceKey, BandMax);
            blackboard.SetValue("CampingRange", CampingRange);
            blackboard.SetValue("RetreatClaimDuration", 10f);
            blackboard.SetValue("HoldTime", 6f);
            blackboard.SetValue("IdleActTime", 1f);
            blackboard.SetValue("CoverOnly", true);
            blackboard.SetValue("FiringSpotRange", 9f);
            blackboard.SetValue("CoverSpotCandidates", 128f);
            if (banded)
            {
                blackboard.SetValue(MinKey, BandMin);
                blackboard.SetValue(MaxKey, BandMax);
                blackboard.SetValue(HardMinKey, BandHardMin);
            }

            htnComponent.RootTask = new HTNCompoundTask { Task = _operativeRoot };
            entManager.System<HTNSystem>().SetHTNEnabled((mobUid, htnComponent), true);
            entManager.System<NPCSystem>().WakeNPC(mobUid, htnComponent);
        });
    }

    /// <summary>
    ///     Runs the fight for <paramref name="ticks"/> ticks, keeping the gun loaded, and returns the distance to the hostile
    ///         once a second from <paramref name="fromTick"/>.
    /// </summary>
    private async Task<List<float>> Sample(Scene scene, int ticks, int fromTick, StringBuilder log)
    {
        var transformSystem = scene.EntManager.System<SharedTransformSystem>();
        var samples = new List<float>();
        for (var tick = 0; tick < ticks; tick += 30)
        {
            await Pair.RunTicksSync(30);
            await Pair.Server.WaitPost(() =>
            {
                scene.Fired |= KeepLoaded(scene.EntManager, scene.MobUid);
                var distance = Distance(transformSystem, scene.MobUid, scene.HostileUid);
                if (tick + 30 >= fromTick)
                    samples.Add(distance);

                log.AppendLine($"+{tick + 30}: {distance:0.0} tiles, {Branches(scene)}");
            });
        }

        return samples;
    }

    private static string Branches(Scene scene)
    {
        var htnComponent = scene.EntManager.GetComponent<HTNComponent>(scene.MobUid);
        var juke = scene.EntManager.TryGetComponent<NPCJukeComponent>(scene.MobUid, out var jukeComponent) ? $"juke {jukeComponent.JukeType} {jukeComponent.KsMinFiringDistance}-{jukeComponent.KsMaxFiringDistance}" : "no juke";
        var steering = scene.EntManager.HasComponent<NPCSteeringComponent>(scene.MobUid) ? "steering" : "no steering";
        var ranged = scene.EntManager.TryGetComponent<NPCRangedCombatComponent>(scene.MobUid, out var rangedComponent) ? $"ranged {rangedComponent.Target}" : "no ranged";
        return (htnComponent.Plan == null
            ? "no plan"
            : $"branches {string.Join(",", htnComponent.Plan.BranchTraversalRecord)}, {htnComponent.Plan.CurrentOperator.GetType().Name}") + $", {juke}, {steering}, {ranged}";
    }

    private static float Distance(SharedTransformSystem transformSystem, EntityUid aUid, EntityUid bUid)
    {
        return (transformSystem.GetWorldPosition(aUid) - transformSystem.GetWorldPosition(bUid)).Length();
    }

    /// <summary>
    ///     Puts a loaded test pistol, a round chambered, in a new hand.
    /// </summary>
    private static EntityUid StageGun(IEntityManager entManager, EntityUid mobUid)
    {
        var handsSystem = entManager.System<Content.Shared.Hands.EntitySystems.SharedHandsSystem>();
        handsSystem.AddHand(mobUid, "right", Content.Shared.Hands.Components.HandLocation.Right);

        var gunUid = entManager.SpawnEntity(TestPistol, entManager.GetComponent<TransformComponent>(mobUid).Coordinates);
        Assert.That(handsSystem.TryPickup(mobUid, gunUid, "right"), "the operative should be holding the pistol");

        if (entManager.TryGetComponent<Content.Shared.Weapons.Ranged.Components.ChamberMagazineAmmoProviderComponent>(gunUid, out var chamberComponent))
            entManager.System<Content.Shared.Weapons.Ranged.Systems.SharedGunSystem>().UseChambered(gunUid, chamberComponent, mobUid);

        KeepLoaded(entManager, mobUid); // the round chambered does not count as one shot
        return gunUid;
    }

    /// <summary>
    ///     Refills the magazine of the gun the operative holds: running dry ends a fight for reasons of its own. Returns
    ///         whether it had shot any of it.
    /// </summary>
    private static bool KeepLoaded(IEntityManager entManager, EntityUid mobUid)
    {
        var handsSystem = entManager.System<Content.Shared.Hands.EntitySystems.SharedHandsSystem>();
        if (!handsSystem.TryGetHeldItem(mobUid, "right", out var gunUid) ||
            !entManager.System<Robust.Shared.Containers.SharedContainerSystem>().TryGetContainer(gunUid.Value, "gun_magazine", out var magazineContainer) ||
            magazineContainer.ContainedEntities.Count == 0)
            return false;

        var magazineUid = magazineContainer.ContainedEntities[0];
        var ballisticComponent = entManager.GetComponent<Content.Shared.Weapons.Ranged.Components.BallisticAmmoProviderComponent>(magazineUid);
        var shot = ballisticComponent.Entities.Count + ballisticComponent.UnspawnedCount < ballisticComponent.Capacity;
        entManager.System<Content.Shared.Weapons.Ranged.Systems.SharedGunSystem>().SetBallisticUnspawned((magazineUid, ballisticComponent), ballisticComponent.Capacity);
        return shot;
    }
}
