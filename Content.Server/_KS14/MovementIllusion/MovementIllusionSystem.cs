using System.Runtime.CompilerServices;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;
using DependencyAttribute = Robust.Shared.IoC.DependencyAttribute;

namespace Content.Server._KS14.MovementIllusion;

public sealed partial class MovementIllusionSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private SharedPhysicsSystem _physicsSystem = default!;

    [Dependency] private EntityQuery<MovementIllusionMapComponent> _illusionMapQuery = default!;
    [Dependency] private EntityQuery<MovementIllusionFocusComponent> _illusionFocusQuery = default!;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;

    public static readonly TimeSpan CleanupDelay = TimeSpan.FromSeconds(120f);
    public static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(6f);
    private TimeSpan _nextUpdate = TimeSpan.MinValue;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_gameTiming.CurTime < _nextUpdate)
            return;

        _nextUpdate = _gameTiming.CurTime + UpdateInterval;

        var eqe = EntityQueryEnumerator<MovementIllusionBanishedComponent, PhysicsComponent>();
        while (eqe.MoveNext(out var uid, out var illusionBanishedComponent, out var physicsComponent))
        {
            // Only what is still loose in an illusion map is ever deleted: a mark left behind by an entity that has
            //     since been put in a container, or taken to another map, is dropped instead.
            if (!_illusionMapQuery.HasComponent(Transform(uid).ParentUid))
            {
                RemCompDeferred<MovementIllusionBanishedComponent>(uid);
                continue;
            }

            if (_gameTiming.CurTime > illusionBanishedComponent.DeleteTime)
            {
                QueueDel(uid);
                continue;
            }

            _physicsSystem.SetLinearVelocity(uid, illusionBanishedComponent.Velocity, wakeBody: false, body: physicsComponent);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)] // The server can handle it
    [SubscribeLocalEvent]
    private void OnParentChanged(ref EntParentChangedMessage args)
    {
        // Only what is parented straight to the illusion map, off the focus grid, is banished. Anything else (a body
        //     part, an item in a hand or a bag, a mob on a strap, whatever has left the map) is not, and loses its mark.
        if (_illusionMapQuery.TryGetComponent(args.Transform.ParentUid, out var illusionMapComponent) &&
            !Paused(args.Transform.ParentUid) &&
            !_illusionFocusQuery.HasComponent(args.Entity) &&
            _physicsQuery.TryGetComponent(args.Entity, out var physicsComponent))
        {
            var illusionBanishedComponent = EnsureComp<MovementIllusionBanishedComponent>(args.Entity);
            illusionBanishedComponent.DeleteTime = _gameTiming.CurTime + CleanupDelay;
            illusionBanishedComponent.Velocity = illusionMapComponent.Velocity;

            _physicsSystem.SetLinearVelocity(args.Entity, physicsComponent.LinearVelocity + illusionBanishedComponent.Velocity, body: physicsComponent);
            return;
        }

        if (HasComp<MovementIllusionBanishedComponent>(args.Entity))
            RemCompDeferred<MovementIllusionBanishedComponent>(args.Entity);
    }
}
