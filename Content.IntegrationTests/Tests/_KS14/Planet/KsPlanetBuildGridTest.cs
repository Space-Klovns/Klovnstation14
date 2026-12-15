#nullable enable
using Content.IntegrationTests.Tests.Interaction;
using Content.Server._KS14.Planet;
using Content.Shared._KS14.Tiles;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.IntegrationTests.Tests._KS14.Planet;

/// <summary>
///     A hole broken in a grid standing on a planet is mended on that grid, as in space, though the click over it lands
///         on the planet's ground; ground nothing stands beside is left to the planet.
/// </summary>
[TestOf(typeof(KsBuildGridSystem))]
public sealed class KsPlanetBuildGridTest : InteractionTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: ksPlanet
  id: KsTestBuildGridPlanet
  size: 128,128
  baseTile: FloorSnow
  ensureConnectivity: false
";

    private const string Ground = "FloorSnow";

    private async Task MakePlanetAsync()
    {
        await Server.WaitPost(() => SEntMan.System<KsPlanetSystem>().MakePlanet(MapData.MapUid, "KsTestBuildGridPlanet", 1));

        // The player streams the ground in around them.
        await RunTicks(30);
    }

    /// <summary>
    ///     The planet's own tile at the target, under any grid standing there.
    /// </summary>
    private async Task AssertGround(string proto)
    {
        await Server.WaitAssertion(() =>
        {
            var coords = SEntMan.GetCoordinates(TargetCoords);
            var ground = MapSystem.GetTileRef(MapData.MapUid, SEntMan.GetComponent<MapGridComponent>(MapData.MapUid), coords);
            Assert.That(TileMan[ground.Tile.TypeId].ID, Is.EqualTo(proto), "the planet's ground is left as it was");
        });
    }

    [Test]
    public async Task HoleIsMendedOnTheGrid()
    {
        await MakePlanetAsync();

        // Broken through to the ground: the click (in map coordinates) now lands on the planet. Set by hand, as SetTile
        // checks for space where the ground now shows.
        await Server.WaitPost(() => MapSystem.SetTile(MapData.Grid, SEntMan.GetCoordinates(TargetCoords), Tile.Empty));
        await AssertTile(Ground);

        await InteractUsing(Rod);
        await AssertTile(Lattice);
        await AssertGround(Ground);

        await InteractUsing(FloorItem);
        await AssertTile(Plating);
        await AssertGround(Ground);
        AssertGridCount(2); // The station and the planet's own: no new grid.
    }

    [Test]
    public async Task OpenGroundIsLeftToThePlanet()
    {
        await MakePlanetAsync();

        // Well away from the grid: nothing of it beside the tile.
        TargetCoords = SEntMan.GetNetCoordinates(new EntityCoordinates(MapData.MapUid, MapData.GridCoords.Position + new System.Numerics.Vector2(4.5f, 0.5f)));
        await AssertTile(Ground);

        await InteractUsing(Rod);
        await AssertTile(Ground);
    }
}
