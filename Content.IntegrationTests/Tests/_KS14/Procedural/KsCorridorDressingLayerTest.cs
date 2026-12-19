#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server.Decals;
using Content.Server.Procedural;
using Content.Shared._KS14.Procedural;
using Content.Shared.Doors.Components;
using Content.Shared.Maps;
using Content.Shared.Procedural;
using Robust.Server.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests._KS14.Procedural;

/// <summary>
///     <see cref="KsCorridorDressingDunGen"/> on real sectored dungeons (the sectored test config from
///         <c>KsDungeonGenerationTest</c>, with upstream's skirting): each seed is generated with and without the layer,
///         and only the sectors' corridors may differ. Mechanism test, on this fixture's own configs.
/// </summary>
[TestFixture]
[TestOf(typeof(KsCorridorDressingDunGen))]
public sealed class KsCorridorDressingLayerTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    // Generation is time-sliced across ticks; a generous cap, not a tuned wait.
    private const int MaxTicksPerDungeon = 20000;

    // Fixed, so a failure is the same failure on every run.
    private static readonly int[] Seeds = [1, 7];

    private readonly ProtoId<DungeonConfigPrototype> _plain = "KsTestDungeonSectoredSkirted";
    private readonly ProtoId<DungeonConfigPrototype> _dressed = "KsTestDungeonSectoredDressed";

    [TestPrototypes]
    private const string Prototypes = @"
- type: dungeonConfig
  id: KsTestDungeonSectoredSkirted
  layers:
  - !type:PrefabDunGen
    roomWhitelist:
      tags:
      - SalvageExperiment
    presets:
    - KsTestDungeonSectorPreset
    ksPacks:
    - KsTestDungeonPackTight
    - KsTestDungeonPackWide
    - KsTestDungeonPackBelt
  - !type:KsCoreDunGen
    cores:
    - KsTestDungeonCore
    coreRooms:
      tags:
      - KsDungeonCoreGeneric
    fallbackCoreRooms:
      tags:
      - SalvageExperiment
    connectorRooms:
      tags:
      - KsDungeonConnectorGeneric
  - !type:KsSectorDunGen
    gateRooms:
      tags:
      - KsDungeonConnectorGeneric
    minBeltGates: 2
    maxBeltGates: 3
    minBulkheadGates: 1
    maxBulkheadGates: 2
  - !type:KsRoomLinkDunGen
    tile: FloorSteel
    coreTile: FloorBlueCircuit
    maxGap: 5
    linkChance: 1
  - !type:KsCorridorNetworkDunGen
    width: 3
    tile: FloorSteel
    coreTile: FloorBlueCircuit
  - !type:RoomEntranceDunGen
    tile: FloorSteel
    contents: KsTestDungeonDoor
  - !type:EntranceFlankDunGen
    tile: FloorSteel
    contents: KsTestDungeonWindow
  - !type:KsCoreDressingDunGen
    wall: WallPlastitanium
    tile: FloorSteel
  - !type:BoundaryWallDunGen
    wall: WallSolid
    tile: FloorSteel
  - !type:CorridorDecalSkirtingDunGen
    cardinalDecals:
      South: BrickTileWhiteLineS
      East: BrickTileWhiteLineE
      North: BrickTileWhiteLineN
      West: BrickTileWhiteLineW
    cornerDecals:
      SouthEast: BrickTileWhiteCornerSe
      SouthWest: BrickTileWhiteCornerSw
      NorthEast: BrickTileWhiteCornerNe
      NorthWest: BrickTileWhiteCornerNw
    pocketDecals:
      SouthWest: BrickTileWhiteInnerSw
      SouthEast: BrickTileWhiteInnerSe
      NorthWest: BrickTileWhiteInnerNw
      NorthEast: BrickTileWhiteInnerNe

- type: dungeonConfig
  id: KsTestDungeonSectoredDressed
  layers:
  - !type:PrefabDunGen
    roomWhitelist:
      tags:
      - SalvageExperiment
    presets:
    - KsTestDungeonSectorPreset
    ksPacks:
    - KsTestDungeonPackTight
    - KsTestDungeonPackWide
    - KsTestDungeonPackBelt
  - !type:KsCoreDunGen
    cores:
    - KsTestDungeonCore
    coreRooms:
      tags:
      - KsDungeonCoreGeneric
    fallbackCoreRooms:
      tags:
      - SalvageExperiment
    connectorRooms:
      tags:
      - KsDungeonConnectorGeneric
  - !type:KsSectorDunGen
    gateRooms:
      tags:
      - KsDungeonConnectorGeneric
    minBeltGates: 2
    maxBeltGates: 3
    minBulkheadGates: 1
    maxBulkheadGates: 2
  - !type:KsRoomLinkDunGen
    tile: FloorSteel
    coreTile: FloorBlueCircuit
    maxGap: 5
    linkChance: 1
  - !type:KsCorridorNetworkDunGen
    width: 3
    tile: FloorSteel
    coreTile: FloorBlueCircuit
  - !type:RoomEntranceDunGen
    tile: FloorSteel
    contents: KsTestDungeonDoor
  - !type:EntranceFlankDunGen
    tile: FloorSteel
    contents: KsTestDungeonWindow
  - !type:KsCoreDressingDunGen
    wall: WallPlastitanium
    tile: FloorSteel
  - !type:BoundaryWallDunGen
    wall: WallSolid
    tile: FloorSteel
  - !type:CorridorDecalSkirtingDunGen
    cardinalDecals:
      South: BrickTileWhiteLineS
      East: BrickTileWhiteLineE
      North: BrickTileWhiteLineN
      West: BrickTileWhiteLineW
    cornerDecals:
      SouthEast: BrickTileWhiteCornerSe
      SouthWest: BrickTileWhiteCornerSw
      NorthEast: BrickTileWhiteCornerNe
      NorthWest: BrickTileWhiteCornerNw
    pocketDecals:
      SouthWest: BrickTileWhiteInnerSw
      SouthEast: BrickTileWhiteInnerSe
      NorthWest: BrickTileWhiteInnerNw
      NorthEast: BrickTileWhiteInnerNe
  - !type:KsCorridorDressingDunGen
    sideTile: FloorTechMaint
    walkwayTile: Plating
    walkway: KsCatwalkIron
    lineDecals:
      North: WarnLineW
      South: WarnLineN
      East: WarnLineE
      West: WarnLineS
    cornerDecals:
      NorthEast: WarnCornerNE
      NorthWest: WarnCornerNW
      SouthEast: WarnCornerSE
      SouthWest: WarnCornerSW
    endDecals:
      North: WarnEndN
      South: WarnEndS
      East: WarnEndE
      West: WarnEndW
    innerCornerDecals:
      NorthEast: WarnCornerSmallNE
      NorthWest: WarnCornerSmallNW
      SouthEast: WarnCornerSmallSE
      SouthWest: WarnCornerSmallSW
";

    /// <summary>
    ///     What one generation left: each grid tile's floor, the tiles holding a door, the tiles the walkway entity
    ///         stands on, and each tile's decal ids. Read on the game thread before the map goes.
    /// </summary>
    private sealed class Snapshot
    {
        public readonly Dictionary<Vector2i, string> Floors = new();
        public readonly HashSet<Vector2i> Doors = new();
        public readonly HashSet<Vector2i> Walkways = new();
        public readonly Dictionary<Vector2i, List<string>> Decals = new();
        public readonly HashSet<Vector2i> Dressed = new();
        public readonly HashSet<Vector2i> UndressedCorridors = new();
    }

    /// <summary>
    ///     Every sector corridor tile is side or walkway floor, with the walkway entity on each walkway tile but a door's
    ///         and nowhere else; every other tile of the map, belt and core corridors included, is as without the layer.
    /// </summary>
    [Test]
    public async Task OuterCorridorsAreDressedTheRestUnchanged()
    {
        var layer = Layer();
        var walkwayTiles = 0;

        foreach (var seed in Seeds)
        {
            var plain = await Generate(_plain, seed, layer);
            var dressed = await Generate(_dressed, seed, layer);
            var label = $"seed {seed}";

            Assert.That(dressed.Dressed, Is.Not.Empty, $"{label}: no sector corridor");
            Assert.That(dressed.UndressedCorridors, Is.Not.Empty, $"{label}: no belt or core corridor");

            Assert.Multiple(() =>
            {
                foreach (var (tile, floor) in dressed.Floors)
                {
                    if (dressed.Dressed.Contains(tile))
                    {
                        Assert.That(floor, Is.AnyOf(layer.SideTile.Id, layer.WalkwayTile.Id), $"{label}: sector corridor {tile}");
                        var isWalkway = floor == layer.WalkwayTile.Id;
                        Assert.That(dressed.Walkways.Contains(tile), Is.EqualTo(isWalkway && !dressed.Doors.Contains(tile)),
                            $"{label}: walkway entity at {tile} on {floor}");
                        walkwayTiles += isWalkway ? 1 : 0;
                        continue;
                    }

                    Assert.That(floor, Is.EqualTo(plain.Floors.GetValueOrDefault(tile)), $"{label}: {tile}, not a sector corridor, changed");
                    Assert.That(dressed.Walkways.Contains(tile), Is.False, $"{label}: walkway entity at {tile}, not a sector corridor");
                }
            });
        }

        // Most of a 3-wide corridor's length has a middle; a handful would mean the walkway is lost somewhere.
        Assert.That(walkwayTiles, Is.GreaterThan(50), "too few walkway tiles over the seeds");
    }

    /// <summary>
    ///     Dressed tiles carry the layer's stripes and none of the skirting's; each side tile beside the walkway on one
    ///         edge only has the line for that edge.
    /// </summary>
    [Test]
    public async Task StripesFaceTheWalkway()
    {
        var layer = Layer();
        var ownDecals = layer.LineDecals.Values
            .Concat(layer.CornerDecals.Values)
            .Concat(layer.EndDecals.Values)
            .Concat(layer.InnerCornerDecals.Values)
            .Select(id => id.Id)
            .ToHashSet();
        var lines = 0;

        foreach (var seed in Seeds)
        {
            var dressed = await Generate(_dressed, seed, layer);
            var label = $"seed {seed}";

            Assert.Multiple(() =>
            {
                foreach (var tile in dressed.Dressed)
                {
                    var decals = dressed.Decals.GetValueOrDefault(tile) ?? new List<string>();
                    Assert.That(decals, Is.SubsetOf(ownDecals), $"{label}: decal on dressed tile {tile} is not the layer's");

                    if (dressed.Floors[tile] != layer.SideTile.Id || dressed.Doors.Contains(tile))
                        continue;

                    var walkwayEdges = new List<Direction>();
                    foreach (var edge in new[] { Direction.North, Direction.East, Direction.South, Direction.West })
                    {
                        var neighbour = tile + edge.ToIntVec();
                        if (dressed.Dressed.Contains(neighbour) && dressed.Floors[neighbour] == layer.WalkwayTile.Id)
                            walkwayEdges.Add(edge);
                    }

                    if (walkwayEdges.Count != 1)
                        continue;

                    Assert.That(decals, Does.Contain(layer.LineDecals[walkwayEdges[0]].Id),
                        $"{label}: side tile {tile} with the walkway {walkwayEdges[0]} of it");
                    lines++;
                }
            });
        }

        Assert.That(lines, Is.GreaterThan(50), "too few side tiles beside the walkway over the seeds");
    }

    private KsCorridorDressingDunGen Layer()
    {
        return SProtoMan.Index(_dressed).Layers.OfType<KsCorridorDressingDunGen>().Single();
    }

    /// <summary>
    ///     Generates one dungeon on a new map and reads it back; fails the test if the server logged an error.
    /// </summary>
    private async Task<Snapshot> Generate(ProtoId<DungeonConfigPrototype> configId, int seed, KsCorridorDressingDunGen layer)
    {
        var config = SProtoMan.Index(configId);
        EntityUid mapUid = default;
        MapGridComponent? grid = null;
        Task<List<Dungeon>>? task = null;

        await Server.WaitPost(() =>
        {
            mapUid = Server.System<MapSystem>().CreateMap(out _, runMapInit: false);
            grid = Server.EntMan.EnsureComponent<MapGridComponent>(mapUid);
            task = Server.System<DungeonSystem>().GenerateDungeonAsync(config, mapUid, grid, Vector2i.Zero, seed);
        });

        for (var ticks = 0; ticks < MaxTicksPerDungeon && !task!.IsCompleted; ticks++)
        {
            await Pair.RunTicksSync(1);
        }

        Assert.That(task!.IsCompleted, Is.True, $"{configId} seed {seed}: generation did not finish in {MaxTicksPerDungeon} ticks");
        var dungeons = await task;
        Assert.That(Pair.ServerLogHandler.FailingLogs, Is.Empty, $"{configId} seed {seed}: error logged during generation");

        var snapshot = new Snapshot();
        await Server.WaitPost(() => Read(snapshot, mapUid, grid!, dungeons[^1], layer));
        await Server.WaitPost(() => Server.EntMan.DeleteEntity(mapUid));
        return snapshot;
    }

    private void Read(Snapshot snapshot, EntityUid mapUid, MapGridComponent grid, Dungeon dungeon, KsCorridorDressingDunGen layer)
    {
        var mapSystem = Server.System<MapSystem>();
        var decalSystem = Server.System<DecalSystem>();
        var tileDefinitions = Server.ResolveDependency<ITileDefinitionManager>();

        var tiles = mapSystem.GetAllTilesEnumerator(mapUid, grid);
        while (tiles.MoveNext(out var tileRef))
        {
            var tile = tileRef.Value.GridIndices;
            snapshot.Floors[tile] = tileDefinitions[tileRef.Value.Tile.TypeId].ID;

            var anchored = mapSystem.GetAnchoredEntitiesEnumerator(mapUid, grid, tile);
            while (anchored.MoveNext(out var uid))
            {
                if (Server.EntMan.HasComponent<DoorComponent>(uid))
                    snapshot.Doors.Add(tile);
            }
        }

        // The map is not initialised, so paused: the plain enumerator would skip all of it.
        var walkwayQuery = Server.EntMan.AllEntityQueryEnumerator<MetaDataComponent, TransformComponent>();
        while (walkwayQuery.MoveNext(out var meta, out var transform))
        {
            if (transform.ParentUid == mapUid && meta.EntityPrototype?.ID == layer.Walkway?.Id)
                snapshot.Walkways.Add(mapSystem.TileIndicesFor(mapUid, grid, transform.Coordinates));
        }

        foreach (var (_, decal) in decalSystem.GetDecalsIntersecting(mapUid, new Box2(-10000f, -10000f, 10000f, 10000f)))
        {
            var tile = (decal.Coordinates + new Vector2(0.5f, 0.5f)).Floored();
            snapshot.Decals.GetOrNew(tile).Add(decal.Id);
        }

        // Which corridors the layer is for, read from the dungeon independently of the layer's own filter.
        foreach (var tile in dungeon.CorridorTiles)
        {
            var isCoreCorridor = dungeon.KsCore!.CoreCorridorTiles.Contains(tile);
            var inSector = !isCoreCorridor && dungeon.KsSectors!.AreaAt(tile).Sector >= 0;
            (inSector ? snapshot.Dressed : snapshot.UndressedCorridors).Add(tile);
        }
    }
}
