using System.Numerics;
using Content.Server._KS14.Extraction.Power;
using Content.Server._KS14.Procedural;
using Content.Shared._KS14.Procedural;
using Content.Shared.Climbing.Components;
using Content.Shared.Doors.Components;
using Content.Shared.Tag;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Extraction.Generation;

/// <summary>
///     What stands on a tile of the facility, as far as a walking mob is concerned: the bits of
///         <see cref="KsTileWalkFlags"/> (the one walkability rule), read through <see cref="KsRaidTileSystem.ClassifyTiles"/>.
/// </summary>
[Flags]
public enum KsRaidTileFlags : byte
{
    None = 0,

    /// <inheritdoc cref="KsTileWalkFlags.Free"/>
    Free = (byte) KsTileWalkFlags.Free,

    Door = (byte) KsTileWalkFlags.Door,

    /// <inheritdoc cref="KsTileWalkFlags.Blocked"/>
    Blocked = (byte) KsTileWalkFlags.Blocked,

    /// <inheritdoc cref="KsTileWalkFlags.Wall"/>
    /// <remarks>
    ///     The wall tags are <see cref="KsRaidTileSystem.WallTags"/>.
    /// </remarks>
    Wall = (byte) KsTileWalkFlags.Wall,

    /// <inheritdoc cref="KsTileWalkFlags.Climbable"/>
    /// <remarks>
    ///     <see cref="KsRaidTileSystem.IsWalkable"/> still reads a climbable tile as solid.
    /// </remarks>
    Climbable = (byte) KsTileWalkFlags.Climbable,
}

/// <summary>
///     Reads a raid map's facility tile by tile while it is made: what is on each tile and which zone it belongs to.
///         Shared by what places things on the finished layout (the power plant, the security fixtures).
/// </summary>
public sealed partial class KsRaidTileSystem : EntitySystem
{
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;
    [Dependency] private EntityQuery<DoorComponent> _doorQuery = default!;
    [Dependency] private EntityQuery<ClimbableComponent> _climbableQuery = default!;
    [Dependency] private TagSystem _tagSystem = default!;

    /// <summary>
    ///     The tags that make a structure a real wall or window, the one list every wall-hung fixture of the raid
    ///         that wants a wall and not just any solid thing (a table, a machine, a girder) goes by.
    /// </summary>
    public static readonly ProtoId<TagPrototype>[] WallTags = ["Wall", "Window"];

    public static readonly Vector2i[] Neighbours = [new(1, 0), new(-1, 0), new(0, 1), new(0, -1)];

    /// <summary>
    ///     The zone of every tile of the facility: a room's tiles are its zone, the core's square is the deepest, and
    ///         everything else (corridors, walls) takes the zone of the room it is nearest by steps over the grid.
    /// </summary>
    public Dictionary<Vector2i, int> GetZoneOfTiles(KsRaidMapComponent raidMapComponent, Entity<MapGridComponent> grid)
    {
        var gridTiles = new HashSet<Vector2i>();
        var tileEnumerator = _mapSystem.GetAllTiles(grid.Owner, grid.Comp);
        while (tileEnumerator.MoveNext(out var tileRef))
        {
            gridTiles.Add(tileRef.Value.GridIndices);
        }

        var zoneOfTile = new Dictionary<Vector2i, int>();
        if (raidMapComponent.CoreBounds is { } coreBounds)
        {
            foreach (var tile in gridTiles)
            {
                if (coreBounds.Contains(tile))
                    zoneOfTile[tile] = raidMapComponent.DeepestZone;
            }
        }

        var queue = new Queue<Vector2i>();
        foreach (var room in raidMapComponent.Rooms)
        {
            foreach (var tile in room.Tiles)
            {
                if (zoneOfTile.TryAdd(tile, room.Zone))
                    queue.Enqueue(tile);
            }
        }

        // On a sectored map a tile takes the zone of the nearest room of its own area (core, belt or sector), never
        // of one across a wall between areas; then whatever is left, the nearest room's.
        var sectored = raidMapComponent.BeltBounds != null && raidMapComponent.CoreBounds != null;
        if (sectored)
        {
            Spread(raidMapComponent, gridTiles, zoneOfTile, queue, withinArea: true);

            foreach (var tile in zoneOfTile.Keys)
            {
                queue.Enqueue(tile);
            }
        }

        Spread(raidMapComponent, gridTiles, zoneOfTile, queue, withinArea: false);
        return zoneOfTile;
    }

    private static void Spread(
        KsRaidMapComponent raidMapComponent,
        HashSet<Vector2i> gridTiles,
        Dictionary<Vector2i, int> zoneOfTile,
        Queue<Vector2i> queue,
        bool withinArea)
    {
        while (queue.TryDequeue(out var tile))
        {
            foreach (var offset in Neighbours)
            {
                var next = tile + offset;
                if (!gridTiles.Contains(next) || zoneOfTile.ContainsKey(next))
                    continue;

                if (withinArea && GetArea(raidMapComponent, next) != GetArea(raidMapComponent, tile))
                    continue;

                zoneOfTile[next] = zoneOfTile[tile];
                queue.Enqueue(next);
            }
        }
    }

    /// <summary>
    ///     The area of a tile of a sectored map: <see cref="KsRaidDistricts.Core"/> the core's square,
    ///         <see cref="KsRaidDistricts.Belt"/> the belt, else the sector (0 north-east, 1 north-west, 2 south-west,
    ///         3 south-east; <see cref="KsRaidDistricts.Outside"/> outside the belt of an unquartered map). The areas
    ///         that are districts carry the district's number.
    /// </summary>
    public static int GetArea(KsRaidMapComponent raidMapComponent, Vector2i tile)
    {
        var core = raidMapComponent.CoreBounds!.Value;
        if (core.ContainsTile(tile))
            return KsRaidDistricts.Core;

        if (raidMapComponent.BeltBounds!.Value.ContainsTile(tile))
            return KsRaidDistricts.Belt;

        if (raidMapComponent.Sectors.Count == 0)
            return KsRaidDistricts.Outside;

        // The axes through the core's centre, as the dungeon's sectors (KsDungeonSectors.Centre).
        var east = tile.X >= (core.Left + core.Right) / 2;
        var north = tile.Y >= (core.Bottom + core.Top) / 2;
        return north ? (east ? 0 : 1) : (east ? 3 : 2);
    }

    /// <summary>
    ///     Every non-empty tile of the grid, with what stands on it (<see cref="KsTileWalkability.Classify"/>).
    /// </summary>
    public Dictionary<Vector2i, KsRaidTileFlags> ClassifyTiles(Entity<MapGridComponent> grid)
    {
        var queries = new KsTileWalkabilityQueries(_physicsQuery, _doorQuery, _climbableQuery);
        var tiles = new Dictionary<Vector2i, KsRaidTileFlags>();
        var tileEnumerator = _mapSystem.GetAllTiles(grid.Owner, grid.Comp);
        while (tileEnumerator.MoveNext(out var tileRef))
        {
            var anchored = _mapSystem.GetAnchoredEntitiesEnumerator(grid.Owner, grid.Comp, tileRef.Value.GridIndices);
            tiles[tileRef.Value.GridIndices] = (KsRaidTileFlags) KsTileWalkability.Classify(anchored, queries, _tagSystem, WallTags);
        }

        return tiles;
    }

    /// <summary>
    ///     Whether something can walk the tile: free floor or a door. A climbable tile counts as solid here.
    /// </summary>
    public static bool IsWalkable(Dictionary<Vector2i, KsRaidTileFlags> tiles, Vector2i tile)
    {
        return (GetFlags(tiles, tile) & (KsRaidTileFlags.Free | KsRaidTileFlags.Door)) != 0;
    }

    /// <summary>
    ///     The four sides a wall mount is looked for on, in the order they are tried.
    /// </summary>
    private static readonly Direction[] WallSides = [Direction.North, Direction.East, Direction.South, Direction.West];

    /// <summary>
    ///     Whether <paramref name="tile"/> is free floor (no door, nothing solid) with a wall on one of its four sides:
    ///         <paramref name="wallSide"/> is the first such side, north first and then clockwise. A wall is (by default) a tile of the
    ///         grid with something on it that stops a mob: the void past the map's end or a breach is no wall, whatever
    ///         <see cref="GetFlags"/> reads it as.
    /// </summary>
    public static bool TryGetWallSide(
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        Vector2i tile,
        out Direction wallSide,
        KsRaidTileFlags wallFlag = KsRaidTileFlags.Blocked)
    {
        wallSide = Direction.Invalid;
        if ((GetFlags(tiles, tile) & (KsRaidTileFlags.Free | KsRaidTileFlags.Door | KsRaidTileFlags.Blocked)) != KsRaidTileFlags.Free)
            return false;

        foreach (var side in WallSides)
        {
            if (!tiles.TryGetValue(tile + side.ToIntVec(), out var sideFlags) || (sideFlags & wallFlag) == 0)
                continue;

            wallSide = side;
            return true;
        }

        return false;
    }

    /// <summary>
    ///     The rotation of a wall mount hung on the wall at <paramref name="wallSide"/>: it faces away from it.
    /// </summary>
    public static Angle GetWallMountRotation(Direction wallSide)
    {
        return wallSide.GetOpposite().ToAngle();
    }

    /// <summary>
    ///     The free tile nearest <paramref name="anchor"/> (within <paramref name="radius"/> tiles on both axes, ties in
    ///         <see cref="KsTileOrder"/>) that has a wall beside it and is not in <paramref name="reserved"/>, and the
    ///         rotation a mount on its wall takes. Draws nothing. False if there is none.
    /// </summary>
    public static bool TryFindWallMount(
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        Vector2i anchor,
        int radius,
        HashSet<Vector2i> reserved,
        out Vector2i mountTile,
        out Angle rotation,
        KsRaidTileFlags wallFlag = KsRaidTileFlags.Blocked)
    {
        mountTile = default;
        rotation = Angle.Zero;
        var found = false;
        var foundDistance = int.MaxValue;
        var foundSide = Direction.Invalid;
        for (var x = -radius; x <= radius; x++)
        {
            for (var y = -radius; y <= radius; y++)
            {
                var tile = anchor + new Vector2i(x, y);
                var distance = Math.Abs(x) + Math.Abs(y);
                if (reserved.Contains(tile)
                    || found && (distance > foundDistance || distance == foundDistance && KsTileOrder.Compare(tile, mountTile) > 0)
                    || !TryGetWallSide(tiles, tile, out var side, wallFlag))
                {
                    continue;
                }

                found = true;
                foundDistance = distance;
                foundSide = side;
                mountTile = tile;
            }
        }

        if (found)
            rotation = GetWallMountRotation(foundSide);

        return found;
    }

    /// <summary>
    ///     A tile off the grid is solid: nothing stands there and nothing walks there.
    /// </summary>
    public static KsRaidTileFlags GetFlags(Dictionary<Vector2i, KsRaidTileFlags> tiles, Vector2i tile)
    {
        return tiles.TryGetValue(tile, out var flags) ? flags : KsRaidTileFlags.Blocked;
    }

    /// <summary>
    ///     Whether <paramref name="width"/> tiles from <paramref name="start"/> along <paramref name="across"/> are a
    ///         cross-section of a straight passage exactly that wide: all free, reachable corridor (no room, no door, and
    ///         none of it <paramref name="reserved"/>), closed by a wall just past both ends; and the same, reserved tiles
    ///         aside, for the <paramref name="margin"/> cross-sections on each side of it along the passage.
    /// </summary>
    public static bool IsStraightSection(
        KsRaidMapComponent raidMapComponent,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> roomTiles,
        HashSet<Vector2i> reserved,
        Vector2i start,
        Vector2i across,
        int width,
        int margin)
    {
        var along = new Vector2i(across.Y, across.X);
        for (var offset = -margin; offset <= margin; offset++)
        {
            var first = start + along * offset;
            if ((GetFlags(tiles, first - across) & KsRaidTileFlags.Blocked) == 0
                || (GetFlags(tiles, first + across * width) & KsRaidTileFlags.Blocked) == 0)
            {
                return false;
            }

            for (var step = 0; step < width; step++)
            {
                var tile = first + across * step;
                var flags = GetFlags(tiles, tile);
                if ((flags & KsRaidTileFlags.Free) == 0
                    || (flags & KsRaidTileFlags.Door) != 0
                    || roomTiles.Contains(tile)
                    || !raidMapComponent.Distance.ContainsKey(tile)
                    || (offset == 0 && reserved.Contains(tile)))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>
    ///     The middle of the facility: the reachable tile nearest the core's middle, or with no core the middle of every
    ///         reachable room tile. Where the site's response makes for, and where the purge starts from.
    /// </summary>
    public static Vector2i FindCentre(KsRaidMapComponent raidMapComponent)
    {
        Vector2 aim;
        if (raidMapComponent.CoreBounds is { } coreBounds)
            aim = coreBounds.Center;
        else
        {
            var sum = Vector2.Zero;
            var count = 0;
            foreach (var room in raidMapComponent.Rooms)
            {
                foreach (var tile in room.Tiles)
                {
                    if (!raidMapComponent.Distance.ContainsKey(tile))
                        continue;

                    sum += TileCentre(tile);
                    count++;
                }
            }

            aim = count > 0 ? sum / count : Vector2.Zero;
        }

        var centre = Vector2i.Zero;
        var centreDistance = float.MaxValue;
        foreach (var tile in raidMapComponent.Distance.Keys)
        {
            var distance = (TileCentre(tile) - aim).LengthSquared();
            if (distance > centreDistance || distance == centreDistance && Content.Shared._KS14.Procedural.KsTileOrder.Compare(tile, centre) > 0)
                continue;

            centre = tile;
            centreDistance = distance;
        }

        return centre;
    }

    public static Vector2 TileCentre(Vector2i tile)
    {
        return new Vector2(tile.X + 0.5f, tile.Y + 0.5f);
    }
}
