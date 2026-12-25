using Content.Shared._KS14.Planet;
using Robust.Shared.Map;

namespace Content.Server._KS14.Planet;

/// <summary>
///     Finds open ground on a planet to put someone down on.
/// </summary>
public sealed partial class KsPlanetSystem
{
    /// <summary>
    ///     A random open tile of the planet's own ground, nothing on it, between two distances from the edge of a world
    ///         box such as a station's, from which the box can be walked to without breaking anything: somewhere to put
    ///         someone down on foot. Generates the regions it looks at if it must.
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

        if (!Resolve(planet, ref planet.Comp, false) || planet.Comp.Terrain is not { } terrain)
            return false;

        // Everything a spot or its walk can touch, built now, once.
        var area = around.Enlarged(maxDistance + 2f);
        var areaTiles = new Box2i(
            (int) MathF.Floor(area.Left), (int) MathF.Floor(area.Bottom),
            (int) MathF.Ceiling(area.Right), (int) MathF.Ceiling(area.Top));

        EnsureRegionsIn(planet, areaTiles);

        for (var attempt = 0; attempt < 300; attempt++)
        {
            var candidate = new Vector2i(
                random.Next(areaTiles.Left, areaTiles.Right),
                random.Next(areaTiles.Bottom, areaTiles.Top));
            var centre = (System.Numerics.Vector2) candidate + new System.Numerics.Vector2(0.5f);
            var distance = DistanceToBox(centre, around);

            if (distance < minDistance || distance > maxDistance ||
                !IsOpen(terrain, candidate, requireBase: true) ||
                !CanWalkTo(terrain, candidate, around, areaTiles))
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

        for (var y = area.Bottom; y < area.Top; y += KsPlanetRegion.Size / 2)
        {
            for (var x = area.Left; x < area.Right; x += KsPlanetRegion.Size / 2)
            {
                EnsureRegionAt((planet, planet.Comp), terrain, new Vector2i(x, y));
            }

            EnsureRegionAt((planet, planet.Comp), terrain, new Vector2i(area.Right - 1, y));
        }

        EnsureRegionAt((planet, planet.Comp), terrain, new Vector2i(area.Left, area.Top - 1));
        EnsureRegionAt((planet, planet.Comp), terrain, area.TopRight - Vector2i.One);
    }

    private void EnsureRegionAt(Entity<KsPlanetDataComponent> planet, KsPlanetTerrain terrain, Vector2i tile)
    {
        if (terrain.TryGetRegionIndex(terrain.WrapTile(tile), out var region))
            EnsureRegion(planet, region);
    }

    private static float DistanceToBox(System.Numerics.Vector2 point, Box2 box)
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
    ///     Whether the box can be reached from a tile over open layout ground, staying inside <paramref name="limit"/>.
    /// </summary>
    private static bool CanWalkTo(KsPlanetTerrain terrain, Vector2i from, Box2 box, Box2i limit)
    {
        var goal = box.Enlarged(1f);
        var seen = new HashSet<Vector2i> { from };
        var frontier = new Queue<Vector2i>();
        frontier.Enqueue(from);
        var steps = new[] { new Vector2i(1, 0), new Vector2i(-1, 0), new Vector2i(0, 1), new Vector2i(0, -1) };

        while (frontier.TryDequeue(out var tile))
        {
            if (goal.Contains((System.Numerics.Vector2) tile + new System.Numerics.Vector2(0.5f)))
                return true;

            foreach (var step in steps)
            {
                var next = tile + step;

                if (!limit.Contains(next) || !seen.Add(next) || !IsOpen(terrain, next, requireBase: false))
                    continue;

                frontier.Enqueue(next);
            }
        }

        return false;
    }
}
