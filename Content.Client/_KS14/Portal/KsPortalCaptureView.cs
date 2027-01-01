using System.Numerics;
using Robust.Shared.Map;

namespace Content.Client._KS14.Portal;

/// <summary>
///     What a view portal's picture is of: everything that has to be unchanged for an earlier one to be shown again.
/// </summary>
/// <param name="Centre">The middle of the picture.</param>
/// <param name="Viewer">The viewer, carried through the portal. Only matters with <paramref name="DrawFov"/>.</param>
/// <param name="DrawFov">Whether walls over there hide what is behind them: whether they do for the viewer over here.</param>
public readonly record struct KsPortalCaptureView(
    MapId MapId,
    Vector2 Centre,
    Angle Rotation,
    Vector2 Scale,
    Vector2 Viewer,
    bool DrawFov)
{
    public bool ShowsSameAs(KsPortalCaptureView other)
    {
        return MapId == other.MapId &&
               Scale == other.Scale &&
               DrawFov == other.DrawFov &&
               (Centre - other.Centre).LengthSquared() < 1e-8f &&
               (!DrawFov || (Viewer - other.Viewer).LengthSquared() < 1e-8f) &&
               Math.Abs(Angle.ShortestDistance(Rotation, other.Rotation)) < 1e-5;
    }

    /// <summary>
    ///     Points an eye at this view. The engine works FOV out from an eye's position, and centres the picture on its
    ///         position plus its offset.
    /// </summary>
    /// <param name="sightOrigin">
    ///     Where sight starts over there, from <see cref="KsPortalSight"/>. Without one the picture has no FOV: seeing
    ///         through the walls over there beats seeing nothing.
    /// </param>
    public void Aim(Robust.Shared.Graphics.Eye eye, Vector2? sightOrigin, bool drawLight)
    {
        var position = sightOrigin ?? Centre;

        eye.Position = new MapCoordinates(position, MapId);
        eye.Offset = Centre - position;
        eye.Rotation = Rotation;
        eye.Scale = Scale;
        eye.DrawFov = sightOrigin != null;
        eye.DrawLight = drawLight;
    }
}
