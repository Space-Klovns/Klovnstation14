#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Planet;
using Content.Server._KS14.Planet.Generation;
using Content.Shared._KS14.Planet;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Manager;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Planet;

/// <summary>
///     The planet layout on its own: what goes where, without any map.
/// </summary>
[TestFixture]
[TestOf(typeof(KsPlanetRegionGenerator))]
public sealed partial class KsPlanetLayoutTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false };

    [TestPrototypes]
    public const string Prototypes = @"
- type: entity
  id: KsTestPlanetRock

- type: entity
  id: KsTestPlanetTree

- type: entity
  id: KsTestPlanetRiver

- type: entity
  id: KsTestPlanetMob

- type: biomeMarkerLayer
  id: KsTestPlanetMobs
  prototype: KsTestPlanetMob
  radius: 8
  size: 64
  minGroupSize: 1
  maxGroupSize: 3

- type: ksPlanet
  id: KsTestPlanet
  size: 128,128
  baseTile: FloorSnow
  stationClearance: 6
  mobStationClearance: 12
  minRegionSize: 8
  barrierTiles:
  - FloorIce
  rivers:
  - coreEntity: KsTestPlanetRiver
    bankTile: FloorIce
    coreThreshold: 0.85
    bankThreshold: 0.8
    noise:
      seed: 3
      noiseType: OpenSimplex2
      frequency: 0.03
      fractalType: Ridged
      octaves: 1
    crossingThreshold: 0.6
    crossingNoise:
      seed: 4
      noiseType: OpenSimplex2
      frequency: 0.08
      fractalType: None
  entities:
  - barrier: true
    entities:
    - KsTestPlanetRock
    allowedTiles:
    - FloorSnow
    threshold: -0.3
    noise:
      seed: 0
      noiseType: Cellular
      frequency: 0.08
      fractalType: FBm
      octaves: 3
      cellularDistanceFunction: Euclidean
      cellularReturnType: Distance2
  - entities:
    - KsTestPlanetTree
    allowedTiles:
    - FloorSnow
    threshold: -1
    density: 0.3
    minBarrierDistance: 3
    noise:
      seed: 1
      noiseType: OpenSimplex2
      frequency: 0.05
  markers:
  - layer: KsTestPlanetMobs
    minBarrierDistance: 2

- type: ksPlanet
  parent: KsTestPlanet
  id: KsTestPlanetUnconnected
  ensureConnectivity: false

- type: ksPlanet
  parent: KsTestPlanet
  id: KsTestPlanetFlat
  wrap: false

- type: ksPlanet
  parent: KsTestPlanet
  id: KsTestPlanetWide
  size: 256,256

- type: ksPlanet
  parent: KsTestPlanetWide
  id: KsTestPlanetWideUnconnected
  ensureConnectivity: false

# Ice lakes everywhere the noise dips, crossed by rivers that keep ice away from them.
- type: ksPlanet
  id: KsTestIcePlanet
  size: 128,128
  baseTile: FloorSnow
  tiles:
  - tile: FloorIce
    threshold: 0
    noise:
      seed: 0
      noiseType: OpenSimplex2
      frequency: 0.05
  rivers:
  - coreEntity: KsTestPlanetRiver
    coreThreshold: 0.85
    clearTiles:
    - FloorIce
    clearRadius: 3
    noise:
      seed: 3
      noiseType: OpenSimplex2
      frequency: 0.03
      fractalType: Ridged
      octaves: 1

- type: ksPlanet
  parent: KsTestIcePlanet
  id: KsTestIcePlanetUncleared
  rivers:
  - coreEntity: KsTestPlanetRiver
    coreThreshold: 0.85
    noise:
      seed: 3
      noiseType: OpenSimplex2
      frequency: 0.03
      fractalType: Ridged
      octaves: 1
";

    private static readonly Box2i Station = new(-5, -5, 5, 5);

    private const string TestPlanet = "KsTestPlanet";
    private const string WidePlanet = "KsTestPlanetWide";

    private KsPlanetLayout Lay(ProtoId<KsPlanetPrototype> proto, int seed)
    {
        var server = Pair.Server;
        var generator = new KsPlanetRegionGenerator(
            server.ProtoMan.Index(proto),
            seed,
            new[] { Station },
            server.ProtoMan,
            server.ResolveDependency<ITileDefinitionManager>(),
            server.ResolveDependency<ISerializationManager>());

        return generator.GenerateAll();
    }

    private static Vector2i TileOf(KsPlanetLayout layout, int index)
    {
        return new Vector2i(index % layout.Width, index / layout.Width) + layout.Origin;
    }

    private static bool HasEntity(KsPlanetLayout layout, int index, string proto)
    {
        return layout.EntityPalette[layout.Entities[index]] is { } id && id.Id == proto;
    }

    private static bool Blocks(KsPlanetLayout layout, int index)
    {
        return HasEntity(layout, index, "KsTestPlanetRock") || HasEntity(layout, index, "KsTestPlanetRiver");
    }

    private static IEnumerable<int> Neighbours(KsPlanetLayout layout, int index)
    {
        var x = index % layout.Width;
        var y = index / layout.Width;
        yield return y * layout.Width + KsPlanetWrap.Mod(x + 1, layout.Width);
        yield return y * layout.Width + KsPlanetWrap.Mod(x - 1, layout.Width);
        yield return KsPlanetWrap.Mod(y + 1, layout.Height) * layout.Width + x;
        yield return KsPlanetWrap.Mod(y - 1, layout.Height) * layout.Width + x;
    }

    /// <summary>
    ///     Walkable regions of at least <paramref name="minSize"/> tiles that can't be walked to from the station.
    /// </summary>
    private static int CutOffRegions(KsPlanetLayout layout, int minSize)
    {
        var count = layout.Width * layout.Height;
        var region = new int[count];
        var next = 0;
        var stationRegion = -1;

        layout.TryGetIndex(Station.BottomLeft, out var stationIndex);
        var cutOff = 0;

        for (var start = 0; start < count; start++)
        {
            if (region[start] != 0 || Blocks(layout, start))
                continue;

            var id = ++next;
            var frontier = new List<int> { start };
            region[start] = id;

            for (var i = 0; i < frontier.Count; i++)
            {
                foreach (var neighbour in Neighbours(layout, frontier[i]))
                {
                    if (region[neighbour] != 0 || Blocks(layout, neighbour))
                        continue;

                    region[neighbour] = id;
                    frontier.Add(neighbour);
                }
            }

            if (frontier.Contains(stationIndex))
                stationRegion = id;
            else if (frontier.Count >= minSize)
                cutOff++;
        }

        Assert.That(stationRegion, Is.Not.EqualTo(-1), "the station stands on open ground");
        return cutOff;
    }

    [Test]
    public async Task LayoutIsDeterministic()
    {
        await Pair.Server.WaitAssertion(() =>
        {
            var first = Lay("KsTestPlanet", 1234);
            var again = Lay("KsTestPlanet", 1234);
            var other = Lay("KsTestPlanet", 4321);

            Assert.That(again.Tiles, Is.EqualTo(first.Tiles));
            Assert.That(again.Entities, Is.EqualTo(first.Entities));
            Assert.That(other.Entities, Is.Not.EqualTo(first.Entities), "a different seed gives a different planet");
        });
    }

    [Test]
    public async Task StationIsKeptClear()
    {
        await Pair.Server.WaitAssertion(() =>
        {
            var proto = Pair.Server.ProtoMan.Index<KsPlanetPrototype>(TestPlanet);

            for (var seed = 1; seed <= 5; seed++)
            {
                var layout = Lay("KsTestPlanet", seed);
                var clear = Station.Enlarged(proto.StationClearance);

                for (var y = clear.Bottom; y < clear.Top; y++)
                {
                    for (var x = clear.Left; x < clear.Right; x++)
                    {
                        Assert.That(layout.TryGetIndex(new Vector2i(x, y), out var index));
                        Assert.That(layout.Entities[index], Is.Zero, $"nothing at {x},{y} by the station (seed {seed})");
                    }
                }

                var mobs = layout.Placements.Values.SelectMany(p => p).ToList();
                Assert.That(mobs, Is.Not.Empty, "the test planet places mobs");

                foreach (var mob in mobs)
                {
                    var dx = Math.Max(Math.Max(Station.Left - mob.Tile.X, mob.Tile.X - (Station.Right - 1)), 0);
                    var dy = Math.Max(Math.Max(Station.Bottom - mob.Tile.Y, mob.Tile.Y - (Station.Top - 1)), 0);
                    Assert.That(MathF.Sqrt(dx * dx + dy * dy), Is.GreaterThanOrEqualTo(proto.MobStationClearance),
                        $"mob at {mob.Tile} too near the station (seed {seed})");
                }
            }
        });
    }

    /// <summary>
    ///     Rivers and rock never leave open ground the station can't walk to.
    /// </summary>
    [TestCase("KsTestPlanet", "KsTestPlanetUnconnected")]
    [TestCase("KsTestPlanetWide", "KsTestPlanetWideUnconnected")]
    public async Task EveryOpenRegionReachesTheStation(string planet, string control)
    {
        await Pair.Server.WaitAssertion(() =>
        {
            var proto = Pair.Server.ProtoMan.Index<KsPlanetPrototype>(planet);
            var sawCutOff = false;

            for (var seed = 1; seed <= 10; seed++)
            {
                // The control: the same planet without the connectivity pass does cut areas off.
                sawCutOff |= CutOffRegions(Lay(control, seed), proto.MinRegionSize) > 0;

                Assert.That(CutOffRegions(Lay(planet, seed), proto.MinRegionSize), Is.Zero,
                    $"open ground cut off from the station (seed {seed})");
            }

            Assert.That(sawCutOff, "the test planet cuts regions off without the connectivity pass");
        });
    }

    /// <summary>
    ///     Flora stands back from rock, rivers and ice.
    /// </summary>
    [Test]
    public async Task FloraKeepsAwayFromBarriers()
    {
        await Pair.Server.WaitAssertion(() =>
        {
            var server = Pair.Server;
            var tileDefinitions = server.ResolveDependency<ITileDefinitionManager>();
            var proto = server.ProtoMan.Index<KsPlanetPrototype>(TestPlanet);
            var minDistance = proto.Entities.Single(e => !e.Barrier).MinBarrierDistance;
            var layout = Lay("KsTestPlanet", 99);
            var trees = 0;

            bool Barrier(int index) =>
                Blocks(layout, index) || tileDefinitions[layout.TilePalette[layout.Tiles[index]]].ID == "FloorIce";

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
                        Assert.That(Barrier(near), Is.False, $"tree at {tile} within {minDistance} of a barrier");
                    }
                }
            }

            Assert.That(trees, Is.GreaterThan(0), "the test planet grows trees");
        });
    }

    /// <summary>
    ///     Noise carries on across the seam as smoothly as it runs anywhere else, which it doesn't on a planet that
    ///         doesn't blend.
    /// </summary>
    [Test]
    public async Task NoiseContinuesAcrossTheSeam()
    {
        await Pair.Server.WaitAssertion(() =>
        {
            var serialization = Pair.Server.ResolveDependency<ISerializationManager>();
            var source = Pair.Server.ProtoMan.Index<KsPlanetPrototype>(TestPlanet).Entities[0].Noise;
            const int size = 128;

            var wrapped = new KsPlanetNoise(source, 5, size, size, wrap: true, blend: 32, serialization);
            var plain = new KsPlanetNoise(source, 5, size, size, wrap: false, blend: 32, serialization);

            float Step(KsPlanetNoise noise, int x) =>
                Enumerable.Range(0, size).Average(y => MathF.Abs(noise.Sample(KsPlanetWrap.Mod(x + 1, size), y) - noise.Sample(x, y)));

            var inside = Step(wrapped, size / 2);
            Assert.That(Step(wrapped, size - 1), Is.LessThan(inside * 2f), "the seam is no rougher than the middle");
            Assert.That(Step(plain, size - 1), Is.GreaterThan(inside * 2f), "without blending the seam is a cliff");
        });
    }

    /// <summary>
    ///     Every planet there is lays out, with open ground around a station and nothing cut off from it.
    /// </summary>
    [Test]
    public async Task EveryPlanetLaysOut()
    {
        await Pair.Server.WaitAssertion(() =>
        {
            foreach (var proto in Pair.Server.ProtoMan.EnumeratePrototypes<KsPlanetPrototype>())
            {
                if (proto.Abstract || Pair.IsTestPrototype(proto))
                    continue;

                var watch = System.Diagnostics.Stopwatch.StartNew();
                var layout = Lay(proto.ID, 1);
                Assert.That(layout.Bounds, Is.EqualTo(new Box2i(-proto.Size / 2, proto.Size / 2)),
                    $"{proto.ID} runs from -size/2 to size/2");
                TestContext.Out.WriteLine($"{proto.ID} ({proto.Size.X}x{proto.Size.Y}): {watch.ElapsedMilliseconds} ms, " +
                                          $"{layout.Placements.Values.Sum(p => p.Count)} placements");

                Assert.That(layout.TryGetIndex(Station.BottomLeft, out var index));
                Assert.That(layout.Entities[index], Is.Zero, $"{proto.ID} leaves the station clear");
            }
        });
    }

    /// <summary>
    ///     Ice within a river's clear radius of its core is turned back to the base tile.
    /// </summary>
    [Test]
    public async Task NoIceBesideTheRiver()
    {
        await Pair.Server.WaitAssertion(() =>
        {
            var tileDefinitions = Pair.Server.ResolveDependency<ITileDefinitionManager>();

            int IceNearCores(KsPlanetLayout layout, int radius)
            {
                var near = 0;

                for (var index = 0; index < layout.Entities.Length; index++)
                {
                    if (!HasEntity(layout, index, "KsTestPlanetRiver"))
                        continue;

                    var tile = TileOf(layout, index);

                    for (var dy = -radius; dy <= radius; dy++)
                    {
                        for (var dx = -radius; dx <= radius; dx++)
                        {
                            if (Math.Abs(dx) + Math.Abs(dy) > radius)
                                continue;

                            layout.TryGetIndex(layout.WrapTile(tile + new Vector2i(dx, dy)), out var other);

                            if (tileDefinitions[layout.TilePalette[layout.Tiles[other]]].ID == "FloorIce")
                                near++;
                        }
                    }
                }

                return near;
            }

            Assert.That(IceNearCores(Lay("KsTestIcePlanetUncleared", 2), 3), Is.GreaterThan(0),
                "the test planet does lay ice beside its river when nothing clears it");
            Assert.That(IceNearCores(Lay("KsTestIcePlanet", 2), 3), Is.Zero, "no ice beside the river");
        });
    }

    /// <summary>
    ///     A wrapping planet's edges come out like anywhere else: rock reaches right up to them, the seam running through
    ///         it as through open ground.
    /// </summary>
    [Test]
    public async Task RockReachesTheEdgesOfAWrappingPlanet()
    {
        await Pair.Server.WaitAssertion(() =>
        {
            int EntitiesInRing(KsPlanetLayout layout, int from, int to)
            {
                var count = 0;

                for (var y = 0; y < layout.Height; y++)
                {
                    for (var x = 0; x < layout.Width; x++)
                    {
                        var depth = Math.Min(Math.Min(x, layout.Width - 1 - x), Math.Min(y, layout.Height - 1 - y));

                        if (depth >= from && depth < to && layout.Entities[y * layout.Width + x] != 0)
                            count++;
                    }
                }

                return count;
            }

            var wrapping = Lay("KsTestPlanet", 5);
            Assert.That(EntitiesInRing(wrapping, 0, 2), Is.GreaterThan(0), "rock along the edges");
            Assert.That(EntitiesInRing(wrapping, 0, 1), Is.GreaterThan(0), "right up to them");
        });
    }

    /// <summary>
    ///     A region comes out the same whatever was built before it, and however many are built at once.
    /// </summary>
    [Test]
    public async Task RegionsDontDependOnOrder()
    {
        await Pair.Server.WaitAssertion(() =>
        {
            var server = Pair.Server;
            KsPlanetRegionGenerator Generator() => new(
                server.ProtoMan.Index<KsPlanetPrototype>(WidePlanet),
                77,
                new[] { Station },
                server.ProtoMan,
                server.ResolveDependency<ITileDefinitionManager>(),
                server.ResolveDependency<ISerializationManager>());

            var inOrder = Generator().GenerateAll();

            var reversed = Generator();
            var indices = new List<Vector2i>();

            for (var y = 0; y < reversed.Terrain.RegionsY; y++)
            {
                for (var x = 0; x < reversed.Terrain.RegionsX; x++)
                {
                    indices.Add(new Vector2i(x, y));
                }
            }

            indices.Reverse();
            var regions = new KsPlanetRegion[indices.Count];
            System.Threading.Tasks.Parallel.For(0, indices.Count, i => regions[i] = reversed.Generate(indices[i]));
            var outOfOrder = new KsPlanetLayout(reversed.Terrain, regions);

            Assert.That(outOfOrder.Tiles, Is.EqualTo(inOrder.Tiles));
            Assert.That(outOfOrder.Entities, Is.EqualTo(inOrder.Entities));
            Assert.That(outOfOrder.Placements.Values.SelectMany(p => p).Select(p => p.Id).Order(),
                Is.EqualTo(inOrder.Placements.Values.SelectMany(p => p).Select(p => p.Id).Order()));
        });
    }
}
