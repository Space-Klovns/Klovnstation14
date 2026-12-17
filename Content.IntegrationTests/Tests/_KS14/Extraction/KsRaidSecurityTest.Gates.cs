#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Hazards;
using Content.Server._KS14.Extraction.Security;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared._KS14.Extraction.Themes.Security;
using Content.Shared._KS14.Procedural;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The tesla gates beyond the throats (mechanism test, own themes on the sectored test dungeon, the security
///         placed straight onto each laid-out map): rows across straight hallways, checkpoints across belt gate rooms,
///         gates inside room doors, their counts from the data, the same gates from the same seed, and never a gate
///         that takes an insertion's last gate-free walk to an extraction.
/// </summary>
public sealed partial class KsRaidSecurityTest
{
    private readonly ProtoId<KsRaidThemePrototype> _rowsTheme = "KsTestRaidThemeGateRows";
    private readonly ProtoId<KsRaidThemePrototype> _checkpointsTheme = "KsTestRaidThemeGateCheckpoints";
    private readonly ProtoId<KsRaidThemePrototype> _doorwaysTheme = "KsTestRaidThemeGateDoorways";
    private readonly ProtoId<KsRaidThemePrototype> _everywhereTheme = "KsTestRaidThemeGateEverywhere";
    private readonly ProtoId<KsRaidThemePrototype> _countsTheme = "KsTestRaidThemeGateCounts";
    private readonly ProtoId<KsRaidThemePrototype> _throatsTheme = "KsTestRaidThemeGateThroats";

    // Fixed, so a failure is the same failure on every run; layouts that are discarded are skipped.
    private static readonly int[] GateSeeds = [1, 2, 3, 4];

    // Generation is time-sliced across ticks; a generous cap, not a tuned wait.
    private const int MaxTicksPerDungeon = 20000;

    // Spacing and safe distance 0, so only the rule under test holds a gate back. Throats chance 0 but in the
    // throats theme: elsewhere they are not the kinds under test.
    [TestPrototypes]
    private const string GatePrototypes = @"
- type: ksRaidTheme
  id: KsTestRaidThemeGateRows
  dungeon: KsTestDungeonSectored
  requireCore: true
  insertionCount: 2
  extractionCount: 2
  minExtractionDistance: 2
  minReachableRooms: 3
  zones:
  - ring: Outer
    passageSecurity:
      gate: KsTeslaGateBusFed
      chance: 0
      minSpacing: 0
      safeDistance: 0
      rows: { min: 1, max: 1 }
  - ring: Belt
    passageSecurity:
      gate: KsTeslaGateBusFed
      chance: 0
      minSpacing: 0
      safeDistance: 0
      rows: { min: 1, max: 1 }
  - ring: Core

- type: ksRaidTheme
  id: KsTestRaidThemeGateCheckpoints
  dungeon: KsTestDungeonSectored
  requireCore: true
  insertionCount: 2
  extractionCount: 2
  minExtractionDistance: 2
  minReachableRooms: 3
  zones:
  - ring: Outer
  - ring: Belt
    passageSecurity:
      gate: KsTeslaGateBusFed
      chance: 0
      minSpacing: 0
      safeDistance: 0
      checkpointChance: 1
  - ring: Core

- type: ksRaidTheme
  id: KsTestRaidThemeGateDoorways
  dungeon: KsTestDungeonSectored
  requireCore: true
  insertionCount: 2
  extractionCount: 2
  minExtractionDistance: 2
  minReachableRooms: 3
  zones:
  - ring: Outer
    passageSecurity:
      gate: KsTeslaGateBusFed
      chance: 0
      minSpacing: 0
      safeDistance: 0
      doorways: { min: 1, max: 1 }
  - ring: Belt
  - ring: Core

- type: ksRaidTheme
  id: KsTestRaidThemeGateEverywhere
  dungeon: KsTestDungeonSectored
  requireCore: true
  insertionCount: 2
  extractionCount: 2
  minExtractionDistance: 2
  minReachableRooms: 3
  zones:
  - ring: Outer
    passageSecurity:
      gate: KsTeslaGateBusFed
      chance: 0
      minSpacing: 0
      safeDistance: 0
      rows: { min: 50, max: 50 }
      doorways: { min: 50, max: 50 }
  - ring: Belt
    passageSecurity:
      gate: KsTeslaGateBusFed
      chance: 0
      minSpacing: 0
      safeDistance: 0
      rows: { min: 50, max: 50 }
      doorways: { min: 50, max: 50 }
      checkpointChance: 1
  - ring: Core

- type: ksRaidTheme
  id: KsTestRaidThemeGateCounts
  dungeon: KsTestDungeonSectored
  requireCore: true
  insertionCount: 2
  extractionCount: 2
  minExtractionDistance: 2
  minReachableRooms: 3
  zones:
  - ring: Outer
    passageSecurity:
      gate: KsTeslaGateBusFed
      chance: 0
      minSpacing: 0
      safeDistance: 0
      rows: { min: 1, max: 2 }
      doorways: { min: 1, max: 2 }
  - ring: Belt
    passageSecurity:
      gate: KsTeslaGateBusFed
      chance: 0
      minSpacing: 0
      safeDistance: 0
      rows: { min: 1, max: 2 }
  - ring: Core

- type: ksRaidTheme
  id: KsTestRaidThemeGateThroats
  dungeon: KsTestDungeonSectored
  requireCore: true
  insertionCount: 2
  extractionCount: 2
  minExtractionDistance: 2
  minReachableRooms: 3
  zones:
  - ring: Outer
    passageSecurity:
      gate: KsTeslaGateBusFed
      chance: 1
      maxPerZone: 1000
      minSpacing: 0
      safeDistance: 0
  - ring: Belt
    passageSecurity:
      gate: KsTeslaGateBusFed
      chance: 1
      maxPerZone: 1000
      minSpacing: 0
      safeDistance: 0
  - ring: Core
";

    /// <summary>
    ///     Lays out <paramref name="themeId"/> for each of <see cref="GateSeeds"/>, places its security with the seed's
    ///         stream, and runs <paramref name="check"/> on the server thread before the map is deleted.
    /// </summary>
    private async Task ForEachGatedLayout(
        ProtoId<KsRaidThemePrototype> themeId,
        Action<KsRaidThemePrototype, Entity<KsRaidMapComponent>, KsRaidSecurityComponent, string> check,
        int[]? seeds = null)
    {
        var theme = SProtoMan.Index(themeId);
        var built = 0;
        foreach (var seed in seeds ?? GateSeeds)
        {
            await KsRaidTestHelpers.LayOutTheme(Pair, theme, seed, MaxTicksPerDungeon, (layoutBuilt, _, raidMap, _) =>
            {
                if (!layoutBuilt)
                    return;

                built++;
                var grid = SComp<MapGridComponent>(raidMap.Owner);
                SEntMan.System<KsRaidSecuritySystem>().Place(raidMap, (raidMap.Owner, grid), theme, new System.Random(seed));
                check(theme, raidMap, SComp<KsRaidSecurityComponent>(raidMap.Owner), $"{theme.ID} seed {seed}");
            });
        }

        Assert.That(built, Is.GreaterThan(0), $"precondition: no layout of {theme.ID} was built");
    }

    /// <summary>
    ///     The insertion tiles a walk from the extraction tiles over the layout reaches, never onto
    ///         <paramref name="blocked"/>.
    /// </summary>
    private static HashSet<Vector2i> InsertionsWithAWayOut(KsRaidMapComponent raidMap, HashSet<Vector2i> blocked)
    {
        var reached = new HashSet<Vector2i>();
        var queue = new Queue<Vector2i>();
        foreach (var extraction in raidMap.ExtractionTiles.Where(tile => !blocked.Contains(tile)))
        {
            if (reached.Add(extraction))
                queue.Enqueue(extraction);
        }

        while (queue.TryDequeue(out var tile))
        {
            foreach (var offset in KsRaidTileSystem.Neighbours)
            {
                var next = tile + offset;
                if (raidMap.Distance.ContainsKey(next) && !blocked.Contains(next) && reached.Add(next))
                    queue.Enqueue(next);
            }
        }

        return raidMap.InsertionTiles.Where(reached.Contains).ToHashSet();
    }

    /// <summary>
    ///     The tile an entity stands on, on a laid-out map whose grid is the map itself.
    /// </summary>
    private Vector2i TileOnLaidOutMap(EntityUid gridUid, EntityUid uid)
    {
        return SEntMan.System<SharedMapSystem>().TileIndicesFor(gridUid, SComp<MapGridComponent>(gridUid), SComp<TransformComponent>(uid).Coordinates);
    }

    private Dictionary<Vector2i, KsRaidTileFlags> Classify(EntityUid gridUid)
    {
        return SEntMan.System<KsRaidTileSystem>().ClassifyTiles((gridUid, SComp<MapGridComponent>(gridUid)));
    }

    private static bool IsBlocked(Dictionary<Vector2i, KsRaidTileFlags> tiles, Vector2i tile)
    {
        return (KsRaidTileSystem.GetFlags(tiles, tile) & KsRaidTileFlags.Blocked) != 0;
    }

    [Test]
    public async Task RowSpansTheHallway()
    {
        var rows = 0;
        await ForEachGatedLayout(_rowsTheme, (theme, raidMap, security, label) =>
        {
            var tiles = Classify(raidMap.Owner);
            var roomTiles = raidMap.Comp.Rooms.SelectMany(room => room.Tiles).ToHashSet();
            foreach (var fixture in security.Fixtures.Where(fixture => fixture.Kind == KsRaidSecurityKind.RowGate))
            {
                rows++;
                var settings = theme.Zones[fixture.Zone].PassageSecurity!;
                var row = fixture.Tiles;
                Assert.That(row, Has.Count.EqualTo(settings.RowWidth), $"{label}: a row should be as wide as the data says");
                Assert.That(fixture.Entities.Select(uid => TileOnLaidOutMap(raidMap.Owner, uid)), Is.EqualTo(row), $"{label}: a gate should stand on each tile of the row");

                var across = row[1] - row[0];
                Assert.That(Math.Abs(across.X) + Math.Abs(across.Y), Is.EqualTo(1), $"{label}: a row should run along one axis");
                Assert.That(row.Zip(row.Skip(1), (first, second) => second - first), Is.All.EqualTo(across), $"{label}: a row should be one straight line");

                // Wall to wall, and as straight for the margin on each side: not at a turn or a junction's mouth.
                var along = new Vector2i(across.Y, across.X);
                for (var offset = -settings.RowMargin; offset <= settings.RowMargin; offset++)
                {
                    var shifted = row.Select(tile => tile + along * offset).ToList();
                    Assert.That(IsBlocked(tiles, shifted[0] - across) && IsBlocked(tiles, shifted[^1] + across), Is.True,
                        $"{label}: the hallway {offset} along from the row at {row[0]} should be walled just past both ends");
                    Assert.That(shifted.All(tile => KsRaidTileSystem.GetFlags(tiles, tile) == KsRaidTileFlags.Free && !roomTiles.Contains(tile)), Is.True,
                        $"{label}: the hallway {offset} along from the row at {row[0]} should be free corridor, all of it");
                }
            }
        });

        Assert.That(rows, Is.GreaterThan(0), "precondition: no row was placed on any layout");
    }

    [Test]
    public async Task CheckpointRowsCrossBeltGateRooms()
    {
        var checkpoints = 0;
        var beltGates = 0;
        await ForEachGatedLayout(_checkpointsTheme, (_, raidMap, security, label) =>
        {
            foreach (var gate in raidMap.Comp.Gates.Where(gate => gate.Wall == KsGateWall.Belt))
            {
                beltGates++;
                var room = raidMap.Comp.Rooms[gate.Room];
                var roomTiles = room.Tiles.ToHashSet();
                var fixtures = security.Fixtures
                    .Where(fixture => fixture.Kind == KsRaidSecurityKind.Checkpoint && fixture.Tiles.All(roomTiles.Contains))
                    .ToList();

                if (fixtures.Count == 0)
                {
                    // Held back only where the room, walled off, would take an insertion's last way out.
                    var others = security.ReservedTiles.ToHashSet();
                    var before = InsertionsWithAWayOut(raidMap.Comp, others);
                    others.UnionWith(roomTiles);
                    Assert.That(InsertionsWithAWayOut(raidMap.Comp, others), Is.Not.EquivalentTo(before),
                        $"{label}: belt gate room {gate.Room} got no checkpoint, though closing it seals nobody in");
                    continue;
                }

                checkpoints++;
                Assert.That(fixtures, Has.Count.EqualTo(1), $"{label}: a belt gate room should have one checkpoint");
                var row = fixtures[0].Tiles;
                Assert.That(fixtures[0].Entities.Select(uid => TileOnLaidOutMap(raidMap.Owner, uid)), Is.EqualTo(row), $"{label}: a gate should stand on each tile of the checkpoint");
                if (row.Count == 1 && KsRaidTileSystem.Neighbours.Any(offset => gate.DoorA + offset == row[0]))
                    continue;

                // A row from wall to wall: room tiles in line, and none past either end.
                var across = row.Count > 1 ? row[1] - row[0] : new Vector2i(0, 0);
                var inward = KsRaidTileSystem.Neighbours.First(offset => roomTiles.Contains(gate.DoorA + offset));
                if (row.Count == 1)
                    across = new Vector2i(inward.Y, inward.X);

                Assert.That(Math.Abs(across.X) + Math.Abs(across.Y) == 1 && across != inward && across != -inward, Is.True,
                    $"{label}: a checkpoint row should run across the way through the room");
                Assert.That(roomTiles.Contains(row[0] - across) || roomTiles.Contains(row[^1] + across), Is.False,
                    $"{label}: a checkpoint row should reach from wall to wall of the room");
            }
        });

        Assert.That(beltGates, Is.GreaterThan(0), "precondition: no layout had a belt gate room");
        Assert.That(checkpoints, Is.GreaterThan(0), "precondition: no checkpoint was placed on any layout");
    }

    [Test]
    public async Task DoorwayGateBehindTheDoor()
    {
        var doorways = 0;
        await ForEachGatedLayout(_doorwaysTheme, (_, raidMap, security, label) =>
        {
            var tiles = Classify(raidMap.Owner);
            var roomOfTile = new Dictionary<Vector2i, KsRaidRoom>();
            foreach (var room in raidMap.Comp.Rooms)
            {
                foreach (var tile in room.Tiles)
                {
                    roomOfTile[tile] = room;
                }
            }

            foreach (var fixture in security.Fixtures.Where(fixture => fixture.Kind == KsRaidSecurityKind.DoorwayGate))
            {
                doorways++;
                var gateTile = fixture.Tiles.Single();
                Assert.That(TileOnLaidOutMap(raidMap.Owner, fixture.Entities.Single()), Is.EqualTo(gateTile), $"{label}: the gate should stand on its tile");
                Assert.That(roomOfTile.TryGetValue(gateTile, out var room), Is.True, $"{label}: a doorway gate should stand inside a room");
                Assert.That(room!.Role, Is.Not.AnyOf(KsRaidRoomRole.Gate, KsRaidRoomRole.Connector), $"{label}: no doorway gate in a gate or connector room");

                var opensOntoCorridor = KsRaidTileSystem.Neighbours.Any(offset =>
                {
                    var door = gateTile + offset;
                    var outside = door + offset;
                    return (KsRaidTileSystem.GetFlags(tiles, door) & KsRaidTileFlags.Door) != 0
                           && KsRaidTileSystem.GetFlags(tiles, outside) == KsRaidTileFlags.Free
                           && !roomOfTile.ContainsKey(outside);
                });
                Assert.That(opensOntoCorridor, Is.True, $"{label}: the doorway gate at {gateTile} should be just inside a door whose other side is corridor");
            }
        });

        Assert.That(doorways, Is.GreaterThan(0), "precondition: no doorway gate was placed on any layout");
    }

    [Test]
    public async Task InsertionsKeepAGateFreeWayOut()
    {
        var gates = 0;
        await ForEachGatedLayout(_everywhereTheme, (_, raidMap, security, label) =>
        {
            gates += security.Fixtures.Sum(fixture => fixture.Entities.Count);
            var before = InsertionsWithAWayOut(raidMap.Comp, new HashSet<Vector2i>());
            Assert.That(before, Is.Not.Empty, $"precondition: {label}: no insertion can walk to an extraction even with no gates");
            Assert.That(InsertionsWithAWayOut(raidMap.Comp, security.ReservedTiles), Is.EquivalentTo(before),
                $"{label}: every insertion that could walk out should still have a gate-free way to an extraction");
        });

        Assert.That(gates, Is.GreaterThan(0), "precondition: no gate was placed on any layout");
    }

    /// <summary>
    ///     A gate in every narrow passage the data allows, so some would close off the only walk out: those are left
    ///         open.
    /// </summary>
    [Test]
    public async Task ThroatGatesLeaveAWayOut()
    {
        var throats = 0;
        await ForEachGatedLayout(_throatsTheme, (_, raidMap, security, label) =>
        {
            throats += security.Fixtures.Count(fixture => fixture.Kind == KsRaidSecurityKind.PassageGate);
            var before = InsertionsWithAWayOut(raidMap.Comp, new HashSet<Vector2i>());
            Assert.That(before, Is.Not.Empty, $"precondition: {label}: no insertion can walk to an extraction even with no gates");
            Assert.That(InsertionsWithAWayOut(raidMap.Comp, security.ReservedTiles), Is.EquivalentTo(before),
                $"{label}: a throat gate should never close off an insertion's last gate-free way to an extraction");
        });

        Assert.That(throats, Is.GreaterThan(0), "precondition: no throat gate was placed on any layout");
    }

    /// <summary>
    ///     A room's bounds hold its last column and row, so a tile two steps right of (or above) a room is two from
    ///         it, nearer than a room three away. The far room's group comes first, so a tie would pick it.
    /// </summary>
    [Test]
    public void TilesBesideARoomCountItsLastColumnAndRow()
    {
        var raidMap = new KsRaidMapComponent();
        raidMap.Rooms.Add(new KsRaidRoom { Bounds = new Box2i(0, 0, 2, 2) });
        raidMap.Rooms.Add(new KsRaidRoom { Bounds = new Box2i(7, 0, 9, 2) });
        raidMap.Rooms.Add(new KsRaidRoom { Bounds = new Box2i(0, 7, 2, 9) });
        var groups = new List<(int Zone, List<int> Rooms)> { (0, [1, 2]), (0, [0]) };

        Assert.That(KsRaidTileSystem.GetGroupIndexOfTile(raidMap, groups, new Vector2i(4, 1), zone: 0), Is.EqualTo(1),
            "a tile two right of a room should go to that room's group, not to one three away");
        Assert.That(KsRaidTileSystem.GetGroupIndexOfTile(raidMap, groups, new Vector2i(1, 4), zone: 0), Is.EqualTo(1),
            "a tile two above a room should go to that room's group, not to one three away");
    }

    [Test]
    public async Task CountsComeFromTheData()
    {
        var reachedMin = new HashSet<KsRaidSecurityKind>();
        var kinds = new (KsRaidSecurityKind Kind, Func<KsRaidPassageSecurity, KsRaidGateCount> CountOf)[]
        {
            (KsRaidSecurityKind.RowGate, settings => settings.Rows),
            (KsRaidSecurityKind.DoorwayGate, settings => settings.Doorways),
        };

        await ForEachGatedLayout(_countsTheme, (theme, raidMap, security, label) =>
        {
            var groups = KsRaidTileSystem.GetGroups(raidMap.Comp);
            Assert.That(security.Fixtures.Select(fixture => fixture.Kind), Has.None.EqualTo(KsRaidSecurityKind.Checkpoint), $"{label}: no checkpoint without a checkpoint chance");

            for (var zone = 0; zone < theme.Zones.Count; zone++)
            {
                var groupsOfZone = groups.Count(group => group.Zone == zone);
                foreach (var (kind, countOf) in kinds)
                {
                    var placed = security.Fixtures.Count(fixture => fixture.Kind == kind && fixture.Zone == zone);
                    var count = theme.Zones[zone].PassageSecurity is { } settings ? countOf(settings) : new KsRaidGateCount();
                    Assert.That(placed, Is.LessThanOrEqualTo(count.Max * groupsOfZone), $"{label}: zone {zone} got more {kind} than its {groupsOfZone} groups may have");
                    if (count.Max > 0 && placed >= count.Min * groupsOfZone)
                        reachedMin.Add(kind);
                }
            }
        });

        Assert.That(reachedMin, Is.EquivalentTo(kinds.Select(kind => kind.Kind)), "precondition: some kind never reached its least count in any zone, so the draw was never seen");
    }

    [Test]
    public async Task SameSeedSameGates()
    {
        var runs = new List<List<string>>();
        for (var run = 0; run < 2; run++)
        {
            await ForEachGatedLayout(_everywhereTheme, (_, _, security, _) =>
            {
                runs.Add(security.Fixtures
                    .Select(fixture => $"{fixture.Kind} {fixture.Zone} {string.Join(" ", fixture.Tiles)}")
                    .ToList());
            }, seeds: [GateSeeds[0]]);
        }

        Assert.That(runs[0], Is.Not.Empty, "precondition: the seed placed no gates");
        Assert.That(runs[1], Is.EqualTo(runs[0]), "the same seed should place the same gates");
    }
}
