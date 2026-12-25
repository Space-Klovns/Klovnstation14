#nullable enable
using Content.Shared._KS14.Planet;
using System.Linq;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Planet;

public sealed partial class KsPlanetLayoutTest
{
    [TestPrototypes]
    public const string LiquidPrototypes = @"
# Ice everywhere, cleared back from the river, and trees wherever it was cleared.
- type: ksPlanet
  parent: KsTestIcePlanet
  id: KsTestIceRiverTreePlanet
  tiles:
  - tile: FloorIce
    threshold: -2
    noise:
      seed: 0
      noiseType: OpenSimplex2
      frequency: 0.05
  rivers:
  - coreEntity: KsTestPlanetRiver
    coreThreshold: 0.85
    clearTiles:
    - FloorIce
    clearRadius: 6
    noise:
      seed: 3
      noiseType: OpenSimplex2
      frequency: 0.03
      fractalType: Ridged
      octaves: 1
  entities:
  - entities:
    - KsTestPlanetTree
    allowedTiles:
    - FloorSnow
    threshold: -1
    minBarrierDistance: 3
    noise:
      seed: 1
      noiseType: OpenSimplex2
      frequency: 0.05
";

    private readonly ProtoId<KsPlanetPrototype> _iceRiverTreePlanet = "KsTestIceRiverTreePlanet";

    /// <summary>
    ///     A river that ran over ice, since cleared from under it, still keeps flora away.
    /// </summary>
    [Test]
    public async Task FloraKeepsAwayFromARiverOverClearedIce()
    {
        await Pair.Server.WaitAssertion(() =>
        {
            var minDistance = Pair.Server.ProtoMan.Index(_iceRiverTreePlanet).Entities.Single().MinBarrierDistance;
            var layout = Lay(_iceRiverTreePlanet, 2);
            var trees = 0;

            for (var index = 0; index < layout.Entities.Length; index++)
            {
                if (!HasEntity(layout, index, "KsTestPlanetTree"))
                    continue;

                trees++;
                var tile = TileOf(layout, index);

                for (var dy = -minDistance + 1; dy < minDistance; dy++)
                {
                    for (var dx = -minDistance + 1; dx < minDistance; dx++)
                    {
                        if (Math.Abs(dx) + Math.Abs(dy) >= minDistance)
                            continue;

                        layout.TryGetIndex(layout.WrapTile(tile + new Vector2i(dx, dy)), out var near);
                        Assert.That(HasEntity(layout, near, "KsTestPlanetRiver"), Is.False, $"tree at {tile} within {minDistance} of the river");
                    }
                }
            }

            Assert.That(trees, Is.GreaterThan(0), "trees grow where the ice was cleared");
        });
    }
}
