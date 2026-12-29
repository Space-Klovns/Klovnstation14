using System.Numerics;
using Content.Shared._KS14.Companions;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.Server._KS14.Companions;

/// <summary>
///     Steers every hovering companion after its hover point: the owner's spot on its grid or map (followed into a
///         locker or pod) plus the entry's offset, in that grid's frame, so the owner turning doesn't swing it round.
///         It moves at <see cref="KsCompanionEntry.HoverStiffness"/> times the distance left, capped at
///         <see cref="KsCompanionEntry.HoverMaxSpeed"/>, so it trails and settles; past
///         <see cref="KsCompanionEntry.HoverSnapDistance"/>, or on another map, it is put there at once.
/// </summary>
/// <remarks>
///     Its velocity is relative to its parent, so on the owner's grid that grid's own motion carries it for free.
///         Over another parent (the owner just stepped onto a shuttle) the difference between the two frames'
///         velocities is added, so a moving grid doesn't leave it behind.
/// </remarks>
public sealed partial class KsCompanionHoverSystem : EntitySystem
{
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private SharedPhysicsSystem _physicsSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private EntityQuery<KsCompanionsComponent> _companionsQuery = default!;

    /// <summary>
    ///     A hovering companion this close to its hover point stops there, rather than creeping at a vanishing speed.
    /// </summary>
    private const float HoverSettleDistance = 0.01f;

    public override void Initialize()
    {
        base.Initialize();

        // Before physics steps, so a push it took since (a shove, an explosion, its own gun's recoil) is overwritten
        //     before it ever moves them. Before the companions are respawned, so that one just spawned stays where it was
        //     put until the next tick.
        UpdatesBefore.Add(typeof(SharedPhysicsSystem));
        UpdatesBefore.Add(typeof(KsCompanionSystem));
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<KsCompanionComponent, PhysicsComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var companionComponent, out var physicsComponent, out var transformComponent))
        {
            if (companionComponent.Mode != KsCompanionMode.Hover ||
                companionComponent.Released ||
                companionComponent.OwnerUid is not { } ownerUid ||
                !_companionsQuery.TryComp(ownerUid, out var companionsComponent) ||
                companionComponent.Index >= companionsComponent.Companions.Count ||
                TerminatingOrDeleted(ownerUid))
                continue;

            Hover((uid, physicsComponent, transformComponent), ownerUid, companionsComponent.Companions[companionComponent.Index], frameTime);
        }
    }

    private void Hover(Entity<PhysicsComponent, TransformComponent> companion, EntityUid ownerUid, KsCompanionEntry entry, float frameTime)
    {
        // Put in something (picked up, boxed): it stays there, rather than being pulled back out.
        if (_containerSystem.IsEntityInContainer(companion.Owner))
            return;

        var hoverCoordinates = _transformSystem.GetMoverCoordinates(ownerUid).Offset(entry.Offset);
        var hoverMapCoordinates = _transformSystem.ToMapCoordinates(hoverCoordinates);
        if (hoverMapCoordinates.MapId == MapId.Nullspace)
            return;

        var companionMapCoordinates = _transformSystem.GetMapCoordinates(companion.Owner, companion.Comp2);
        var toHover = hoverMapCoordinates.Position - companionMapCoordinates.Position;
        var distance = toHover.Length();

        if (companionMapCoordinates.MapId != hoverMapCoordinates.MapId || distance > entry.HoverSnapDistance)
        {
            _transformSystem.SetCoordinates(companion.Owner, hoverCoordinates);
            _physicsSystem.SetLinearVelocity(companion.Owner, Vector2.Zero, body: companion.Comp1);
            return;
        }

        var velocity = Vector2.Zero;
        if (distance > HoverSettleDistance)
        {
            // Never so fast that it passes the point in one tick, whatever the stiffness.
            var speed = MathF.Min(distance * entry.HoverStiffness, MathF.Min(entry.HoverMaxSpeed, distance / frameTime));
            velocity = toHover * (speed / distance);
        }

        if (companion.Comp2.ParentUid != hoverCoordinates.EntityId)
        {
            velocity += _physicsSystem.GetMapLinearVelocity(hoverCoordinates) -
                        _physicsSystem.GetMapLinearVelocity(companion.Comp2.Coordinates);
        }

        _physicsSystem.SetLinearVelocity(companion.Owner, velocity, body: companion.Comp1);
    }
}
