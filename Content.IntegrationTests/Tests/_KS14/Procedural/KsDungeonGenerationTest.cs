#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server.Procedural;
using Content.Shared.Climbing.Components;
using Content.Shared.Doors.Components;
using Content.Shared.Physics;
using Content.Shared.Procedural;
using Robust.Server.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Procedural;

/// <summary>
///     Runs real dungeon generation jobs for the configs the extraction mode relies on, over several seeds: each must
///         produce rooms without logging an error, leave no job behind, and give the same rooms for the same seed.
///         Covers upstream's configs, the mode's sealed copies of them, and the module's own config when the module is
///         there. Each run's length in ticks is written to the test output.
/// </summary>
[TestFixture]
[TestOf(typeof(DungeonSystem))]
public sealed class KsDungeonGenerationTest : GameTest
{
    // Generation is time-sliced across ticks; a generous cap, not a tuned wait.
    private const int MaxTicksPerDungeon = 20000;

    private readonly ProtoId<DungeonConfigPrototype> _experiment = "Experiment";

    private readonly ProtoId<DungeonConfigPrototype> _postLayerFirst = "KsTestDungeonPostLayerFirst";

    // The module's atlas config; private data, so only tested where the module is checked out (and not static, so the
    // YAML linter does not demand it of public checkouts).
    private readonly ProtoId<DungeonConfigPrototype> _moduleConfig = "KsSsx04";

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
    [TestCase("Experiment", false)]
    [TestCase("LavaBrig", false)]
    [TestCase("SnowyLabs", false)]
    [TestCase("Haunted", false)]
    [TestCase("Mineshaft", false)]
    [TestCase("KsRaidSealedExperiment", true)]
    [TestCase("KsRaidSealedLavaBrig", true)]
    [TestCase("KsRaidSealedSnowyLabs", true)]
    public async Task ConfigGeneratesRoomsOverSeeds(string configId, bool isSealed)
    {
        await GeneratesRoomsOverSeeds(SProtoMan.Index<DungeonConfigPrototype>(configId), isSealed);
    }

    [Test]
    public async Task ModuleConfigGeneratesRoomsOverSeeds()
    {
        if (!SProtoMan.TryIndex(_moduleConfig, out var config))
        {
            Assert.Ignore($"{_moduleConfig} is module data and the module is not here.");
            return;
        }

        await GeneratesRoomsOverSeeds(config, isSealed: true);
    }

    /// <param name="isSealed">
    ///     The config is meant to have no way out: no floor that can be walked on borders the void.
    /// </param>
    private async Task GeneratesRoomsOverSeeds(DungeonConfigPrototype config, bool isSealed)
    {
        var configId = config.ID;

        foreach (var seed in Seeds)
        {
            var first = await Generate(config, seed, isSealed);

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
    private async Task<List<Box2i>> Generate(DungeonConfigPrototype config, int seed, bool isSealed = false)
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

        var ticks = 0;
        for (; ticks < MaxTicksPerDungeon && !task!.IsCompleted; ticks++)
        {
            await Pair.RunTicksSync(1);
        }

        Assert.That(task!.IsCompleted, Is.True, $"{config.ID} seed {seed}: generation did not finish in {MaxTicksPerDungeon} ticks");
        TestContext.Out.WriteLine($"KsDungeonGenerationTest: {config.ID} seed {seed} took {ticks} ticks");
        var dungeons = await task;

        // Let the system's own cleanup run too.
        await Pair.RunTicksSync(2);

        Assert.That(Pair.ServerLogHandler.FailingLogs, Is.Empty, $"{config.ID} seed {seed}: error logged during generation");

        var rooms = dungeons.SelectMany(d => d.Rooms).Select(r => r.Bounds).ToList();

        if (isSealed)
        {
            await Server.WaitAssertion(() =>
            {
                var openings = FindWaysOut(mapUid, dungeons.SelectMany(dungeon => dungeon.RoomTiles));
                Assert.That(openings, Is.Empty, $"{config.ID} seed {seed}: walkable tiles border the void at {string.Join(", ", openings.Take(10).Select(tile => Describe(mapUid, tile)))}");
            });
        }

        await Server.WaitPost(() => Server.EntMan.DeleteEntity(mapUid));
        return rooms;
    }

    /// <summary>
    ///     Floor that can be walked to from a room (nothing anchored on the way that stops a walking mob, doors and
    ///         climbables aside) with a side open to the void. Stray floor outside the walls that nothing leads to is not a way out.
    /// </summary>
    private List<Vector2i> FindWaysOut(EntityUid mapUid, IEnumerable<Vector2i> roomTiles)
    {
        var mapSystem = Server.System<MapSystem>();
        var grid = SEntMan.GetComponent<MapGridComponent>(mapUid);
        var openings = new List<Vector2i>();

        bool IsFloor(Vector2i tile)
        {
            return mapSystem.TryGetTileRef(mapUid, grid, tile, out var tileRef) && !tileRef.Tile.IsEmpty;
        }

        bool CanStand(Vector2i tile)
        {
            if (!IsFloor(tile))
                return false;

            var anchored = mapSystem.GetAnchoredEntities(mapUid, grid, tile);
            while (anchored.MoveNext(out var anchoredUid))
            {
                if (SEntMan.TryGetComponent<PhysicsComponent>(anchoredUid, out var body)
                    && body.CanCollide
                    && body.Hard
                    && (body.CollisionLayer & (int) CollisionGroup.MobMask) != 0
                    && !SEntMan.HasComponent<DoorComponent>(anchoredUid)
                    && !SEntMan.HasComponent<ClimbableComponent>(anchoredUid))
                {
                    return false;
                }
            }

            return true;
        }

        var sides = new[] { Vector2i.Up, Vector2i.Down, Vector2i.Left, Vector2i.Right };
        var reached = new HashSet<Vector2i>();
        var queue = new Queue<Vector2i>();
        foreach (var tile in roomTiles)
        {
            if (CanStand(tile) && reached.Add(tile))
                queue.Enqueue(tile);
        }

        while (queue.TryDequeue(out var tile))
        {
            var open = false;
            foreach (var offset in sides)
            {
                var next = tile + offset;
                if (!IsFloor(next))
                    open = true;
                else if (!reached.Contains(next) && CanStand(next))
                {
                    reached.Add(next);
                    queue.Enqueue(next);
                }
            }

            if (open)
                openings.Add(tile);
        }

        return openings;
    }

    /// <summary>
    ///     A tile and its eight neighbours, with what is anchored on each, for a failure message.
    /// </summary>
    private string Describe(EntityUid mapUid, Vector2i centre)
    {
        var mapSystem = Server.System<MapSystem>();
        var grid = SEntMan.GetComponent<MapGridComponent>(mapUid);
        var parts = new List<string>();

        for (var y = 1; y >= -1; y--)
        {
            for (var x = -1; x <= 1; x++)
            {
                var tile = centre + new Vector2i(x, y);
                var empty = !mapSystem.TryGetTileRef(mapUid, grid, tile, out var tileRef) || tileRef.Tile.IsEmpty;
                var anchored = new List<string>();
                var enumerator = mapSystem.GetAnchoredEntities(mapUid, grid, tile);
                while (enumerator.MoveNext(out var anchoredUid))
                {
                    anchored.Add(SEntMan.GetComponent<MetaDataComponent>(anchoredUid.Value).EntityPrototype?.ID ?? "?");
                }

                parts.Add($"{tile}:{(empty ? "void" : "floor")}[{string.Join("+", anchored)}]");
            }
        }

        return "{" + string.Join(" ", parts) + "}";
    }
}
