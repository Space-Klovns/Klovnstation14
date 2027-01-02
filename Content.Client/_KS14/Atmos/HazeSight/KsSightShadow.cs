using System.Numerics;

namespace Content.Client._KS14.Atmos.HazeSight;

/// <summary>
///     The shadow a convex shape casts, as if whatever is looked at shone: from in it, that is out of sight.
/// </summary>
public static class KsSightShadow
{
    /// <summary>
    ///     How far an eye is from the shadow.
    /// </summary>
    /// <param name="corners">Of the shape, counterclockwise.</param>
    /// <param name="point">What is looked at.</param>
    /// <returns>0 in the shadow, or if the point is in the shape.</returns>
    public static float Distance(ReadOnlySpan<Vector2> corners, Vector2 point, Vector2 eye)
    {
        // The shape's outermost corners on both sides, seen from the point.
        var left = corners[0] - point;
        var right = left;
        var isPointOutside = false;
        var isEyeBefore = false;
        var previous = corners[^1];
        foreach (var corner in corners)
        {
            var arm = corner - point;
            if (Cross(left, arm) > 0f)
                left = arm;

            if (Cross(right, arm) < 0f)
                right = arm;

            var side = corner - previous;
            if (Cross(side, point - previous) < 0f)
            {
                isPointOutside = true;
                isEyeBefore |= Cross(side, eye - previous) < 0f;
            }

            previous = corner;
        }

        var eyeArm = eye - point;
        if (!isPointOutside || !isEyeBefore && Cross(right, eyeArm) >= 0f && Cross(eyeArm, left) >= 0f)
            return 0f;

        return MathF.Min(DistanceToEdge(left, eyeArm), DistanceToEdge(right, eyeArm));
    }

    /// <summary>
    ///     How far an eye is from the line that goes on from a corner, away from the point. Both are seen from the point.
    /// </summary>
    private static float DistanceToEdge(Vector2 corner, Vector2 eye)
    {
        var past = eye - corner;
        return Vector2.Dot(past, corner) <= 0f ? past.Length() : MathF.Abs(Cross(corner, past)) / corner.Length();
    }

    private static float Cross(Vector2 first, Vector2 second)
    {
        return first.X * second.Y - first.Y * second.X;
    }
}
