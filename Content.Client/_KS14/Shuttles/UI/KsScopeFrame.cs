using System.Numerics;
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
}
