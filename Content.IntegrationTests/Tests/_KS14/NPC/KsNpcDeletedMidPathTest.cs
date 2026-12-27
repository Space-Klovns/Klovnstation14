#nullable enable
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server.NPC.Systems;
using Content.Shared.NPC;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     An NPC deleted while steering's path is being worked out is nothing to throw over.
/// </summary>
public sealed class KsNpcDeletedMidPathTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    [Test]
    public async Task TestDeletedWhileItsPathIsWorkedOut()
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

        await server.WaitPost(() =>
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

            entManager.DeleteEntity(walkerUid);
        });

        // An error logged or thrown by then fails the test.
        await Pair.RunTicksSync(30);
    }
}
