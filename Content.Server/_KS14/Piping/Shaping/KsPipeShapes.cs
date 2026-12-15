using Content.Shared.Atmos;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Piping.Shaping;

/// <summary>
/// Picks the pipe piece that covers a set of directions.
/// </summary>
public static class KsPipeShapes
{
    /// <summary>
    /// Shapes in order of how many directions they open, so the first that covers a set is the tightest fit.
    /// </summary>
    private static readonly PipeShape[] ShapesByOpenings =
    [
        PipeShape.Half,
        PipeShape.Straight,
        PipeShape.Bend,
        PipeShape.TJunction,
        PipeShape.Fourway,
    ];

    /// <summary>
    /// The available shape opening the fewest directions that still covers all of <paramref name="directions"/>,
    /// and the rotation that turns its unrotated, south-facing <see cref="PipeShapeHelpers.ToBaseDirection"/> onto
    /// them. That is the exact shape when it is available; otherwise a larger one whose extra ends stay open (a
    /// straight for a dead end, when a family has no half piece).
    /// </summary>
    /// <returns>False if no available shape covers them.</returns>
    public static bool TryGetCoveringShape(
        PipeDirection directions,
        IReadOnlyDictionary<PipeShape, EntProtoId> available,
        out PipeShape shape,
        out Angle rotation)
    {
        foreach (var candidate in ShapesByOpenings)
        {
            if (!available.ContainsKey(candidate))
                continue;

            var baseDirection = candidate.ToBaseDirection();
            for (var quarterTurns = 0; quarterTurns < 4; quarterTurns++)
            {
                var candidateRotation = Angle.FromDegrees(90 * quarterTurns);
                if (!baseDirection.RotatePipeDirection(candidateRotation).HasDirection(directions))
                    continue;

                shape = candidate;
                rotation = candidateRotation;
                return true;
            }
        }

        shape = default;
        rotation = default;
        return false;
    }
}
