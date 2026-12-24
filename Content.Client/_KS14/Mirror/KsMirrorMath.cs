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
    /// <param name="Length">The height above the line that the reflection ends at.</param>
    /// <param name="FloorAlpha">Opacity of the reflection at the line.</param>
    /// <param name="TopAlpha">Opacity of the reflection at its far end.</param>
    /// <param name="Left">What is further left isn't mirrored about this line.</param>
    /// <param name="Right">What is further right isn't mirrored about this line.</param>
    public readonly record struct Reflection(
        Vector2 Foot,
        float Slope,
        float Length,
        float FloorAlpha,
        float TopAlpha,
        float Left = float.NegativeInfinity,
        float Right = float.PositiveInfinity)
    {
        public float GetFloor(float x) => Slope == 0f ? Foot.Y : Foot.Y + (x - Foot.X) * Slope;

        public float GetHeight(Vector2 point) => point.Y - GetFloor(point.X);

        /// <summary>
        ///     Where a point on the sprite ends up in its reflection.
        /// </summary>
        public Vector2 Mirror(Vector2 point) => new(point.X, 2f * GetFloor(point.X) - point.Y);

        /// <summary>
        ///     Opacity of the reflection of what is at a height above the line.
        /// </summary>
        public float GetAlpha(float height) => Length <= 0f ? 0f : MathHelper.Lerp(FloorAlpha, TopAlpha, Math.Clamp(height / Length, 0f, 1f));
    }

    /// <param name="height">Height of the sprite above the line.</param>
    public static Reflection GetReflection(Vector2 foot, float height, float opacity, float maxLength = float.PositiveInfinity, float slope = 0f)
    {
        if (height <= 0f)
            return new Reflection(foot, slope, 0f, 0f, 0f);

        var fadeHeight = MathF.Max(MinFadeHeight, height);
        var length = MathF.Min(MathF.Min(height, fadeHeight / Fade), maxLength);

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
        // Each of the four cuts adds at most one corner.
        private Vector2[] _points = new Vector2[12];
        private Vector2[] _cut = new Vector2[12];
        private float[] _distances = new float[12];

        /// <summary>
        ///     The corners <see cref="Clip"/> left, in order.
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
            Cut(ref count, new Vector2(-reflection.Slope, 1f), -floor);
            Cut(ref count, new Vector2(reflection.Slope, -1f), floor + reflection.Length);
            if (float.IsFinite(reflection.Left))
                Cut(ref count, new Vector2(1f, 0f), -reflection.Left);
            if (float.IsFinite(reflection.Right))
                Cut(ref count, new Vector2(-1f, 0f), reflection.Right);

            return count < 3 ? 0 : count;
        }

        private void Cut(ref int count, Vector2 normal, float offset)
        {
            const float epsilon = 0.0001f;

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
