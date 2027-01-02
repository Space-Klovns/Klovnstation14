using Content.Shared.Throwing;
using Content.Shared._Trauma.Throwing;
using Robust.Client.Physics;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;

namespace Content.Client._Trauma.Throwing;

/// <summary>
/// Lets thrown items and projectiles' physics be predicted.
/// </summary>
public sealed partial class PredictedThrowingSystem : EntitySystem
{
    [Dependency] private SharedPhysicsSystem _physics = default!;
    // KS14 start
    [Dependency] private Robust.Client.Player.IPlayerManager _playerManager = default!;
    [Dependency] private Content.Shared.Weapons.Ranged.Systems.SharedGunSystem _gunSystem = default!;
    [Dependency] private EntityQuery<ThrownItemComponent> _thrownItemQuery = default!;
    // KS14 end

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<PredictedThrownItemComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<PredictedThrownItemComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<PredictedThrownItemComponent, UpdateIsPredictedEvent>(OnUpdateIsPredicted);
    }

    private void OnUpdateIsPredicted(Entity<PredictedThrownItemComponent> ent, ref UpdateIsPredictedEvent args)
    {
        // KS14 start: only this client's own throws, and nobody's, run ahead of the server. Anyone else's, predicted, ran the
        //      client's whole lead ahead of its last state, so it appeared that far from where it was thrown.
        if (IsClientSide(ent) ||
            !_thrownItemQuery.TryComp(ent, out var thrownItemComponent) ||
            thrownItemComponent.Thrower is not { } throwerUid ||
            _gunSystem.KsGetPredictingUser(throwerUid) == _playerManager.LocalEntity)
            args.IsPredicted = true;
        // KS14 end
    }

    // KS14 start
    /// <summary>
    ///     To be called when a thrown item's state has arrived: one thrown on in flight has a new thrower,
    ///         and starts nothing up.
    /// </summary>
    public void KsOnThrownItemState(EntityUid uid)
    {
        if (HasComp<PredictedThrownItemComponent>(uid))
            _physics.UpdateIsPredicted(uid);
    }
    // KS14 end

    private void OnStartup(Entity<PredictedThrownItemComponent> ent, ref ComponentStartup args)
    {
        // start predicted physics immediately
        _physics.UpdateIsPredicted(ent.Owner);
    }

    private void OnShutdown(Entity<PredictedThrownItemComponent> ent, ref ComponentShutdown args)
    {
        // stop predicted physics after a brief delay so it doesn't rubber band with client-server ping
        Timer.Spawn(1000, () => _physics.UpdateIsPredicted(ent.Owner));
    }
}
