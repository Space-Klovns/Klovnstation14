using System.Linq;
using Robust.Shared.Map;

namespace Content.Server.NPC.Pathfinding;

/// <summary>
///     How far it is to walk a path, in tiles.
/// </summary>
public sealed partial class PathfindingSystem
{
    /// <summary>
    ///     How far it is from <paramref name="from"/> along the whole of <paramref name="path"/> to <paramref name="to"/>.
    /// </summary>
    public float KsGetPathLength(MapCoordinates from, IEnumerable<PathPoly> path, MapCoordinates to)
    {
        var length = 0f;
        var previous = from;

        foreach (var poly in path)
        {
            var position = _transform.ToMapCoordinates(poly.Coordinates);
            length += _ksPlanetWrap.Delta(previous, position).Length();
            previous = position;
        }

        return length + _ksPlanetWrap.Delta(previous, to).Length();
    }

    /// <summary>
    ///     How far it still is to <paramref name="to"/> for one that is walking <paramref name="path"/> and has got to
    ///         <paramref name="from"/>: on from the tile nearest it, without going back to the middle of that one.
    ///         A path has every tile on it, not only the corners, as nothing uses what <see cref="Simplify"/> makes of it.
    /// </summary>
    public float KsGetPathLengthLeft(MapCoordinates from, List<PathPoly> path, MapCoordinates to)
    {
        var nearestIndex = 0;
        var nearestDistance = float.MaxValue;

        for (var i = 0; i < path.Count; i++)
        {
            var distance = _ksPlanetWrap.Delta(from, _transform.ToMapCoordinates(path[i].Coordinates)).LengthSquared();
            if (distance >= nearestDistance)
                continue;

            nearestDistance = distance;
            nearestIndex = i;
        }

        return KsGetPathLength(from, path.Skip(nearestIndex + 1), to);
    }
}
