using Content.Shared.Doors.Components;
using Content.Shared.Physics;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;

namespace Content.Server._KS14.Extraction.Generation;

/// <summary>
///     What stands on a tile of the facility, as far as a walking mob is concerned.
/// </summary>
[Flags]
public enum KsRaidTileFlags : byte
{
    None = 0,

    /// <summary>
    ///     Nothing anchored on it that a standing mob would collide with.
    /// </summary>
    Free = 1 << 0,

    Door = 1 << 1,

    /// <summary>
    ///     Something anchored on it that stops a mob, other than a door: a wall, a machine.
    /// </summary>
    Blocked = 1 << 2,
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

        while (queue.TryDequeue(out var tile))
        {
            foreach (var offset in Neighbours)
            {
                var next = tile + offset;
                if (gridTiles.Contains(next) && zoneOfTile.TryAdd(next, zoneOfTile[tile]))
                    queue.Enqueue(next);
            }
        }

        return zoneOfTile;
    }

    public Dictionary<Vector2i, KsRaidTileFlags> ClassifyTiles(Entity<MapGridComponent> grid)
    {
        const int mobMask = (int) CollisionGroup.MobMask;
        const int mobLayer = (int) CollisionGroup.MobLayer;

        var tiles = new Dictionary<Vector2i, KsRaidTileFlags>();
        var tileEnumerator = _mapSystem.GetAllTiles(grid.Owner, grid.Comp);
        while (tileEnumerator.MoveNext(out var tileRef))
        {
            var flags = KsRaidTileFlags.Free;
            var anchored = _mapSystem.GetAnchoredEntitiesEnumerator(grid.Owner, grid.Comp, tileRef.Value.GridIndices);
            while (anchored.MoveNext(out var anchoredUid))
            {
                if (!_physicsQuery.TryComp(anchoredUid, out var physicsComponent) || !physicsComponent.CanCollide || !physicsComponent.Hard)
                    continue;

                if ((physicsComponent.CollisionLayer & mobMask) != 0 || (physicsComponent.CollisionMask & mobLayer) != 0)
                    flags &= ~KsRaidTileFlags.Free;

                if (_doorQuery.HasComp(anchoredUid))
                    flags |= KsRaidTileFlags.Door;
                else if ((physicsComponent.CollisionLayer & mobMask) != 0)
                    flags |= KsRaidTileFlags.Blocked;
            }

            tiles[tileRef.Value.GridIndices] = flags;
        }

        return tiles;
    }

    /// <summary>
    ///     A tile off the grid is solid: nothing stands there and nothing walks there.
    /// </summary>
    public static KsRaidTileFlags GetFlags(Dictionary<Vector2i, KsRaidTileFlags> tiles, Vector2i tile)
    {
        return tiles.TryGetValue(tile, out var flags) ? flags : KsRaidTileFlags.Blocked;
    }
}
