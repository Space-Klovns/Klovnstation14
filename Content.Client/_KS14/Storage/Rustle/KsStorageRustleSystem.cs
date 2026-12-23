using System.Numerics;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Storage.Rustle;
using Robust.Client.Animations;
using Robust.Client.GameObjects;
using Robust.Shared.Animations;
using Robust.Shared.Configuration;
using Robust.Shared.Timing;
using static Robust.Client.Animations.AnimationTrackProperty;

namespace Content.Client._KS14.Storage.Rustle;

/// <inheritdoc/>
public sealed partial class KsStorageRustleSystem : KsSharedStorageRustleSystem
{
    [Dependency] private AnimationPlayerSystem _animationPlayerSystem = default!;
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private IGameTiming _gameTiming = default!;

    public const string AnimationKey = "storage-rustle";

    /// <summary>
    ///     The sprite's scale at the bottom of the squash, at a <see cref="KsCCVars.StorageSquish"/> of 1: a little wider and
    ///         shorter. A lower setting squashes it less, in proportion.
    /// </summary>
    private static readonly Vector2 FullSquash = new(1.035f, 0.95f);

    private const float SquashSeconds = 0.1f;
    private const float SpringSeconds = 0.15f;

    /// <summary>
    ///     <see cref="KsCCVars.StorageSquish"/>, kept between 0 and 1.
    /// </summary>
    private float _squish;

    public override void Initialize()
    {
        base.Initialize();

        Subs.CVar(_configurationManager, KsCCVars.StorageSquish, squish => _squish = Math.Clamp(squish, 0f, 1f), invokeImmediately: true);
    }

    [SubscribeNetworkEvent]
    private void OnKsStorageRustle(KsStorageRustleEvent ev)
    {
        Squash(GetEntity(ev.Storage));
    }

    protected override void Play(EntityUid storage, EntityUid? user)
    {
        if (_gameTiming.IsFirstTimePredicted)
            Squash(storage);
    }

    private void Squash(EntityUid storage)
    {
        if (_squish <= 0f || !TryComp(storage, out SpriteComponent? spriteComponent))
            return;

        // A squash already playing is left to finish, as it springs back to the scale it started from: one started over it
        //     would take the squashed scale for the resting one
        var animationPlayerComponent = EnsureComp<AnimationPlayerComponent>(storage);
        if (_animationPlayerSystem.HasRunningAnimation(animationPlayerComponent, AnimationKey))
            return;

        _animationPlayerSystem.Play((storage, animationPlayerComponent), BuildAnimation(spriteComponent.Scale, _squish), AnimationKey);
    }

    /// <summary>
    ///     The squash for a sprite at <paramref name="resting"/> scale, <paramref name="squish"/> of the full one.
    /// </summary>
    private static Animation BuildAnimation(Vector2 resting, float squish)
    {
        return new Animation
        {
            Length = TimeSpan.FromSeconds(SquashSeconds + SpringSeconds),
            AnimationTracks =
            {
                new AnimationTrackComponentProperty
                {
                    ComponentType = typeof(SpriteComponent),
                    Property = nameof(SpriteComponent.Scale),
                    InterpolationMode = AnimationInterpolationMode.Linear,
                    KeyFrames =
                    {
                        new KeyFrame(resting, 0f),
                        new KeyFrame(resting * Vector2.Lerp(Vector2.One, FullSquash, squish), SquashSeconds),
                        new KeyFrame(resting, SpringSeconds),
                    },
                },
            },
        };
    }
}
