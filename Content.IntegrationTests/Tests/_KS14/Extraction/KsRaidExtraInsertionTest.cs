#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Generation;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared.Procedural;
using Robust.Shared.GameObjects;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The extra deploy points of a sectored layout: as many as the theme asks for, by the insertions' rules, never a
///         shorter walk to the core than the nearest insertion, spread out, and drawn from a stream of their own so the
///         rest of the layout is the same with or without them. Real dungeons of the sectored test config laid out with
///         this fixture's themes over seeds. Mechanism tests.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidLayoutSystem))]
public sealed class KsRaidExtraInsertionTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    private readonly ProtoId<KsRaidThemePrototype> _plainTheme = "KsTestRaidThemeExtraInsertionsNone";
    private readonly ProtoId<KsRaidThemePrototype> _extrasTheme = "KsTestRaidThemeExtraInsertions";

    // Generation is time-sliced across ticks; a generous cap, not a tuned wait.
    private const int MaxTicksPerDungeon = 20000;

    // Fixed, so a failure is the same failure on every run.
    private static readonly int[] Seeds = [1, 2, 3, 4, 5, 6];

    // Two themes alike but for the extra points. One outer kind, so the points are picked from one candidate set.
    [TestPrototypes]
    private const string Prototypes = @"
- type: ksRaidTheme
  id: KsTestRaidThemeExtraInsertionsNone
  dungeon: KsTestDungeonSectored
  requireCore: true
  minCoreWalkRatio: 1.5
  insertionCount: 2
  extractionCount: 2
  minExtractionDistance: 30
  zones:
  - ring: Outer
  - ring: Belt
  - ring: Core

- type: ksRaidTheme
  id: KsTestRaidThemeExtraInsertions
  dungeon: KsTestDungeonSectored
  requireCore: true
  minCoreWalkRatio: 1.5
  insertionCount: 2
  extraInsertionCount: 6
  extractionCount: 2
  minExtractionDistance: 30
  zones:
  - ring: Outer
  - ring: Belt
  - ring: Core
";

    /// <summary>
    ///     Over seeds: a layout with extra points is the layout without them, plus the points; and the points keep their
    ///         rules. Most seeds build.
    /// </summary>
    [Test]
    public async Task ExtraInsertionsAddPointsAndMoveNothing()
    {
        var plainTheme = SProtoMan.Index(_plainTheme);
        var extrasTheme = SProtoMan.Index(_extrasTheme);
        var built = 0;

        foreach (var seed in Seeds)
        {
            var (mapUid, gridComponent, dungeons, _) = await KsRaidTestHelpers.GenerateDungeon(Pair, extrasTheme, seed, MaxTicksPerDungeon);
            await Server.WaitAssertion(() =>
            {
                var label = $"seed {seed}";
                try
                {
                    var plain = BuildLayout(mapUid, gridComponent, dungeons, plainTheme, seed) is { } plainMap ? new LayoutSnapshot(plainMap) : null;
                    var extras = BuildLayout(mapUid, gridComponent, dungeons, extrasTheme, seed);
                    if (plain == null || extras == null)
                    {
                        Assert.That(plain == null && extras == null, Is.True, $"{label}: built with one theme and not the other");
                        return;
                    }

                    built++;
                    Assert.Multiple(() =>
                    {
                        Assert.That(plain.ExtraInsertionTiles, Is.Empty, $"{label}: no extra points when the theme asks for none");
                        LayoutIsUnmoved(plain, extras, label);
                        Assert.That(extras.ExtraInsertionTiles, Has.Count.EqualTo(extrasTheme.ExtraInsertionCount), $"{label}: as many extra points as the theme asks for");
                        PointsKeepTheInsertionRules(extrasTheme, extras, label);
                        PointsAreSpreadOut(extras, label);
                    });
                }
                finally
                {
                    SEntMan.DeleteEntity(mapUid);
                }
            });
        }

        Assert.That(built, Is.GreaterThanOrEqualTo(Seeds.Length * 2 / 3), "too few seeds gave a layout");
    }

    /// <summary>
    ///     What the layout wrote to the raid map, or null if it was not built. The extra points get a stream of their
    ///         own, as the generation job gives them.
    /// </summary>
    private KsRaidMapComponent? BuildLayout(EntityUid mapUid, MapGridComponent gridComponent, List<Dungeon> dungeons, KsRaidThemePrototype theme, int seed)
    {
        var raidMapComponent = SEntMan.EnsureComponent<KsRaidMapComponent>(mapUid);
        var built = Server.System<KsRaidLayoutSystem>().TryBuildLayout(
            (mapUid, raidMapComponent),
            (mapUid, gridComponent),
            dungeons.SelectMany(dungeon => dungeon.Rooms).ToList(),
            theme,
            new System.Random(seed),
            out _,
            core: KsDungeonCore.Flatten(dungeons),
            sectors: KsDungeonSectors.Flatten(dungeons),
            extraInsertionRandom: new System.Random(seed + 1));

        return built ? raidMapComponent : null;
    }

    /// <summary>
    ///     The results of a layout kept apart from the component, which the next layout writes over.
    /// </summary>
    private sealed class LayoutSnapshot(KsRaidMapComponent raidMap)
    {
        public readonly List<Vector2i> InsertionTiles = new(raidMap.InsertionTiles);
        public readonly List<Vector2i> ExtraInsertionTiles = new(raidMap.ExtraInsertionTiles);
        public readonly List<Vector2i> ExtractionTiles = new(raidMap.ExtractionTiles);
        public readonly Dictionary<Vector2i, int> Distance = new(raidMap.Distance);
        public readonly List<int> Zones = raidMap.Rooms.Select(room => room.Zone).ToList();
    }

    private static void LayoutIsUnmoved(LayoutSnapshot plain, KsRaidMapComponent extras, string label)
    {
        Assert.That(extras.InsertionTiles, Is.EqualTo(plain.InsertionTiles), $"{label}: the same insertions");
        Assert.That(extras.ExtractionTiles, Is.EqualTo(plain.ExtractionTiles), $"{label}: the same extraction points");
        Assert.That(extras.Distance, Is.EquivalentTo(plain.Distance), $"{label}: the same walking distances");
        Assert.That(extras.Rooms.Select(room => room.Zone), Is.EqualTo(plain.Zones), $"{label}: the same zones");
    }

    /// <summary>
    ///     Each point new, in an outer room of the outer ring, far enough from the core by the theme's ratio, and
    ///         walking no less far to the core than the nearest insertion, and not close to an exit.
    /// </summary>
    private static void PointsKeepTheInsertionRules(KsRaidThemePrototype theme, KsRaidMapComponent raidMap, string label)
    {
        var coreWalk = KsRaidTestHelpers.WalkOver(raidMap, raidMap.Connectors.Select(connector => connector.InnerDoor));
        var nearestInsertion = raidMap.InsertionTiles.Min(insertion => coreWalk[insertion]);
        var exitWalk = KsRaidTestHelpers.WalkOver(raidMap, raidMap.ExtractionTiles);

        Assert.That(raidMap.ExtraInsertionTiles, Is.Unique, $"{label}: extra points repeat");
        foreach (var point in raidMap.ExtraInsertionTiles)
        {
            Assert.That(raidMap.InsertionTiles, Does.Not.Contain(point), $"{label}: extra point {point} is an insertion");

            var room = raidMap.Rooms.Find(candidate => candidate.Tiles.Contains(point));
            Assert.That(room, Is.Not.Null, $"{label}: extra point {point} is in no room");
            Assert.That(room!.Role, Is.EqualTo(KsRaidRoomRole.Outer), $"{label}: extra point {point} is in a {room.Role} room");
            Assert.That(room.Ring, Is.EqualTo(KsRaidRing.Outer), $"{label}: extra point {point} is in the {room.Ring}");

            Assert.That(coreWalk.TryGetValue(point, out var walk), Is.True, $"{label}: extra point {point} cannot walk to the core");
            Assert.That(walk, Is.GreaterThanOrEqualTo(nearestInsertion), $"{label}: extra point {point} walks {walk} to the core, the nearest insertion {nearestInsertion}");
            Assert.That(exitWalk[point], Is.GreaterThanOrEqualTo(theme.MinExtractionDistance), $"{label}: extra point {point} walks only {exitWalk[point]} to an exit");
            var straight = KsRaidTestHelpers.DistanceToBox(point, raidMap.CoreBounds!.Value);
            Assert.That(walk, Is.GreaterThanOrEqualTo(theme.MinCoreWalkRatio * straight), $"{label}: extra point {point} walks {walk} to the core, {straight:0.0} away");
        }
    }

    /// <summary>
    ///     Picked farthest first: each point's walk to the nearest point before it, insertions included, is no longer
    ///         than the one before's, and none stands on another.
    /// </summary>
    private static void PointsAreSpreadOut(KsRaidMapComponent raidMap, string label)
    {
        var before = new List<Vector2i>(raidMap.InsertionTiles);
        var previous = int.MaxValue;
        foreach (var point in raidMap.ExtraInsertionTiles)
        {
            var gap = KsRaidTestHelpers.WalkOver(raidMap, before)[point];
            Assert.That(gap, Is.GreaterThan(0), $"{label}: extra point {point} stands on another");
            Assert.That(gap, Is.LessThanOrEqualTo(previous), $"{label}: extra point {point} is {gap} from the points before it, the one before {previous}: not farthest first");
            previous = gap;
            before.Add(point);
        }
    }
}
