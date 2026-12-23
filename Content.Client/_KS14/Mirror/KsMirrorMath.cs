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
    ///     How opaque a reflection is where it meets the thing it reflects.
    /// </summary>
    public const float Strength = 0.5f;

    /// <summary>
    ///     How much of its strength a reflection loses over the height of the thing it reflects.
    /// </summary>
    public const float Fade = 1.2f;

    /// <summary>
    ///     The least height a reflection fades out over, in metres, so that small things aren't fainter than big ones.
    /// </summary>
    public const float MinFadeHeight = 1f;

    /// <summary>
    ///     The part of a sprite that is reflected: from the floor line up to <paramref name="Top"/>.
    /// </summary>
    /// <param name="Floor">The height the sprite is mirrored about.</param>
    /// <param name="Top">The height on the sprite that the reflection ends at.</param>
    /// <param name="FloorAlpha">Opacity of the reflection at the floor line.</param>
    /// <param name="TopAlpha">Opacity of the reflection at its far end.</param>
    public readonly record struct Reflection(float Floor, float Top, float FloorAlpha, float TopAlpha)
    {
        public float Length => Top - Floor;

        /// <summary>
        ///     Where the height of a point on the sprite ends up in its reflection.
        /// </summary>
        public float Mirror(float height) => 2f * Floor - height;
    }

    public static Reflection GetReflection(float floor, float spriteTop, float opacity, float maxLength = float.PositiveInfinity)
    {
        var height = spriteTop - floor;
        if (height <= 0f)
            return new Reflection(floor, floor, 0f, 0f);

        var fadeHeight = MathF.Max(MinFadeHeight, height);
        var length = MathF.Min(MathF.Min(height, fadeHeight / Fade), maxLength);

        // In whole pixels of the sprite. The engine moves the corners of what it draws to whole pixels of the screen, which
        //     would stretch or squash a reflection that ends partway through one.
        length = MathF.Floor(length * EyeManager.PixelsPerMeter + 0.01f) / EyeManager.PixelsPerMeter;
        return new Reflection(
            floor,
            floor + length,
            Strength * opacity,
            MathF.Max(0f, Strength * opacity * (1f - Fade * length / fadeHeight)));
    }

    /// <summary>
    ///     The lowest height of a tile turned by <paramref name="rotation"/> on screen, from its middle.
    /// </summary>
    public static float GetTileFloor(Angle rotation)
        => -0.5f * (float)(Math.Abs(Math.Cos(rotation.Theta)) + Math.Abs(Math.Sin(rotation.Theta)));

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
