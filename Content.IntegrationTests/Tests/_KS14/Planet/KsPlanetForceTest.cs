#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Planet;
using Content.Server.GameTicking;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Planet;
using Content.Shared.Maps;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Planet;

/// <summary>
///     <c>klovn.planet.force</c>: any game map, even a whole map file, put on a planet, as dev starts do.
/// </summary>
[TestFixture]
[TestOf(typeof(KsPlanetSystem))]
public sealed class KsPlanetForceTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestForcedRock
  components:
  - type: Transform
    anchored: true

- type: ksPlanet
  id: KsTestForcedPlanet
  size: 256,256
  baseTile: FloorSnow
  stationClearance: 4
  ensureConnectivity: false
  entities:
  - barrier: true
    entities:
    - KsTestForcedRock
    threshold: -2
    noise:
      seed: 0
      noiseType: OpenSimplex2
      frequency: 0.01
";

    private const string DevMap = "Dev";
    private static readonly ProtoId<KsPlanetPrototype> ForcedPlanet = "KsTestForcedPlanet";

    private async Task<MapId> LoadDevAsync()
    {
        var server = Pair.Server;
        var mapId = MapId.Nullspace;

        await server.WaitPost(() =>
        {
            server.System<GameTicker>().LoadGameMap(server.ProtoMan.Index<GameMapPrototype>(DevMap), out mapId);
            server.System<SharedMapSystem>().InitializeMap(mapId);
        });

        return mapId;
    }

    [Test]
    public async Task ForcedPlanetGoesUnderAWholeMap()
    {
        var server = Pair.Server;
        await OverrideCVar(Side.Server, KsCCVars.PlanetForce, "KsTestForcedPlanet");
        var mapId = await LoadDevAsync();

        await server.WaitAssertion(() =>
        {
            var map = server.System<SharedMapSystem>();
            var transform = server.System<SharedTransformSystem>();
            var mapUid = map.GetMap(mapId);
            Assert.That(server.EntMan.HasComponent<KsPlanetComponent>(mapUid), "the Dev map became a planet");

            var station = map.GetAllGrids(mapId)
                .Where(g => g.Owner != mapUid)
                .MaxBy(g => g.Comp.LocalAABB.Size.LengthSquared());
            var bounds = transform.GetWorldMatrix(station.Owner).TransformBox(station.Comp.LocalAABB);
            Assert.That(bounds.Center.Length(), Is.LessThan(1f), "the station is centred on the origin");
            Assert.That(transform.GetWorldRotation(station.Owner).Theta, Is.EqualTo(0d).Within(1e-6), "and keeps its saved rotation");

            var planetGrid = server.EntMan.GetComponent<MapGridComponent>(mapUid);
            var clearance = server.ProtoMan.Index(ForcedPlanet).StationClearance;

            bool HasRock(Vector2i tile)
            {
                var anchored = map.GetAnchoredEntitiesEnumerator(mapUid, planetGrid, tile);

                while (anchored.MoveNext(out var uid))
                {
                    if (server.EntMan.GetComponent<MetaDataComponent>(uid.Value).EntityPrototype?.ID == "KsTestForcedRock")
                        return true;
                }

                return false;
            }

            var left = (int) MathF.Floor(bounds.Left);
            var bottom = (int) MathF.Floor(bounds.Bottom);
            var right = (int) MathF.Ceiling(bounds.Right);
            var top = (int) MathF.Ceiling(bounds.Top);

            // Just inside the clearance, level with the station's middle: clear. Well past it: the planet's rock.
            Assert.That(HasRock(new Vector2i(left - clearance, 0)), Is.False, "clear beside the station");
            Assert.That(HasRock(new Vector2i(right + clearance - 1, 0)), Is.False, "clear on its other side");
            Assert.That(HasRock(new Vector2i(0, bottom - clearance)), Is.False, "clear below it");
            Assert.That(HasRock(new Vector2i(0, top + clearance - 1)), Is.False, "clear above it");
            Assert.That(HasRock(new Vector2i(left - clearance - 3, 0)), "rock past the clearance");
        });
    }

    [Test]
    public async Task NothingForcedLeavesTheMapAlone()
    {
        var server = Pair.Server;
        await OverrideCVar(Side.Server, KsCCVars.PlanetForce, string.Empty);
        var mapId = await LoadDevAsync();

        await server.WaitAssertion(() =>
        {
            var map = server.System<SharedMapSystem>();
            var mapUid = map.GetMap(mapId);
            Assert.That(server.EntMan.HasComponent<KsPlanetComponent>(mapUid), Is.False);

            // Off a planet the map is still thrown in at a random angle, as it always was.
            var station = map.GetAllGrids(mapId).MaxBy(g => g.Comp.LocalAABB.Size.LengthSquared());
            Assert.That(server.System<SharedTransformSystem>().GetWorldRotation(station.Owner).Theta, Is.Not.EqualTo(0d).Within(1e-6));
        });
    }

    /// <summary>
    ///     A shuttle sent near a station lands at a random angle in space, but keeps its saved rotation on a planet.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task ShuttleLandingKeepsItsRotationOnAPlanet(bool planet)
    {
        var server = Pair.Server;
        var map = server.System<SharedMapSystem>();
        var transform = server.System<SharedTransformSystem>();
        EntityUid shuttle = default;

        await server.WaitPost(() =>
        {
            var targetMap = map.CreateMap(out var targetMapId);
            var station = map.CreateGridEntity(targetMapId);
            map.SetTile(station, Vector2i.Zero, new Tile(1));

            if (planet)
            {
                var planets = server.System<KsPlanetSystem>();
                planets.MakePlanet(targetMap, "KsTestForcedPlanet", seed: 2);
                planets.GetTerrain(targetMap);
            }

            map.CreateMap(out var shuttleMapId);
            var shuttleGrid = map.CreateGridEntity(shuttleMapId);
            map.SetTile(shuttleGrid, Vector2i.Zero, new Tile(1));
            shuttle = shuttleGrid.Owner;

            Assert.That(server.System<Content.Server.Shuttles.Systems.ShuttleSystem>().TryFTLProximity(shuttle, station.Owner));
        });

        await server.WaitAssertion(() =>
        {
            var rotation = transform.GetWorldRotation(shuttle).Theta;

            if (planet)
                Assert.That(rotation, Is.EqualTo(0d).Within(1e-6), "on a planet it keeps its saved rotation");
            else
                Assert.That(rotation, Is.Not.EqualTo(0d).Within(1e-6), "in space it still lands at a random angle");
        });
    }
}
