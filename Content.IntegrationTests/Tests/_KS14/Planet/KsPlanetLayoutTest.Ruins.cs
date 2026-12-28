using Content.Server._KS14.Planet;
using Content.Shared._KS14.Planet;
using Robust.Shared.Maths;
using System.Collections.Generic;
using System.Linq;

namespace Content.IntegrationTests.Tests._KS14.Planet;

public sealed partial class KsPlanetLayoutTest
{
    [TestPrototypes]
    private const string RuinPrototypes = @"
- type: ksPlanetRuin
  id: KsTestPlanetRuinNear
  footprint: 20,12
  dungeon: Experiment
  minStationDistance: 40
  maxStationDistance: 300

- type: ksPlanetRuin
  id: KsTestPlanetRuinFar
  footprint: 9,31
  dungeon: Experiment
  minStationDistance: 350

- type: ksPlanet
  id: KsTestPlanetRuins
  size: 1024,1024
  baseTile: FloorSnow
  stationClearance: 6
  ruins:
    KsTestPlanetRuinNear: 1
    KsTestPlanetRuinFar: 2
  minRuins: 3
  maxRuins: 4
  entities:
  - barrier: true
    entities: [ WallRockSnow ]
    noise:
      seed: 3
      frequency: 0.03
";

    private const string RuinPlanet = "KsTestPlanetRuins";

    /// <summary>
    ///     Ruins come out the same for a seed, no two in one cell of the planet, as far from the station as each wants to
    ///         be, and with the ground under them clear.
    /// </summary>
    [Test]
    public async Task RuinsArePlaced()
    {
        await Pair.Server.WaitAssertion(() =>
        {
            var proto = Pair.Server.ProtoMan.Index<KsPlanetPrototype>(RuinPlanet);
            var seen = new HashSet<string>();

            for (var seed = 0; seed < 4; seed++)
            {
                var layout = Lay(RuinPlanet, seed);
                var ruins = layout.Ruins;
                Assert.That(ruins, Is.EqualTo(Lay(RuinPlanet, seed).Ruins), "the same seed gave other ruins");
                Assert.That(ruins, Is.Not.Empty);
                Assert.That(ruins, Has.Count.LessThanOrEqualTo(proto.MaxRuins));

                foreach (var ruin in ruins)
                {
                    seen.Add(ruin.Ruin);
                    var ruinProto = Pair.Server.ProtoMan.Index(ruin.Ruin);
                    var dx = System.Math.Max(0, System.Math.Max(Station.Left - ruin.Centre.X, ruin.Centre.X - (Station.Right - 1)));
                    var dy = System.Math.Max(0, System.Math.Max(Station.Bottom - ruin.Centre.Y, ruin.Centre.Y - (Station.Top - 1)));
                    var distance = System.MathF.Sqrt(dx * dx + dy * dy);

                    Assert.That(ruin.Bounds.Size, Is.EqualTo(ruinProto.Footprint));
                    Assert.That(distance, Is.InRange(ruinProto.MinStationDistance, (float) ruinProto.MaxStationDistance));
                    Assert.That(ruins.Count(other => other.Bounds.Intersects(ruin.Bounds)), Is.EqualTo(1), "ruins overlap");

                    for (var x = ruin.Bounds.Left; x < ruin.Bounds.Right; x++)
                    {
                        for (var y = ruin.Bounds.Bottom; y < ruin.Bounds.Top; y++)
                        {
                            var entity = layout.Entities[(y - layout.Origin.Y) * layout.Width + x - layout.Origin.X];
                            Assert.That(entity, Is.Zero, $"something stands in a ruin at {x}, {y}");
                        }
                    }
                }
            }

            Assert.That(seen, Has.Count.EqualTo(2), "one of the two kinds of ruin was never picked");
        });
    }
}
