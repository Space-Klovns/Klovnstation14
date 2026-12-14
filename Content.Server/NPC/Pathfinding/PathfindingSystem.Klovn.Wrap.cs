using System.Numerics;
using Content.Shared._KS14.Planet;

namespace Content.Server.NPC.Pathfinding;

/// <summary>
///     The navmesh of a planet that wraps around: chunks along one edge are neighbours of those along the opposite one,
///         and every distance goes the short way round, so a path may cross the seam.
/// </summary>
/// <remarks>
///     A planet's edges fall on chunk boundaries: planets come in sizes of whole regions, which are whole chunks.
///         Polys keep their real boxes; the box of a neighbour across the seam is shifted by the planet's size only to
///         test whether the two touch, and distances between them are wrapped.
/// </remarks>
public sealed partial class PathfindingSystem
{
    [Dependency] private KsPlanetWrapSystem _ksPlanetWrap = default!;

    /// <summary>
    ///     The size of the planet <paramref name="graphUid"/> is, if it wraps; zero otherwise, which
    ///         <see cref="KsWrapDiff"/> leaves alone.
    /// </summary>
    private Vector2 KsGetWrapSize(EntityUid graphUid)
    {
        return _ksPlanetWrap.TryGetWrapSize(graphUid, out var size) ? size : Vector2.Zero;
    }

    /// <summary>
    ///     <paramref name="diff"/> the short way round a planet of <paramref name="wrapSize"/>; as it is for zero.
    /// </summary>
    private static Vector2 KsWrapDiff(Vector2 diff, Vector2 wrapSize)
    {
        return wrapSize == Vector2.Zero ? diff : KsPlanetWrap.NearestImage(Vector2.Zero, diff, wrapSize);
    }

    /// <summary>
    ///     Whether the chunk at <paramref name="origin"/> lies on a planet of <paramref name="wrapSize"/>, rather than
    ///         past one of its edges.
    /// </summary>
    private static bool KsIsOnPlanet(Vector2i origin, Vector2 wrapSize)
    {
        var half = new Vector2i((int) wrapSize.X / ChunkSize / 2, (int) wrapSize.Y / ChunkSize / 2);
        return origin.X >= -half.X && origin.X < half.X && origin.Y >= -half.Y && origin.Y < half.Y;
    }

    /// <summary>
    ///     The chunk at <paramref name="origin"/>, or on a wrapping planet the one across the seam it stands for when
    ///         <paramref name="origin"/> lies past an edge, with the shift that brings that chunk's boxes next to the
    ///         chunk looking for it.
    /// </summary>
    private static GridPathfindingChunk? KsGetNeighborChunk(GridPathfindingComponent component, Vector2i origin, Vector2 wrapSize, out Vector2 shift)
    {
        shift = Vector2.Zero;
        GridPathfindingChunk? chunk;

        if (wrapSize == Vector2.Zero)
            return component.Chunks.GetValueOrDefault(origin);

        // Past an edge, always the chunk across the seam: there may be one out there too, of open space, made by
        //      something that moved past the edge, and it leads nowhere.
        var chunks = new Vector2i((int) wrapSize.X / ChunkSize, (int) wrapSize.Y / ChunkSize);
        var wrapped = new Vector2i(
            KsPlanetWrap.Mod(origin.X + chunks.X / 2, chunks.X) - chunks.X / 2,
            KsPlanetWrap.Mod(origin.Y + chunks.Y / 2, chunks.Y) - chunks.Y / 2);

        if (!component.Chunks.TryGetValue(wrapped, out chunk))
            return null;

        shift = (Vector2) (origin - wrapped) * ChunkSize;
        return chunk;
    }
}
