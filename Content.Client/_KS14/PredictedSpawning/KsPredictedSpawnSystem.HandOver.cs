using Content.Shared._KS14.PredictedSpawning;
using Robust.Client.GameObjects;
using Robust.Shared.Physics.Events;

namespace Content.Client._KS14.PredictedSpawning;

/// <summary>
///     Which copy of a shot is shown: hiding the server's, and handing a kept one over to it.
/// </summary>
public sealed partial class KsPredictedSpawnSystem
{
    /// <summary>
    ///     The kept copy got there before the server's: it leaves the rest to that one, which is shown in its place once the
    ///         server has released it. What it went on to hit would be played, and dealt, by the server's as well.
    /// </summary>
    public override void ReleaseToServer(EntityUid uid)
    {
        if (_keptQuery.TryComp(uid, out var keptComponent))
            keptComponent.HandedOver = true;
    }

    public override bool IsHandedOver(EntityUid uid) => _keptQuery.TryComp(uid, out var keptComponent) && keptComponent.HandedOver;

    private void DeleteKeptCopyOf(EntityUid serverUid)
    {
        // Deferred, as this usually runs while a state is applied (see PredictedQueueDelDeferrable).
        var keptEnumerator = EntityQueryEnumerator<KsKeptPredictedSpawnComponent>();
        while (keptEnumerator.MoveNext(out var keptComponent))
        {
            if (keptComponent.ServerCopy == serverUid)
                keptComponent.DeletionDeferred = true;
        }
    }

    [SubscribeLocalEvent]
    private void OnAfterAutoHandleState(Entity<KsPredictedSpawnComponent> entity, ref AfterAutoHandleStateEvent args)
    {
        if (entity.Comp.LifeStage < ComponentLifeStage.Running)
            return; // a new entity's; OnStartup handles it

        RefreshHidden(entity);
        if (entity.Comp.Released)
            DeleteKeptCopyOf(entity.Owner);
    }

    /// <summary>
    ///     The hidden copy must not take part in anything here either: its predicted hit, impact effect or fly-by
    ///         would play next to the kept copy's. Nor must a kept copy that has been handed over, whose hits are the
    ///         server's to show.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnPreventCollide(Entity<KsPredictedSpawnComponent> entity, ref PreventCollideEvent args)
    {
        if (IsHiddenHere(entity) || IsHandedOver(entity.Owner))
            args.Cancelled = true;
    }

    private void RefreshHidden(Entity<KsPredictedSpawnComponent> entity)
    {
        if (!IsHiddenHere(entity))
        {
            if (entity.Comp.Released)
                ShowHidden(entity.Owner);

            return;
        }

        var hiddenComponent = EnsureComp<KsHiddenServerCopyComponent>(entity.Owner);
        if (_spriteQuery.TryComp(entity.Owner, out var spriteComponent) && spriteComponent.Visible)
        {
            _spriteSystem.SetVisible((entity.Owner, spriteComponent), false);
            hiddenComponent.SpriteHidden = true;
        }

        // Done outside prediction (state application), so the reset does not restore it; it stays off until the
        //      server next changes the light, which a projectile's does not.
        if (_pointLightSystem.TryGetLight(entity.Owner, out var lightComponent) && lightComponent.Enabled)
        {
            _pointLightSystem.SetEnabled(entity.Owner, false, lightComponent);
            hiddenComponent.LightDisabled = true;
        }

        PhysicsSystem.UpdateIsPredicted(entity.Owner);
    }

    /// <summary>
    ///     Undoes <see cref="RefreshHidden"/> for a server copy that has been released.
    /// </summary>
    private void ShowHidden(EntityUid uid)
    {
        if (!_hiddenQuery.TryComp(uid, out var hiddenComponent))
            return;

        if (hiddenComponent.SpriteHidden && _spriteQuery.TryComp(uid, out var spriteComponent))
            _spriteSystem.SetVisible((uid, spriteComponent), true);

        if (hiddenComponent.LightDisabled)
            _pointLightSystem.SetEnabled(uid, true);

        RemComp(uid, hiddenComponent);
        PhysicsSystem.UpdateIsPredicted(uid);
    }
}
