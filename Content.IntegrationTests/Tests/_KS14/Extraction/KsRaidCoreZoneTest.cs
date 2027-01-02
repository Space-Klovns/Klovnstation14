#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Extraction.Generation;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The deepest zone is the core's own square: the tiles just outside it are the room's they belong to, on every side.
/// </summary>
[TestOf(typeof(KsRaidTileSystem))]
public sealed class KsRaidCoreZoneTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private const int Size = 9;
    private const int CoreZone = 2;

    [Test]
    public async Task TestTilesPastEverySideOfTheCoreAreNotItsZone()
    {
        var map = await Pair.CreateTestMap();
        var core = new Box2i(3, 3, 6, 6);
        await Server.WaitAssertion(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var raidMapComponent = SEntMan.AddComponent<KsRaidMapComponent>(map.MapUid);
            var room = new KsRaidRoom { Bounds = new Box2i(0, 0, Size, Size), Zone = 0, Role = KsRaidRoomRole.Outer };
            for (var x = 0; x < Size; x++)
            {
                for (var y = 0; y < Size; y++)
                {
                    var tile = new Vector2i(x, y);
                    mapSystem.SetTile(map.Grid, tile, map.Tile.Tile);
                    if (!core.ContainsTile(tile))
                        room.Tiles.Add(tile);
                }
            }

            raidMapComponent.Rooms.Add(room);
#pragma warning disable RA0002 // Access: what the layout would have set
            raidMapComponent.CoreBounds = core;
            raidMapComponent.DeepestZone = CoreZone;
#pragma warning restore RA0002

            var zoneOfTile = SEntMan.System<KsRaidTileSystem>().GetZoneOfTiles(raidMapComponent, map.Grid);
            using (Assert.EnterMultipleScope())
            {
                foreach (var (tile, zone) in zoneOfTile)
                    Assert.That(zone, Is.EqualTo(core.ContainsTile(tile) ? CoreZone : 0), $"the zone of {tile}");
            }
        });
    }
}
