#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared._KS14.Lava;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Lava;

/// <summary>
///     Whether lava has lava all round it goes by what lies there now, one or several to a tile.
/// </summary>
[TestOf(typeof(KsLavaSystem))]
public sealed class KsLavaSurroundedTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private readonly EntProtoId _lava = "KsLavaSurroundedTestLava";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsLavaSurroundedTestLava
  components:
  - type: Transform
    anchored: true
  - type: KsLava
    damage:
      types:
        Heat: 1
";

    [Test]
    public async Task TestLosingOneOfTwoOnATileLeavesItLava()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var lavaSystem = SEntMan.System<KsLavaSystem>();
            EntityUid centreUid = default, sideUid = default;

            for (var x = 0; x < 3; x++)
            {
                for (var y = 0; y < 3; y++)
                {
                    mapSystem.SetTile(map.Grid, new Vector2i(x, y), map.Tile.Tile);
                    var uid = SEntMan.SpawnEntity(_lava, new EntityCoordinates(map.Grid, x + 0.5f, y + 0.5f));
                    if (x == 1 && y == 1)
                        centreUid = uid;
                    else if (x == 2 && y == 1)
                        sideUid = uid;
                }
            }

            var secondUid = SEntMan.SpawnEntity(_lava, new EntityCoordinates(map.Grid, 2.5f, 1.5f));
            var centre = new Entity<KsLavaComponent>(centreUid, SEntMan.GetComponent<KsLavaComponent>(centreUid));
            Assert.That(lavaSystem.IsSurrounded(centre), "precondition: lava on every side");

            SEntMan.DeleteEntity(sideUid);
            Assert.That(lavaSystem.IsSurrounded(centre), "the other lava on that tile is still there");

            SEntMan.DeleteEntity(secondUid);
            Assert.That(lavaSystem.IsSurrounded(centre), Is.False, "with neither, that side is open");
        });
    }
}
