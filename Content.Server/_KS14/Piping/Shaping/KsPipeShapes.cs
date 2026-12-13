using Content.Shared.Atmos;

namespace Content.Server._KS14.Piping.Shaping;

/// <summary>
/// Picks the pipe piece that covers a set of directions.
/// </summary>
public static class KsPipeShapes
{
    /// <summary>
    /// The shape covering exactly <paramref name="directions"/>, and the rotation that turns its unrotated,
    /// south-facing <see cref="PipeShapeHelpers.ToBaseDirection"/> into them.
    /// </summary>
    public static (PipeShape Shape, Angle Rotation) GetShapeAndRotation(PipeDirection directions)
    {
        var shape = directions.PipeDirectionToPipeShape();
        var baseDirection = shape.ToBaseDirection();

        for (var quarterTurns = 0; quarterTurns < 4; quarterTurns++)
        {
            var rotation = Angle.FromDegrees(90 * quarterTurns);
            if (baseDirection.RotatePipeDirection(rotation) == directions)
                return (shape, rotation);
        }

        throw new ArgumentOutOfRangeException(nameof(directions), $"No rotation of {shape} gives {directions}.");
    }
}
