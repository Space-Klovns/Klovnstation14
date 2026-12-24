using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Flood.Hive;
using Content.Shared.Maps;
using Content.Server.Station.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

[TestFixture]
[TestOf(typeof(KsFloodAlertSystem))]
public sealed class KsFloodAlertTest : GameTest
{
    // Dirty: the hive is in nullspace, and only recycling the pair clears it for the next test.
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private static readonly EntProtoId Carpet = "KsFloodCarpet";

    private const string StationMapId = "KsFloodAlertTestStationMap";

    [TestPrototypes]
    private const string Prototypes = $@"
- type: entity
  parent: [ BaseStation, BaseStationAlertLevels ]
  id: KsFloodAlertTestStation
  categories: [ HideSpawnMenu ]

- type: gameMap
  id: {StationMapId}
  minPlayers: 0
  mapName: {StationMapId}
  mapPath: /Maps/Test/empty.yml
  stations:
    Station:
      mapNameTemplate: {StationMapId}
      stationProto: KsFloodAlertTestStation
      components: []
";

    [Test]
    public async Task StationWithAnyCarpetIsToldTheHiveWideStage()
    {
        var stationMap = await Pair.CreateTestMap();
        var wildMap = await Pair.CreateTestMap();
        EntityUid stationUid = default;
        await Server.WaitPost(() =>
        {
            var stationConfig = SProtoMan.Index<GameMapPrototype>(StationMapId).Stations["Station"];
            stationUid = SEntMan.System<StationSystem>()
                .InitializeNewStation(stationConfig, [stationMap.Grid.Owner], "Test Station");

            // One stage, out of reach of the station's own carpet.
            const int needed = 3;
#pragma warning disable RA0002 // The hive has a fixed prototype.
            SEntMan.System<KsFloodHiveSystem>().EnsureHive().Comp.Stages =
            [
                new KsFloodStage
                {
                    Carpet = needed,
                    InfectedHosts = 100,
                    Announcement = "ks-flood-alert-1",
                    AnnouncementColor = Color.Orange,
                },
            ];
#pragma warning restore RA0002

            SSpawnAtPosition(Carpet, stationMap.GridCoords);

            // The carpet that reaches the first stage grows away from any station.
            var mapSystem = SEntMan.System<SharedMapSystem>();
            for (var i = 0; i < needed; i++)
            {
                var tile = new Vector2i(i, 0);
                mapSystem.SetTile(wildMap.Grid, tile, wildMap.Tile.Tile);
                SSpawnAtPosition(Carpet, mapSystem.GridTileToLocal(wildMap.Grid, wildMap.Grid.Comp, tile));
            }
        });

        await Pair.RunTicksSync(Server.Timing.TickRate * 2);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.TryGetComponent<KsFloodStationAlertComponent>(stationUid, out var alert), Is.True,
                "A station with any carpet should get the hive's alert.");
            Assert.That(alert!.AnnouncedStage, Is.EqualTo(1));
        });
    }
}
