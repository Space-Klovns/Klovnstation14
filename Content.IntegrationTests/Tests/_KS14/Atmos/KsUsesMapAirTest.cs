using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Atmos;
using Content.Server.Atmos.EntitySystems;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Maps;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Atmos;

/// <summary>
///     A grid marked as using its map's air (<see cref="KsUsesMapAirComponent"/>) is never given an atmosphere of its
///         own by automatic atmos, however large it grows, and what stands on it breathes the map's air. An unmarked
///         grid as large gets its atmosphere as before.
/// </summary>
[TestFixture]
[TestOf(typeof(AutomaticAtmosSystem))]
public sealed class KsUsesMapAirTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private static readonly ProtoId<ContentTileDefinition> Floor = "FloorSteel";

    private readonly EntProtoId _breather = "KsUsesMapAirTestBreather";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsUsesMapAirTestBreather
";

    /// <summary>
    ///     Well past the size automatic atmos gives a grid an atmosphere at.
    /// </summary>
    private const int Side = 6;

    [Test]
    public async Task AGridUsingItsMapsAirNeverGetsAnAtmosphere([Values] bool usesMapAir)
    {
        var testMap = await Pair.CreateTestMap();
        var atmosphereSystem = Server.System<AtmosphereSystem>();
        var mapSystem = Server.System<SharedMapSystem>();
        Entity<MapGridComponent> grid = default;

        await Server.WaitPost(() =>
        {
            var moles = new float[Atmospherics.AdjustedNumberOfGases];
            moles[(int) Gas.Oxygen] = Atmospherics.OxygenMolesStandard;
            moles[(int) Gas.Nitrogen] = Atmospherics.NitrogenMolesStandard;
            atmosphereSystem.SetMapAtmosphere(testMap.MapUid, space: false, new GasMixture(moles, Atmospherics.T20C));

            grid = mapSystem.CreateGridEntity(testMap.MapUid);
            if (usesMapAir)
                SEntMan.AddComponent<KsUsesMapAirComponent>(grid.Owner);

            SetFloor(grid, Side);
        });

        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            if (!usesMapAir)
            {
                Assert.That(SEntMan.HasComponent<GridAtmosphereComponent>(grid.Owner), Is.True,
                    "the control: a grid this large gets an atmosphere of its own");
                return;
            }

            Assert.That(SEntMan.HasComponent<GridAtmosphereComponent>(grid.Owner), Is.False,
                "a grid using its map's air should get no atmosphere of its own");
        });

        if (!usesMapAir)
            return;

        // It grows: its mass changes again.
        await Server.WaitPost(() => SetFloor(grid, Side + 2));
        await Pair.RunTicksSync(5);

        EntityUid breatherUid = default;
        await Server.WaitPost(() =>
        {
            breatherUid = SEntMan.SpawnAtPosition(_breather, mapSystem.GridTileToLocal(grid.Owner, grid.Comp, new Vector2i(1, 1)));
        });

        await Pair.RunTicksSync(2);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<GridAtmosphereComponent>(grid.Owner), Is.False,
                "nor after it grows");

            // What a respirator inhales from.
            var air = atmosphereSystem.GetContainingMixture(breatherUid, excite: true);
            Assert.That(air, Is.Not.Null, "something on the grid should have air around it");
            Assert.That(atmosphereSystem.IsMixtureProbablySafe(air), Is.True, "and breathe the map's air");
            Assert.That(air!.GetMoles(Gas.Oxygen), Is.EqualTo(Atmospherics.OxygenMolesStandard).Within(0.01f),
                "the map's air, not a mixture of the grid's own");
        });
    }

    private void SetFloor(Entity<MapGridComponent> grid, int side)
    {
        var mapSystem = Server.System<SharedMapSystem>();
        var floor = new Tile(SProtoMan.Index(Floor).TileId);
        for (var x = 0; x < side; x++)
        {
            for (var y = 0; y < side; y++)
            {
                mapSystem.SetTile(grid.Owner, grid.Comp, new Vector2i(x, y), floor);
            }
        }
    }
}
