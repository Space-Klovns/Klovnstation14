#nullable enable
using System;
using System.Numerics;
using System.Threading;
using Content.IntegrationTests.Fixtures;
using Content.Server.NPC.Pathfinding;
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
///     What may happen to an NPC while steering's path for it is being worked out. A cancelled request still ends, as no path.
/// </summary>
public sealed class KsNpcSteeringPathRequestTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    /// <summary>
    ///     Deleted: nothing to throw over.
    /// </summary>
    [Test]
    public async Task TestDeletedWhileItsPathIsWorkedOut()
    {
        await RunWhileItsPathIsWorkedOut((entManager, walkerUid, _) => entManager.DeleteEntity(walkerUid));

        // An error logged or thrown by then fails the test.
        await Pair.RunTicksSync(30);
    }

    /// <summary>
    ///     Sent elsewhere: it does not set out on the path to where it was going before, as it does when it is not.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task TestSentElsewhereWhileItsPathIsWorkedOut(bool sentElsewhere)
    {
        await RunWhileItsPathIsWorkedOut((entManager, walkerUid, gridUid) =>
        {
            var steeringComponent = entManager.GetComponent<NPCSteeringComponent>(walkerUid);
            if (sentElsewhere)
                entManager.System<NPCSteeringSystem>().Register(walkerUid, new EntityCoordinates(gridUid, new Vector2(-7.5f, 8.7f)));

            // The answer to the first request, before steering has asked again. A search gets a few milliseconds an update, so
            //      on a busy machine one may not be enough.
            var pathfindingSystem = entManager.System<PathfindingSystem>();
            for (var i = 0; i < 100 && steeringComponent.CurrentPath.Count == 0; i++)
            {
                pathfindingSystem.Update(0f);
            }

            Assert.That(steeringComponent.CurrentPath.Count == 0, Is.EqualTo(sentElsewhere), "it should take the path to where it was going only if it still is");
        });
    }

    /// <summary>
    ///     A search nobody wants any more ends without finding the path it would have.
    /// </summary>
    [TestCase(true, PathResult.NoPath)]
    [TestCase(false, PathResult.Path)]
    public async Task TestACancelledSearchIsNotCarriedOut(bool cancelled, PathResult expected)
    {
        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var tileDefinitionManager = server.ResolveDependency<ITileDefinitionManager>();
        var map = await Pair.CreateTestMap();
        var min = new Vector2i(-10, -10);
        var max = new Vector2i(10, 10);
        EntityUid gridUid = default;

        await server.WaitPost(() => gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, min, max).Owner);
        await WaitForNavmesh(Pair, gridUid, min, max);

        using var tokenSource = new CancellationTokenSource();
        Task<PathResultEvent> search = null!;
        await server.WaitPost(() =>
        {
            var walkerUid = SpawnAt(entManager, "MobHuman", gridUid, -8, 0);
            search = entManager.System<PathfindingSystem>().GetPath(walkerUid,
                new EntityCoordinates(gridUid, new Vector2(-7.5f, 0.5f)),
                new EntityCoordinates(gridUid, new Vector2(8.5f, 0.5f)),
                0f,
                tokenSource.Token);

            if (cancelled)
                tokenSource.Cancel();
        });

        for (var i = 0; i < 100 && !search.IsCompleted; i++)
        {
            await Pair.RunTicksSync(1);
        }

        Assert.That(search.IsCompletedSuccessfully, "the search never ended");
        Assert.That((await search).Result, Is.EqualTo(expected));
    }

    /// <param name="action">Given the entity manager, the walker and its grid.</param>
    private async Task RunWhileItsPathIsWorkedOut(Action<IEntityManager, EntityUid, EntityUid> action)
    {
        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var tileDefinitionManager = server.ResolveDependency<ITileDefinitionManager>();
        var map = await Pair.CreateTestMap();
        var min = new Vector2i(-10, -10);
        var max = new Vector2i(10, 10);
        EntityUid gridUid = default;

        await server.WaitPost(() => gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, min, max).Owner);
        await WaitForNavmesh(Pair, gridUid, min, max);

        await server.WaitAssertion(() =>
        {
            // Off the middle of the goal, so that it asks for a path rather than walk straight there.
            var goalUid = SpawnAt(entManager, "Crowbar", gridUid, 8, 0);
            var walkerUid = SpawnAt(entManager, "MobHuman", gridUid, -8, 0);
            entManager.EnsureComponent<ActiveNPCComponent>(walkerUid);

            var steeringSystem = entManager.System<NPCSteeringSystem>();
            var steeringComponent = steeringSystem.Register(walkerUid, new EntityCoordinates(goalUid, new Vector2(0.2f, 0f)));

            // Steering asks, and pathfinding answers in the next tick.
            steeringSystem.Update(0f);
            Assert.That(steeringComponent.Pathfind, "the test needs it waiting for a path");

            action(entManager, walkerUid, gridUid);
        });
    }
}
