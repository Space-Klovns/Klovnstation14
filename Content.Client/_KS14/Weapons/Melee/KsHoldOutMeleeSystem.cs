using System.Numerics;
using Content.Client.Animations;
using Content.Client.Effects;
using Content.Client.Weapons.Melee;
using Content.Shared._KS14.Weapons.Melee;
using Content.Shared.ActionBlocker;
using Content.Shared.CombatMode;
using Content.Shared.Weapons.Melee;
using Robust.Client.Animations;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Shared.Animations;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Spawners;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Weapons.Melee;

/// <summary>
/// Draws a <see cref="KsHoldOutMeleeComponent"/> weapon out with its wide swing on the first attack and keeps it out,
///     pointed where it attacks, until attacks stop coming.
/// </summary> 
/// <remarks>
/// Every attack reaches here through <see cref="MeleeWeaponSystem.DoLunge"/>, predicted for the attacker and from
///     <c>MeleeLungeEvent</c> for everyone else, so nothing new is networked. The attacker's own weapon follows the
///     cursor every frame while use is held; everyone else's turns towards each attack as it arrives.
/// </remarks>
public sealed partial class KsHoldOutMeleeSystem : EntitySystem
{
    [Dependency] private IEyeManager _eyeManager = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IInputManager _inputManager = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private ActionBlockerSystem _actionBlocker = default!;
    [Dependency] private AnimationPlayerSystem _animation = default!;
    [Dependency] private InputSystem _inputSystem = default!;
    [Dependency] private MeleeWeaponSystem _melee = default!;
    [Dependency] private SharedCombatModeSystem _combatMode = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SpriteSystem _sprite = default!;

    private const string DrawAnimationKey = "ks-hold-out-draw";
    private const string FadeAnimationKey = "ks-hold-out-fade";

    /// <summary>
    /// Shortest draw-out, so a fast weapon's swing is still seen.
    /// </summary>
    private const float MinDrawLength = 0.2f;

    /// <summary>
    /// How long the weapon stays out past the next expected attack.
    /// </summary>
    private const float LingerBuffer = 0.15f;

    private const float FadeLength = 0.15f;

    /// <summary>
    /// How quickly another player's weapon turns towards their latest attack, as a fraction of the gap per second.
    /// </summary>
    private const float TurnRate = 20f;

    private readonly Dictionary<EntityUid, HeldOut> _heldOut = new();
    private readonly List<EntityUid> _toRemove = new();

    public override void Shutdown()
    {
        base.Shutdown();

        foreach (var held in _heldOut.Values)
        {
            QueueDel(held.Visual);
        }

        _heldOut.Clear();
    }

    /// <summary>
    /// Draws the weapon out, or keeps it out and turns it to <paramref name="localPos"/>.
    /// </summary>
    /// <returns>False if the weapon is not held out or this is not a light attack, and it should lunge as usual.</returns>
    public bool TryHandleLunge(EntityUid user, EntityUid weapon, Angle arc, Vector2 localPos, string? animation)
    {
        if (!HasComp<KsHoldOutMeleeComponent>(weapon)
            || !TryComp<MeleeWeaponComponent>(weapon, out var melee)
            || animation != melee.Animation.Id)
        {
            return false;
        }

        if (localPos == Vector2.Zero)
            return true;

        var now = _timing.RealTime;
        var direction = localPos.ToWorldAngle();
        var linger = TimeSpan.FromSeconds(1f / _melee.GetAttackRate(weapon, user, melee) + LingerBuffer);

        if (_heldOut.TryGetValue(weapon, out var held))
        {
            if (held.User == user && !held.Fading && Exists(held.Visual))
            {
                held.Target = direction;
                held.Expires = now + linger;
                return true;
            }

            QueueDel(held.Visual);
            _heldOut.Remove(weapon);
        }

        if (!TryComp(user, out TransformComponent? userXform) || userXform.MapID == MapId.Nullspace)
            return true;

        var visual = Spawn(melee.WideAnimation, userXform.Coordinates);

        if (!TryComp<SpriteComponent>(visual, out var sprite))
        {
            QueueDel(visual);
            return true;
        }

        // This system deletes it, not the end of an animation or a despawn timer.
        RemComp<EffectVisualsComponent>(visual);
        RemComp<TimedDespawnComponent>(visual);

        if (TryComp(weapon, out SpriteComponent? weaponSprite))
            _sprite.CopySprite((weapon, weaponSprite), (visual, sprite));

        EnsureComp<TrackUserComponent>(visual).User = user;

        if (melee.SwingLeft)
            arc *= -1;

        var drawLength = MathF.Max(1f / melee.AttackRate * 0.6f, MinDrawLength);
        _sprite.SetRotation((visual, sprite), direction);
        _animation.Play(visual, GetDrawAnimation(direction, arc, melee.WideAnimationRotation, drawLength, melee.AnimationOffset), DrawAnimationKey);

        var drawTime = TimeSpan.FromSeconds(drawLength);

        _heldOut[weapon] = new HeldOut
        {
            Visual = visual,
            User = user,
            Target = direction,
            Current = direction,
            Drawn = now + drawTime,
            Expires = now + (linger > drawTime ? linger : drawTime),
        };

        return true;
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        if (_heldOut.Count == 0)
            return;

        var now = _timing.RealTime;

        foreach (var (weapon, held) in _heldOut)
        {
            if (!TryComp<SpriteComponent>(held.Visual, out var sprite))
            {
                _toRemove.Add(weapon);
                continue;
            }

            if (held.Fading)
            {
                if (now >= held.Expires)
                {
                    QueueDel(held.Visual);
                    _toRemove.Add(weapon);
                }

                continue;
            }

            if (!TryComp<MeleeWeaponComponent>(weapon, out var melee) || !Exists(held.User))
            {
                StartFade(held, sprite, now);
                continue;
            }

            if (IsLocallyHeldOut(held.User, weapon, melee, out var cursorDirection))
            {
                held.Target = cursorDirection;
                held.Current = cursorDirection;
                held.Expires = TimeSpan.FromSeconds(Math.Max(held.Expires.TotalSeconds, now.TotalSeconds + LingerBuffer));
            }
            else
            {
                held.Current = Angle.Lerp(held.Current, held.Target, MathF.Min(1f, frameTime * TurnRate));
            }

            if (now >= held.Expires)
            {
                StartFade(held, sprite, now);
                continue;
            }

            // The draw-out animation owns the pose until it ends.
            if (now < held.Drawn)
                continue;

            _sprite.SetRotation((held.Visual, sprite), held.Current + melee.WideAnimationRotation);
            _sprite.SetOffset((held.Visual, sprite), held.Current.RotateVec(new Vector2(0f, -melee.AnimationOffset)));
        }

        foreach (var weapon in _toRemove)
        {
            _heldOut.Remove(weapon);
        }

        _toRemove.Clear();
    }

    /// <summary>
    /// Whether the local player is holding use with this weapon and could attack, and where it points if so, in the
    ///     same frame as the lunge directions.
    /// </summary>
    private bool IsLocallyHeldOut(EntityUid user, EntityUid weapon, MeleeWeaponComponent melee, out Angle direction)
    {
        direction = default;

        if (user != _player.LocalEntity
            || _inputSystem.CmdStates.GetState(EngineKeyFunctions.Use) != BoundKeyState.Down
            || !_combatMode.IsInCombatMode(user)
            || !_melee.TryGetWeapon(user, out var weaponUid, out _)
            || weaponUid != weapon
            || !_actionBlocker.CanAttack(user, weapon: (weapon, melee), pure: true))
        {
            return false;
        }

        var mousePos = _eyeManager.PixelToMap(_inputManager.MouseScreenPosition);
        var userXform = Transform(user);

        if (mousePos.MapId != userXform.MapID)
            return false;

        var localPos = Vector2.Transform(mousePos.Position, _transform.GetInvWorldMatrix(userXform));

        if (localPos.LengthSquared() <= 0f)
            return false;

        direction = userXform.LocalRotation.RotateVec(localPos).ToWorldAngle();
        return true;
    }

    private void StartFade(HeldOut held, SpriteComponent sprite, TimeSpan now)
    {
        held.Fading = true;
        held.Expires = now + TimeSpan.FromSeconds(FadeLength);

        _animation.Stop(held.Visual, DrawAnimationKey);
        _animation.Play(held.Visual,
            new Animation
            {
                Length = TimeSpan.FromSeconds(FadeLength),
                AnimationTracks =
                {
                    new AnimationTrackComponentProperty
                    {
                        ComponentType = typeof(SpriteComponent),
                        Property = nameof(SpriteComponent.Color),
                        KeyFrames =
                        {
                            new AnimationTrackProperty.KeyFrame(sprite.Color, 0f),
                            new AnimationTrackProperty.KeyFrame(sprite.Color.WithAlpha(0f), FadeLength),
                        },
                    },
                },
            },
            FadeAnimationKey);
    }

    /// <summary>
    /// The wide swing's sweep, ending pointed at <paramref name="direction"/> instead of past it.
    /// </summary>
    private static Animation GetDrawAnimation(Angle direction, Angle arc, Angle spriteRotation, float length, float offset)
    {
        var startRotation = direction + arc * 0.5f;

        var startOffset = startRotation.RotateVec(new Vector2(0f, -offset * 0.9f));
        var peakOffset = direction.RotateVec(new Vector2(0f, -offset * 1.1f));
        var heldOffset = direction.RotateVec(new Vector2(0f, -offset));

        return new Animation
        {
            Length = TimeSpan.FromSeconds(length),
            AnimationTracks =
            {
                new AnimationTrackComponentProperty
                {
                    ComponentType = typeof(SpriteComponent),
                    Property = nameof(SpriteComponent.Rotation),
                    KeyFrames =
                    {
                        new AnimationTrackProperty.KeyFrame(startRotation + spriteRotation, 0f),
                        new AnimationTrackProperty.KeyFrame(Angle.Lerp(startRotation, direction, 0.8f) + spriteRotation, length * 0.6f),
                        new AnimationTrackProperty.KeyFrame(direction + spriteRotation, length * 0.4f, Easings.OutQuart),
                    },
                },
                new AnimationTrackComponentProperty
                {
                    ComponentType = typeof(SpriteComponent),
                    Property = nameof(SpriteComponent.Offset),
                    KeyFrames =
                    {
                        new AnimationTrackProperty.KeyFrame(startOffset, 0f),
                        new AnimationTrackProperty.KeyFrame(peakOffset, length * 0.6f),
                        new AnimationTrackProperty.KeyFrame(heldOffset, length * 0.4f, Easings.OutQuart),
                    },
                },
            },
        };
    }

    private sealed class HeldOut
    {
        public EntityUid Visual;
        public EntityUid User;

        /// <summary>
        /// Where the latest attack pointed.
        /// </summary>
        public Angle Target;

        /// <summary>
        /// Where the weapon points now, turning towards <see cref="Target"/>.
        /// </summary>
        public Angle Current;

        /// <summary>
        /// When the draw-out animation ends and this system takes over the pose.
        /// </summary>
        public TimeSpan Drawn;

        /// <summary>
        /// When the weapon is put away, or, while fading, when the visual is deleted.
        /// </summary>
        public TimeSpan Expires;

        public bool Fading;
    }
}
