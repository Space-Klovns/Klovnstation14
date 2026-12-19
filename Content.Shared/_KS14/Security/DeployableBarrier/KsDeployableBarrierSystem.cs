using Content.Shared.Lock;
using Content.Shared.Security.Components;
using Content.Shared.Security.Systems;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.Shared._KS14.Security.DeployableBarrier;

/// <summary>
/// A barrier that starts locked (mapped deployed) is anchored and made hard by <see cref="DeployableBarrierSystem"/>
/// at map init, but its body keeps the prototype's <c>canCollide: false</c>, so nothing hits it. Deploying by hand
/// unanchors first, which turns collision on; this does the same for the map-init path.
/// </summary>
public sealed partial class KsDeployableBarrierSystem : EntitySystem
{
    [Dependency] private SharedPhysicsSystem _physicsSystem = default!;
    [Dependency] private EntityQuery<DeployableBarrierComponent> _barrierQuery = default!;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;

    // LockComponent rather than DeployableBarrierComponent: that pair's MapInit belongs to the upstream system.
    [SubscribeLocalEvent(after: [typeof(DeployableBarrierSystem)])]
    private void OnLockMapInit(Entity<LockComponent> entity, ref MapInitEvent args)
    {
        if (!entity.Comp.Locked
            || !_barrierQuery.HasComp(entity)
            || !Transform(entity).Anchored
            || !_physicsQuery.TryComp(entity, out var physicsComponent))
            return;

        _physicsSystem.SetCanCollide(entity, true, body: physicsComponent);
    }
}
