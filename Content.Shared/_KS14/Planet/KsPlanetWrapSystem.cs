using System.Numerics;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Systems;

namespace Content.Shared._KS14.Planet;

/// <summary>
///     Distances, directions, searches and rays on a planet that wraps around, where what lies just across an edge is
///         near, not a planet's width away. On any other map each gives what it would without the wrap.
/// </summary>
public sealed partial class KsPlanetWrapSystem : EntitySystem
{
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    [Dependency] private EntityQuery<KsPlanetComponent> _planetQuery = default!;
    [Dependency] private EntityQuery<KsPlanetSeamProxyComponent> _proxyQuery = default!;

    /// <summary>
    ///     Most edges a ray is carried across: two is a corner, and a ray no longer than the view never needs more.
    /// </summary>
    private const int MaxCrossings = 3;

    /// <summary>
    ///     How close to an edge, in tiles, a point counts as on it when it is wrapped across.
    /// </summary>
    private const float EdgeTolerance = 1e-4f;

    /// <summary>
    ///     The size of the planet on <paramref name="mapId"/>, if it wraps.
    /// </summary>
    public bool TryGetWrapSize(MapId mapId, out Vector2 size)
    {
        size = default;
        return mapId != MapId.Nullspace && TryGetWrapSize(_map.GetMapOrInvalid(mapId), out size);
    }

    /// <summary>
    ///     The size of the planet <paramref name="mapOrGrid"/> is, if it wraps: a planet is a map and its one grid.
    /// </summary>
    public bool TryGetWrapSize(EntityUid mapOrGrid, out Vector2 size)
    {
        size = default;

        if (!_planetQuery.TryComp(mapOrGrid, out var planet) || !planet.Wrap)
            return false;

        size = planet.Size;
        return true;
    }

    /// <summary>
    ///     The copy of <paramref name="to"/> nearest <paramref name="from"/>: across an edge of a wrapping planet if that
    ///         is nearer, otherwise <paramref name="to"/> itself.
    /// </summary>
    public MapCoordinates NearestImage(MapCoordinates from, MapCoordinates to)
    {
        if (from.MapId != to.MapId || !TryGetWrapSize(from.MapId, out var size))
            return to;

        return new MapCoordinates(KsPlanetWrap.NearestImage(from.Position, to.Position, size), to.MapId);
    }

    /// <summary>
    ///     From <paramref name="from"/> to <paramref name="to"/>, the short way round a wrapping planet.
    /// </summary>
    public Vector2 Delta(MapCoordinates from, MapCoordinates to)
    {
        return NearestImage(from, to).Position - from.Position;
    }

    /// <summary>
    ///     As <see cref="EntityCoordinates.TryDistance(IEntityManager, SharedTransformSystem, EntityCoordinates, out float)"/>,
    ///         the short way round a wrapping planet.
    /// </summary>
    public bool TryDistance(EntityCoordinates a, EntityCoordinates b, out float distance)
    {
        distance = 0f;

        // As the engine's, coordinates on nothing, as an NPC's with no target yet, are no distance at all, not an error.
        if (!a.IsValid(EntityManager) || !b.IsValid(EntityManager))
            return false;

        var mapA = _transform.ToMapCoordinates(a);
        var mapB = _transform.ToMapCoordinates(b);

        if (mapA.MapId != mapB.MapId)
            return false;

        distance = Delta(mapA, mapB).Length();
        return true;
    }

    /// <summary>
    ///     As <see cref="SharedTransformSystem.InRange(EntityCoordinates, EntityCoordinates, float)"/>, the short way
    ///         round a wrapping planet.
    /// </summary>
    public bool InRange(EntityCoordinates a, EntityCoordinates b, float range)
    {
        return TryDistance(a, b, out var distance) && distance <= range;
    }

    /// <summary>
    ///     Whether <paramref name="a"/> and <paramref name="b"/> are on the same map and no further apart than
    ///         <paramref name="range"/>, itself included, the short way round a wrapping planet.
    /// </summary>
    public bool InRange(MapCoordinates a, MapCoordinates b, float range)
    {
        return a.MapId == b.MapId && Delta(a, b).LengthSquared() <= range * range;
    }

    /// <summary>
    ///     The stretches of the straight line from <paramref name="from"/> to <paramref name="to"/> on a wrapping planet,
    ///         where each really lies: <paramref name="to"/> may be past an edge, as <see cref="NearestImage"/> gives it,
    ///         and the line goes on from the opposite edge where it crosses one. On any other map, or from off the
    ///         planet, the line itself.
    /// </summary>
    public void SplitAcross(MapId mapId, Vector2 from, Vector2 to, List<(Vector2 Start, Vector2 End)> pieces)
    {
        pieces.Clear();
        var length = (to - from).Length();

        if (!TryGetWrapSize(mapId, out var size) || length == 0f)
        {
            pieces.Add((from, to));
            return;
        }

        var half = size / 2f;

        if (!new Box2(-half, half).Contains(from))
        {
            pieces.Add((from, to));
            return;
        }

        var direction = (to - from) / length;
        var start = from;
        var travelled = 0f;

        for (var i = 0; i < MaxCrossings; i++)
        {
            var exit = DistanceToExit(start, direction, half);

            if (travelled + exit >= length)
                break;

            var edge = start + direction * exit;
            pieces.Add((start, edge));
            travelled += exit;
            start = WrapOnto(edge, size, half);
        }

        pieces.Add((start, start + direction * (length - travelled)));
    }

    /// <summary>
    ///     Where to search around <paramref name="position"/> for things within <paramref name="range"/>: the position
    ///         itself, and on a wrapping planet the same spot across each edge that range reaches past, so that what
    ///         stands just across is found too. What is found there is found where it really is.
    /// </summary>
    public void SearchCentres(MapId mapId, Vector2 position, float range, List<Vector2> centres)
    {
        centres.Clear();
        centres.Add(position);

        if (!TryGetWrapSize(mapId, out var size))
            return;

        var half = size / 2f;
        var x = position.X + range > half.X ? -size.X : position.X - range < -half.X ? size.X : 0f;
        var y = position.Y + range > half.Y ? -size.Y : position.Y - range < -half.Y ? size.Y : 0f;

        if (x != 0f)
            centres.Add(position + new Vector2(x, 0f));

        if (y != 0f)
            centres.Add(position + new Vector2(0f, y));

        if (x != 0f && y != 0f)
            centres.Add(position + new Vector2(x, y));
    }

    /// <summary>
    ///     Takes the hits of a ray cast from <paramref name="origin"/> and, if it left a wrapping planet before
    ///         <paramref name="maxDistance"/>, drops what it hit past the edge and adds what it hits going on from the
    ///         opposite edge, measured from <paramref name="origin"/> all the same. Hit positions are where things
    ///         really are, on the far side. Anything else is left as it was.
    /// </summary>
    public void ContinueAcross(MapId mapId,
        Vector2 origin,
        Vector2 direction,
        float maxDistance,
        int collisionMask,
        EntityUid? ignored,
        List<RayCastResults> results)
    {
        if (mapId == MapId.Nullspace ||
            !_planetQuery.TryComp(_map.GetMapOrInvalid(mapId), out var planet) ||
            !planet.Wrap ||
            direction.LengthSquared() == 0f)
        {
            return;
        }

        var size = (Vector2) planet.Size;
        var half = size / 2f;
        var bounds = new Box2(-half, half);

        if (!bounds.Contains(origin))
            return;

        direction = direction.Normalized();
        var start = origin;
        var travelled = 0f;

        for (var i = 0; i < MaxCrossings; i++)
        {
            var exit = travelled + DistanceToExit(start, direction, half);

            if (exit >= maxDistance)
                return;

            // Past the edge, only stand-ins for what the next stretch reaches for real; a stand-in's near face lies
            //      on the edge itself, so it is no further than the way out.
            results.RemoveAll(hit => hit.Distance > exit || _proxyQuery.HasComp(hit.HitEntity));
            // From where this stretch started, on the planet: origin plus the whole way travelled has left it by a
            //      planet's width for every edge already crossed, which one wrap can't bring back.
            start = WrapOnto(start + direction * (exit - travelled), size, half);
            travelled = exit;
            var ray = new CollisionRay(start, direction, collisionMask);

            foreach (var hit in _physics.IntersectRay(mapId, ray, maxDistance - travelled, ignored, false))
            {
                results.Add(new RayCastResults(hit.Distance + travelled, hit.HitPos, hit.HitEntity));
            }
        }
    }

    /// <summary>
    ///     A point reached on an edge, brought back onto the planet across whichever edge it is on. Within
    ///         <see cref="EdgeTolerance"/> counts as on it, since a point worked out to lie on an edge can fall just short
    ///         of it, and would otherwise stay put and leave the next stretch no way out.
    /// </summary>
    private static Vector2 WrapOnto(Vector2 point, Vector2 size, Vector2 half)
    {
        if (point.X >= half.X - EdgeTolerance)
            point.X -= size.X;
        else if (point.X <= -half.X + EdgeTolerance)
            point.X += size.X;

        if (point.Y >= half.Y - EdgeTolerance)
            point.Y -= size.Y;
        else if (point.Y <= -half.Y + EdgeTolerance)
            point.Y += size.Y;

        return point;
    }

    /// <summary>
    ///     How far a ray from <paramref name="start"/>, inside a box of <paramref name="half"/> extents about the origin,
    ///         goes before it leaves.
    /// </summary>
    private static float DistanceToExit(Vector2 start, Vector2 direction, Vector2 half)
    {
        var x = direction.X > 0f ? (half.X - start.X) / direction.X
            : direction.X < 0f ? (-half.X - start.X) / direction.X
            : float.PositiveInfinity;
        var y = direction.Y > 0f ? (half.Y - start.Y) / direction.Y
            : direction.Y < 0f ? (-half.Y - start.Y) / direction.Y
            : float.PositiveInfinity;

        return MathF.Max(0f, MathF.Min(x, y));
    }
}
