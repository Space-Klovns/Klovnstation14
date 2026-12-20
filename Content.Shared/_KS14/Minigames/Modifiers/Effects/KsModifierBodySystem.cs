using Content.Shared._KS14.Movement;
using Content.Shared.Eye.Blinding.Systems;
using Content.Shared.Gravity;
using Content.Shared.Movement.Systems;
using Content.Shared.StatusEffectNew;
using Content.Shared.Stunnable;

namespace Content.Shared._KS14.Minigames.Modifiers.Effects;

/// <summary>
///     The predicted body modifiers: speed, no-knockdown, weightlessness, blur and inverted movement. Each is a pure
///         query handler on the body, so the client's own prediction and the server's judgement agree.
/// </summary>
public sealed partial class KsModifierBodySystem : EntitySystem
{
    [Dependency] private MovementSpeedModifierSystem _movementSpeed = default!;
    [Dependency] private SharedGravitySystem _gravity = default!;
    [Dependency] private BlurryVisionSystem _blurryVision = default!;

    #region Speed

    // RefreshMovementSpeedModifiersEvent is a by-value class event: Entity<T> handlers are not allowed (RA0054).
    [SubscribeLocalEvent]
    private void OnSpeedRefresh(EntityUid uid, KsModifierSpeedComponent component, RefreshMovementSpeedModifiersEvent args)
        => args.ModifySpeed(component.Value, component.Value);

    [SubscribeLocalEvent]
    private void OnSpeedStartup(Entity<KsModifierSpeedComponent> ent, ref ComponentStartup args)
        => _movementSpeed.RefreshMovementSpeedModifiers(ent.Owner);

    [SubscribeLocalEvent]
    private void OnSpeedShutdown(Entity<KsModifierSpeedComponent> ent, ref ComponentShutdown args)
        => _movementSpeed.RefreshMovementSpeedModifiers(ent.Owner);

    #endregion

    #region No knockdown

    [SubscribeLocalEvent]
    private void OnBeforeStatusEffect(Entity<KsModifierNoKnockdownComponent> ent, ref BeforeStatusEffectAddedEvent args)
    {
        if (args.Effect == SharedStunSystem.StunId)
            args.Cancelled = true;
    }

    [SubscribeLocalEvent]
    private void OnKnockDown(Entity<KsModifierNoKnockdownComponent> ent, ref KnockDownAttemptEvent args)
        => args.Cancelled = true;

    #endregion

    #region Weightless

    [SubscribeLocalEvent]
    private void OnWeightless(Entity<KsModifierWeightlessComponent> ent, ref IsWeightlessEvent args)
    {
        args.IsWeightless = true;
        args.Handled = true;
    }

    // Only what gravity acts on has a weightlessness to refresh; the modifier may be put on anything.
    [SubscribeLocalEvent]
    private void OnWeightlessStartup(Entity<KsModifierWeightlessComponent> ent, ref ComponentStartup args)
    {
        if (TryComp<GravityAffectedComponent>(ent, out var gravityAffected))
            _gravity.RefreshWeightless((ent.Owner, gravityAffected));
    }

    [SubscribeLocalEvent]
    private void OnWeightlessShutdown(Entity<KsModifierWeightlessComponent> ent, ref ComponentShutdown args)
    {
        if (!TerminatingOrDeleted(ent) && TryComp<GravityAffectedComponent>(ent, out var gravityAffected))
            _gravity.RefreshWeightless((ent.Owner, gravityAffected));
    }

    #endregion

    #region Blur

    // GetBlurEvent is a by-value class event: Entity<T> handlers are not allowed (RA0054).
    [SubscribeLocalEvent]
    private void OnGetBlur(EntityUid uid, KsModifierBlurComponent component, GetBlurEvent args)
        => args.Blur += component.Value;

    [SubscribeLocalEvent]
    private void OnBlurStartup(Entity<KsModifierBlurComponent> ent, ref ComponentStartup args)
        => _blurryVision.UpdateBlurMagnitude(ent.Owner);

    [SubscribeLocalEvent]
    private void OnBlurShutdown(Entity<KsModifierBlurComponent> ent, ref ComponentShutdown args)
        => _blurryVision.UpdateBlurMagnitude(ent.Owner);

    #endregion

    #region Inverted movement

    [SubscribeLocalEvent]
    private void OnUpdateWishDir(Entity<KsModifierInvertedMovementComponent> ent, ref UpdateWishDirEvent args)
        => args.WishDir = -args.WishDir;

    #endregion
}
