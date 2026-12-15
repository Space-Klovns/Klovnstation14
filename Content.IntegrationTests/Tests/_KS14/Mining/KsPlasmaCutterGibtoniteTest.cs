using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Trigger.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Mining;

/// <summary>
///     A plasma cutter bolt that has gone through rock still sets off the gibtonite behind it, not only when gibtonite is
///         the first thing it meets.
/// </summary>
[TestFixture]
public sealed class KsPlasmaCutterGibtoniteTest : GameTest
{
    private static readonly EntProtoId Bolt = "BulletPlasmaCutter";
    private static readonly EntProtoId Rock = "AsteroidRockCoal";
    private static readonly EntProtoId Gibtonite = "AsteroidRockGibtonite";

    [Test]
    public async Task TestBoltPrimesGibtoniteAfterRock([Values(0, 1, 3)] int rocksBefore)
    {
        var server = Pair.Server;
        var entityManager = server.EntMan;

        var testMap = await Pair.CreateTestMap();
        var gridUid = testMap.Grid.Owner;
        var rockUids = new List<EntityUid>();
        EntityUid gibtoniteUid = default;

        await server.WaitPost(() =>
        {
            for (var i = 0; i < rocksBefore; i++)
                rockUids.Add(entityManager.SpawnEntity(Rock, new EntityCoordinates(gridUid, 2.5f + i, 0.5f)));

            gibtoniteUid = entityManager.SpawnEntity(Gibtonite, new EntityCoordinates(gridUid, 2.5f + rocksBefore, 0.5f));
        });
        await server.WaitRunTicks(5);

        await server.WaitPost(() =>
        {
            var boltUid = entityManager.SpawnEntity(Bolt, new EntityCoordinates(gridUid, 0.5f, 0.5f));
            entityManager.System<SharedGunSystem>().ShootProjectile(boltUid, new Vector2(1f, 0f), Vector2.Zero, gunUid: null, speed: 25f);
        });
        await server.WaitRunTicks(15);

        await server.WaitAssertion(() =>
        {
            using (Assert.EnterMultipleScope())
            {
                foreach (var rockUid in rockUids)
                    Assert.That(entityManager.EntityExists(rockUid), Is.False, "A rock before the gibtonite was not gathered, so this proves nothing.");

                Assert.That(entityManager.HasComponent<ActiveTimerTriggerComponent>(gibtoniteUid),
                    $"A bolt that went through {rocksBefore} rocks did not set off the gibtonite behind them.");
            }
        });
    }
}
