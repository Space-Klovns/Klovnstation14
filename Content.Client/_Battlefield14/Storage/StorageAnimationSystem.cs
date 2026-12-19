using System.Numerics;
using Content.Shared._Battlefield14.Storage;
using Content.Shared._KS14.CCVar; // KS14
using Robust.Client.Animations;
using Robust.Client.GameObjects;
using Robust.Shared.Animations;
using Robust.Shared.Configuration; // KS14

namespace Content.Client._Battlefield14.Storage;

/// <summary>
/// Plays a quick squash-and-stretch "rustle" on a storage's sprite as feedback for inserting into,
/// removing from, or opening it.
/// </summary>
public sealed partial class StorageAnimationSystem : EntitySystem // KS14: made partial, for its [Dependency] fields
{
    [Dependency] private AnimationPlayerSystem _animation = default!;
    [Dependency] private IConfigurationManager _configurationManager = default!; // KS14

    private const string AnimationKey = "storage-rustle";

    /// <summary>
    /// Scale multiplier the sprite squashes to before springing back.
    /// </summary>
    private static readonly Vector2 SquashScale = new(1.07f, 0.9f);

    /// <summary>
    /// Time to squash. Kept short so the rustle keeps up with rapid inserts.
    /// </summary>
    private const float SquashTime = 0.1f;

    /// <summary>
    /// Time to spring back to the resting scale.
    /// </summary>
    private const float RestoreTime = 0.15f;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeNetworkEvent<StorageAnimationEvent>(OnStorageAnimation);
    }

    private void OnStorageAnimation(StorageAnimationEvent msg)
    {
        Play(GetEntity(msg.Storage));
    }

    public void Play(EntityUid uid)
    {
        // KS14 start: each player sets how hard it squashes (klovn.storage.squish), none at all at zero
        var squish = Math.Clamp(_configurationManager.GetCVar(KsCCVars.StorageSquish), 0f, 1f);
        if (squish <= 0f)
            return;
        // KS14 end

        if (!TryComp<SpriteComponent>(uid, out var sprite))
            return;

        var player = EnsureComp<AnimationPlayerComponent>(uid);

        // Let the current rustle finish so we always spring back to the true resting scale.
        if (_animation.HasRunningAnimation(player, AnimationKey))
            return;

        var restingScale = sprite.Scale;

        var animation = new Animation
        {
            Length = TimeSpan.FromSeconds(SquashTime + RestoreTime),
            AnimationTracks =
            {
                new AnimationTrackComponentProperty
                {
                    ComponentType = typeof(SpriteComponent),
                    Property = nameof(SpriteComponent.Scale),
                    InterpolationMode = AnimationInterpolationMode.Linear,
                    KeyFrames =
                    {
                        new AnimationTrackProperty.KeyFrame(restingScale, 0f),
                        new AnimationTrackProperty.KeyFrame(restingScale * Vector2.Lerp(Vector2.One, SquashScale, squish) /* KS14: was SquashScale, now scaled by klovn.storage.squish */, SquashTime),
                        new AnimationTrackProperty.KeyFrame(restingScale, RestoreTime),
                    },
                },
            },
        };

        _animation.Play((uid, player), animation, AnimationKey);
    }
}
