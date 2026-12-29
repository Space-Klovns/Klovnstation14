using System.Numerics;
using Content.Client.Animations;
using Robust.Client.Animations;
using Robust.Client.GameObjects;
using Robust.Shared.Animations;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Spawners;
using static Robust.Client.Animations.AnimationTrackProperty;

namespace Content.Client._KS14.Animations;

/// <summary>
///     What a pickup looks like, in place of the stock straight slide: a copy of the item flies to where it is going,
///         shrinking, tilting to one side and dimming as it goes, easing in and out, then fades away there. An item picked up
///         from about where it is going hops up off the spot instead of not moving at all.
/// </summary>
public sealed partial class KsPickupAnimationSystem : EntitySystem
{
    [Dependency] private AnimationPlayerSystem _animationPlayerSystem = default!;
    [Dependency] private IRobustRandom _robustRandom = default!;
    [Dependency] private MetaDataSystem _metaDataSystem = default!;
    [Dependency] private SpriteSystem _spriteSystem = default!;
    [Dependency] private TransformSystem _transformSystem = default!;

    /// <summary>
    ///     The stock pickup animation's key, which the copy keeps.
    /// </summary>
    private const string AnimationKey = "fancy_pickup_anim";

    private static readonly EntProtoId CopyPrototype = "clientsideclone";

    private const float FlightSeconds = 0.3f;
    private const float FadeSeconds = 0.1f;

    /// <summary>
    ///     How long the copy outlives its animation, so the animation's last frame is shown before it goes.
    /// </summary>
    private const float LingerSeconds = 0.05f;

    /// <summary>
    ///     The flight's frames. The engine's tracks blend in straight lines from one frame to the next (its cubic mode is a
    ///         spline through the frames, not an ease), so the ease is made of this many short straight pieces.
    /// </summary>
    private const int FlightFrames = 8;

    /// <summary>
    ///     The copy's size against the item's, as it sets off, as it arrives, and as it fades away.
    /// </summary>
    private const float SetOffScale = 0.75f;
    private const float ArrivalScale = SetOffScale * 0.65f;
    private const float FadedScale = 0.7f;

    /// <summary>
    ///     How opaque the copy is as it arrives, against the item.
    /// </summary>
    private const float ArrivalAlpha = 175f / 255f;

    /// <summary>
    ///     How far the copy tilts by the time it arrives, to one side or the other. It straightens as it fades.
    /// </summary>
    private static readonly Angle Tilt = Angle.FromDegrees(30);

    /// <summary>
    ///     A pickup that goes no further than this, in tiles, hops instead: up by <see cref="HopHeight"/>, from a little to one
    ///         side, <see cref="HopOffset"/>.
    /// </summary>
    private const float HopDistance = 0.5f;
    private const float HopHeight = 10f / 32f;
    private const float HopOffset = 6f / 32f;

    /// <summary>
    ///     Plays the pickup of <paramref name="item"/>, from <paramref name="from"/> to <paramref name="to"/> (a position on
    ///         <paramref name="from"/>'s parent), starting at <paramref name="rotation"/>. An item with no sprite shows nothing.
    /// </summary>
    public void Animate(Entity<MetaDataComponent> item, EntityCoordinates from, Vector2 to, Angle rotation)
    {
        if (!TryComp(item.Owner, out SpriteComponent? itemSpriteComponent))
            return;

        var start = from.Position;
        var end = to;
        if ((end - start).Length() < HopDistance)
        {
            start.X += _robustRandom.Prob(0.5f) ? HopOffset : -HopOffset;
            end.Y += HopHeight;
        }

        var tilt = _robustRandom.Prob(0.5f) ? Tilt : -Tilt;

        var copy = SpawnAttachedTo(CopyPrototype, from.WithPosition(start));
        EnsureComp<EntityPickupAnimationComponent>(copy); // deleted when its animation completes
        EnsureComp<TimedDespawnComponent>(copy).Lifetime = FlightSeconds + FadeSeconds + LingerSeconds;
        _metaDataSystem.SetEntityName(copy, item.Comp.EntityName);
        _transformSystem.SetLocalRotationNoLerp(copy, rotation);

        var copySpriteComponent = Comp<SpriteComponent>(copy);
        _spriteSystem.CopySprite((item.Owner, itemSpriteComponent), (copy, copySpriteComponent));
        _spriteSystem.SetVisible((copy, copySpriteComponent), true);
        _spriteSystem.SetScale((copy, copySpriteComponent), itemSpriteComponent.Scale * SetOffScale);

        var animation = BuildAnimation(start, end, itemSpriteComponent.Scale, itemSpriteComponent.Rotation, tilt, itemSpriteComponent.Color);
        _animationPlayerSystem.Play((copy, Comp<AnimationPlayerComponent>(copy)), animation, AnimationKey);
    }

    /// <summary>
    ///     The animation of a copy of a sprite with the given scale, rotation and colour, flying from <paramref name="start"/>
    ///         to <paramref name="end"/> and tilting by <paramref name="tilt"/> on the way.
    /// </summary>
    private static Animation BuildAnimation(Vector2 start, Vector2 end, Vector2 scale, Angle rotation, Angle tilt, Color color)
    {
        return new Animation
        {
            Length = TimeSpan.FromSeconds(FlightSeconds) + TimeSpan.FromSeconds(FadeSeconds),
            AnimationTracks =
            {
                Track<TransformComponent>(nameof(TransformComponent.LocalPosition),
                    t => Vector2.Lerp(start, end, t)),
                Track<SpriteComponent>(nameof(SpriteComponent.Scale),
                    t => scale * MathHelper.Lerp(SetOffScale, ArrivalScale, t),
                    faded: scale * FadedScale),
                Track<SpriteComponent>(nameof(SpriteComponent.Rotation),
                    t => Angle.Lerp(rotation, rotation + tilt, t),
                    faded: rotation),
                Track<SpriteComponent>(nameof(SpriteComponent.Color),
                    t => color.WithAlpha(color.A * MathHelper.Lerp(1f, ArrivalAlpha, t)),
                    faded: color.WithAlpha(0f)),
            },
        };
    }

    /// <summary>
    ///     A track of a property of <typeparamref name="TComp"/> that follows <paramref name="flight"/> over the flight, from 0
    ///         at the start to 1 on arrival, eased in and out, then moves to <paramref name="faded"/>, if given, as it fades.
    /// </summary>
    private static AnimationTrackComponentProperty Track<TComp>(string property, Func<float, object> flight, object? faded = null)
        where TComp : IComponent
    {
        var track = new AnimationTrackComponentProperty
        {
            ComponentType = typeof(TComp),
            Property = property,
            InterpolationMode = AnimationInterpolationMode.Linear,
        };

        // The first frame at time 0, so the copy starts where the flight does
        track.KeyFrames.Add(new KeyFrame(flight(0f), 0f));
        for (var frame = 1; frame <= FlightFrames; frame++)
        {
            track.KeyFrames.Add(new KeyFrame(flight(EaseInOut((float) frame / FlightFrames)), FlightSeconds / FlightFrames));
        }

        if (faded != null)
            track.KeyFrames.Add(new KeyFrame(faded, FadeSeconds));

        return track;
    }

    /// <summary>
    ///     A cubic ease in and out: slow to start, fast in the middle, slow to stop.
    /// </summary>
    private static float EaseInOut(float t)
    {
        return t < 0.5f ? 4f * t * t * t : 1f - MathF.Pow(2f - 2f * t, 3f) / 2f;
    }
}
