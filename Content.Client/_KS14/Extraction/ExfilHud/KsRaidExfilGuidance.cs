using System.Numerics;
using Content.Shared._KS14.Extraction.ExfilHud;

namespace Content.Client._KS14.Extraction.ExfilHud;

/// <summary>
///     How far and which way the exits on the exfil panel are. No controls here, so the rules can be tested without a
///         screen.
/// </summary>
public static class KsRaidExfilGuidance
{
    /// <summary>
    ///     Within this many tiles of an exit the player is at it, and an arrow would only spin.
    /// </summary>
    public const float ArrivedDistance = 1f;

    /// <summary>
    ///     Which way an exit is on the player's screen, counterclockwise from its right, for an eye turned by
    ///         <paramref name="eyeRotation"/>; null when the player is at it.
    /// </summary>
    public static Angle? GetScreenDirection(Vector2 viewerPosition, Vector2 exitPosition, Angle eyeRotation)
    {
        var offset = exitPosition - viewerPosition;
        return offset.LengthSquared() <= ArrivedDistance * ArrivedDistance
            ? null
            : eyeRotation.RotateVec(offset).ToAngle();
    }

    /// <summary>
    ///     Whether the player could use an exit of this status now.
    /// </summary>
    public static bool IsUsable(KsRaidExfilStatus status)
    {
        return status is KsRaidExfilStatus.Available or KsRaidExfilStatus.Ready;
    }

    /// <summary>
    ///     The row of the nearest exit the player could use now; null if none is known.
    /// </summary>
    public static int? GetNearestUsable(IReadOnlyList<KsRaidExfilRow> rows, Vector2 viewerPosition)
    {
        int? nearest = null;
        var nearestDistanceSquared = float.PositiveInfinity;
        for (var index = 0; index < rows.Count; index++)
        {
            var row = rows[index];
            if (!IsUsable(row.State) || row.Position is not { } position)
                continue;

            var distanceSquared = (position - viewerPosition).LengthSquared();
            if (distanceSquared >= nearestDistanceSquared)
                continue;

            nearest = index;
            nearestDistanceSquared = distanceSquared;
        }

        return nearest;
    }
}
