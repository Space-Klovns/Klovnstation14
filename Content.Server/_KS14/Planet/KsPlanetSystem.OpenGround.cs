using System.Numerics;
using Content.Server._KS14.Procedural;
using Content.Shared._KS14.Planet;
using Content.Shared.Climbing.Components;
using Content.Shared.Doors.Components;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;

namespace Content.Server._KS14.Planet;

/// <summary>
///     Finds open ground on a planet to put someone down on.
/// </summary>
public sealed partial class KsPlanetSystem
{
    [Dependency] private EntityQuery<ClimbableComponent> _climbableQuery = default!;
    [Dependency] private EntityQuery<DoorComponent> _doorQuery = default!;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;

    private readonly List<(Vector2 Shift, Box2 Region)> _groundViews = new();

    /// <summary>
    ///     A random open tile of the planet's own ground, nothing on it nor any grid over it, between two distances from
    ///         the edge of a world box such as a station's, from which the box can be walked to without breaking anything,
    ///         doors and climbing allowed: somewhere to put someone down on foot. Generates the regions it looks at if it
    ///         must.
    /// </summary>
    public bool TryFindOpenTile(
        Entity<KsPlanetDataComponent?> planet,
        Box2 around,
        float minDistance,
        float maxDistance,
        System.Random random,
        out Vector2i tile)
    {
        tile = default;

        if (!Resolve(planet, ref planet.Comp, false) ||
            planet.Comp.Terrain is not { } terrain ||
            !_gridQuery.TryComp(planet, out var grid))
        {
            return false;
        }

        var ground = new Entity<MapGridComponent>(planet, grid);

        // Everything a spot or its walk can touch, built now, once.
        var area = around.Enlarged(maxDistance + 2f);
        var areaTiles = new Box2i(
            (int) MathF.Floor(area.Left), (int) MathF.Floor(area.Bottom),
            (int) MathF.Ceiling(area.Right), (int) MathF.Ceiling(area.Top));

        EnsureRegionsIn(planet, areaTiles);
        FindForeignGrids(planet, terrain, area);

        // Ground a walk has been over in vain: what else lies on it is as cut off, and needs no walk of its own.
        var cutOff = new HashSet<Vector2i>();

        for (var attempt = 0; attempt < 300; attempt++)
        {
            var candidate = new Vector2i(
                random.Next(areaTiles.Left, areaTiles.Right),
                random.Next(areaTiles.Bottom, areaTiles.Top));
            var centre = (Vector2) candidate + new Vector2(0.5f);
            var distance = DistanceToBox(centre, around);

            if (distance < minDistance || distance > maxDistance ||
                cutOff.Contains(candidate) ||
                !IsOpen(terrain, candidate, requireBase: true) ||
                !IsClear(ground, terrain, candidate, standing: true) ||
                !CanWalkTo(ground, terrain, candidate, around, areaTiles, cutOff))
            {
                continue;
            }

            tile = candidate;
            return true;
        }

        return false;
    }

    /// <summary>
    ///     Makes sure every region under a box of world tiles is held, building any that aren't here and now, so that
    ///         <see cref="KsPlanetTerrain.TryGet"/> answers for the whole box.
    /// </summary>
    public void EnsureRegionsIn(Entity<KsPlanetDataComponent?> planet, Box2i area)
    {
        if (!Resolve(planet, ref planet.Comp, false) || planet.Comp.Terrain is not { } terrain)
            return;

        if (area.Width <= 0 || area.Height <= 0)
            return;

        var first = RegionCornerOf(terrain, area.BottomLeft);

        for (var y = first.Y; y < area.Top; y += KsPlanetRegion.Size)
        {
            for (var x = first.X; x < area.Right; x += KsPlanetRegion.Size)
            {
                EnsureRegionAt((planet, planet.Comp), terrain, new Vector2i(x, y));
            }
        }
    }

    /// <summary>
    ///     The south-west tile of the region a tile is in, past the planet's edges too.
    /// </summary>
    private static Vector2i RegionCornerOf(KsPlanetTerrain terrain, Vector2i tile)
    {
        var offset = tile - terrain.Origin;

        return tile - new Vector2i(
            KsPlanetWrap.Mod(offset.X, KsPlanetRegion.Size),
            KsPlanetWrap.Mod(offset.Y, KsPlanetRegion.Size));
    }

    private void EnsureRegionAt(Entity<KsPlanetDataComponent> planet, KsPlanetTerrain terrain, Vector2i tile)
    {
        if (terrain.TryGetRegionIndex(terrain.WrapTile(tile), out var region))
            EnsureRegion(planet, region);
    }

    private static float DistanceToBox(Vector2 point, Box2 box)
    {
        var dx = MathF.Max(MathF.Max(box.Left - point.X, point.X - box.Right), 0f);
        var dy = MathF.Max(MathF.Max(box.Bottom - point.Y, point.Y - box.Top), 0f);
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>
    ///     Whether nothing the layout puts down stands on a tile: no rock, tree or river.
    /// </summary>
    private static bool IsOpen(KsPlanetTerrain terrain, Vector2i tile, bool requireBase)
    {
        return terrain.TryGet(terrain.WrapTile(tile), out var tileValue, out var entityValue) &&
               entityValue == 0 &&
               (!requireBase || tileValue == KsPlanetTerrain.BaseTileIndex);
    }

    /// <summary>
    ///     Fills <see cref="_foreignGrids"/> with the grids over an area, past the planet's edges included.
    /// </summary>
    private void FindForeignGrids(EntityUid planet, KsPlanetTerrain terrain, Box2 area)
    {
        _foreignGrids.Clear();
        _map.FindGridsIntersecting(planet, area, ref _foreignGrids, includeMap: false);

        if (!terrain.Wrap)
            return;

        KsPlanetWrap.ViewsAcross(new Vector2(terrain.Width, terrain.Height), area, _groundViews);

        foreach (var (shift, region) in _groundViews)
        {
            _map.FindGridsIntersecting(planet, region.Translated(shift), ref _foreignGrids, includeMap: false);
        }
    }

    /// <summary>
    ///     Whether nothing really there is in the way on a tile the layout leaves open: a grid over it, or something
    ///         built or moved there since. Ground not streamed in has nothing on it, which says nothing about the layout's
    ///         rock, so this only ever adds to <see cref="IsOpen"/>. Uses the grids <see cref="FindForeignGrids"/> found.
    /// </summary>
    /// <param name="standing">To be put down there, rather than only walk across: no grid, door or table either.</param>
    private bool IsClear(Entity<MapGridComponent> ground, KsPlanetTerrain terrain, Vector2i tile, bool standing)
    {
        tile = terrain.WrapTile(tile);

        if (!HasRoom(ground, tile, standing))
            return false;

        var centre = (Vector2) tile + new Vector2(0.5f);

        foreach (var foreignGrid in _foreignGrids)
        {
            var local = _map.WorldToTile(foreignGrid, foreignGrid.Comp, centre);

            if (!_map.TryGetTileRef(foreignGrid, foreignGrid.Comp, local, out var tileRef) || tileRef.Tile.IsEmpty)
                continue;

            if (standing || !HasRoom(foreignGrid, local, standing))
                return false;
        }

        return true;
    }

    private bool HasRoom(Entity<MapGridComponent> grid, Vector2i tile, bool standing)
    {
        var flags = KsTileWalkability.Classify(
            _map.GetAnchoredEntitiesEnumerator(grid, grid.Comp, tile),
            new KsTileWalkabilityQueries(_physicsQuery, _doorQuery, _climbableQuery));

        return standing ? (flags & KsTileWalkFlags.Free) != 0 : KsTileWalkability.IsPassable(flags);
    }

    /// <summary>
    ///     Whether the box can be reached from a tile over open ground, staying inside <paramref name="limit"/>.
    /// </summary>
    /// <param name="seen">Gains every tile looked at.</param>
    private bool CanWalkTo(Entity<MapGridComponent> ground, KsPlanetTerrain terrain, Vector2i from, Box2 box, Box2i limit, HashSet<Vector2i> seen)
    {
        var goal = box.Enlarged(1f);
        seen.Add(from);
        var frontier = new Queue<Vector2i>();
        frontier.Enqueue(from);
        var steps = new[] { new Vector2i(1, 0), new Vector2i(-1, 0), new Vector2i(0, 1), new Vector2i(0, -1) };

        while (frontier.TryDequeue(out var tile))
        {
            if (goal.Contains((Vector2) tile + new Vector2(0.5f)))
                return true;

            foreach (var step in steps)
            {
                var next = tile + step;

                if (!limit.Contains(next) ||
                    !seen.Add(next) ||
                    !IsOpen(terrain, next, requireBase: false) ||
                    !IsClear(ground, terrain, next, standing: false))
                {
                    continue;
                }

                frontier.Enqueue(next);
            }
        }

        return false;
    }
}
