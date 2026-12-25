using Content.Shared.Projectiles;
using Content.Shared._Trauma.Projectiles;
using Robust.Client.GameObjects;
using Robust.Client.Physics;

namespace Content.Client._Trauma.Projectiles;

/// <summary>
/// Hides the server-spawned projectile when firing a predicted gun.
/// KS14: hiding moved to Content.Client._KS14.PredictedSpawning.KsPredictedSpawnSystem, which keeps the shooter's own copy
/// </summary>
public sealed partial class PredictedProjectileSystem : EntitySystem
{
    /* [Dependency] private SpriteSystem _sprite = default!; */ // KS14: removed, see the summary
    [Dependency] private Robust.Client.Player.IPlayerManager _playerManager = default!; // KS14
    [Dependency] private Robust.Shared.Physics.Systems.SharedPhysicsSystem _physicsSystem = default!; // KS14

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ProjectileComponent, UpdateIsPredictedEvent>(OnUpdateIsPredicted);
        SubscribeLocalEvent<ProjectileComponent, AfterAutoHandleStateEvent>(KsOnAfterAutoHandleState); // KS14
        /* SubscribeNetworkEvent<ShotPredictedProjectileEvent>(OnShotPredictedProjectile); */ // KS14: removed, see the summary
    }

    private void OnUpdateIsPredicted(Entity<ProjectileComponent> ent, ref UpdateIsPredictedEvent args)
    {
        // KS14 start: only this client's own shots run ahead of the server. Anyone else's, predicted, ran the client's
        //      whole lead ahead of its last state, so it appeared that far from where it was fired (#410).
        if (IsClientSide(ent) || ent.Comp.Shooter is { } shooterUid && shooterUid == _playerManager.LocalEntity)
            args.IsPredicted = true;
        // KS14 end
    }

    // KS14 start
    /// <summary>
    ///     A projectile this client shot stops being predicted once it is no longer its shot: pulled out of what it was
    ///         stuck in, reflected, or shot by someone else.
    /// </summary>
    private void KsOnAfterAutoHandleState(Entity<ProjectileComponent> entity, ref AfterAutoHandleStateEvent args)
    {
        // Only ever stops it. A state naming this client's player as the shooter says nothing about who predicts the shot:
        //      one only the server made is not, and what the client shoots itself is queued as it is shot.
        if (TryComp<Robust.Shared.Physics.Components.PhysicsComponent>(entity, out var physicsComponent) &&
            physicsComponent.Predict &&
            entity.Comp.Shooter != _playerManager.LocalEntity)
            _physicsSystem.UpdateIsPredicted(entity.Owner);
    }
    // KS14 end

    // KS14: removed, see the summary
    /*
    private void OnShotPredictedProjectile(ShotPredictedProjectileEvent args)
    {
        var uid = GetEntity(args.Projectile);
        if (uid.IsValid()) // client may not have received the projectile state yet
            _sprite.SetVisible(uid, false);
    }
    */
}
