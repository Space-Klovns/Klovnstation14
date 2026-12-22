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

public sealed partial class KsStorageRustleSystem : SharedKsStorageRustleSystem
{
    [Dependency] private AnimationPlayerSystem _animationPlayer = default!;
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private IGameTiming _timing = default!;

    public const string AnimationKey = "storage-rustle";

    /// <summary>
    ///     The sprite's scale at the bottom of the squash, at a <see cref="KsCCVars.StorageSquish"/> of 1: a little wider and
    ///         shorter. A lower setting squashes it less, in proportion.
    /// </summary>
    public static readonly Vector2 FullSquash = new(1.035f, 0.95f);

    private const float SquashSeconds = 0.1f;
    private const float SpringSeconds = 0.15f;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeNetworkEvent<KsStorageRustleEvent>(OnRustle);
    }

    private void OnRustle(KsStorageRustleEvent ev)
    {
        Squash(GetEntity(ev.Storage));
    }

    protected override void Play(EntityUid storage, EntityUid? user)
    {
        if (_timing.IsFirstTimePredicted)
            Squash(storage);
    }

    private void Squash(EntityUid storage)
    {
        var squish = Math.Clamp(_configurationManager.GetCVar(KsCCVars.StorageSquish), 0f, 1f);
        if (squish <= 0f || !TryComp(storage, out SpriteComponent? sprite))
            return;

        // A squash already playing is left to finish, as it springs back to the scale it started from: one started over it
        //     would take the squashed scale for the resting one
        var player = EnsureComp<AnimationPlayerComponent>(storage);
        if (_animationPlayer.HasRunningAnimation(player, AnimationKey))
            return;

        _animationPlayer.Play((storage, player), BuildAnimation(sprite.Scale, squish), AnimationKey);
    }

    /// <summary>
    ///     The squash for a sprite at <paramref name="resting"/> scale, <paramref name="squish"/> of the full one.
    /// </summary>
    public static Animation BuildAnimation(Vector2 resting, float squish)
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
