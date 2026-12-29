using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Flood.Biomass;
using Content.Server.Atmos.Components;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared._KS14.Flood.Tiles;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

/// <summary>
/// That carpet grows wherever a tile looks open, whatever makes it airtight, and nowhere else.
/// </summary>
[TestOf(typeof(KsSharedFloodBuildingSystem))]
public sealed class KsFloodCarpetOpeningTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private static readonly EntProtoId Firelock = "Firelock";
    private static readonly EntProtoId Constructor = "KsFloodConstructor";
    private static readonly EntProtoId Growth = "KsFloodGrowth";
    private static readonly EntProtoId Pane = "WindowReinforcedDirectional";
    private static readonly EntProtoId Structure = "KsFloodWall";
    private static readonly Vector2i Middle = new(1, 0);
    private static readonly Vector2i Far = new(2, 0);
    private const float SpreadSeconds = 3f;
    private const float DoorSeconds = 2f;

    private readonly EntProtoId _seed = "KsFloodCarpetOpeningTestSeed";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsFloodCarpet
  id: KsFloodCarpetOpeningTestSeed
  components:
  - type: KsFloodCarpet
    minSpreadInterval: 0.1
    maxSpreadInterval: 0.2
    spreadRadius: 2
";

    private TestMapData _map = default!;

    private SharedMapSystem MapSystem => SEntMan.System<SharedMapSystem>();

    private EntityCoordinates At(Vector2i tile)
        => MapSystem.GridTileToLocal(_map.Grid, _map.Grid.Comp, tile);

    /// <summary>
    /// Lays a corridor three tiles long, with carpet spreading from the near end.
    /// </summary>
    private async Task CreateCorridor(EntProtoId obstacle, Angle rotation, Action<EntityUid> prepare = null)
    {
        _map = await Pair.CreateTestMap();
        await Server.WaitPost(() =>
        {
            foreach (var tile in new[] { Middle, Far })
                MapSystem.SetTile(_map.Grid, tile, _map.Tile.Tile);

            var obstacleUid = SEntMan.SpawnAttachedTo(obstacle, At(Middle), rotation: rotation);
            prepare?.Invoke(obstacleUid);
        });
        if (prepare != null)
            await Pair.RunSeconds(DoorSeconds);

        await Server.WaitPost(() => SSpawnAtPosition(_seed, At(Vector2i.Zero)));
        await Pair.RunSeconds(SpreadSeconds);
    }

    private bool HasCarpet(Vector2i tile)
        => SEntMan.System<KsFloodCarpetSystem>().HasCarpet(_map.Grid, tile);

    private static readonly Angle AcrossNearEdge = Angle.FromDegrees(-90);
    private static readonly Angle AlongCorridor = Angle.Zero;

    // Open tiles, and what keeps the rest of the corridor from being reached past them.
    [TestCase("Firelock")]
    [TestCase("HoloFan")]
    [TestCase("PlasticFlapsAirtightClear")]
    [TestCase("PlasticFlapsAirtightOpaque")]
    [TestCase("WindowReinforcedDirectional")]
    [TestCase("Windoor")]
    [TestCase("FirelockEdge")]
    public async Task CarpetGrowsOnOpenTiles(string obstacle)
    {
        await CreateCorridor(obstacle, AlongCorridor);
        await Server.WaitAssertion(() =>
        {
            Assert.That(HasCarpet(Middle), $"No carpet under {obstacle}.");
            Assert.That(HasCarpet(Far), $"Carpet did not grow past {obstacle}.");

            // Anything solid still has no room there.
            Assert.That(SEntMan.System<KsFloodBuildingSystem>().TryBuild(_map.Grid, Structure, Middle), Is.False);
        });
    }

    [TestCase("WindowReinforcedDirectional")]
    [TestCase("Windoor")]
    public async Task CarpetDoesNotCrossAPane(string obstacle)
    {
        await CreateCorridor(obstacle, AcrossNearEdge);
        await Server.WaitAssertion(() =>
        {
            Assert.That(HasCarpet(Middle), Is.False, $"Carpet leaked through {obstacle}.");
            SSpawnAtPosition(_seed, At(Far));
        });
        await Pair.RunSeconds(SpreadSeconds);
        await Server.WaitAssertion(() =>
            Assert.That(HasCarpet(Middle), $"The tile beside {obstacle} is not open from its other side."));
    }

    // Neither what a form lays around itself nor what comes with a nest gets through one.
    [TestCase(-90, false)]
    [TestCase(90, true)]
    public async Task CarpetIsNotLaidThroughAPane(int degrees, bool reaches)
    {
        _map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            MapSystem.SetTile(_map.Grid, Middle, _map.Tile.Tile);
            SEntMan.SpawnAttachedTo(Pane, At(Middle), rotation: Angle.FromDegrees(degrees));
            var constructorUid = SSpawnAtPosition(Constructor, At(Vector2i.Zero));

            SEntMan.System<KsFloodCarpetSystem>().TryLayCarpet(constructorUid, new KsFloodCarpetLaying { Tiles = 4, Limit = 10 });
            Assert.That(HasCarpet(Middle), Is.EqualTo(reaches), "Laid by a form.");

            foreach (var carpetUid in SEntMan.AllEntities<KsFloodCarpetComponent>().ToList())
                SEntMan.DeleteEntity(carpetUid);

            var ev = new KsFloodBuildActionEvent
            {
                Performer = constructorUid,
                Prototype = Growth.Id,
                CarpetAround = true,
                Target = At(Vector2i.Zero),
            };
            SEntMan.EventBus.RaiseLocalEvent(constructorUid, ev);
            Assert.That(ev.Handled, "The nest was refused.");
            Assert.That(HasCarpet(Middle), Is.EqualTo(reaches), "Laid around a nest.");
        });
    }

    [TestCase("AirlockShuttle")]
    [TestCase("Airlock")]
    [TestCase("ReinforcedWindow")]
    [TestCase("ReinforcedWindowDiagonal")]
    public async Task CarpetStaysOffFilledTiles(string obstacle)
    {
        await CreateCorridor(obstacle, AlongCorridor);
        await Server.WaitAssertion(() => Assert.That(HasCarpet(Middle), Is.False, $"Carpet grew under {obstacle}."));
    }

    [Test]
    public async Task FirelockHoldsCarpetOnlyWhileShut()
    {
        EntityUid firelockUid = default;
        await CreateCorridor(Firelock, AlongCorridor, uid =>
        {
            firelockUid = uid;
            SEntMan.System<SharedDoorSystem>().StartClosing(uid);
        });
        await Server.WaitAssertion(() =>
        {
            Assert.That(HasCarpet(Middle), Is.False, "Carpet grew under a shut firelock.");
            SEntMan.System<SharedDoorSystem>().StartOpening(firelockUid);
        });

        // The seed ran out of room long ago, so opening the firelock has to wake it.
        await Pair.RunSeconds(DoorSeconds + SpreadSeconds);
        await Server.WaitAssertion(() =>
        {
            Assert.That(HasCarpet(Middle), "Opening the firelock did not wake the carpet beside it.");
            SEntMan.System<SharedDoorSystem>().StartClosing(firelockUid);
        });
        await Pair.RunSeconds(DoorSeconds);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<DoorComponent>(firelockUid).State, Is.EqualTo(DoorState.Closed), "Carpet kept the firelock open.");
            Assert.That(HasCarpet(Middle), "Shutting the firelock removed its carpet.");
        });
    }
}

/// <summary>
/// That a player's build preview goes by the same rules as the server, which alone has <see cref="AirtightComponent"/>.
/// </summary>
[TestOf(typeof(KsSharedFloodBuildingSystem))]
public sealed class KsFloodCarpetOpeningPredictionTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task ClientAgreesWhatIsInTheWayOfCarpet()
    {
        var map = await Pair.CreateTestMap();
        var spawned = new List<(EntityUid Uid, Vector2i Tile, string Prototype)>();
        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var prototypes = SProtoMan.EnumeratePrototypes<EntityPrototype>()
                .Where(prototype => !prototype.Abstract && !Pair.IsTestPrototype(prototype) &&
                                    prototype.HasComp<AirtightComponent>(SEntMan.ComponentFactory))
                .OrderBy(prototype => prototype.ID);
            // One floor, as loose tiles would split into grids of their own.
            const int Columns = 20;
            const int Spacing = 3;
            var prototypeList = prototypes.ToList();
            var tiles = new List<(Vector2i, Tile)>();
            for (var x = -1; x <= Columns * Spacing; x++)
            {
                for (var y = -1; y <= (prototypeList.Count / Columns + 1) * Spacing; y++)
                    tiles.Add((new Vector2i(x, y), map.Tile.Tile));
            }

            mapSystem.SetTiles(map.Grid, map.Grid.Comp, tiles);
            foreach (var prototype in prototypeList)
            {
                // Apart, so that each has only its own sides to answer for.
                var tile = new Vector2i(spawned.Count % Columns * Spacing, spawned.Count / Columns * Spacing);
                var uid = SEntMan.SpawnAttachedTo(prototype.ID, mapSystem.GridTileToLocal(map.Grid, map.Grid.Comp, tile),
                    rotation: Angle.FromDegrees(90));
                spawned.Add((uid, tile, prototype.ID));
            }
        });
        Assert.That(spawned, Is.Not.Empty);
        await Pair.RunTicksSync(10);

        var expected = new Dictionary<string, string>();
        await Server.WaitPost(() =>
        {
            var system = SEntMan.System<KsFloodBuildingSystem>();
            foreach (var (uid, tile, prototype) in spawned)
            {
                if (SEntMan.EntityExists(uid))
                    expected[prototype] = Describe(system, map.Grid, tile, uid);
            }
        });
        await Client.WaitAssertion(() =>
        {
            var system = CEntMan.System<Content.Client._KS14.Flood.Biomass.KsFloodBuildingSystem>();
            var gridUid = ToClientUid(map.Grid);
            Entity<MapGridComponent> grid =
                (gridUid, CEntMan.GetComponent<MapGridComponent>(gridUid));
            Assert.Multiple(() =>
            {
                foreach (var (uid, tile, prototype) in spawned)
                {
                    if (expected.TryGetValue(prototype, out var answer))
                        Assert.That(Describe(system, grid, tile, ToClientUid(uid)), Is.EqualTo(answer), prototype);
                }
            });
        });
    }

    private static string Describe(
        KsSharedFloodBuildingSystem system,
        Entity<MapGridComponent> grid,
        Vector2i tile,
        EntityUid uid)
    {
        var sides = KsFloodTileSystem.Neighbours
            .Where(offset => system.HasBarrierBetween(grid, tile, tile + offset));
        return $"blocks: {system.BlocksCarpet(uid)}, sides: {string.Join(' ', sides)}";
    }
}
