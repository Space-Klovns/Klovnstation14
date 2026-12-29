#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Tests._KS14.Fluidmos;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Atmos.Monitor.Components;
using Content.Server.Decals;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Atmos.EntitySystems;
using Content.Shared.Decals;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using GridEntity = Robust.Shared.GameObjects.Entity<Content.Shared.Atmos.Components.GridAtmosphereComponent, Content.Shared.Atmos.Components.GasTileOverlayComponent, Robust.Shared.Map.Components.MapGridComponent, Robust.Shared.GameObjects.TransformComponent>;

namespace Content.IntegrationTests.Tests._KS14.Atmos;

/// <summary>
///     That what a grid keeps by tile goes along with the tiles that split off it.
/// </summary>
/// <remarks>
///     Three sealed rooms hang together by one tile, on a grid that is turned and far from the middle of its map. Taking that
///         tile away leaves the largest on the old grid and makes two new ones, whose tiles get other indices.
/// </remarks>
[TestFixture]
[TestOf(typeof(AtmosphereSystem))]
public sealed class KsGridSplitTest : KsTileVaporTestBase
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsGridSplitTestMonitor
  components:
  - type: Transform
    anchored: true
  - type: ApcPowerReceiver
  - type: AtmosDevice
  - type: AtmosMonitor

- type: decal
  id: KsGridSplitTestDecal
  sprite:
    sprite: Decals/bricktile.rsi
    state: dark_box
";

    private readonly EntProtoId _monitorPrototype = "KsGridSplitTestMonitor";
    private readonly ProtoId<DecalPrototype> _decalPrototype = "KsGridSplitTestDecal";

    /// <summary>The tile that holds the three rooms together.</summary>
    private static readonly Vector2i Hub = Vector2i.Zero;

    // Walls included, both corners inclusive.
    private static readonly (Vector2i Min, Vector2i Max) KeptRoom = (new(-9, -3), new(-2, 4));
    private static readonly (Vector2i Min, Vector2i Max) EastRoom = (new(2, -2), new(7, 3));
    private static readonly (Vector2i Min, Vector2i Max) NorthRoom = (new(-3, 7), new(3, 11));

    private SharedTransformSystem Transforms => Pair.Server.System<SharedTransformSystem>();

    /// <param name="stage">
    ///     Where in its cycle the old grid is. Mostly it isn't at the start, and goes through other stages before it finds out
    ///         which tiles are gone.
    /// </param>
    [Test]
    public async Task SplitRoomsKeepTheirAir([Values(AtmosphereProcessingState.Revalidate, AtmosphereProcessingState.TileEqualize)] AtmosphereProcessingState stage)
    {
        var station = await CreateStation();
        await Pair.Server.WaitAssertion(() =>
        {
            // No two tiles alike, so one that got another's air shows.
            var expected = new Dictionary<Vector2i, (float Moles, float Temperature, float Vapor, float FloorTemperature)>();
            foreach (var indices in Inside(KeptRoom).Concat(Inside(EastRoom)).Concat(Inside(NorthRoom)))
            {
                var number = expected.Count;
                var air = Air(station, indices);
                air.SetMoles(Gas.Oxygen, 20f + number * 0.25f);
                air.SetMoles(Gas.WaterVapor, 1f);
                air.Temperature = 330f + number * 0.25f;
                Add(station, indices, Ethanol, 0.1f + number * 0.001f);

                var stationTile = station.Comp1.Tiles[indices];
#pragma warning disable RA0002
                stationTile.Temperature = 400f + number;
#pragma warning restore RA0002
                expected[indices] = (air.TotalMoles, air.Temperature, Moles(air, Ethanol), stationTile.Temperature);
            }

            var before = Contents(station);
#pragma warning disable RA0002
            station.Comp1.State = stage;
#pragma warning restore RA0002
            var pieces = Split(station);
            Assert.That(pieces, Has.Count.EqualTo(2), "precondition: the grid splits in three");

            foreach (var piece in pieces)
            {
                foreach (var (indices, oldIndices) in PieceTiles(station, piece))
                {
                    if (!expected.Remove(oldIndices, out var tile))
                        continue;

                    var air = Atmosphere.GetGridTileMixture(piece.Owner, indices);
                    Assert.That(air, Is.Not.Null, $"The tile that was at {oldIndices} has no air.");
                    Assert.That((air!.TotalMoles, air.Temperature, Moles(air, Ethanol), piece.Comp1.Tiles[indices].Temperature), Is.EqualTo(tile), $"The tile that was at {oldIndices} has other air.");
                    Assert.That(Atmosphere.GetGridTileMixture(station.Owner, oldIndices), Is.Null.Or.Property(nameof(GasMixture.TotalMoles)).Zero,
                        $"The old grid still holds the air of {oldIndices}, and vents it a second time.");
                }
            }

            Assert.That(expected.Keys, Is.EquivalentTo(Inside(KeptRoom)), "precondition: the two smaller rooms split off");

            var pieceContents = pieces.Select(Contents).ToList();
            AssertSame(pieceContents.Append(Contents(station)).Aggregate(Sum), before, "All three grids together, right after the split,");

            // Past the revalidation of every tile, and long enough for a leak to show.
            Cycle(station, 40);
            for (var i = 0; i < pieces.Count; i++)
            {
                Cycle(pieces[i], 40);
                AssertSame(Contents(pieces[i]), pieceContents[i], "A room that split off, after some atmos updates,");
            }

            AssertSame(pieces.Select(Contents).Append(Contents(station)).Aggregate(Sum), before, "All three grids together, after some atmos updates,");
        });
    }

    /// <summary>
    ///     An excited group shares its air out over all its tiles, gone or not, so one that kept those that left would lose the
    ///         rest of the room some of its gas.
    /// </summary>
    [Test]
    public async Task TilesThatLeftAreInNoExcitedGroup()
    {
        var station = await CreateStation();
        await Pair.Server.WaitAssertion(() =>
        {
            Air(station, Inside(EastRoom).First()).AdjustMoles(Gas.Oxygen, 200f);
            Atmosphere.InvalidateTile((station.Owner, station.Comp1), Inside(EastRoom).First());
            Cycle(station, 2);
            var atmosphereComponent = station.Comp1;
            var left = Within(EastRoom.Min, EastRoom.Max).ToHashSet();
            Assert.That(atmosphereComponent.ExcitedGroups.SelectMany(group => group.Tiles).Any(tile => left.Contains(tile.GridIndices)), "precondition: the room's air is moving");

            Split(station);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(atmosphereComponent.ExcitedGroups.SelectMany(group => group.Tiles).Where(tile => left.Contains(tile.GridIndices)), Is.Empty, "A tile that left is still in an excited group.");
                Assert.That(atmosphereComponent.ActiveTiles.Where(tile => left.Contains(tile.GridIndices)), Is.Empty, "A tile that left is still active.");
            }
        });
    }

    [Test]
    public async Task SplitRoomKeepsItsFire()
    {
        var station = await CreateStation();
        await Pair.Server.WaitAssertion(() =>
        {
            foreach (var indices in Inside(EastRoom))
            {
                Air(station, indices).SetMoles(Gas.Plasma, 10f);
            }

            var fire = Inside(EastRoom).Last();
            // Small enough to burn its own part of the tile, as a fire taking in the whole tile goes out in cold air
            Atmosphere.HotspotExpose((station.Owner, station.Comp1), fire, Atmospherics.PlasmaUpperTemperature, Atmospherics.CellVolume / 50f);
            Assert.That(Atmosphere.HasGasHotspot(station.Owner, fire), "precondition: the tile burns");

            var piece = Split(station).Single(piece => PieceTiles(station, piece).Any(tile => tile.Old == fire));
            var newFire = PieceTiles(station, piece).Single(tile => tile.Old == fire).New;
            var plasma = PlasmaMoles(piece);

            // The ones atmos goes through, rather than the tiles that say they burn.
            var fires = new List<(EntityUid Grid, Vector2i Tile)>();
            Atmosphere.GetGasFires(fires);
            Assert.That(fires.Where(entry => entry.Grid == station.Owner || entry.Grid == piece.Owner), Is.EqualTo(new[] { (piece.Owner, newFire) }));

            Cycle(station, 10);
            Cycle(piece, 10);
            // Only a fire burns plasma this cold, so any that burned shows it carried on.
            Assert.That(PlasmaMoles(piece), Is.LessThan(plasma - 0.1f), "The fire went out as the room split off.");
            Assert.That(Atmosphere.HasGasHotspot(station.Owner, fire), Is.False);
        });
    }

    [Test]
    public async Task SplitRoomsKeepTheirDecals()
    {
        var station = await CreateStation();
        await Pair.Server.WaitAssertion(() =>
        {
            var decalSystem = Pair.Server.System<DecalSystem>();
            var expected = new List<(EntityUid Grid, Vector2 Position, double Angle)>();
            var painted = new List<(Vector2i Tile, Vector2 Position, Angle Angle)>();
            foreach (var indices in Inside(KeptRoom).Concat(Inside(EastRoom)).Concat(Inside(NorthRoom)))
            {
                // On the tile, or scribbled somewhere on it. The position is that of the corner, with the middle still on the tile.
                var position = (Vector2)indices + (painted.Count % 2 == 0 ? Vector2.Zero : new Vector2(0.3f, -0.4f));
                var angle = Angle.FromDegrees(painted.Count);
                Assert.That(decalSystem.TryAddDecal(_decalPrototype, new EntityCoordinates(station.Owner, position), out _, rotation: angle));
                painted.Add((indices, position, angle));
            }

            var pieces = Split(station);
            foreach (var (tile, position, angle) in painted)
            {
                var gridUid = pieces.SingleOrDefault(piece => PieceTiles(station, piece).Any(entry => entry.Old == tile), station).Owner;
                expected.Add((gridUid, position, angle.Theta));
            }

            var found = new List<(EntityUid Grid, Vector2 Position, double Angle)>();
            foreach (var grid in pieces.Append(station))
            {
                foreach (var (_, decal) in decalSystem.GetDecalsIntersecting(grid.Owner, grid.Comp3.LocalAABB))
                {
                    // Where it would be on the old grid, which hasn't moved
                    var position = Transforms.WithEntityId(new EntityCoordinates(grid.Owner, decal.Coordinates), station.Owner).Position;
                    found.Add((grid.Owner, position, decal.Angle.Theta));
                }
            }

            Assert.That(found, Has.Count.EqualTo(expected.Count), "Decals were lost or doubled.");
            foreach (var (gridUid, position, angle) in expected)
            {
                Assert.That(found.Count(entry => entry.Grid == gridUid && entry.Angle == angle && (entry.Position - position).Length() < 0.01f), Is.EqualTo(1),
                    $"The decal at {position} isn't on its tile any more.");
            }
        });
    }

    /// <summary>
    ///     A device keeps the mixture of its tile. Had it kept the map's, an air alarm would report a vacuum in a room full of air.
    /// </summary>
    [Test]
    public async Task DevicesReadTheAirThatCameAlong()
    {
        var station = await CreateStation();
        await Pair.Server.WaitAssertion(() =>
        {
            var tile = Inside(EastRoom).First();
            var monitorUid = Pair.Server.EntMan.SpawnEntity(_monitorPrototype, Maps.GridTileToLocal(station.Owner, station.Comp3, tile));
            var monitorComponent = Pair.Server.EntMan.GetComponent<AtmosMonitorComponent>(monitorUid);
            var air = Air(station, tile);
            Assert.That(monitorComponent.TileGas, Is.SameAs(air), "precondition: the monitor reads its tile");

            Split(station);
            Assert.That(monitorComponent.TileGas, Is.SameAs(Atmosphere.GetTileMixture(monitorUid)));
            Assert.That(monitorComponent.TileGas!.TotalMoles, Is.GreaterThan(0f));
        });
    }

    /// <summary>
    ///     The three rooms, settled, that only move on when <see cref="KsTileVaporTestBase.Cycle"/> says so.
    /// </summary>
    private async Task<GridEntity> CreateStation()
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();
        GridEntity station = default;

        await server.WaitPost(() =>
        {
            var gridUid = testMap.Grid.Owner;
            Transforms.SetWorldPositionRotation(gridUid, new Vector2(341.3f, -207.8f), Angle.FromDegrees(37f));

            var arms = new List<Vector2i> { Hub, new(-1, 0), new(1, 0) };
            for (var y = 1; y < NorthRoom.Min.Y; y++)
            {
                arms.Add(new Vector2i(0, y));
            }

            var rooms = new[] { KeptRoom, EastRoom, NorthRoom };
            var tiles = arms.Concat(rooms.SelectMany(room => Within(room.Min, room.Max))).Select(indices => (indices, testMap.Tile.Tile)).ToList();
            Maps.SetTiles(testMap.Grid, tiles);

            foreach (var room in rooms)
            {
                foreach (var indices in Within(room.Min, room.Max).Except(Inside(room)))
                {
                    server.EntMan.SpawnEntity(WallPrototype, Maps.GridTileToLocal(gridUid, testMap.Grid.Comp, indices));
                }
            }

            server.EntMan.EnsureComponent<GridAtmosphereComponent>(gridUid);
            station = Resolve(gridUid);
            Atmosphere.SetAtmosphereSimulation((gridUid, station.Comp1), false);
            Cycle(station, 2);
            foreach (var indices in rooms.SelectMany(Inside))
            {
                var air = Air(station, indices);
                air.Clear();
                air.Temperature = Atmospherics.T20C;
                air.SetMoles(Gas.Oxygen, Atmospherics.OxygenMolesStandard);
                air.SetMoles(Gas.Nitrogen, Atmospherics.NitrogenMolesStandard);
            }

            Cycle(station, 40);
        });

        return station;
    }

    /// <returns>The grids that split off.</returns>
    private List<GridEntity> Split(GridEntity station)
    {
        Maps.SetTile(station.Owner, station.Comp3, Hub, Tile.Empty);

        var pieces = new List<GridEntity>();
        var query = Pair.Server.EntMan.AllEntityQueryEnumerator<GridAtmosphereComponent, TransformComponent>();
        while (query.MoveNext(out var gridUid, out var gridAtmosphereComponent, out var transformComponent))
        {
            if (gridUid == station.Owner || transformComponent.MapUid != station.Comp4.MapUid)
                continue;

            Atmosphere.SetAtmosphereSimulation((gridUid, gridAtmosphereComponent), false);
            pieces.Add(Resolve(gridUid));
        }

        return pieces;
    }

    /// <summary>
    ///     Every tile of <paramref name="piece"/>, with the indices of the same place on the old grid.
    /// </summary>
    private IEnumerable<(Vector2i New, Vector2i Old)> PieceTiles(GridEntity station, GridEntity piece)
    {
        foreach (var tileRef in Maps.GetAllTiles(piece.Owner, piece.Comp3))
        {
            var coordinates = Transforms.ToMapCoordinates(Maps.GridTileToLocal(piece.Owner, piece.Comp3, tileRef.GridIndices));
            yield return (tileRef.GridIndices, Maps.CoordinatesToTile(station.Owner, station.Comp3, coordinates));
        }
    }

    private static IEnumerable<Vector2i> Inside((Vector2i Min, Vector2i Max) room)
    {
        return Within(room.Min + Vector2i.One, room.Max - Vector2i.One);
    }

    private static IEnumerable<Vector2i> Within(Vector2i min, Vector2i max)
    {
        for (var x = min.X; x <= max.X; x++)
        {
            for (var y = min.Y; y <= max.Y; y++)
            {
                yield return new Vector2i(x, y);
            }
        }
    }

    private (double Moles, double Vapor, double Energy) Contents(GridEntity grid)
    {
        var moles = grid.Comp1.Tiles.Values.Where(tile => tile.Air is { Immutable: false }).Sum(tile => (double)tile.Air!.TotalMoles);
        return (moles, Total(grid, Ethanol), Energy(grid));
    }

    private static (double, double, double) Sum((double Moles, double Vapor, double Energy) first, (double Moles, double Vapor, double Energy) second)
    {
        return (first.Moles + second.Moles, first.Vapor + second.Vapor, first.Energy + second.Energy);
    }

    private static void AssertSame((double Moles, double Vapor, double Energy) actual, (double Moles, double Vapor, double Energy) expected, string what)
    {
        Assert.Multiple(() =>
        {
            Assert.That(actual.Moles, Is.EqualTo(expected.Moles).Within(0.1).Percent, $"{what} lost or gained gas.");
            Assert.That(actual.Vapor, Is.EqualTo(expected.Vapor).Within(0.1).Percent, $"{what} lost or gained vapor.");
            Assert.That(actual.Energy, Is.EqualTo(expected.Energy).Within(0.1).Percent, $"{what} lost or gained heat.");
        });
    }

    private static double PlasmaMoles(GridEntity grid)
    {
        return grid.Comp1.Tiles.Values.Sum(tile => (double)(tile.Air?.GetMoles(Gas.Plasma) ?? 0f));
    }
}
