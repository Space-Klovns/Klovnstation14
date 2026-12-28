using System.Numerics;
using Content.Shared.FixedPoint;
using Content.Shared.Fluids.Components;
using Robust.Shared.Map;

namespace Content.Shared._KS14.Fluids;

/// <summary>
///     How the vapors of one spray are spread: evenly about the way it is aimed. Works out where each goes, and does
///         nothing about it.
/// </summary>
/// <param name="Origin">Where it is sprayed from.</param>
/// <param name="Direction">Which way, as a unit vector.</param>
/// <param name="Length">How far to what was aimed at, or as far as it reaches.</param>
/// <param name="Reach">The furthest a vapor may go.</param>
/// <param name="Count">How many vapors there are.</param>
/// <param name="Gap">The turn from each vapor to the next, in degrees.</param>
public readonly record struct KsSprayFan(MapCoordinates Origin, Vector2 Direction, float Length, float Reach, int Count, float Gap)
{
    /// <summary>
    ///     How far from the sprayer a vapor starts, if its target is not nearer than <see cref="NearTarget"/>.
    /// </summary>
    private const float StartDistance = 0.75f;

    /// <summary>
    ///     How far from the sprayer a vapor with a near target starts. A target is also set this much further on.
    /// </summary>
    private const float NearStartDistance = 0.25f;

    private const float NearTarget = 1f;

    /// <summary>
    ///     The spray <paramref name="sprayComponent"/> makes from <paramref name="origin"/> at <paramref name="aimedAt"/>
    ///         with <paramref name="volume"/> left: a vapor to every full transfer, at least one. False if it is aimed at
    ///         the very spot it is at.
    /// </summary>
    public static bool TryAim(SprayComponent sprayComponent, MapCoordinates origin, Vector2 aimedAt, FixedPoint2 volume, out KsSprayFan fan)
    {
        fan = default;
        var delta = aimedAt - origin.Position;
        if (delta == Vector2.Zero || delta == Vector2Helpers.NaN)
            return false;

        var count = Math.Max(Math.Min((volume / sprayComponent.TransferAmount).Int(), sprayComponent.VaporAmount), 1);
        fan = new KsSprayFan(origin,
            delta.Normalized(),
            MathF.Min(delta.Length(), sprayComponent.SprayDistance),
            sprayComponent.SprayDistance,
            count,
            sprayComponent.VaporSpread / count);
        return true;
    }

    /// <summary>
    ///     The way of vapor <paramref name="index"/>, counted from one side of the fan to the other.
    /// </summary>
    public KsSprayPath GetPath(int index)
    {
        var rotation = new Angle(Direction.ToAngle() + Angle.FromDegrees(Gap * index) - Angle.FromDegrees(Gap * (Count - 1) / 2));

        var target = Origin.Offset((Direction + rotation.ToVec()).Normalized() * Length + Direction * NearStartDistance);
        var distance = (target.Position - Origin.Position).Length();
        if (distance > Reach)
            target = Origin.Offset(Direction * Reach);

        var start = Origin.Offset(Direction * (distance < NearTarget ? NearStartDistance : StartDistance));
        return new KsSprayPath(start, target, rotation, Length);
    }
}

/// <summary>
///     Where one vapor of a <see cref="KsSprayFan"/> starts, where it is to end up, and the way and how far it is thrown.
/// </summary>
public readonly record struct KsSprayPath(MapCoordinates Start, MapCoordinates Target, Angle Rotation, float Length);
