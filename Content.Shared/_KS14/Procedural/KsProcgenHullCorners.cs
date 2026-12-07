using Robust.Shared.Maths;

namespace Content.Shared._KS14.Procedural;

public static class KsProcgenHullCorners
{
    public static IEnumerable<Vector2i> Find(Vector2i floor, IReadOnlySet<Vector2i> boundary)
    {
        // Two wall faces of the same floor tile meet only at a vertex until this tile is filled.
        for (var x = -1; x <= 1; x += 2)
        for (var y = -1; y <= 1; y += 2)
        {
            if (boundary.Contains(floor + new Vector2i(x, 0)) &&
                boundary.Contains(floor + new Vector2i(0, y)))
                yield return floor + new Vector2i(x, y);
        }
    }
}
