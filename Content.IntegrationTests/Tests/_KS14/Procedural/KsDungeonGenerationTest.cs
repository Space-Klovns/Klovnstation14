#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server.Procedural;
using Content.Shared.Procedural;
using Robust.Server.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Procedural;

/// <summary>
///     Runs real dungeon generation jobs for the configs the extraction mode relies on, over several seeds: each must
///         produce rooms without logging an error, leave no job behind, and give the same rooms for the same seed.
/// </summary>
[TestFixture]
[TestOf(typeof(DungeonSystem))]
public sealed class KsDungeonGenerationTest : GameTest
{
    // Generation is time-sliced across ticks; a generous cap, not a tuned wait.
    private const int MaxTicksPerDungeon = 20000;

    private readonly ProtoId<DungeonConfigPrototype> _experiment = "Experiment";

    private readonly ProtoId<DungeonConfigPrototype> _postLayerFirst = "KsTestDungeonPostLayerFirst";

    // A layer that works on "the last dungeon", run before any layer has made one.
    [TestPrototypes]
    private const string Prototypes = @"
- type: dungeonConfig
  id: KsTestDungeonPostLayerFirst
  layers:
  - !type:BoundaryWallDunGen
    wall: WallSolid
    tile: FloorSteel
";

    private static readonly int[] Seeds = [1, 7, 31337];

    public override PoolSettings PoolSettings => new() { Dirty = true };

    [Test]
    [TestCase("Experiment")]
    [TestCase("LavaBrig")]
    [TestCase("SnowyLabs")]
    [TestCase("Haunted")]
    [TestCase("Mineshaft")]
    public async Task ConfigGeneratesRoomsOverSeeds(string configId)
    {
        var config = SProtoMan.Index<DungeonConfigPrototype>(configId);

        foreach (var seed in Seeds)
        {
            var first = await Generate(config, seed);

            Assert.That(first, Is.Not.Empty, $"{configId} seed {seed}: no rooms were generated");

            // Same seed, fresh grid: the rooms must land in the same places.
            var second = await Generate(config, seed);
            Assert.That(second, Is.EqualTo(first), $"{configId} seed {seed}: generating again gave different rooms");

            Assert.That(Server.System<DungeonSystem>().KsActiveJobCount, Is.EqualTo(0),
                $"{configId} seed {seed}: finished jobs were left registered");
        }
    }

    [Test]
    public async Task SeedsGiveDifferentRooms()
    {
        var config = SProtoMan.Index(_experiment);
        var a = await Generate(config, Seeds[0]);
        var b = await Generate(config, Seeds[1]);

        Assert.That(b, Is.Not.EqualTo(a), "different seeds produced identical rooms, so the same-seed check proves nothing");
    }

    [Test]
    public async Task LayerNeedingAPreviousDungeonIsSkippedWhenThereIsNone()
    {
        var config = SProtoMan.Index(_postLayerFirst);

        // Generate throws the job's exception, so an index error from dungeons[^1] fails here.
        var rooms = await Generate(config, Seeds[0]);

        Assert.That(rooms, Is.Empty);
    }

    [Test]
    public async Task EmptyDungeonsAreNotShared()
    {
        await Server.WaitAssertion(() =>
        {
            var a = Dungeon.Empty;
            var b = Dungeon.Empty;

            Assert.That(a, Is.Not.SameAs(b));

            a.AddRoom(new DungeonRoom(
                new HashSet<Vector2i> { Vector2i.Zero },
                Vector2.Zero,
                new Box2i(Vector2i.Zero, Vector2i.One),
                new HashSet<Vector2i>()));

            Assert.That(Dungeon.Empty.Rooms, Is.Empty, "a room added to one Dungeon.Empty showed up in the next");
        });
    }

    /// <summary>
    ///     Generates one dungeon on a new map and returns every room's bounds, in order. Fails the test if the
    ///         server logged an error meanwhile.
    /// </summary>
    private async Task<List<Box2i>> Generate(DungeonConfigPrototype config, int seed)
    {
        var dungeonSystem = Server.System<DungeonSystem>();
        var mapSystem = Server.System<MapSystem>();

        EntityUid mapUid = default;
        Task<List<Dungeon>>? task = null;

        await Server.WaitPost(() =>
        {
            mapUid = mapSystem.CreateMap(out _, runMapInit: false);
            var grid = Server.EntMan.EnsureComponent<MapGridComponent>(mapUid);
            task = dungeonSystem.GenerateDungeonAsync(config, mapUid, grid, Vector2i.Zero, seed);
        });

        for (var i = 0; i < MaxTicksPerDungeon && !task!.IsCompleted; i++)
        {
            await Pair.RunTicksSync(1);
        }

        Assert.That(task!.IsCompleted, Is.True, $"{config.ID} seed {seed}: generation did not finish in {MaxTicksPerDungeon} ticks");
        var dungeons = await task;

        // Let the system's own cleanup run too.
        await Pair.RunTicksSync(2);

        Assert.That(Pair.ServerLogHandler.FailingLogs, Is.Empty, $"{config.ID} seed {seed}: error logged during generation");

        var rooms = dungeons.SelectMany(d => d.Rooms).Select(r => r.Bounds).ToList();

        await Server.WaitPost(() => Server.EntMan.DeleteEntity(mapUid));
        return rooms;
    }
}
