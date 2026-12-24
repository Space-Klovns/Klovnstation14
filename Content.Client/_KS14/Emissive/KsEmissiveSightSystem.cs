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

    [Dependency] private OccluderSystem _occluderSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    private readonly List<Entity<OccluderComponent, TransformComponent>> _occluders = [];
    private readonly List<Shadow> _shadows = [];
    private readonly List<Vector2> _maskVertices = [];

    // Scratch, one occluder's edges and one glow's corners.
    private readonly Vector2[] _polygon = new Vector2[PhysicsConstants.MaxPolygonVertices];
    private readonly Vector2[] _corners = new Vector2[4];

    private MapId _mapId;
    private Box2 _worldBounds;
    private Vector2 _eyePosition;
    private float _maskDistance;
    private bool _gathered;

    /// <summary>
    ///     Starts a pass for an eye. The walls are only gathered once something asks what they hide.
    /// </summary>
    /// <param name="worldBounds">Holds every glow that will be asked about.</param>
    public void Begin(MapCoordinates eyeCoordinates, Box2 worldBounds)
    {
        _mapId = eyeCoordinates.MapId;
        _eyePosition = eyeCoordinates.Position;
        _worldBounds = worldBounds.ExtendToContain(_eyePosition); // whatever is in the way is between the two
        _maskDistance = 0f;
        _gathered = false;
        _shadows.Clear();
    }

    /// <summary>
    ///     How much of a box the eye sees. The shadows over a partly hidden one are added to this pass's mask.
    /// </summary>
    /// <param name="bounds">In the frame <paramref name="worldMatrix"/> is from.</param>
    public KsEmissiveVisibility GetVisibility(Box2 bounds, Matrix3x2 worldMatrix)
    {
        if (!_gathered)
            GatherShadows();

        var margin = MathF.Min(EdgeTouchMargin, MathF.Min(bounds.Width, bounds.Height) / 2f);
        bounds = bounds.Enlarged(-margin);
        _corners[0] = Vector2.Transform(bounds.BottomLeft, worldMatrix) - _eyePosition;
        _corners[1] = Vector2.Transform(bounds.BottomRight, worldMatrix) - _eyePosition;
        _corners[2] = Vector2.Transform(bounds.TopRight, worldMatrix) - _eyePosition;
        _corners[3] = Vector2.Transform(bounds.TopLeft, worldMatrix) - _eyePosition;

        var touched = false;
        foreach (var shadow in _shadows)
        {
            if (!Touches(shadow))
                continue;

            touched = true;
            break;
        }

        if (!touched)
            return KsEmissiveVisibility.Visible;

        if (IsHidden())
            return KsEmissiveVisibility.Hidden;

        for (var i = 0; i < _shadows.Count; i++)
        {
            var shadow = _shadows[i];
            if (!shadow.InMask && Touches(shadow))
                _shadows[i] = shadow with { InMask = true };
        }

        foreach (var corner in _corners)
            _maskDistance = MathF.Max(_maskDistance, corner.Length() + EdgeTouchMargin * 2f);

        return KsEmissiveVisibility.Partial;
    }

    /// <summary>
    ///     The shadows over everything found partly hidden this pass, as a list of triangles in world space. Reused by the
    ///         next call.
    /// </summary>
    public List<Vector2> GetMask()
    {
        _maskVertices.Clear();

        // The triangles between the far points cut inside the circle those are on: by a factor of cos(45 degrees) at most,
        //      as each spans half of the shadow's angle, which is under 180.
        var farDistance = _maskDistance * 1.5f;
        foreach (var shadow in _shadows)
        {
            if (!shadow.InMask)
                continue;

            var startDirection = Vector2.Normalize(shadow.Start);
            var endDirection = Vector2.Normalize(shadow.End);
            var middleDirection = startDirection + endDirection;
            middleDirection = middleDirection.LengthSquared() > 0.0001f ? Vector2.Normalize(middleDirection) : shadow.Normal;

            var start = _eyePosition + shadow.Start;
            var startFar = _eyePosition + startDirection * MathF.Max(farDistance, shadow.Start.Length());
            var middleFar = _eyePosition + middleDirection * MathF.Max(farDistance, MathF.Max(shadow.Start.Length(), shadow.End.Length()));
            var endFar = _eyePosition + endDirection * MathF.Max(farDistance, shadow.End.Length());

            AddTriangle(start, _eyePosition + shadow.End, endFar);
            AddTriangle(start, endFar, middleFar);
            AddTriangle(start, middleFar, startFar);
        }

        return _maskVertices;
    }

    private void AddTriangle(Vector2 a, Vector2 b, Vector2 c)
    {
        _maskVertices.Add(a);
        _maskVertices.Add(b);
        _maskVertices.Add(c);
    }

    /// <summary>
    ///     Whether <see cref="_corners"/> may reach into a shadow. Never misses one that does.
    /// </summary>
    private bool Touches(in Shadow shadow)
    {
        // A shadow is what is on the inner side of three lines, so a box wholly on the outer side of one is clear of it.
        var past = false;
        var afterStart = false;
        var beforeEnd = false;
        foreach (var corner in _corners)
        {
            past |= Vector2.Dot(corner, shadow.Normal) > shadow.Distance;
            afterStart |= Vector2Helpers.Cross(shadow.Start, corner) > 0f;
            beforeEnd |= Vector2Helpers.Cross(corner, shadow.End) > 0f;
        }

        return past && afterStart && beforeEnd;
    }

    /// <summary>
    ///     Whether shadows cover all of <see cref="_corners"/>, together if not alone: a glow behind a row of walls is
    ///         mostly behind two of them.
    /// </summary>
    private bool IsHidden()
    {
        // The box as the eye sees it, from its first direction to its last, anticlockwise.
        var first = _corners[0];
        var last = _corners[0];
        foreach (var corner in _corners)
        {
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
            foreach (var shadow in _shadows)
            {
                if (Vector2Helpers.Cross(shadow.Start, current) < -CornerTolerance * current.Length() // starts after the gap would
                    || Vector2Helpers.Cross(next, shadow.End) <= CornerTolerance * next.Length() // gets no further
                    || Vector2Helpers.Cross(current, shadow.End) <= 0f
                    || !IsPast(shadow))
                    continue;

                next = shadow.End;
            }

            if (next == current)
                return false;

            // Past the last direction, or so far that it can't be compared by the cross product any more.
            if (Vector2Helpers.Cross(last, next) >= 0f)
                return true;

            current = next;
        }
    }

    private bool IsPast(in Shadow shadow)
    {
        foreach (var corner in _corners)
        {
            if (Vector2.Dot(corner, shadow.Normal) < shadow.Distance)
                return false;
        }

        return true;
    }

    private void GatherShadows()
    {
        _gathered = true;
        _occluders.Clear();
        _occluderSystem.QueryAabb(_occluders, _mapId, _worldBounds);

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
                _polygon[i] = Vector2.Transform(polygon[clockwise ? i : count - 1 - i], matrix) - _eyePosition;

            var sharedEdges = occluder.Comp1.OccludingEdges;
            for (var i = 0; i < count; i++)
            {
                var start = _polygon[(i + 1) % count];
                var end = _polygon[i];
                if (Vector2Helpers.Cross(start, end) <= CornerTolerance * CornerTolerance) // faces the eye, or is seen end on
                    continue;

                // An edge against another wall. That wall is seen too if it goes on beside a side the eye sees, like the
                //      next one in a row; if not it is a second layer behind this one, and hidden.
                if ((sharedEdges & (1 << i)) != 0
                    && (IsSeenSide((i + count - 1) % count, count, sharedEdges) || IsSeenSide((i + 1) % count, count, sharedEdges)))
                    continue;

                var normal = end - start;
                normal = Vector2.Normalize(new Vector2(normal.Y, -normal.X)); // away from the eye
                _shadows.Add(new Shadow(start, end, normal, Vector2.Dot(start, normal), InMask: false));
            }
        }
    }

    /// <summary>
    ///     Whether an edge of <see cref="_polygon"/> faces the eye with no wall against it.
    /// </summary>
    private bool IsSeenSide(int edge, int count, byte sharedEdges)
    {
        return (sharedEdges & (1 << edge)) == 0 && Vector2Helpers.Cross(_polygon[edge], _polygon[(edge + 1) % count]) > 0f;
    }

    private static float GetSignedArea(ReadOnlySpan<Vector2> polygon)
    {
        var area = 0f;
        for (var i = 0; i < polygon.Length; i++)
            area += Vector2Helpers.Cross(polygon[i], polygon[(i + 1) % polygon.Length]);

        return area / 2f;
    }

    /// <summary>
    ///     What one edge of a wall hides. <paramref name="Start"/> to <paramref name="End"/> is anticlockwise around the
    ///         eye, and everything is relative to the eye.
    /// </summary>
    /// <param name="Normal">Away from the eye.</param>
    /// <param name="Distance">From the eye to the line the edge is on.</param>
    /// <param name="InMask">Whether it is over something partly hidden.</param>
    private readonly record struct Shadow(Vector2 Start, Vector2 End, Vector2 Normal, float Distance, bool InMask);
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
