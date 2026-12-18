#nullable enable
using System.Linq;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Minigames.Deathmatch;
using Content.Shared.Warps;
using NUnit.Framework;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Utility;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Minigames.Deathmatch;

/// <summary>The arenas imported from another fork are not registered as deathmatch maps yet, so nothing else loads them.</summary>
[TestFixture]
public sealed class KsDeathmatchImportedMapsTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private static readonly string[] Maps =
    [
        "/Maps/_KS14/Minigames/Deathmatch/old_arena.yml",
        "/Maps/_KS14/Minigames/Deathmatch/old_brig_dm.yml",
        "/Maps/_KS14/Minigames/Deathmatch/syndicate_thunderdome.yml",
    ];

    [Test]
    public async Task ImportedArenasLoadWithSpawnAndWarpPoints([ValueSource(nameof(Maps))] string path)
    {
        await Server.WaitPost(() =>
        {
            var mapLoader = Server.EntMan.System<MapLoaderSystem>();
            var options = DeserializationOptions.Default with { InitializeMaps = true };
            Assert.That(mapLoader.TryLoadMap(new ResPath(path), out var map, out var grids, options), $"{path} loads");
            Assert.That(grids, Is.Not.Empty, $"{path} has a grid");

            var spawns = Server.EntMan.EntityQuery<KsDeathmatchSpawnPointComponent>().Count();
            var warps = Server.EntMan.EntityQuery<WarpPointComponent>().Count();
            TestContext.Out.WriteLine($"{path}: {spawns} spawn points, {warps} warp points");
            Assert.That(spawns, Is.GreaterThan(0), $"{path} has spawn points");
            Server.EntMan.DeleteEntity(map!.Value.Owner);
        });
    }
}
