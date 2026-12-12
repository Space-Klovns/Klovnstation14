using System.Numerics;
using Robust.Shared.Maths;

namespace Content.Shared._KS14.Procedural;

/// <summary>
///     Tile distances and facings shared by the procedural stages. Plain integer arithmetic, so a caller that adopts
///         one draws and compares exactly as its own copy did.
/// </summary>
public static class KsTileMath
{
    /// <summary>
    ///     What turns the angle of a tile direction into the rotation of a sprite that faces it: zero is south, a
    ///         quarter turn is east.
    /// </summary>
    public static readonly Angle FacingOffset = Angle.FromDegrees(90);

    public static int Manhattan(Vector2i first, Vector2i second)
    {
        return Math.Abs(first.X - second.X) + Math.Abs(first.Y - second.Y);
    }

    public static int Chebyshev(Vector2i first, Vector2i second)
    {
        return Math.Max(Math.Abs(first.X - second.X), Math.Abs(first.Y - second.Y));
    }

    /// <summary>
    ///     The rotation that makes something face <paramref name="direction"/>: its angle plus a quarter turn.
    /// </summary>
    public static Angle FacingAngle(Vector2i direction)
    {
        return new Vector2(direction.X, direction.Y).ToAngle() + FacingOffset;
    }
}
