using System.Numerics;
using Robust.Client.Graphics;

namespace Content.Client._KS14.Mirror;

/// <summary>
///     The geometry of <see cref="KsMirrorOverlay"/>, apart from it so that it can be tested without a renderer.
/// </summary>
/// <remarks>
///     Everything here is in view space: metres from the middle of the view, turned with the eye, so X is right and Y
///         is up on screen whatever the grid, the eye and the entity are turned by.
/// </remarks>
public static class KsMirrorMath
{
    /// <summary>
    ///     How much of its strength a reflection loses over the height of the thing it reflects.
    /// </summary>
    public const float Fade = 1.2f;

    /// <summary>
    ///     The least height a reflection fades out over, in metres, so that small things aren't fainter than big ones.
    /// </summary>
    public const float MinFadeHeight = 1f;

    /// <summary>
    ///     An edge this close to upright on screen, by the cosine of its slope, shows no reflection worth drawing.
    /// </summary>
    private const float MinEdgeCosine = 0.03f;

    /// <summary>
    ///     How a sprite is mirrored: each column of it about the point of a line right below, up to a certain height
    ///         above that line.
    /// </summary>
    /// <param name="Foot">A point of the line the sprite is mirrored about.</param>
    /// <param name="Slope">Slope of that line. Level for all but the edges of turned tiles.</param>
    /// <param name="Length">How much of the sprite's height is reflected, from <paramref name="Lift"/> up.</param>
    /// <param name="FloorAlpha">Opacity of the reflection at the sprite's lowest point.</param>
    /// <param name="TopAlpha">Opacity of the reflection at its far end.</param>
    /// <param name="Left">What is further left isn't mirrored about this line.</param>
    /// <param name="Right">What is further right isn't mirrored about this line.</param>
    /// <param name="Lift">
    ///     How far above the line the sprite's lowest point is, for what is in the air. Its reflection is as far below it.
    /// </param>
    public readonly record struct Reflection(
        Vector2 Foot,
        float Slope,
        float Length,
        float FloorAlpha,
        float TopAlpha,
        float Left = float.NegativeInfinity,
        float Right = float.PositiveInfinity,
        float Lift = 0f)
    {
        /// <summary>
        ///     How far below the line the reflection ends.
        /// </summary>
        public float Reach => Lift + Length;

        public float GetFloor(float x) => Slope == 0f ? Foot.Y : Foot.Y + (x - Foot.X) * Slope;

        public float GetHeight(Vector2 point) => point.Y - GetFloor(point.X);

        /// <summary>
        ///     Where a point on the sprite ends up in its reflection.
        /// </summary>
        public Vector2 Mirror(Vector2 point) => new(point.X, 2f * GetFloor(point.X) - point.Y);

        /// <summary>
        ///     Opacity of the reflection of what is at a height above the line.
        /// </summary>
        public float GetAlpha(float height) => Length <= 0f ? 0f : MathHelper.Lerp(FloorAlpha, TopAlpha, Math.Clamp((height - Lift) / Length, 0f, 1f));
    }

    /// <param name="height">Height of the sprite above the line.</param>
    public static Reflection GetReflection(Vector2 foot, float height, float opacity, float slope = 0f)
    {
        if (height <= 0f)
            return new Reflection(foot, slope, 0f, 0f, 0f);

        var fadeHeight = MathF.Max(MinFadeHeight, height);
        var length = MathF.Min(height, fadeHeight / Fade);

        // In whole pixels of the sprite. The engine moves the corners of what it draws to whole pixels of the screen, which
        //     would stretch or squash a reflection that ends partway through one.
        length = MathF.Floor(length * EyeManager.PixelsPerMeter + 0.01f) / EyeManager.PixelsPerMeter;
        return new Reflection(foot, slope, length, opacity, MathF.Max(0f, opacity * (1f - Fade * length / fadeHeight)));
    }

    /// <summary>
    ///     An edge of a tile that faces down the screen.
    /// </summary>
    /// <param name="Side">Which one: 0 is the tile's own south, and then counterclockwise.</param>
    /// <param name="Rotation">What turns south into the way the edge faces on screen.</param>
    /// <param name="Slope">Slope of the edge on screen.</param>
    public readonly record struct LowerEdge(int Side, Angle Rotation, float Slope)
    {
        /// <summary>
        ///     Where the tile on the other side of this edge is, on the grid.
        /// </summary>
        public Vector2i Neighbour => Side switch
        {
            0 => new Vector2i(0, -1),
            1 => new Vector2i(1, 0),
            2 => new Vector2i(0, 1),
            _ => new Vector2i(-1, 0),
        };

        /// <param name="center">Middle of the tile.</param>
        /// <param name="distance">How far from it the edge is.</param>
        public Vector2 GetFoot(Vector2 center, float distance) => center + Rotation.RotateVec(new Vector2(0f, -distance));
    }

    /// <summary>
    ///     The edges a tile turned by <paramref name="rotation"/> has at its bottom on screen: one if it's square to the
    ///         screen, otherwise two.
    /// </summary>
    /// <param name="edges">Room for two.</param>
    /// <returns>How many there are.</returns>
    public static int GetLowerEdges(Angle rotation, LowerEdge[] edges)
    {
        var count = 0;
        for (var side = 0; side < 4 && count < 2; side++)
        {
            var edgeRotation = new Angle(rotation.Theta + side * Math.PI / 2);
            var cosine = Math.Cos(edgeRotation.Theta);
            if (cosine > MinEdgeCosine)
                edges[count++] = new LowerEdge(side, edgeRotation, (float)(Math.Sin(edgeRotation.Theta) / cosine));
        }

        return count;
    }

    /// <summary>
    ///     Splits a tile between the reflections in its two lower edges, at the corner where these meet: each column of
    ///         it is mirrored about the edge that is under it.
    /// </summary>
    public static void SplitAtCorner(ref Reflection a, ref Reflection b)
    {
        var x = (b.GetFloor(0f) - a.GetFloor(0f)) / (a.Slope - b.Slope);
        if (a.Slope < b.Slope)
        {
            a = a with { Right = x };
            b = b with { Left = x };
        }
        else
        {
            a = a with { Left = x };
            b = b with { Right = x };
        }
    }

    /// <summary>
    ///     Cuts a convex shape down to the part of it that a reflection shows.
    /// </summary>
    public sealed class Clipper
    {
        // Each cut adds at most one corner. Clip makes four, and more room is made for what HideBelow makes.
        private Vector2[] _points = new Vector2[12];
        private Vector2[] _cut = new Vector2[12];
        private float[] _distances = new float[12];

        /// <summary>
        ///     The corners <see cref="Clip"/> and <see cref="HideBelow"/> left, in order.
        /// </summary>
        public Vector2[] Points => _points;

        /// <param name="corners">Up to eight.</param>
        /// <returns>How many corners are left, in <see cref="Points"/>.</returns>
        public int Clip(Vector2[] corners, in Reflection reflection)
        {
            Array.Copy(corners, _points, corners.Length);
            var count = corners.Length;

            // Where a*x + b*y + c is above zero.
            var floor = reflection.GetFloor(0f);
            Cut(ref count, new Vector2(-reflection.Slope, 1f), -(floor + reflection.Lift));
            Cut(ref count, new Vector2(reflection.Slope, -1f), floor + reflection.Reach);
            if (float.IsFinite(reflection.Left))
                Cut(ref count, new Vector2(1f, 0f), -reflection.Left);
            if (float.IsFinite(reflection.Right))
                Cut(ref count, new Vector2(-1f, 0f), reflection.Right);

            return count < 3 ? 0 : count;
        }

        /// <summary>
        ///     Cuts what <see cref="Clip"/> left down to what is reflected above a line, i.e. between the thing and a wall.
        /// </summary>
        /// <param name="count">How many corners there were.</param>
        /// <returns>How many are left.</returns>
        public int HideBelow(int count, in WallTop wall, in Reflection reflection)
        {
            Cut(ref count, new Vector2(2f * reflection.Slope - wall.Slope, -1f), 2f * reflection.GetFloor(0f) - wall.GetHeight(0f));
            return count < 3 ? 0 : count;
        }

        private void Cut(ref int count, Vector2 normal, float offset)
        {
            const float epsilon = 0.0001f;

            if (count + 1 > _points.Length)
            {
                Array.Resize(ref _points, count * 2);
                Array.Resize(ref _cut, count * 2);
                Array.Resize(ref _distances, count * 2);
            }

            var anyOutside = false;
            for (var i = 0; i < count; i++)
            {
                _distances[i] = Vector2.Dot(_points[i], normal) + offset;
                anyOutside |= _distances[i] < -epsilon;
            }

            if (!anyOutside)
                return;

            var kept = 0;
            for (var i = 0; i < count; i++)
            {
                var next = (i + 1) % count;
                var inside = _distances[i] >= -epsilon;
                if (inside)
                    _cut[kept++] = _points[i];

                if (inside != _distances[next] >= -epsilon)
                    _cut[kept++] = Vector2.Lerp(_points[i], _points[next], Math.Clamp(_distances[i] / (_distances[i] - _distances[next]), 0f, 1f));
            }

            (_points, _cut) = (_cut, _points);
            count = kept;
        }
    }

    /// <summary>
    ///     An edge of a wall that faces up the screen. Nothing above it is seen in the floor below it.
    /// </summary>
    public readonly record struct WallTop(Vector2 Left, Vector2 Right)
    {
        public float Slope => (Right.Y - Left.Y) / (Right.X - Left.X);

        public float GetHeight(float x) => Left.Y + (x - Left.X) * Slope;
    }

    /// <summary>
    ///     What the walls keep from being reflected. A reflection shows each column of a thing straight down-screen of it,
    ///         so a wall hides it in what is straight down-screen of the wall, as long as the wall is on the way there.
    /// </summary>
    public sealed class WallShadows
    {
        /// <summary>
        ///     How far a wall may reach past where a thing stands and still be below it, in metres.
        /// </summary>
        public const float Tolerance = 0.005f;

        /// <summary>
        ///     The least width of a wall that is worth cutting a reflection for, in metres.
        /// </summary>
        private const float MinWidth = 0.01f;

        private readonly List<WallTop> _walls = [];
        private readonly Occupancy _wallCells = new();

        // Scratch, the walls that hide something of one reflection, and where each of these starts and ends to.
        private readonly List<WallTop> _hiding = [];
        private readonly List<float> _ends = [];

        /// <summary>
        ///     The columns <see cref="Split"/> cut the reflection into, from left to right.
        /// </summary>
        public readonly List<Part> Parts = [];

        /// <summary>
        ///     The walls that <see cref="Part"/> refers to.
        /// </summary>
        public readonly List<WallTop> PartWalls = [];

        /// <param name="bounds">Holds every reflection, and everything between one and what it's of.</param>
        public void Reset(Box2 bounds)
        {
            _walls.Clear();
            _wallCells.Reset(bounds);
        }

        /// <param name="polygon">Convex, in either order.</param>
        /// <param name="matrix">From the frame of the polygon to view space.</param>
        public void Add(ReadOnlySpan<Vector2> polygon, in Matrix3x2 matrix)
        {
            var center = Vector2.Zero;
            foreach (var corner in polygon)
                center += corner;

            center = Vector2.Transform(center / polygon.Length, matrix);

            var previous = Vector2.Transform(polygon[^1], matrix);
            foreach (var corner in polygon)
            {
                var next = Vector2.Transform(corner, matrix);
                var top = previous.X < next.X ? new WallTop(previous, next) : new WallTop(next, previous);
                previous = next;
                if (top.Right.X - top.Left.X < MinWidth || top.GetHeight(center.X) <= center.Y)
                    continue;

                _walls.Add(top);
                _wallCells.Mark(new Box2(top.Left.X, MathF.Min(top.Left.Y, top.Right.Y), top.Right.X, MathF.Max(top.Left.Y, top.Right.Y)));
            }
        }

        /// <summary>
        ///     Splits a reflection into columns that each have the same walls in the way, in <see cref="Parts"/>.
        /// </summary>
        /// <param name="stand">
        ///     A point of the line that the thing stands on. What isn't wholly below that line, like the wall that a thing
        ///         hangs on, isn't between the thing and the floor that reflects it.
        /// </param>
        /// <param name="slope">Slope of that line.</param>
        /// <param name="left">Left end of the reflection.</param>
        /// <param name="right">Right end of the reflection.</param>
        /// <returns>False if no wall hides any of it. There are no parts then.</returns>
        public bool Split(in Reflection reflection, Vector2 stand, float slope, float left, float right)
        {
            Parts.Clear();
            PartWalls.Clear();
            if (_walls.Count == 0 || right - left < MinWidth)
                return false;

            var standLine = new WallTop(stand, stand + new Vector2(1f, slope));
            var bottom = MathF.Min(reflection.GetFloor(left), reflection.GetFloor(right)) - reflection.Reach;
            var top = MathF.Max(standLine.GetHeight(left), standLine.GetHeight(right));
            if (bottom >= top || !_wallCells.Overlaps(new Box2(left, bottom, right, top)))
                return false;

            _hiding.Clear();
            foreach (var wall in _walls)
            {
                var start = MathF.Max(left, wall.Left.X);
                var end = MathF.Min(right, wall.Right.X);
                if (end - start < MinWidth)
                    continue;

                // Only as much of it as is below where the thing stands.
                var startDepth = standLine.GetHeight(start) + Tolerance - wall.GetHeight(start);
                var endDepth = standLine.GetHeight(end) + Tolerance - wall.GetHeight(end);
                if (startDepth < 0f && endDepth < 0f)
                    continue;

                if (startDepth < 0f || endDepth < 0f)
                {
                    var crossing = MathHelper.Lerp(start, end, startDepth / (startDepth - endDepth));
                    if (startDepth < 0f)
                        start = crossing;
                    else
                        end = crossing;

                    if (end - start < MinWidth)
                        continue;
                }

                // The reflection doesn't get as far as this wall.
                if (wall.GetHeight(start) <= reflection.GetFloor(start) - reflection.Reach &&
                    wall.GetHeight(end) <= reflection.GetFloor(end) - reflection.Reach)
                    continue;

                _hiding.Add(new WallTop(new Vector2(start, wall.GetHeight(start)), new Vector2(end, wall.GetHeight(end))));
            }

            if (_hiding.Count == 0)
                return false;

            _ends.Clear();
            _ends.Add(left);
            _ends.Add(right);
            foreach (var wall in _hiding)
            {
                _ends.Add(wall.Left.X);
                _ends.Add(wall.Right.X);
            }

            _ends.Sort();
            for (var i = 1; i < _ends.Count; i++)
            {
                var start = _ends[i - 1];
                var end = _ends[i];
                if (end - start < 0.0001f)
                    continue;

                var middle = (start + end) / 2f;
                var firstWall = PartWalls.Count;
                foreach (var wall in _hiding)
                {
                    if (wall.Left.X < middle && wall.Right.X > middle)
                        PartWalls.Add(wall);
                }

                Parts.Add(new Part(start, end, firstWall, PartWalls.Count - firstWall));
            }

            return true;
        }

        /// <param name="FirstWall">The first of the walls that hide some of it, in <see cref="PartWalls"/>.</param>
        public readonly record struct Part(float Left, float Right, int FirstWall, int WallCount);
    }

    /// <summary>
    ///     The lowest height any of <paramref name="points"/> has once transformed by <paramref name="matrix"/>.
    /// </summary>
    public static float GetLowest(Vector2[] points, in Matrix3x2 matrix)
    {
        var lowest = float.PositiveInfinity;
        foreach (var point in points)
            lowest = MathF.Min(lowest, point.X * matrix.M12 + point.Y * matrix.M22 + matrix.M32);

        return lowest;
    }

    /// <summary>
    ///     The matrix the engine draws a layer of a sprite with, before the layer's own, as in
    ///         <c>SpriteSystem.RenderSprite</c>. In view space there is no eye rotation left to undo.
    /// </summary>
    /// <param name="screenRotation">Rotation of the entity on screen, i.e. its world rotation plus the eye's.</param>
    public static Matrix3x2 GetSpriteMatrix(
        in Matrix3x2 spriteLocalMatrix,
        Vector2 viewPosition,
        Angle screenRotation,
        bool noRotation,
        bool snapCardinals)
    {
        var rotation = screenRotation.Reduced().FlipPositive();
        if (noRotation)
            rotation = Angle.Zero;
        else if (snapCardinals)
            rotation -= rotation.RoundToCardinalAngle();

        return Matrix3x2.Multiply(spriteLocalMatrix, Matrix3Helpers.CreateTransform(viewPosition, rotation));
    }

    /// <summary>
    ///     The convex hull of the pixels <paramref name="isOpaque"/> (frame, x, y from the top left) holds for in any
    ///         frame, in metres from the middle of the image, Y up. Empty if there are none.
    /// </summary>
    public static Vector2[] BuildOpaqueHull(Vector2i size, int frames, Func<int, int, int, bool> isOpaque)
    {
        var points = new List<Vector2>();
        for (var y = 0; y < size.Y; y++)
        {
            var left = int.MaxValue;
            var right = -1;
            for (var frame = 0; frame < frames; frame++)
            {
                for (var x = 0; x < size.X; x++)
                {
                    if (!isOpaque(frame, x, y))
                        continue;

                    left = Math.Min(left, x);
                    right = Math.Max(right, x);
                }
            }

            if (right < 0)
                continue;

            points.Add(new Vector2(left, y));
            points.Add(new Vector2(left, y + 1));
            points.Add(new Vector2(right + 1, y));
            points.Add(new Vector2(right + 1, y + 1));
        }

        if (points.Count == 0)
            return [];

        points.Sort(static (a, b) => a.X != b.X ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y));

        // Andrew's monotone chain: the lower half left to right, then the upper half back again.
        var hull = new List<Vector2>();
        AddHalf(points, hull);
        points.Reverse();
        AddHalf(points, hull);

        var result = new Vector2[hull.Count];
        for (var i = 0; i < result.Length; i++)
            result[i] = new Vector2(hull[i].X - size.X / 2f, size.Y / 2f - hull[i].Y) / EyeManager.PixelsPerMeter;

        return result;

        static void AddHalf(List<Vector2> points, List<Vector2> hull)
        {
            var start = hull.Count;
            foreach (var point in points)
            {
                while (hull.Count >= start + 2 && Cross(hull[^2], hull[^1], point) <= 0f)
                    hull.RemoveAt(hull.Count - 1);

                hull.Add(point);
            }

            // The other half starts with it.
            hull.RemoveAt(hull.Count - 1);
        }

        static float Cross(Vector2 origin, Vector2 a, Vector2 b)
            => (a.X - origin.X) * (b.Y - origin.Y) - (a.Y - origin.Y) * (b.X - origin.X);
    }

    /// <summary>
    ///     The corners of an image that has no known pixels, in the form <see cref="BuildOpaqueHull"/> gives them.
    /// </summary>
    public static Vector2[] BuildFullHull(Vector2i size)
        => BuildOpaqueHull(size, 1, static (_, _, _) => true);

    /// <summary>
    ///     Packs boxes into rows, in the order they come. The width is fixed and the height grows up to a limit.
    /// </summary>
    public struct ShelfPacker(int width, int maxHeight)
    {
        private int _x;
        private int _y;
        private int _rowHeight;

        /// <summary>
        ///     Height of everything packed so far.
        /// </summary>
        public readonly int UsedHeight => _y + _rowHeight;

        /// <returns>False if the box doesn't fit any more.</returns>
        public bool TryPack(Vector2i size, out Vector2i position)
        {
            position = default;
            if (size.X > width)
                return false;

            var x = _x;
            var y = _y;
            var rowHeight = _rowHeight;
            if (x + size.X > width)
            {
                x = 0;
                y += rowHeight;
                rowHeight = 0;
            }

            if (y + size.Y > maxHeight)
                return false;

            position = new Vector2i(x, y);
            _x = x + size.X;
            _y = y;
            _rowHeight = Math.Max(rowHeight, size.Y);
            return true;
        }
    }

    /// <summary>
    ///     Which square metres of the view something covers. Answers "could these overlap" without comparing pairs, and
    ///         may say yes to things up to a metre apart.
    /// </summary>
    public sealed class Occupancy
    {
        private bool[] _cells = [];
        private Vector2 _origin;
        private int _width;
        private int _height;

        public void Reset(Box2 bounds)
        {
            _origin = bounds.BottomLeft;
            _width = (int)MathF.Ceiling(bounds.Width) + 1;
            _height = (int)MathF.Ceiling(bounds.Height) + 1;

            var count = _width * _height;
            if (_cells.Length < count)
                _cells = new bool[count];
            else
                Array.Clear(_cells, 0, count);
        }

        public void Mark(Box2 box)
        {
            if (!TryGetRange(box, out var left, out var bottom, out var right, out var top))
                return;

            for (var y = bottom; y <= top; y++)
                Array.Fill(_cells, true, y * _width + left, right - left + 1);
        }

        public bool Overlaps(Box2 box)
        {
            if (!TryGetRange(box, out var left, out var bottom, out var right, out var top))
                return false;

            for (var y = bottom; y <= top; y++)
            {
                for (var x = left; x <= right; x++)
                {
                    if (_cells[y * _width + x])
                        return true;
                }
            }

            return false;
        }

        private bool TryGetRange(Box2 box, out int left, out int bottom, out int right, out int top)
        {
            left = Math.Max(0, (int)MathF.Floor(box.Left - _origin.X));
            bottom = Math.Max(0, (int)MathF.Floor(box.Bottom - _origin.Y));
            right = Math.Min(_width - 1, (int)MathF.Floor(box.Right - _origin.X));
            top = Math.Min(_height - 1, (int)MathF.Floor(box.Top - _origin.Y));
            return left <= right && bottom <= top;
        }
    }
}
