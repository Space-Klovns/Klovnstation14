#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Server._KS14.Extraction.Generation;
using Content.Shared.Procedural;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Server.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Golden;

/// <summary>
///     Turns generated maps into <see cref="KsRaidGoldenSnapshot"/> sections. Every line is built from integers and ids
///         with the invariant culture: tiles by position and tile name, entities by prototype, the tile they stand
///         on and their rotation rounded to a quarter turn (a half-tile or a degree of float noise must not move a
///         golden), never a uid. Sets are sorted ordinally; lists keep the generator's order, which is part of what
///         the seed promises.
/// </summary>
public static class KsRaidGoldenCapture
{
    /// <summary>
    ///     The dungeons' own record: rooms, connections, doors, core and sector shapes, in generated order.
    /// </summary>
    public static List<string> DungeonLines(IReadOnlyList<Dungeon> dungeons)
    {
        var lines = new List<string>();
        for (var index = 0; index < dungeons.Count; index++)
        {
            var dungeon = dungeons[index];
            lines.Add(Invariant($"dungeon {index} preset {dungeon.KsPreset}"));

            for (var roomIndex = 0; roomIndex < dungeon.Rooms.Count; roomIndex++)
            {
                var room = dungeon.Rooms[roomIndex];
                lines.Add(Invariant($"room {roomIndex} {room.Bounds} entrances {string.Join(';', room.Entrances.Select(Format))}"));
            }

            lines.AddRange(dungeon.KsConnections.Select(connection => Invariant($"connection {connection}")));
            lines.Add("doors " + string.Join(';', Sorted(dungeon.KsDoorTiles.Select(Format))));
            lines.Add("entrances " + string.Join(';', Sorted(dungeon.Entrances.Select(Format))));

            if (dungeon.KsCore is { } core)
            {
                lines.Add(Invariant($"core {core.Bounds} {core.Layout} generator {core.GeneratorRoom} rooms {string.Join(';', core.CoreRooms)}"));
                lines.AddRange(core.Connectors.Select(connector => Invariant($"connector {connector}")));
            }

            if (dungeon.KsSectors is { } sectors)
            {
                lines.Add(Invariant($"sectors core {sectors.Core} belt {sectors.Belt} centre {sectors.Centre} quartered {sectors.Quartered}"));
                lines.AddRange(sectors.Gates.Select(gate => Invariant($"gate {gate}")));
            }
        }

        return lines;
    }

    /// <summary>
    ///     What the layout decided: seed and attempt, insertion and extraction tiles, every room with its zone, role,
    ///         ring and sector, the core, belt, connectors, gates and sectors.
    /// </summary>
    public static List<string> LayoutLines(KsRaidMapComponent raidMap)
    {
        var lines = new List<string>
        {
            Invariant($"seed {raidMap.Seed} attempts {raidMap.Attempts} theme {raidMap.Theme} deepest zone {raidMap.DeepestZone}"),
            "insertions " + string.Join(';', Sorted(raidMap.InsertionTiles.Select(Format))),
            "extractions " + string.Join(';', Sorted(raidMap.ExtractionTiles.Select(Format))),
            Invariant($"core {raidMap.CoreBounds} belt {raidMap.BeltBounds} generator room {raidMap.GeneratorRoom}"),
        };

        for (var index = 0; index < raidMap.Rooms.Count; index++)
        {
            var room = raidMap.Rooms[index];
            lines.Add(Invariant($"room {index} {room.Bounds} distance {room.Distance} zone {room.Zone} role {room.Role} generator {room.IsGenerator} ring {room.Ring} sector {room.Sector} hazard {room.Hazard} tiles {room.Tiles.Count}"));
        }

        lines.AddRange(raidMap.Connectors.Select(connector => Invariant($"connector {connector}")));
        lines.AddRange(raidMap.Gates.Select(gate => Invariant($"gate {gate}")));
        lines.AddRange(raidMap.Sectors.Select(sector => Invariant($"sector zone {sector.Zone} rooms {string.Join(';', sector.Rooms)}")));
        return lines;
    }

    /// <summary>
    ///     Every tile of the grid that is not space, as position and tile name, sorted.
    /// </summary>
    public static List<string> TileLines(IEntityManager entityManager, Entity<MapGridComponent> grid, ITileDefinitionManager tileDefinitionManager)
    {
        var mapSystem = entityManager.System<SharedMapSystem>();
        var lines = new List<string>();
        foreach (var tile in mapSystem.GetAllTiles(grid.Owner, grid.Comp))
        {
            if (!tile.Tile.IsEmpty)
                lines.Add(Invariant($"{tile.GridIndices.X},{tile.GridIndices.Y} {tileDefinitionManager[tile.Tile.TypeId].ID}"));
        }

        return Sorted(lines);
    }

    /// <summary>
    ///     Every entity on the map but the map and its grid, nested ones included (an NPC's gear counts), as prototype,
    ///         tile and quarter turns, sorted. The tile is that of the entity's world position: the grid sits at the
    ///         map's origin, unrotated.
    /// </summary>
    public static List<string> EntityLines(IEntityManager entityManager, EntityUid mapUid, EntityUid gridUid, bool generatedOnly)
    {
        var transformSystem = entityManager.System<SharedTransformSystem>();
        var lines = new List<string>();
        var query = entityManager.AllEntityQueryEnumerator<MetaDataComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var metaData, out var transform))
        {
            if (uid == mapUid || uid == gridUid || transform.MapUid != mapUid)
                continue;

            var prototypeId = metaData.EntityPrototype?.ID ?? "<none>";
            if (generatedOnly && !IsGenerated(prototypeId))
                continue;

            var position = transformSystem.GetWorldPosition(transform);
            var turns = (int) Math.Round(transformSystem.GetWorldRotation(transform).Degrees / 90.0);
            lines.Add(Invariant($"{metaData.EntityPrototype?.ID ?? "<none>"} {(int) Math.Floor(position.X)},{(int) Math.Floor(position.Y)} r{((turns % 4) + 4) % 4}"));
        }

        return Sorted(lines);
    }

    /// <summary>
    ///     What the raid's own stages place: the test prototypes of the themes, the cable the power stage lays and the grid's chain machines. The
    ///         rest of a raid map is the dungeon rooms' random spawners (loot, soap, folders), which draw from the shared
    ///         random as the dungeon job's wall-clock slices fall, so they differ from run to run; dropped here on
    ///         purpose, and the dungeon alone (snapshotted whole) still guards the prefab content.
    /// </summary>
    private static readonly HashSet<string> GridPrototypes =
    [
        "KsRaidPlantGeneratorHv", "KsRaidSubstation", "KsRaidApc", "KsRaidBusRelay", "KsRaidCableHv", "KsRaidCableMv",
        "KsRaidCableHvLead",
    ];

    private static bool IsGenerated(string prototypeId)
    {
        return prototypeId.StartsWith("KsTest", StringComparison.Ordinal) || prototypeId == "CableApcExtension"
            || GridPrototypes.Contains(prototypeId);
    }

    private static string Format(Vector2i tile)
    {
        return Invariant($"{tile.X},{tile.Y}");
    }

    private static List<string> Sorted(IEnumerable<string> lines)
    {
        var sorted = lines.ToList();
        sorted.Sort(string.CompareOrdinal);
        return sorted;
    }

    private static string Invariant(FormattableString text)
    {
        return FormattableString.Invariant(text);
    }
}
