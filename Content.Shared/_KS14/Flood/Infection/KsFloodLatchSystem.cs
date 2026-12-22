using Content.Shared.ActionBlocker;
using Content.Shared.Alert;
using Content.Shared.Movement.Events;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Events;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.Projectiles;
using Content.Shared.Standing;
using Content.Shared.Pulling.Events;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Events;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.Flood.Infection;

/// <summary>
/// Attaches infectors to bodies, holds them still there, and takes them off again. Who may be a host, and what an
/// infector does to one, is <see cref="KsSharedFloodInfectorSystem"/>'s business.
/// </summary>
public sealed partial class KsFloodLatchSystem : EntitySystem
{
    [Dependency] private ActionBlockerSystem _actionBlockerSystem = default!;
    [Dependency] private AlertsSystem _alertsSystem = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private PullingSystem _pullingSystem = default!;
    [Dependency] private SharedPhysicsSystem _physicsSystem = default!;
    [Dependency] private StandingStateSystem _standingStateSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private EntityQuery<KsFloodHostComponent> _hostQuery = default!;
    [Dependency] private EntityQuery<KsFloodLatchedComponent> _latchedQuery = default!;
    [Dependency] private EntityQuery<PullableComponent> _pullableQuery = default!;
    [Dependency] private EntityQuery<ProjectileComponent> _projectileQuery = default!;
    [Dependency] private EntityQuery<TargetedProjectileComponent> _targetedQuery = default!;

    private static readonly ProtoId<AlertPrototype> LatchedAlert = "KsFloodLatched";

    /// <summary>
    /// Whether the infector is attached to anything.
    /// </summary>
    public bool IsLatched(EntityUid uid)
        => _latchedQuery.TryComp(uid, out var latchedComponent) && latchedComponent.LifeStage <= ComponentLifeStage.Running;

    /// <summary>
    /// Finds what the infector is attached to.
    /// </summary>
    public bool TryGetHost(EntityUid infectorUid, out EntityUid hostUid)
    {
        hostUid = default;
        if (!IsLatched(infectorUid))
            return false;

        hostUid = _latchedQuery.Comp(infectorUid).Host;
        return true;
    }

    /// <summary>
    /// Whether the infector is attached to this host.
    /// </summary>
    public bool IsLatchedTo(EntityUid infectorUid, EntityUid hostUid)
        => IsLatched(infectorUid) && _latchedQuery.Comp(infectorUid).Host == hostUid;

    /// <summary>
    /// Attaches the infector to the host, which must be free.
    /// </summary>
    public Entity<KsFloodHostComponent> Attach(EntityUid infectorUid, EntityUid hostUid)
    {
        if (_pullableQuery.TryComp(infectorUid, out var pullableComponent) && pullableComponent.BeingPulled)
            _pullingSystem.TryStopPull(infectorUid, pullableComponent);

        var hostComponent = EnsureComp<KsFloodHostComponent>(hostUid);
        hostComponent.Infector = infectorUid;
        Dirty(hostUid, hostComponent);

        // Moved before the component is added, as a latched infector that changes parent comes off.
        var latchedComponent = Factory.GetComponent<KsFloodLatchedComponent>();
        latchedComponent.Host = hostUid;
        _transformSystem.SetCoordinates(infectorUid, new EntityCoordinates(hostUid, latchedComponent.Offset));
        AddComp(infectorUid, latchedComponent, overwrite: true);
        Dirty(infectorUid, latchedComponent);

        // After the reparent, which carries velocity over.
        _physicsSystem.ResetDynamics(infectorUid, Comp<PhysicsComponent>(infectorUid));
        return (hostUid, hostComponent);
    }

    /// <summary>
    /// Takes the infector off its host and leaves it beside it, at rest.
    /// </summary>
    public void Detach(EntityUid infectorUid)
    {
        // Everything else follows from the shutdown, so that no way off skips it.
        if (IsLatched(infectorUid))
            RemComp<KsFloodLatchedComponent>(infectorUid);
    }

    /// <summary>
    /// Drops from a ray's hits the body that the shot is not meant for: the host of an infector aimed at, or an
    /// infector not aimed at whose host stands.
    /// </summary>
    public void RemoveSparedHits(List<RayCastResults> results, EntityUid? targetUid)
        => results.RemoveAll(hit => IsSpared(hit.HitEntity, targetUid));

    private bool IsSpared(EntityUid hitUid, EntityUid? targetUid)
    {
        if (_hostQuery.TryComp(hitUid, out var hostComponent))
            return targetUid != null && hostComponent.Infector == targetUid;

        return IsLatched(hitUid) && targetUid != hitUid && !_standingStateSystem.IsDown(_latchedQuery.Comp(hitUid).Host);
    }

    // Nothing may carry an infector off its host, such as an explosion's push.
    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<KsFloodLatchedComponent, TransformComponent, PhysicsComponent>();
        while (query.MoveNext(out var uid, out var latchedComponent, out var transformComponent, out var physicsComponent))
        {
            if (latchedComponent.LifeStage > ComponentLifeStage.Running ||
                transformComponent.ParentUid != latchedComponent.Host ||
                transformComponent.LocalPosition.EqualsApprox(latchedComponent.Offset))
                continue;

            _transformSystem.SetLocalPosition(uid, latchedComponent.Offset, transformComponent);
            _physicsSystem.ResetDynamics(uid, physicsComponent);
        }
    }

    #region Events

    [SubscribeLocalEvent]
    private void OnStartup(Entity<KsFloodLatchedComponent> entity, ref ComponentStartup args)
    {
        _actionBlockerSystem.UpdateCanMove(entity);
        _alertsSystem.ShowAlert(entity.Owner, LatchedAlert);

        var ev = new KsFloodAttachedEvent(entity.Comp.Host);
        RaiseLocalEvent(entity, ref ev);
    }

    [SubscribeLocalEvent]
    private void OnShutdown(Entity<KsFloodLatchedComponent> entity, ref ComponentShutdown args)
    {
        var hostUid = entity.Comp.Host;
        if (_hostQuery.TryComp(hostUid, out var hostComponent) && hostComponent.Infector == entity.Owner &&
            hostComponent.LifeStage <= ComponentLifeStage.Running)
            RemCompDeferred<KsFloodHostComponent>(hostUid);

        if (!TerminatingOrDeleted(entity))
        {
            _actionBlockerSystem.UpdateCanMove(entity);
            _alertsSystem.ClearAlert(entity.Owner, LatchedAlert);

            // A state brings its own transform.
            if (!_gameTiming.ApplyingState && !TerminatingOrDeleted(hostUid) && Transform(entity).ParentUid == hostUid)
            {
                _transformSystem.PlaceNextTo(entity.Owner, hostUid);
                _physicsSystem.ResetDynamics(entity, Comp<PhysicsComponent>(entity));
            }
        }

        var ev = new KsFloodDetachedEvent(hostUid);
        RaiseLocalEvent(entity, ref ev);
    }

    [SubscribeLocalEvent]
    private void OnHostShutdown(Entity<KsFloodHostComponent> entity, ref ComponentShutdown args)
    {
        if (IsLatchedTo(entity.Comp.Infector, entity.Owner))
            Detach(entity.Comp.Infector);
    }

    // Or the infector would be deleted along with its host. Everything on a map being deleted goes with it.
    [SubscribeLocalEvent]
    private void OnHostTerminating(Entity<KsFloodHostComponent> entity, ref EntityTerminatingEvent args)
    {
        if (!_gameTiming.ApplyingState && IsLatchedTo(entity.Comp.Infector, entity.Owner) &&
            !TerminatingOrDeleted(entity.Comp.Infector) && !TerminatingOrDeleted(Transform(entity).ParentUid))
            _transformSystem.PlaceNextTo(entity.Comp.Infector, entity.Owner);
    }

    [SubscribeLocalEvent]
    private void OnParentChanged(Entity<KsFloodLatchedComponent> entity, ref EntParentChangedMessage args)
    {
        if (!_gameTiming.ApplyingState && args.Transform.ParentUid != entity.Comp.Host && !TerminatingOrDeleted(entity))
            Detach(entity);
    }

    [SubscribeLocalEvent]
    private void OnUpdateCanMove(Entity<KsFloodLatchedComponent> entity, ref UpdateCanMoveEvent args)
    {
        if (entity.Comp.LifeStage <= ComponentLifeStage.Running)
            args.Cancel();
    }

    [SubscribeLocalEvent]
    private void OnPullAttempt(Entity<KsFloodLatchedComponent> entity, ref BeingPulledAttemptEvent args)
        => args.Cancel();

    // With mob pushing on, an infector would push its host away while being carried along, so that the two overlap
    // and slide on forever.
    [SubscribeLocalEvent]
    private void OnMobTargetCollide(Entity<KsFloodLatchedComponent> entity, ref AttemptMobTargetCollideEvent args)
        => args.Cancelled = true;

    [SubscribeLocalEvent]
    private void OnMobCollide(Entity<KsFloodLatchedComponent> entity, ref AttemptMobCollideEvent args)
        => args.Cancelled = true;

    [SubscribeLocalEvent]
    private void OnHostPreventCollide(Entity<KsFloodHostComponent> entity, ref PreventCollideEvent args)
        => SpareFromProjectile(ref args);

    [SubscribeLocalEvent]
    private void OnPreventCollide(Entity<KsFloodLatchedComponent> entity, ref PreventCollideEvent args)
        => SpareFromProjectile(ref args);

    private void SpareFromProjectile(ref PreventCollideEvent args)
    {
        if (!args.Cancelled && _projectileQuery.HasComp(args.OtherEntity) &&
            IsSpared(args.OurEntity, _targetedQuery.CompOrNull(args.OtherEntity)?.Target))
            args.Cancelled = true;
    }

    #endregion
}
