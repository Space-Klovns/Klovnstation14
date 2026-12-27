using Content.Shared._KS14.PredictedSpawning;
using Content.Shared.Projectiles;
using Robust.Client.GameObjects;
using Robust.Shared.Physics.Events;
using Robust.Shared.Timing;

namespace Content.Client._KS14.PredictedSpawning;

/// <summary>
///     Which copy of a shot is shown: hiding the server's, and handing a kept one over to it.
/// </summary>
public sealed partial class KsPredictedSpawnSystem
{
    [Dependency] private EntityQuery<ProjectileComponent> _projectileQuery = default!;

    /// <summary>
    ///     How much further than where a kept copy was handed over the server's may get before it is decided that it never will
    ///         be released there. The two are not in quite the same place, so where both are reflected they are a few ticks
    ///         apart; taken back too soon, the kept copy would be turned round to one about to come its way.
    /// </summary>
    private static readonly TimeSpan HandOverMargin = TimeSpan.FromSeconds(0.2);

    /// <summary>
    ///     The latest tick predicted for the first time, which is when the kept copies last moved. What they hit can be found
    ///         on a re-predicted tick, or while a state is applied, when the current tick is an earlier one.
    /// </summary>
    private GameTick _lastFirstTimeTick;

    /// <summary>
    ///     The kept copy got there before the server's: it leaves the rest to that one, which is shown in its place once the
    ///         server has released it. What it went on to hit would be played, and dealt, by the server's as well.
    /// </summary>
    public override void ReleaseToServer(EntityUid uid)
    {
        if (_keptQuery.TryComp(uid, out var keptComponent))
            keptComponent.HandedOverTick = _lastFirstTimeTick;
    }

    public override bool IsHandedOver(EntityUid uid) => _keptQuery.TryComp(uid, out var keptComponent) && keptComponent.HandedOverTick != null;

    /// <summary>
    ///     Takes a kept copy that was handed over back if the server's copy is well past where it was, and was not released:
    ///         only this client saw it reflected. It is again the shooter's, faces the way the server's does, and hits things.
    /// </summary>
    private bool TryTakeBack(Entity<KsKeptPredictedSpawnComponent> entity, EntityUid serverUid)
    {
        if (entity.Comp.HandedOverTick is not { } handedOverTick ||
            !TryComp(serverUid, out KsPredictedSpawnComponent? serverComponent))
            return false;

        // By how long each had flown, as the server may have taken the shot late.
        var keptFlownTicks = (int)handedOverTick.Value - (int)entity.Comp.SpawnTick.Value;
        var serverFlownTicks = (int)_clientGameTiming.LastRealTick.Value - (int)serverComponent.SpawnTick.Value;
        if ((serverFlownTicks - keptFlownTicks) * GameTiming.TickPeriod <= HandOverMargin)
            return false;

        entity.Comp.HandedOverTick = null;

        // Not lerped: it is put straight there, too far to be lerped, and what a lerp of its rotation alone renders would stay.
        var parentRotation = _transformSystem.GetWorldRotation(Transform(entity.Owner).ParentUid);
        _transformSystem.SetLocalRotationNoLerp(entity.Owner, _transformSystem.GetWorldRotation(serverUid) - parentRotation);

        if (_projectileQuery.TryComp(entity.Owner, out var keptProjectileComponent) &&
            _projectileQuery.TryComp(serverUid, out var serverProjectileComponent))
        {
            keptProjectileComponent.Shooter = serverProjectileComponent.Shooter;
            keptProjectileComponent.Weapon = serverProjectileComponent.Weapon;
            keptProjectileComponent.KsReflector = serverProjectileComponent.KsReflector;
            keptProjectileComponent.KsReflectedGun = serverProjectileComponent.KsReflectedGun;
        }

        return true;
    }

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
