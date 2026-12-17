using System.Linq;
using System.Numerics;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Hazards;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Procedural;
using Content.Shared.Tag;
using Content.Shared.Wall;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Extraction.Signs;

/// <summary>
///     Hangs signs on the walls by a raid map's doors, and answers whether a wall tile is free to hang one: for the
///         turret warnings and directions, the breach signs, and whatever else wants the nearest free wall by a door.
///         Draws nothing.
/// </summary>
public sealed partial class KsRaidWallSignSystem : EntitySystem
{
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private TagSystem _tagSystem = default!;
    [Dependency] private EntityLookupSystem _lookupSystem = default!;
    [Dependency] private EntityQuery<WallMountComponent> _wallMountQuery = default!;

    private static readonly ProtoId<TagPrototype> WallTag = "Wall";
    private static readonly ProtoId<TagPrototype> WindowTag = "Window";

    /// <summary>
    ///     How far, in tiles on each axis, a window's bounds must reach to fill its tile; a directional pane is a fifth.
    /// </summary>
    private const float FullWindowSize = 0.9f;

    /// <summary>
    ///     How far from a door, in tiles along its approach and then to either side of it, a sign may hang when no wall
    ///         flanks the door itself (a door between windows, say).
    /// </summary>
    public const int SignReach = 3;

    /// <summary>
    ///     Hangs a sign for a door, seen from the side it is entered from (<paramref name="outward"/>), on the wall with
    ///         nothing mounted on it fewest steps from the door, the two that flank it first. Walking out along the
    ///         approach up to <see cref="SignReach"/> tiles: a wall facing the way the door does, along its own wall or
    ///         one the approach passes through (an airlock's outer door), within as many tiles to either side; a wall
    ///         beside the approach within as many; or the wall across it within twice that. Faces the tile it is seen
    ///         from, or points along <paramref name="arrowRotation"/> if given. A sign without an arrow is turned to open
    ///         floor if the side it would face has none, and a wall with none beside it takes none. Where none of those
    ///         is a free wall (a door between windows, opening on a room of machines), it hangs on the nearest of them
    ///         that is a full window instead. False if neither is near enough.
    /// </summary>
    public bool PlaceSign(
        Entity<MapGridComponent> grid,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> signed,
        EntProtoId prototype,
        Vector2i door,
        Vector2i outward,
        Angle? arrowRotation)
    {
        var candidates = FindSignCandidates(tiles, door, outward);

        // Stable: equal costs keep the order above. A wall anywhere in reach before a window.
        var ordered = candidates.OrderBy(candidate => candidate.Cost).ToList();
        var turnToFloor = arrowRotation == null;
        if (!TryPickMount(grid, tiles, signed, ordered, IsWall, turnToFloor, out var mount)
            && !TryPickMount(grid, tiles, signed, ordered, IsFullWindow, turnToFloor, out mount))
        {
            return false;
        }

        signed.Add(mount.Tile);
        var rotation = arrowRotation ?? KsTileMath.FacingAngle(mount.Facing);
        SpawnAttachedTo(prototype, _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, mount.Tile), rotation: rotation);
        return true;
    }

    /// <summary>
    ///     The walls a sign for <paramref name="door"/> may hang on, as (wall tile, the way it faces, steps from the
    ///         door), in the order they are found: the two flanks, then along the wall, then across.
    /// </summary>
    private static List<(Vector2i Tile, Vector2i Facing, int Cost)> FindSignCandidates(
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        Vector2i door,
        Vector2i outward)
    {
        var along = new Vector2i(outward.Y, outward.X);
        var candidates = new List<(Vector2i Tile, Vector2i Facing, int Cost)>
        {
            (door + along, outward, 1),
            (door - along, outward, 1),
        };

        AddSignCandidatesAlongWall(tiles, door, outward, along, candidates);
        AddSignCandidatesAcross(tiles, door, outward, along, candidates);
        return candidates;
    }

    // Further along the door's own wall, or along a wall the approach passes through (an airlock's outer door), where
    //   the flanks are windows or doors: a wall facing the way the door does, seen from the approach.
    private static void AddSignCandidatesAlongWall(
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        Vector2i door,
        Vector2i outward,
        Vector2i along,
        List<(Vector2i Tile, Vector2i Facing, int Cost)> candidates)
    {
        for (var step = 0; step < SignReach; step++)
        {
            foreach (var side in new[] { along, -along })
            {
                for (var sideStep = step == 0 ? 2 : 1; sideStep <= SignReach; sideStep++)
                {
                    var onLine = door + outward * step + side * sideStep;
                    if (!KsRaidTileSystem.IsWalkable(tiles, onLine) && KsRaidTileSystem.IsWalkable(tiles, onLine + outward))
                        candidates.Add((onLine, outward, step + sideStep));
                }
            }
        }
    }

    // The wall across may be beyond the side walls' reach, past a wide corridor or a small hall.
    private static void AddSignCandidatesAcross(
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        Vector2i door,
        Vector2i outward,
        Vector2i along,
        List<(Vector2i Tile, Vector2i Facing, int Cost)> candidates)
    {
        for (var step = 1; step <= 2 * SignReach; step++)
        {
            var approach = door + outward * step;
            if (!KsRaidTileSystem.IsWalkable(tiles, approach))
            {
                candidates.Add((approach, -outward, step));
                break;
            }

            if (step > SignReach)
                continue;

            foreach (var side in new[] { along, -along })
            {
                for (var sideStep = 1; sideStep <= SignReach; sideStep++)
                {
                    var beside = approach + side * sideStep;
                    if (KsRaidTileSystem.IsWalkable(tiles, beside))
                        continue;

                    candidates.Add((beside, -side, step + sideStep));
                    break;
                }
            }
        }
    }

    /// <summary>
    ///     The first of <paramref name="ordered"/> that is blocked, unsigned, passes <paramref name="isMount"/>, has
    ///         nothing mounted on it yet and, if <paramref name="turnToFloor"/>, a side with open floor to face (the
    ///         asked one first).
    /// </summary>
    private bool TryPickMount(
        Entity<MapGridComponent> grid,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> signed,
        List<(Vector2i Tile, Vector2i Facing, int Cost)> ordered,
        Func<Entity<MapGridComponent>, Vector2i, bool> isMount,
        bool turnToFloor,
        out (Vector2i Tile, Vector2i Facing) mount)
    {
        foreach (var (tile, facing, _) in ordered)
        {
            if (signed.Contains(tile)
                || (KsRaidTileSystem.GetFlags(tiles, tile) & KsRaidTileFlags.Blocked) == 0
                || !isMount(grid, tile)
                || HoldsWallMount(grid, tile))
            {
                continue;
            }

            // A sign reads from open floor: turned to the way it was asked to face, or failing that the nearest way
            //   that has some (a flank wall at a corner, say, whose outward side is more wall). An arrow points where
            //   it is told.
            Vector2i? readFrom = turnToFloor ? KsRaidTileSystem.FindOpenSide(tiles, tile, facing) : facing;
            if (readFrom is not { } readFacing)
                continue;

            mount = (tile, readFacing);
            return true;
        }

        mount = default;
        return false;
    }

    /// <summary>
    ///     Whether a wall is anchored on the tile.
    /// </summary>
    public bool IsWall(Entity<MapGridComponent> grid, Vector2i tile)
    {
        var anchored = _mapSystem.GetAnchoredEntitiesEnumerator(grid.Owner, grid.Comp, tile);
        while (anchored.MoveNext(out var anchoredUid))
        {
            if (anchoredUid is { } uid && _tagSystem.HasTag(uid, WallTag))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Whether a window filling the whole tile is anchored on it: not a directional pane along one edge.
    /// </summary>
    public bool IsFullWindow(Entity<MapGridComponent> grid, Vector2i tile)
    {
        var anchored = _mapSystem.GetAnchoredEntitiesEnumerator(grid.Owner, grid.Comp, tile);
        while (anchored.MoveNext(out var anchoredUid))
        {
            if (anchoredUid is not { } uid || !_tagSystem.HasTag(uid, WindowTag))
                continue;

            var bounds = _lookupSystem.GetWorldAABB(uid);
            if (bounds.Width >= FullWindowSize && bounds.Height >= FullWindowSize)
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Whether anything is already mounted on the tile's wall.
    /// </summary>
    public bool HoldsWallMount(Entity<MapGridComponent> grid, Vector2i tile)
    {
        var found = new HashSet<EntityUid>();
        _lookupSystem.GetLocalEntitiesIntersecting(grid.Owner, tile, found);
        foreach (var uid in found)
        {
            if (_wallMountQuery.HasComp(uid))
                return true;
        }

        return false;
    }
}
