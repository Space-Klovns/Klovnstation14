using System.Numerics;
using Robust.Client.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Physics;

namespace Content.Client._KS14.Emissive;

/// <summary>
///     Works out what the walls hide from the eye, so <see cref="EmissiveOverlay"/> can keep the bloom from being fed by
///         pixels nobody sees: as FOV does, but before the blur rather than after it.
/// </summary>
/// <remarks>
///     A wall hides what is past its far edges, so that the wall itself is seen, which is how the engine's own FOV works.
///         Each such edge throws one shadow: the area past the edge, between the two lines from the eye through its ends.
///         The engine's FOV depth map isn't open to content.
///
///     All of it is in world space, relative to the eye.
/// </remarks>
public sealed partial class KsEmissiveSightSystem : EntitySystem
{
    /// <summary>
    ///     How far into a shadow a glow must reach to count, in metres. Something mounted on a wall ends exactly where the
    ///         wall's shadow starts.
    /// </summary>
    private const float EdgeTouchMargin = 1f / EyeManager.PixelsPerMeter;

    // Neighbouring walls' corners are worked out apart, so they can be this far from meeting.
    private const float CornerTolerance = 0.001f;

    /// <summary>
    ///     How long the walls are kept while nothing tells they changed. Covers two doors swapping at once, which leaves as
    ///         many occluders as before.
    /// </summary>
    private static readonly TimeSpan WallLifetime = TimeSpan.FromSeconds(0.25);

    // Walls are gathered this much past the bounds asked for, in metres, so walking doesn't gather them every frame.
    private const float WallQueryMargin = 1f;

    // An eye that is no further than this from where the shadows were worked out keeps them, in metres.
    private const float EyeTolerance = 0.001f;

    // As many maps as are kept: the levels of a z-level stack are each drawn every frame.
    private const int MaxKeptMaps = 6;

    // Sectors around the eye, to find the walls that others hide. A multiple of 4.
    private const int SectorCount = 256;

    // Over the most that the cosine to a direction inside a sector is above the larger of those at its ends, as a factor.
    private const float SectorCosineMargin = 1.0005f;

    [Dependency] private OccluderSystem _occluderSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    private readonly List<Entity<OccluderComponent, TransformComponent>> _occluders = [];

    // Scratch, one occluder's corners and what its edges are.
    private readonly Vector2[] _polygon = new Vector2[PhysicsConstants.MaxPolygonVertices];
    private readonly WallEdge[] _polygonEdges = new WallEdge[PhysicsConstants.MaxPolygonVertices];

    // Scratch, for joining edges that carry on from one another: which one starts and ends at a corner.
    private readonly Dictionary<EdgeEndKey, int> _edgesByStart = [];
    private readonly Dictionary<EdgeEndKey, int> _edgesByEnd = [];

    // Which way each boundary between two sectors around the eye is, one long.
    private readonly Vector2[] _sectorDirections = CreateSectorDirections();

    // Scratch, how far the eye sees in each sector at most, where one shadow spans all of it.
    private readonly float[] _sectorDistances = new float[SectorCount];

    // Scratch, the shadows that reach the glow being asked about.
    private readonly List<int> _touching = [];

    // Last used first.
    private readonly List<MapSight> _maps = [];
    private MapSight _current = new();
    private uint _lastVersion;

    /// <summary>
    ///     Starts a pass for an eye. The walls are only gathered once something asks what they hide.
    /// </summary>
    /// <param name="worldBounds">Holds every glow that will be asked about.</param>
    /// <param name="occluderStamp">Another value than the last time means the walls changed.</param>
    /// <returns>
    ///     Never 0. The same as for an earlier pass if everything <see cref="GetVisibility"/> said then still holds,
    ///         and what was partly hidden then is still in the mask, so it needn't be asked again.
    /// </returns>
    public uint Begin(MapCoordinates eyeCoordinates, Box2 worldBounds, int occluderStamp, TimeSpan now)
    {
        _current = TakeMap(eyeCoordinates.MapId);

        worldBounds = worldBounds.ExtendToContain(eyeCoordinates.Position); // whatever is in the way is between the two
        if (_current.Version == 0
            || _current.OccluderStamp != occluderStamp
            || now >= _current.WallsExpireAt
            || !_current.WallBounds.Contains(worldBounds.BottomLeft)
            || !_current.WallBounds.Contains(worldBounds.TopRight))
        {
            _current.OccluderStamp = occluderStamp;
            _current.WallsExpireAt = now + WallLifetime;
            _current.WallBounds = worldBounds.Enlarged(WallQueryMargin);
            _current.WallsGathered = false;
        }
        else if ((_current.EyePosition - eyeCoordinates.Position).LengthSquared() <= EyeTolerance * EyeTolerance)
        {
            return _current.Version;
        }

        _current.EyePosition = eyeCoordinates.Position;
        _current.ShadowsCast = false;
        _current.ShadowCount = 0;
        _current.MaskDistance = 0f;
        _current.MaskVertices.Clear();
        _current.MaskOutdated = false;
        return _current.Version = ++_lastVersion;
    }

    private MapSight TakeMap(MapId mapId)
    {
        var index = _maps.FindIndex(map => map.MapId == mapId);
        var sight = index >= 0 ? _maps[index] : new MapSight { MapId = mapId };
        if (index == 0)
            return sight;

        if (index > 0)
            _maps.RemoveAt(index);
        else if (_maps.Count == MaxKeptMaps)
            _maps.RemoveAt(MaxKeptMaps - 1);

        _maps.Insert(0, sight);
        return sight;
    }

    /// <summary>
    ///     How much of a box the eye sees. The shadows over a partly hidden one are added to this pass's mask.
    /// </summary>
    /// <param name="bounds">In the frame <paramref name="worldMatrix"/> is from.</param>
    public KsEmissiveVisibility GetVisibility(Box2 bounds, Matrix3x2 worldMatrix)
    {
        if (!_current.ShadowsCast)
            CastShadows();

        var margin = MathF.Min(EdgeTouchMargin, MathF.Min(bounds.Width, bounds.Height) / 2f);
        bounds = bounds.Enlarged(-margin);
        var glow = new Glow(Vector2.Transform(bounds.Center, worldMatrix) - _current.EyePosition,
            Vector2.TransformNormal(new Vector2(bounds.Width / 2f, 0f), worldMatrix),
            Vector2.TransformNormal(new Vector2(0f, bounds.Height / 2f), worldMatrix));

        // A shadow is what is on the inner side of three lines, so a glow wholly on the outer side of one is clear of it.
        //      Most are clear by the circle around them already.
        var radius = MathF.Sqrt(glow.HalfWidth.LengthSquared() + glow.HalfHeight.LengthSquared());
        _touching.Clear();
        var shadows = _current.Shadows;
        for (var i = 0; i < _current.ShadowCount; i++)
        {
            ref readonly var shadow = ref shadows[i];
            var past = Vector2.Dot(glow.Center, shadow.Normal) - shadow.Distance;
            if (past <= -radius)
                continue;

            var afterStart = Vector2.Dot(glow.Center, shadow.StartInward);
            if (afterStart <= -radius)
                continue;

            var beforeEnd = Vector2.Dot(glow.Center, shadow.EndInward);
            if (beforeEnd <= -radius
                || past <= -glow.GetReach(shadow.Normal)
                || afterStart <= -glow.GetReach(shadow.StartInward)
                || beforeEnd <= -glow.GetReach(shadow.EndInward))
                continue;

            _touching.Add(i);
        }

        if (_touching.Count == 0)
            return KsEmissiveVisibility.Visible;

        if (IsHidden(glow))
            return KsEmissiveVisibility.Hidden;

        foreach (var i in _touching)
        {
            _current.MaskOutdated |= !shadows[i].InMask;
            shadows[i].InMask = true;
        }

        var distance = glow.Center.Length() + radius + EdgeTouchMargin * 2f;
        if (distance > _current.MaskDistance)
        {
            _current.MaskDistance = distance;
            _current.MaskOutdated = true;
        }

        return KsEmissiveVisibility.Partial;
    }

    /// <summary>
    ///     The shadows over everything found partly hidden this pass, as a list of triangles in world space. Reused by later
    ///         passes.
    /// </summary>
    public List<Vector2> GetMask()
    {
        var vertices = _current.MaskVertices;
        if (!_current.MaskOutdated)
            return vertices;

        _current.MaskOutdated = false;
        vertices.Clear();

        // The triangles between the far points cut inside the circle those are on: by a factor of cos(45 degrees) at most,
        //      as each spans half of the shadow's angle, which is under 180.
        var farDistance = _current.MaskDistance * 1.5f;
        var eyePosition = _current.EyePosition;
        for (var i = 0; i < _current.ShadowCount; i++)
        {
            ref readonly var shadow = ref _current.Shadows[i];
            if (!shadow.InMask)
                continue;

            var startLength = shadow.Start.Length();
            var endLength = shadow.End.Length();
            var startDirection = shadow.Start / startLength;
            var endDirection = shadow.End / endLength;
            var middleDirection = startDirection + endDirection;
            middleDirection = middleDirection.LengthSquared() > 0.0001f ? Vector2.Normalize(middleDirection) : shadow.Normal;

            var start = eyePosition + shadow.Start;
            var startFar = eyePosition + startDirection * MathF.Max(farDistance, startLength);
            var middleFar = eyePosition + middleDirection * MathF.Max(farDistance, MathF.Max(startLength, endLength));
            var endFar = eyePosition + endDirection * MathF.Max(farDistance, endLength);

            AddTriangle(vertices, start, eyePosition + shadow.End, endFar);
            AddTriangle(vertices, start, endFar, middleFar);
            AddTriangle(vertices, start, middleFar, startFar);
        }

        return vertices;
    }

    private static void AddTriangle(List<Vector2> vertices, Vector2 a, Vector2 b, Vector2 c)
    {
        vertices.Add(a);
        vertices.Add(b);
        vertices.Add(c);
    }

    /// <summary>
    ///     Whether the <see cref="_touching"/> shadows cover all of a glow, together if not alone: a glow behind a row of
    ///         walls is mostly behind two of them.
    /// </summary>
    private bool IsHidden(in Glow glow)
    {
        // The box as the eye sees it, from its first direction to its last, anticlockwise.
        var first = glow.GetCorner(0);
        var last = first;
        for (var i = 1; i < 4; i++)
        {
            var corner = glow.GetCorner(i);
            if (Vector2Helpers.Cross(corner, first) > 0f)
                first = corner;
            if (Vector2Helpers.Cross(last, corner) > 0f)
                last = corner;
        }

        // An eye inside the box, or in line with it: no such order.
        if (Vector2Helpers.Cross(first, last) <= 0f)
            return false;

        // Sweep across it, from the end of one shadow that is in front of all of it to the next.
        var current = first;
        while (true)
        {
            var next = current;
            var currentTolerance = CornerTolerance * current.Length();
            var nextTolerance = currentTolerance;
            foreach (var i in _touching)
            {
                ref readonly var shadow = ref _current.Shadows[i];
                if (Vector2Helpers.Cross(shadow.Start, current) < -currentTolerance // starts after the gap would
                    || Vector2Helpers.Cross(next, shadow.End) <= nextTolerance // gets no further
                    || Vector2Helpers.Cross(current, shadow.End) <= 0f
                    || Vector2.Dot(glow.Center, shadow.Normal) - glow.GetReach(shadow.Normal) < shadow.Distance) // not past it
                    continue;

                next = shadow.End;
                nextTolerance = CornerTolerance * next.Length();
            }

            if (next == current)
                return false;

            // Past the last direction, or so far that it can't be compared by the cross product any more.
            if (Vector2Helpers.Cross(last, next) >= 0f)
                return true;

            current = next;
        }
    }

    private void GatherWalls()
    {
        _current.WallsGathered = true;
        var edges = _current.WallEdges;
        var joints = _current.WallJoints;
        edges.Clear();
        joints.Clear();
        _edgesByStart.Clear();
        _edgesByEnd.Clear();
        _occluders.Clear();
        _occluderSystem.QueryAabb(_occluders, _current.MapId, _current.WallBounds);

        foreach (var occluder in _occluders)
        {
            var polygon = occluder.Comp1.Polygon;
            var count = polygon.Length;
            if (count < 3 || count > _polygon.Length)
                continue;

            // Clockwise, which is the order OccludingEdges numbers the edges in.
            var matrix = _transformSystem.GetWorldMatrix(occluder.Comp2);
            var clockwise = GetSignedArea(polygon) < 0f;
            for (var i = 0; i < count; i++)
                _polygon[i] = Vector2.Transform(polygon[clockwise ? i : count - 1 - i], matrix);

            for (var i = 0; i < count; i++)
                _polygonEdges[i] = new WallEdge(_polygon[(i + 1) % count], _polygon[i]);

            var sharedEdges = occluder.Comp1.OccludingEdges;
            for (var i = 0; i < count; i++)
            {
                var edge = _polygonEdges[i];
                if (edge.Length <= CornerTolerance)
                    continue;

                var previous = (i + count - 1) % count;
                var next = (i + 1) % count;
                var previousShared = (sharedEdges & (1 << previous)) != 0;
                var nextShared = (sharedEdges & (1 << next)) != 0;

                // An edge against another wall. That wall is seen too if it goes on beside a side the eye sees, like the
                //      next one in a row; if not it is a second layer behind this one, and hidden.
                if ((sharedEdges & (1 << i)) != 0 && (!previousShared || !nextShared))
                {
                    joints.Add(new WallJoint(edge,
                        _polygonEdges[previousShared ? next : previous],
                        _polygonEdges[nextShared ? previous : next]));
                    continue;
                }

                AddWallEdge(edges, edge);
            }
        }

        // Those that became part of a longer one.
        edges.RemoveAll(static edge => edge.Length == 0f);
    }

    /// <summary>
    ///     Adds an edge, joined with those it carries on from and into: the shadow of a row of walls is then one, not one
    ///         for each wall.
    /// </summary>
    private void AddWallEdge(List<WallEdge> edges, WallEdge edge)
    {
        if (_edgesByEnd.Remove(new EdgeEndKey(edge.Start, edge.Normal), out var before))
        {
            edge = new WallEdge(edges[before].Start, edge.End);
            edges[before] = default;
        }

        if (_edgesByStart.Remove(new EdgeEndKey(edge.End, edge.Normal), out var after))
        {
            edge = new WallEdge(edge.Start, edges[after].End);
            edges[after] = default;
        }

        _edgesByStart[new EdgeEndKey(edge.Start, edge.Normal)] = edges.Count;
        _edgesByEnd[new EdgeEndKey(edge.End, edge.Normal)] = edges.Count;
        edges.Add(edge);
    }

    private void CastShadows()
    {
        if (!_current.WallsGathered)
            GatherWalls();

        _current.ShadowsCast = true;
        var eyePosition = _current.EyePosition;
        var maxCount = _current.WallEdges.Count + _current.WallJoints.Count;
        if (_current.Shadows.Length < maxCount)
            _current.Shadows = new Shadow[maxCount * 2];

        foreach (var edge in _current.WallEdges)
            TryCastShadow(edge, eyePosition);

        foreach (var joint in _current.WallJoints)
        {
            if (!joint.Previous.Faces(eyePosition) && !joint.Next.Faces(eyePosition))
                TryCastShadow(joint.Edge, eyePosition);
        }

        RemoveHiddenShadows();
    }

    private void TryCastShadow(in WallEdge edge, Vector2 eyePosition)
    {
        var distance = edge.Distance - Vector2.Dot(eyePosition, edge.Normal);
        if (distance * edge.Length <= CornerTolerance * CornerTolerance) // faces the eye, or is seen end on
            return;

        var start = edge.Start - eyePosition;
        var end = edge.End - eyePosition;
        var startDirection = start / start.Length();
        var endDirection = end / end.Length();
        _current.Shadows[_current.ShadowCount++] = new Shadow
        {
            Start = start,
            End = end,
            Normal = edge.Normal,
            Distance = distance,
            StartInward = new Vector2(-startDirection.Y, startDirection.X),
            EndInward = new Vector2(endDirection.Y, -endDirection.X),
            StartSector = GetSector(start),
            EndSector = GetSector(end),
        };
    }

    /// <summary>
    ///     Leaves out the shadows of walls that are themselves in shadow, which hide nothing more. In a station that is most
    ///         of them.
    /// </summary>
    private void RemoveHiddenShadows()
    {
        Array.Fill(_sectorDistances, float.PositiveInfinity);

        var shadows = _current.Shadows;
        for (var i = 0; i < _current.ShadowCount; i++)
        {
            ref readonly var shadow = ref shadows[i];
            var (first, last) = GetSectors(shadow);

            // The first and last are only partly spanned.
            for (var sector = first + 1; sector < last; sector++)
            {
                var cosine = MathF.Min(Vector2.Dot(_sectorDirections[sector % SectorCount], shadow.Normal),
                    Vector2.Dot(_sectorDirections[(sector + 1) % SectorCount], shadow.Normal));
                if (cosine <= 0f)
                    continue;

                ref var distance = ref _sectorDistances[sector % SectorCount];
                distance = MathF.Min(distance, shadow.Distance / cosine);
            }
        }

        var kept = 0;
        for (var i = 0; i < _current.ShadowCount; i++)
        {
            if (!IsWallHidden(shadows[i]))
                shadows[kept++] = shadows[i];
        }

        _current.ShadowCount = kept;
    }

    private bool IsWallHidden(in Shadow shadow)
    {
        var (first, last) = GetSectors(shadow);
        for (var sector = first; sector <= last; sector++)
        {
            var cosine = MathF.Max(Vector2.Dot(_sectorDirections[sector % SectorCount], shadow.Normal),
                Vector2.Dot(_sectorDirections[(sector + 1) % SectorCount], shadow.Normal));

            // Multiplied out: the nearest the wall comes to the eye in this sector is its distance over the cosine.
            if (_sectorDistances[sector % SectorCount] * cosine * SectorCosineMargin >= shadow.Distance)
                return false;
        }

        return true;
    }

    /// <summary>
    ///     The sectors a shadow is in, from first to last. The last can be past <see cref="SectorCount"/>.
    /// </summary>
    private static (int First, int Last) GetSectors(in Shadow shadow)
    {
        var first = (int)shadow.StartSector;
        var last = (int)shadow.EndSector;
        if (last < first)
            last += SectorCount;

        // A shadow is under half a turn, so one this wide is so narrow that rounding swapped its ends.
        return last - first > SectorCount / 2 + 1 ? (last, first + SectorCount) : (first, last);
    }

    /// <summary>
    ///     Which sector a direction is in, anticlockwise from east, and how far through it. Not quite even in angle, but
    ///         needs no trigonometry.
    /// </summary>
    private static float GetSector(Vector2 direction)
    {
        var part = direction.X / (MathF.Abs(direction.X) + MathF.Abs(direction.Y)); // 1 to the east, -1 to the west
        var sector = (direction.Y >= 0f ? 1f - part : 3f + part) * (SectorCount / 4);
        return sector >= SectorCount ? 0f : sector;
    }

    private static Vector2[] CreateSectorDirections()
    {
        var directions = new Vector2[SectorCount];
        for (var i = 0; i < SectorCount; i++)
        {
            var part = i / (SectorCount / 4f);
            var x = part <= 2f ? 1f - part : part - 3f;
            var y = 1f - MathF.Abs(x);
            directions[i] = Vector2.Normalize(new Vector2(x, part <= 2f ? y : -y));
        }

        return directions;
    }

    private static float GetSignedArea(ReadOnlySpan<Vector2> polygon)
    {
        var area = 0f;
        for (var i = 0; i < polygon.Length; i++)
            area += Vector2Helpers.Cross(polygon[i], polygon[(i + 1) % polygon.Length]);

        return area / 2f;
    }

    /// <summary>
    ///     The walls of one map, and the shadows they throw from the last eye there.
    /// </summary>
    private sealed class MapSight
    {
        public MapId MapId;

        /// <summary>
        ///     What <see cref="Begin"/> returned. 0 until the first.
        /// </summary>
        public uint Version;

        public int OccluderStamp;
        public TimeSpan WallsExpireAt;
        public Box2 WallBounds;
        public bool WallsGathered;

        /// <summary>
        ///     The edges that throw a shadow from any eye on their inner side.
        /// </summary>
        public readonly List<WallEdge> WallEdges = [];

        public readonly List<WallJoint> WallJoints = [];

        public Vector2 EyePosition;
        public bool ShadowsCast;
        public Shadow[] Shadows = []; // the first ShadowCount are in use
        public int ShadowCount;

        public float MaskDistance;
        public bool MaskOutdated;
        public readonly List<Vector2> MaskVertices = [];
    }

    /// <summary>
    ///     One edge of a wall, or of several in a row, in world space. An eye on its inner side has <see cref="Start"/> to
    ///         <see cref="End"/> anticlockwise around it.
    /// </summary>
    private readonly struct WallEdge
    {
        public readonly Vector2 Start;
        public readonly Vector2 End;

        /// <summary>
        ///     Out of the wall, one long.
        /// </summary>
        public readonly Vector2 Normal;

        /// <summary>
        ///     From the world's origin to the line it is on, along <see cref="Normal"/>.
        /// </summary>
        public readonly float Distance;

        public readonly float Length;

        public WallEdge(Vector2 start, Vector2 end)
        {
            var along = end - start;
            Start = start;
            End = end;
            Length = along.Length();
            Normal = Length > 0f ? new Vector2(along.Y, -along.X) / Length : Vector2.Zero;
            Distance = Vector2.Dot(start, Normal);
        }

        public bool Faces(Vector2 eyePosition)
        {
            return Vector2.Dot(eyePosition, Normal) > Distance;
        }
    }

    /// <summary>
    ///     An edge with another wall against it, which throws no shadow while the eye sees a side beside it: the other wall
    ///         carries on from that side. <paramref name="Previous"/> and <paramref name="Next"/> are those sides, the same
    ///         one twice if the other has a wall against it too.
    /// </summary>
    private readonly record struct WallJoint(WallEdge Edge, WallEdge Previous, WallEdge Next);

    /// <summary>
    ///     An end of an edge and the way the edge faces, to find what carries on from it. Rounded to a centimetre, as
    ///         neighbouring walls' corners are worked out apart.
    /// </summary>
    private readonly record struct EdgeEndKey(int X, int Y, int NormalX, int NormalY)
    {
        public EdgeEndKey(Vector2 corner, Vector2 normal) : this((int)MathF.Round(corner.X * 100f),
            (int)MathF.Round(corner.Y * 100f),
            (int)MathF.Round(normal.X * 100f),
            (int)MathF.Round(normal.Y * 100f))
        {
        }
    }

    /// <summary>
    ///     What one edge of a wall hides. <see cref="Start"/> to <see cref="End"/> is anticlockwise around the eye, and
    ///         everything is relative to the eye.
    /// </summary>
    private struct Shadow
    {
        public Vector2 Start;
        public Vector2 End;

        /// <summary>
        ///     Away from the eye.
        /// </summary>
        public Vector2 Normal;

        /// <summary>
        ///     From the eye to the line the edge is on.
        /// </summary>
        public float Distance;

        /// <summary>
        ///     Across the line from the eye through <see cref="Start"/>, into the shadow. One long, as the next.
        /// </summary>
        public Vector2 StartInward;

        /// <summary>
        ///     Across the line from the eye through <see cref="End"/>, into the shadow.
        /// </summary>
        public Vector2 EndInward;

        /// <summary>
        ///     The <see cref="GetSector"/> of <see cref="Start"/>, and of <see cref="End"/>.
        /// </summary>
        public float StartSector;
        public float EndSector;

        /// <summary>
        ///     Whether it is over something partly hidden.
        /// </summary>
        public bool InMask;
    }

    /// <summary>
    ///     The box being asked about, relative to the eye. The halves are vectors from its centre to two of its sides.
    /// </summary>
    private readonly record struct Glow(Vector2 Center, Vector2 HalfWidth, Vector2 HalfHeight)
    {
        /// <summary>
        ///     How far it reaches from its centre along a direction.
        /// </summary>
        public float GetReach(Vector2 direction)
        {
            return MathF.Abs(Vector2.Dot(HalfWidth, direction)) + MathF.Abs(Vector2.Dot(HalfHeight, direction));
        }

        public Vector2 GetCorner(int index)
        {
            return Center + ((index & 1) == 0 ? HalfWidth : -HalfWidth) + ((index & 2) == 0 ? HalfHeight : -HalfHeight);
        }
    }
}

/// <summary>
///     How much of a glow the eye sees past the walls.
/// </summary>
public enum KsEmissiveVisibility : byte
{
    Hidden,

    /// <summary>
    ///     Some of it is hidden, or may be: it needs <see cref="KsEmissiveSightSystem.GetMask"/>.
    /// </summary>
    Partial,

    Visible,
}
