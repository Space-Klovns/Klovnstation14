#nullable enable
using System;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server.NPC.Components;
using Content.Server.NPC.Systems;
using Content.Shared.NPC;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     A path ends on a tile whose middle is in range of where the NPC is going. In the far corner of that tile it is not in
///         range yet, and it walks on until it is. It used to count as done with the tile, ask for a path, and be given the
///         same tile again, for good: an operative stood in front of a locker with a gun in it and never opened it.
/// </summary>
public sealed class KsNpcSteeringPathEndTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    /// <param name="cornerX">Where on the last tile it is, from the middle of that tile.</param>
    /// <param name="cornerY">As <paramref name="cornerX"/>.</param>
    /// <param name="range">How near it has to get.</param>
    [TestCase(0.2f, 0.2f, 1.5f)] // the tile diagonally next to its goal's, as at a locker
    [TestCase(0.4f, 0.4f, 1.5f)]
    [TestCase(-0.1f, 0.4f, 1.5f)]
    [TestCase(0.4f, 0.4f, 3f)] // the second tile diagonally from it
    public async Task TestGetsInRangeFromTheCornerOfTheLastTile(float cornerX, float cornerY, float range)
    {
        var server = Pair.Server;
        var map = await Pair.CreateTestMap();
        var min = new Vector2i(-6, -6);
        var max = new Vector2i(6, 6);
        EntityUid gridUid = default;

        await server.WaitPost(() => gridUid = MakeTestGrid(map, min, max));
        await WaitForNavmesh(Pair, gridUid, min, max);

        // The furthest diagonal tile whose middle is in range.
        var tilesAway = (int)(range / MathF.Sqrt(2f));
        var goal = new Vector2(0.5f, 0.5f);
        var start = goal + new Vector2(tilesAway, tilesAway) + new Vector2(cornerX, cornerY);

        await AssertGetsInRange(gridUid, start, goal, range);
    }

    /// <summary>
    ///     Near enough to walk straight at its goal, but for a railing in between: that has it ask for a path too.
    /// </summary>
    [Test]
    public async Task TestGetsInRangeWithARailingInTheWay()
    {
        var map = await Pair.CreateTestMap();
        var min = new Vector2i(-6, -6);
        var max = new Vector2i(6, 6);
        EntityUid gridUid = default;

        // Along the side of the goal's tile that the walker is on.
        await Pair.Server.WaitPost(() =>
        {
            gridUid = MakeTestGrid(map, min, max);
            var railingUid = SpawnAt(Pair.Server.EntMan, "Railing", gridUid, 0, 0);
            Pair.Server.EntMan.System<SharedTransformSystem>().SetLocalRotation(railingUid, Angle.FromDegrees(90));
        });
        await WaitForNavmesh(Pair, gridUid, min, max);

        // From 1.4 tiles away, on the next tile, whose middle is 1 away.
        await AssertGetsInRange(gridUid, new Vector2(1.9f, 0.5f), new Vector2(0.5f, 0.5f), range: 1.25f);
    }

    private EntityUid MakeTestGrid(TestMapData map, Vector2i min, Vector2i max)
    {
        var entManager = Pair.Server.EntMan;
        var gridUid = MakeGrid(entManager, Pair.Server.ResolveDependency<ITileDefinitionManager>(), map.MapId, map.Grid, min, max).Owner;
        GiveGravity(entManager, gridUid);
        return gridUid;
    }

    private async Task AssertGetsInRange(EntityUid gridUid, Vector2 start, Vector2 goal, float range)
    {
        var server = Pair.Server;
        var entManager = server.EntMan;
        EntityUid walkerUid = default;

        await server.WaitAssertion(() =>
        {
            Assert.That((start - goal).Length(), Is.GreaterThan(range), "the test needs it to start out of range");

            walkerUid = entManager.SpawnEntity("MobHuman", new EntityCoordinates(gridUid, start));
            entManager.EnsureComponent<ActiveNPCComponent>(walkerUid);
            entManager.System<NPCSteeringSystem>().Register(walkerUid, new EntityCoordinates(gridUid, goal)).Range = range;
        });

        // Under a tile to walk.
        var status = SteeringStatus.Moving;
        for (var i = 0; i < 30 && status == SteeringStatus.Moving; i++)
        {
            await Pair.RunTicksSync(5);
            await server.WaitPost(() => status = entManager.GetComponent<NPCSteeringComponent>(walkerUid).Status);
        }

        Assert.That(status, Is.EqualTo(SteeringStatus.InRange),
            $"it should have walked on until it was in range, but it is at {entManager.GetComponent<TransformComponent>(walkerUid).LocalPosition}");
    }
}
