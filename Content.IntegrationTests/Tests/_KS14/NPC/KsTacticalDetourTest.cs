#nullable enable
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators;
using Content.Server.NPC;
using Content.Server.NPC.Pathfinding;
using Content.Server.NPC.Queries.Curves;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     Cover it can see but can only reach the long way round: a glass wall runs north and south of the owner, with a way
///         round only past its north end. A pillar east of the glass puts the spot behind it, 2.8 tiles from the owner in a
///         straight line and about 24 to walk, out of the threat's sight, and a spot on the owner's own side, 3 tiles off.
///         With <see cref="TacticalPositionOperator.MaxDetourFactor"/> it takes the one it can walk to; without, the
///         nearest, across the glass.
/// </summary>
public sealed class KsTacticalDetourTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private static readonly Vector2 OwnerPosition = new(0.5f, -0.5f);
    private static readonly Vector2 ThreatPosition = new(9.5f, 0.5f);

    private async Task<(IEntityManager EntManager, EntityUid GridUid, EntityUid OwnerUid)> SetUp()
    {
        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var tileDefinitionManager = server.ResolveDependency<ITileDefinitionManager>();
        var map = await Pair.CreateTestMap();
        EntityUid gridUid = default, ownerUid = default;

        await server.WaitPost(() =>
        {
            gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-5, -12), new Vector2i(13, 12)).Owner;

            for (var y = -8; y <= 8; y++)
                SpawnAt(entManager, TestWindow, gridUid, 1, y);

            // Its shadow hides (2, -3) from the threat, across the glass, and (0, -4) on the owner's side. Nothing else is out
            //      of sight: the grid ends within the threat's sight radius.
            SpawnAt(entManager, TestWall, gridUid, 3, -3);
            ownerUid = SpawnAt(entManager, SyndicateMob, gridUid, 0, -1);
        });

        await Pair.RunTicksSync(90); // for the navmesh to build
        return (entManager, gridUid, ownerUid);
    }

    private static TacticalPositionOperator Search(float? maxDetourFactor, bool distanceByWalk = false)
    {
        return new TacticalPositionOperator
        {
            ReferenceCoordinatesKey = "OwnerCoordinates",
            MaxRange = 30f,
            AvoidFireLanes = false,
            LosReferenceCoordinatesKey = "KsTestThreat",
            LosRadius = 15f,
            LosCurve = new InverseBoolCurve(),
            MaxDetourFactor = maxDetourFactor,
            DistanceByWalk = distanceByWalk,
            // Clearly prefers being near.
            DistanceCurve = new QuadraticCurve { Slope = -1f, Exponent = 1f, YOffset = 1f },
        };
    }

    private async Task<EntityCoordinates?> Plan(IEntityManager entManager, EntityUid gridUid, EntityUid ownerUid, TacticalPositionOperator searchOperator)
    {
        Task<(bool Valid, Dictionary<string, object>? Effects)> planTask = default!;

        await Pair.Server.WaitPost(() =>
        {
            entManager.EntitySysManager.DependencyCollection.InjectDependencies(searchOperator, oneOff: true);

            var blackboard = new NPCBlackboard();
            blackboard.SetValue(NPCBlackboard.Owner, ownerUid);
            blackboard.SetValue("VisionRadius", 20f);
            blackboard.SetValue("OwnerCoordinates", new EntityCoordinates(gridUid, OwnerPosition));
            blackboard.SetValue("KsTestThreat", new EntityCoordinates(gridUid, ThreatPosition));
            planTask = searchOperator.Plan(blackboard, default);
        });

        for (var i = 0; i < 120 && !planTask.IsCompleted; i++)
            await Pair.RunTicksSync(1);

        Assert.That(planTask.IsCompletedSuccessfully, "the position search never finished");
        var (valid, effects) = await planTask;
        return valid ? (EntityCoordinates) effects![searchOperator.KeyCoordinates] : null;
    }

    /// <summary>
    ///     With a detour limit, it takes the spot on its own side. Without one, the control, the nearest spot out of the
    ///         threat's sight, across the glass. The control is also what shows the test can fail.
    /// </summary>
    [Test]
    public async Task TestTakesTheCoverItCanWalkTo([Values] bool limitDetour)
    {
        var (entManager, gridUid, ownerUid) = await SetUp();
        var chosen = await Plan(entManager, gridUid, ownerUid, Search(limitDetour ? 1.8f : null));

        Assert.That(chosen, Is.Not.Null, "a spot should be found");

        if (limitDetour)
            Assert.That(chosen!.Value.Position.X, Is.LessThan(1f), $"it should take the cover on its own side, not {chosen.Value.Position}");
        else
            Assert.That(chosen!.Value.Position.X, Is.GreaterThan(1.5f), $"without a limit, the nearest cover is across the glass, not {chosen.Value.Position}");
    }

    /// <summary>
    ///     Scoring the distance by the walk, the spot across the glass is a long way off, and the one on its own side wins
    ///         with no limit on the detour.
    /// </summary>
    [Test]
    public async Task TestDistanceByWalkPrefersTheNearerWalk()
    {
        var (entManager, gridUid, ownerUid) = await SetUp();
        var chosen = await Plan(entManager, gridUid, ownerUid, Search(maxDetourFactor: null, distanceByWalk: true));

        Assert.That(chosen, Is.Not.Null, "a spot should be found");
        Assert.That(chosen!.Value.Position.X, Is.LessThan(1f), $"it should take the cover on its own side, not {chosen.Value.Position}");
    }

    /// <summary>
    ///     A walk is never shorter than the straight line, and the one to the spot across the glass is much longer.
    /// </summary>
    [Test]
    public async Task TestWalkIsNeverShorterThanTheStraightLine()
    {
        var (entManager, gridUid, ownerUid) = await SetUp();
        var candidates = new List<PathPoly>();
        var walks = new List<float>();
        Task<List<PathPoly>> task = default!;

        await Pair.Server.WaitPost(() =>
            task = entManager.System<PathfindingSystem>().GetTacticalCandidates(ownerUid, new EntityCoordinates(gridUid, OwnerPosition), 30f, 400, default, walks: walks));

        for (var i = 0; i < 120 && !task.IsCompleted; i++)
            await Pair.RunTicksSync(1);

        candidates = await task;
        var sawLongDetour = false;

        Assert.Multiple(() =>
        {
            Assert.That(candidates, Is.Not.Empty);
            Assert.That(walks, Has.Count.EqualTo(candidates.Count), "one walk per candidate");

            for (var i = 0; i < candidates.Count; i++)
            {
                var straight = (candidates[i].Coordinates.Position - OwnerPosition).Length();
                Assert.That(walks[i], Is.GreaterThanOrEqualTo(straight - 1f), $"the walk to {candidates[i].Coordinates.Position}");

                if (candidates[i].Coordinates.Position.X > 1.5f && straight < 3.5f && walks[i] > 10f)
                    sawLongDetour = true;
            }

            Assert.That(sawLongDetour, "the spot just across the glass should be a long walk");
        });
    }
}
