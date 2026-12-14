using System.Numerics;
using Content.Shared._KS14.Weapons.Melee;
using Robust.Client.Animations;
using Robust.Client.GameObjects;
using Robust.Shared.Animations;

namespace Content.Client._KS14.Weapons.Melee;

/// <summary>
/// The swing of a <see cref="KsSweepComboComponent"/> sweep: slow enough to follow across the arc, easing in and out,
///     then fading where it stopped.
/// </summary>
/// <remarks>
/// It is one animation because the weapon arc is deleted when its first animation ends.
/// </remarks>
public sealed partial class KsSweepComboVisualsSystem : EntitySystem
{
    /// <summary>
    /// How long a sweep of no width would take; wider ones add <see cref="SecondsPerHalfTurn"/> per half turn.
    /// </summary>
    private const float BaseSweepSeconds = 0.15f;

    private const float SecondsPerHalfTurn = 0.3f;

    /// <summary>
    /// How long the weapon stays where the sweep ended before fading.
    /// </summary>
    private const float HoldSeconds = 0.08f;

    private const float FadeSeconds = 0.2f;

    /// <summary>
    /// Keyframes along the sweep; the offset moves in straight lines between them, so enough to keep to the arc.
    /// </summary>
    private const int Steps = 16;

    /// <param name="centre">Direction of the middle of the sweep, the sprite's rotation before any animation.</param>
    /// <param name="arc">Signed width; the sweep runs from <c>centre + arc / 2</c> to <c>centre - arc / 2</c>.</param>
    /// <param name="spriteRotation">The weapon's wide-swing sprite rotation.</param>
    /// <param name="offset">How far out from the user the weapon is drawn.</param>
    /// <param name="color">The sprite's colour to fade out from.</param>
    public Animation GetSweepAnimation(Angle centre, Angle arc, Angle spriteRotation, float offset, Color color)
    {
        var sweepLength = BaseSweepSeconds + SecondsPerHalfTurn * (float) (Math.Abs(arc.Theta) / Math.PI);
        var start = centre + arc * 0.5;
        var step = sweepLength / Steps;

        var rotation = new AnimationTrackComponentProperty
        {
            ComponentType = typeof(SpriteComponent),
            Property = nameof(SpriteComponent.Rotation),
            InterpolationMode = AnimationInterpolationMode.Linear,
        };

        var spriteOffset = new AnimationTrackComponentProperty
        {
            ComponentType = typeof(SpriteComponent),
            Property = nameof(SpriteComponent.Offset),
            InterpolationMode = AnimationInterpolationMode.Linear,
        };

        for (var i = 0; i <= Steps; i++)
        {
            // Smoothstep, so it speeds up out of the start and slows into the end.
            var t = (float) i / Steps;
            var progress = t * t * (3f - 2f * t);
            var angle = start - arc * progress;
            var keyTime = i == 0 ? 0f : step;

            rotation.KeyFrames.Add(new AnimationTrackProperty.KeyFrame(angle + spriteRotation, keyTime));
            spriteOffset.KeyFrames.Add(new AnimationTrackProperty.KeyFrame(angle.RotateVec(new Vector2(0f, -offset)), keyTime));
        }

        var fade = new AnimationTrackComponentProperty
        {
            ComponentType = typeof(SpriteComponent),
            Property = nameof(SpriteComponent.Color),
            KeyFrames =
            {
                new AnimationTrackProperty.KeyFrame(color, 0f),
                new AnimationTrackProperty.KeyFrame(color, sweepLength + HoldSeconds),
                new AnimationTrackProperty.KeyFrame(color.WithAlpha(0f), FadeSeconds),
            },
        };

        return new Animation
        {
            Length = TimeSpan.FromSeconds(sweepLength + HoldSeconds + FadeSeconds),
            AnimationTracks = { rotation, spriteOffset, fade },
        };
    }
}
