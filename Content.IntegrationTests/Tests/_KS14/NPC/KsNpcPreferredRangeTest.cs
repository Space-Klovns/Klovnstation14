#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators;
using Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators.Time;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Systems;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Server.NPC.HTN.PrimitiveTasks.Operators;
using Content.Server.NPC.HTN.PrimitiveTasks.Operators.Combat.Melee;
using Content.Server.NPC.Queries.Curves;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.NPC;
using Robust.Shared.CPUJob.JobQueues;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     A preferred range: an operative with <c>PreferredRangeMin</c>, <c>PreferredRangeMax</c> and
///         <c>PreferredRangeHardMin</c> on its blackboard takes spots in that band from the hostile
///         (<see cref="TacticalPositionOperator.RangeBandReferenceCoordinatesKey"/>), takes cover from one inside the hard
///         minimum, and one with <c>MeleeLastResortRange</c> falls back rather than charge when it has nothing to shoot.
///         Without the keys nothing changes, which is what every operative but the raid's NT has.
/// </summary>
public sealed class KsNpcPreferredRangeTest : GameTest
{
    public override PoolSettings PoolSettings => new() { ServerLightTree = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsSquadTestMobSyndicate
  id: KsPreferredRangeTestMob
  components:
  - type: Hands
  - type: CombatMode
";

    private readonly ProtoId<HTNCompoundPrototype> _operativeRoot = "KsOperativeCombatCompound";
    private const string TestMob = "KsPreferredRangeTestMob";

    // The band the test mob keeps, as the raid's NT keep theirs: what is asserted is read back from these.
    private const float BandMin = 5f;
    private const float BandMax = 7f;
    private const float BandHardMin = 4f;
    private const float LastResortRange = 1.5f;

    private const string MinKey = "PreferredRangeMin";
    private const string MaxKey = "PreferredRangeMax";
    private const string HardMinKey = "PreferredRangeHardMin";
    private const string LastResortKey = "MeleeLastResortRange";

    /// <summary>
    ///     An operative 3 tiles from a hostile in an open room. A search that likes spots near where it stands takes its own
    ///         tile, inside the hard minimum. With the band it takes one in the band. Set up for a band but with none of the
    ///         keys on the blackboard, it takes the very spot it would without, which is every operative but the raid's NT.
    /// </summary>
    [Test]
    public async Task TestTheBandKeepsSpotsOutOfReachOfTheHostile()
    {
        var scene = await SetUpOpenRoom();

        var unbanded = await SearchFromOwner(scene, rangeBandKey: false, stageBand: false);
        var bandWithoutKeys = await SearchFromOwner(scene, rangeBandKey: true, stageBand: false);
        var banded = await SearchFromOwner(scene, rangeBandKey: true, stageBand: true);

        Assert.Multiple(() =>
        {
            Assert.That(unbanded, Is.LessThan(BandHardMin),
                "the premise: without a band, a search for a spot near the operative takes one within the hard minimum");
            Assert.That(bandWithoutKeys, Is.EqualTo(unbanded).Within(0.01f),
                "with none of the band's keys on the blackboard, the search must pick what it would without the band");
            Assert.That(banded, Is.InRange(BandHardMin, BandMax + 0.5f),
                $"with the band, the spot must be {BandHardMin} to {BandMax} tiles from the hostile; it is {banded:0.0}");
        });
    }

    /// <summary>
    ///     In the dark an unlit hostile is noticed only up close, and a spot in the band would lose it: the band is off, and
    ///         the search takes what it would without one.
    /// </summary>
    [Test]
    public async Task TestTheBandIsOffForAHostileSeenOnlyUpClose()
    {
        await OverrideCVar(Side.Server, KsCCVars.NpcLightDetection, true);
        var scene = await SetUpOpenRoom();

        var unbanded = await SearchFromOwner(scene, rangeBandKey: false, stageBand: false);

        await Pair.Server.WaitAssertion(() =>
        {
            var perceptionSystem = scene.EntManager.System<NpcPerceptionSystem>();
            var noticeRange = perceptionSystem.GetNoticeRange(scene.OwnerUid, scene.HostileUid);
            Assert.That(noticeRange, Is.LessThan(BandMax),
                $"the premise: an unlit hostile in the dark is noticed only nearer than the band's far edge (seen light {perceptionSystem.GetSeenLight(scene.OwnerUid, scene.HostileUid)})");
        });

        var inTheDark = await SearchFromOwner(scene, rangeBandKey: true, stageBand: true);

        Assert.That(inTheDark, Is.EqualTo(unbanded).Within(0.01f),
            $"in the dark the band should be off and the spot the one picked without it ({unbanded:0.0} tiles off); it is {inTheDark:0.0}");
    }

    /// <summary>
    ///     A hostile inside the hard minimum sends an armed operative that keeps a band to cover, as being pinned down does
    ///         (the first branch of the gun compound). Without the keys, the same scene does not.
    /// </summary>
    [Test]
    public async Task TestACrowdedOperativeTakesCover()
    {
        var withBand = await PlanCrowded(stageBand: true);
        var withoutBand = await PlanCrowded(stageBand: false);

        Assert.Multiple(() =>
        {
            Assert.That(withBand.Tasks.Any(IsPinnedCover),
                $"a hostile inside the hard minimum should send it to cover, got: {Describe(withBand)}");
            Assert.That(withoutBand.Tasks.Any(IsPinnedCover), Is.False,
                $"without the band's keys a near hostile changes nothing, got: {Describe(withoutBand)}");
        });

        static bool IsPinnedCover(HTNPrimitiveTask task) => task.Operator is SetTimeOperator { Key: "PinnedCoverDueAt" };
    }

    /// <summary>
    ///     With nothing to shoot with, an operative for which melee is a last resort falls back from a hostile a few tiles
    ///         off instead of charging it, and fights one at arm's length. Without the key it charges, as every operative but
    ///         the raid's pistol troopers does.
    /// </summary>
    [Test]
    public async Task TestALastResortFighterFallsBackInsteadOfCharging()
    {
        var charging = await PlanUnarmed(hostileTiles: 3, lastResort: false);
        var fallingBack = await PlanUnarmed(hostileTiles: 3, lastResort: true);
        var cornered = await PlanUnarmed(hostileTiles: 0.8f, lastResort: true); // inside MeleeRange, which a tile away is not quite

        Assert.Multiple(() =>
        {
            Assert.That(charging.Tasks.Any(IsCharge),
                $"the premise: without the key it walks up to hit the hostile, got: {Describe(charging)}");
            Assert.That(fallingBack.Tasks.Any(IsCharge), Is.False,
                $"with melee a last resort it must not walk up to a hostile 3 tiles off, got: {Describe(fallingBack)}");
            Assert.That(fallingBack.Tasks.Any(task => task.Operator is TacticalPositionOperator { Key: "RetreatTarget" }),
                $"it should fall back instead, got: {Describe(fallingBack)}");
            Assert.That(cornered.Tasks.Any(task => task.Operator is MeleeOperator),
                $"cornered within {LastResortRange} tiles, it should fight, got: {Describe(cornered)}");
        });

        static bool IsCharge(HTNPrimitiveTask task) => task.Operator is MoveToOperator { RangeKey: "MeleeRange" };
    }

    private sealed record OpenRoom(IEntityManager EntManager, EntityUid GridUid, EntityUid OwnerUid, EntityUid HostileUid);

    /// <summary>
    ///     An open 20 by 12 room, the operative at its middle and the hostile 3 tiles east.
    /// </summary>
    private async Task<OpenRoom> SetUpOpenRoom()
    {
        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var tileDefinitionManager = server.ResolveDependency<ITileDefinitionManager>();
        var map = await Pair.CreateTestMap();
        EntityUid gridUid = default;
        EntityUid ownerUid = default;
        EntityUid hostileUid = default;

        await server.WaitPost(() =>
        {
            gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-10, -6), new Vector2i(10, 6)).Owner;
            ownerUid = SpawnAt(entManager, SyndicateMob, gridUid, 0, 0);
            hostileUid = SpawnAt(entManager, NanoTrasenMob, gridUid, 3, 0);
        });

        await WaitForNavmesh(Pair, gridUid, new Vector2i(-10, -6), new Vector2i(10, 6));

        return new OpenRoom(entManager, gridUid, ownerUid, hostileUid);
    }

    /// <summary>
    ///     A search for a spot that sees the hostile, nearer the operative being better, as the firing-spot search is.
    ///         Returns how far the spot it picks is from the hostile.
    /// </summary>
    private async Task<float> SearchFromOwner(OpenRoom scene, bool rangeBandKey, bool stageBand)
    {
        var searchOperator = new TacticalPositionOperator
        {
            ReferenceCoordinatesKey = "KsTestReference",
            MaxRange = 9f,
            MaxCandidates = 256,
            AvoidFireLanes = false,
            ExclusiveClaims = true, // its own claims from the searches before do not count against it
            DistanceCurve = new QuadraticCurve { Slope = -1f, Exponent = 1f, YOffset = 1f },
            LosReferenceCoordinatesKey = "KsTestThreat",
            LosRadius = 15f,
            LosCurve = new BoolCurve(),
            RangeBandReferenceCoordinatesKey = rangeBandKey ? "KsTestThreat" : null,
        };

        System.Threading.Tasks.Task<(bool Valid, Dictionary<string, object>? Effects)> planTask = default!;
        var hostileCoordinates = default(EntityCoordinates);

        await Pair.Server.WaitPost(() =>
        {
            scene.EntManager.EntitySysManager.DependencyCollection.InjectDependencies(searchOperator, oneOff: true);
            hostileCoordinates = scene.EntManager.GetComponent<TransformComponent>(scene.HostileUid).Coordinates;

            var blackboard = new NPCBlackboard();
            blackboard.SetValue(NPCBlackboard.Owner, scene.OwnerUid);
            blackboard.SetValue("VisionRadius", 17.5f);
            blackboard.SetValue("KsTestReference", scene.EntManager.GetComponent<TransformComponent>(scene.OwnerUid).Coordinates);
            blackboard.SetValue("KsTestThreat", hostileCoordinates);
            blackboard.SetValue("Target", scene.HostileUid);
            if (stageBand)
                StageBand(blackboard);

            planTask = searchOperator.Plan(blackboard, default);
        });

        for (var i = 0; i < 120 && !planTask.IsCompleted; i++)
        {
            await Pair.RunTicksSync(1);
        }

        Assert.That(planTask.IsCompletedSuccessfully, "the position search never finished");
        var (valid, effects) = await planTask;
        Assert.That(valid && effects != null, "the search should find a spot in an open room");

        var spot = (EntityCoordinates) effects![searchOperator.KeyCoordinates];
        var distance = 0f;
        await Pair.Server.WaitPost(() =>
        {
            var transformSystem = scene.EntManager.System<SharedTransformSystem>();
            distance = (transformSystem.ToMapCoordinates(spot).Position - transformSystem.ToMapCoordinates(hostileCoordinates).Position).Length();
        });

        return distance;
    }

    private static void StageBand(NPCBlackboard blackboard)
    {
        blackboard.SetValue(MinKey, BandMin);
        blackboard.SetValue(MaxKey, BandMax);
        blackboard.SetValue(HardMinKey, BandHardMin);
    }

    /// <summary>
    ///     Plans the operative root for an armed operative with a hostile 2 tiles east, and a wall 3 tiles west to take
    ///         cover behind: a corner 4 tiles from the hostile that still sees it.
    /// </summary>
    private async Task<HTNPlan> PlanCrowded(bool stageBand)
    {
        return await PlanOperative((entManager, mobUid, gridUid) =>
        {
            for (var y = 1; y <= 3; y++)
            {
                SpawnAt(entManager, TestWall, gridUid, -2, y);
            }

            var handsSystem = entManager.System<Content.Shared.Hands.EntitySystems.SharedHandsSystem>();
            var gunUid = entManager.SpawnEntity(TestPistol, entManager.GetComponent<TransformComponent>(mobUid).Coordinates);
            Assert.That(handsSystem.TryPickup(mobUid, gunUid, "right"), "the operative should be holding the pistol");
            if (entManager.TryGetComponent<Content.Shared.Weapons.Ranged.Components.ChamberMagazineAmmoProviderComponent>(gunUid, out var chamberComponent))
                entManager.System<Content.Shared.Weapons.Ranged.Systems.SharedGunSystem>().UseChambered(gunUid, chamberComponent, mobUid);

            var blackboard = entManager.GetComponent<HTNComponent>(mobUid).Blackboard;
            blackboard.SetValue("RangedRange", 8f);
            blackboard.SetValue("MaxFiringDistance", 7f);
            if (stageBand)
                StageBand(blackboard);

            return StageVisibleHostile(entManager, mobUid, gridUid, tilesEast: 2);
        });
    }

    /// <summary>
    ///     Plans the operative root for an operative with empty hands and nothing to pick up, a hostile
    ///         <paramref name="hostileTiles"/> tiles east.
    /// </summary>
    private async Task<HTNPlan> PlanUnarmed(float hostileTiles, bool lastResort)
    {
        return await PlanOperative((entManager, mobUid, gridUid) =>
        {
            if (lastResort)
                entManager.GetComponent<HTNComponent>(mobUid).Blackboard.SetValue(LastResortKey, LastResortRange);

            return StageVisibleHostile(entManager, mobUid, gridUid, hostileTiles);
        });
    }

    /// <summary>
    ///     A hostile <paramref name="tilesEast"/> tiles east of the operative, in its sight and reacted to, as the target of
    ///         the fight so far.
    /// </summary>
    private static EntityUid StageVisibleHostile(IEntityManager entManager, EntityUid mobUid, EntityUid gridUid, float tilesEast)
    {
        var hostileUid = entManager.SpawnEntity(NanoTrasenMob, new EntityCoordinates(gridUid, new Vector2(tilesEast + 0.5f, 0.5f)));
        var now = Robust.Shared.IoC.IoCManager.Resolve<IGameTiming>().CurTime;
        entManager.System<NpcPerceptionSystem>().SetContact(mobUid, hostileUid, new NpcContact(NpcContactState.Visible,
            now, now, now, entManager.GetComponent<TransformComponent>(hostileUid).Coordinates, default, null, Reacted: true));
        return hostileUid;
    }

    /// <summary>
    ///     Plans the operative root, swapped in at runtime, for the test mob in an open room once <paramref name="stage"/>
    ///         has set it up, with the hostile it returns as the target it has been fighting.
    /// </summary>
    private async Task<HTNPlan> PlanOperative(System.Func<IEntityManager, EntityUid, EntityUid, EntityUid> stage)
    {
        var protoManager = Pair.Server.ResolveDependency<IPrototypeManager>();
        if (!protoManager.HasIndex(_operativeRoot))
            Assert.Ignore("the operative HTN is in the private _KsModule submodule, which is not present");

        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var tileDefinitionManager = server.ResolveDependency<ITileDefinitionManager>();
        var map = await Pair.CreateTestMap();
        EntityUid gridUid = default;
        EntityUid mobUid = default;

        await server.WaitPost(() =>
        {
            gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-10, -6), new Vector2i(10, 6)).Owner;
            mobUid = SpawnAt(entManager, TestMob, gridUid, 0, 0);
            entManager.System<Content.Shared.Hands.EntitySystems.SharedHandsSystem>()
                .AddHand(mobUid, "right", Content.Shared.Hands.Components.HandLocation.Right);
        });

        await WaitForNavmesh(Pair, gridUid, new Vector2i(-10, -6), new Vector2i(10, 6));

        HTNPlanJob job = default!;
        await server.WaitPost(() =>
        {
            var hostileUid = stage(entManager, mobUid, gridUid);

            var blackboard = entManager.GetComponent<HTNComponent>(mobUid).Blackboard.ShallowClone();
            blackboard.SetValue(NPCBlackboard.Owner, mobUid);
            blackboard.SetValue("Target", hostileUid);
            blackboard.SetValue("VisionRadius", 17.5f);
            blackboard.SetValue("AggroVisionRadius", 25f);
            blackboard.SetValue("CampingRange", 0.75f);
            blackboard.SetValue("RetreatClaimDuration", 10f);
            blackboard.SetValue("HoldTime", 6f);
            blackboard.SetValue(EnsureVirtualMarkerOperator.MarkerSet, new HashSet<string> { "OpInCombat" });

            job = new HTNPlanJob(
                maxTime: 10,
                protoManager,
                new HTNCompoundTask { Task = _operativeRoot },
                blackboard,
                branchTraversal: null);
        });

        for (var i = 0; i < 300 && job.Status != JobStatus.Finished; i++)
        {
            if (job.Status == JobStatus.Waiting)
                await Pair.RunTicksSync(1);
            else
                await server.WaitPost(() => job.Run());
        }

        Assert.That(job.Status, Is.EqualTo(JobStatus.Finished));
        Assert.That(job.Exception, Is.Null);
        Assert.That(job.Result, Is.Not.Null, "the operative root planned nothing at all");

        return job.Result!;
    }

    private static string Describe(HTNPlan plan)
    {
        return string.Join(", ", plan.Tasks.Select(task => task.Operator.GetType().Name)) + $" [{string.Join(",", plan.BranchTraversalRecord)}]";
    }
}
