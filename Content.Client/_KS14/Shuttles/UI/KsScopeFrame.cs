using System.Numerics;
using Content.Shared._KS14.Sensors;
using Content.Shared._KS14.Sensors.Prototypes;

namespace Content.Client._KS14.Shuttles.UI;

/// <summary>
///     What everything drawn on a radar or map in one frame shares: how the world lands on the control, the clock and
///         the colours. Positions "in view" are control pixels.
/// </summary>
/// <param name="ReducedMotion">The player's reduce-motion setting: fades, blinks and pings hold still.</param>
public readonly record struct KsScopeFrame(
    Vector2 PixelSize,
    float UIScale,
    Matrix3x2 WorldToView,
    TimeSpan CurTime,
    bool ReducedMotion,
    KsSensorHudPrototype Hud)
{
    public Vector2 ToView(Vector2 worldPosition) => Vector2.Transform(worldPosition, WorldToView);

    /// <summary>
    ///     True and the rim-pinned position when <paramref name="pos"/> is outside the
    ///         view box, false and the unchanged position when inside. The square
    ///         normalize keeps the bearing to the contact so the marker sits in the
    ///         right direction.
    /// </summary>
    public bool ClampToRim(Vector2 pos, out Vector2 clamped)
    {
        var offset = pos / PixelSize - new Vector2(0.5f, 0.5f);
        var offsetMax = MathF.Max(MathF.Abs(offset.X), MathF.Abs(offset.Y)) * 2f;
        if (offsetMax > 1f)
        {
            clamped = (offset / offsetMax + new Vector2(0.5f, 0.5f)) * PixelSize;
            return true;
        }

        clamped = pos;
        return false;
    }

    /// <summary>
    ///     The top-left corner closest to <paramref name="topLeft"/> that keeps a block of <paramref name="size"/> inside
    ///         the view. A block larger than the view sits at the top-left edge rather than being pushed off it.
    /// </summary>
    public Vector2 KeepInView(Vector2 topLeft, Vector2 size)
    {
        return Vector2.Clamp(topLeft, Vector2.Zero, Vector2.Max(Vector2.Zero, PixelSize - size));
    }

    /// <summary>
    ///     The corners of a contact's last-known bounding rectangle, in view, with its centre of mass at
    ///         <paramref name="estimatedPosition"/>. The estimate tracks the centre of mass, so corners are taken
    ///         relative to <see cref="KsSensorContactState.LocalCenter"/>, not the rectangle's centre.
    /// </summary>
    public (Vector2 BottomLeft, Vector2 BottomRight, Vector2 TopRight, Vector2 TopLeft) SilhouetteCorners(KsSensorContactState contact, Vector2 estimatedPosition)
    {
        var bounds = contact.LocalBounds;
        return (
            CornerToView(contact, estimatedPosition, new Vector2(bounds.Left, bounds.Bottom)),
            CornerToView(contact, estimatedPosition, new Vector2(bounds.Right, bounds.Bottom)),
            CornerToView(contact, estimatedPosition, new Vector2(bounds.Right, bounds.Top)),
            CornerToView(contact, estimatedPosition, new Vector2(bounds.Left, bounds.Top)));
    }

    private Vector2 CornerToView(KsSensorContactState contact, Vector2 estimatedPosition, Vector2 localCorner)
    {
        return ToView(estimatedPosition + contact.Rotation.RotateVec(localCorner - contact.LocalCenter));
    }
}
