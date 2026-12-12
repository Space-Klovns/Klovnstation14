using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Light;

/// <summary>
///     The direction a light's mask never reaches: where a point is lit by nothing of that light, whatever its distance.
///         Pure geometry on the mask's cones; how bright the light is anywhere else is the engine's
///         (<c>LightLevelSystem</c>), and is not worked out again here.
/// </summary>
public static class KsLightMaskBlindSpot
{
    /// <summary>How far past a cone's outer width a candidate direction is put, so rounding cannot land it inside.</summary>
    private static readonly Angle Margin = Angle.FromDegrees(1);

    /// <summary>
    ///     A world direction (an <see cref="Angle"/> as <see cref="Angle.FromWorldVec"/> makes them) in which
    ///         <paramref name="light"/>, with <paramref name="mask"/>, lights nothing; false for a light with no mask or
    ///         whose cones cover every direction.
    /// </summary>
    public static bool TryGetDirection(
        SharedPointLightComponent light,
        LightMaskPrototype? mask,
        Angle worldRotation,
        out Angle direction)
    {
        direction = Angle.Zero;
        if (mask == null)
            return false;

        // Relative to the mask, as the engine measures it (LightLevelSystem.GetColourFromLight).
        foreach (var cone in mask.LightCones)
        {
            // Straight behind a cone, then just past either edge of it, for masks whose cones face several ways.
            if (TryCandidate(mask, cone.Direction + Angle.FromDegrees(180), out var relative)
                || TryCandidate(mask, cone.Direction + cone.OuterWidth + Margin, out relative)
                || TryCandidate(mask, cone.Direction - cone.OuterWidth - Margin, out relative))
            {
                direction = SharedPointLightSystem.GetMaskWorldRotation(light, worldRotation) + relative;
                return true;
            }
        }

        return false;
    }

    private static bool TryCandidate(LightMaskPrototype mask, Angle relative, out Angle reached)
    {
        reached = relative;
        foreach (var cone in mask.LightCones)
        {
            if (Math.Abs(Angle.ShortestDistance(relative, cone.Direction)) <= cone.OuterWidth)
                return false;
        }

        return true;
    }
}
