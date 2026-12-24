using System.Numerics;
using Robust.Shared.Physics.Components;

namespace Content.Shared._KS14.Portal;

public sealed partial class KsPortalTravelSystem
{
    /// <summary>
    ///     How fast an entity moves as seen from a portal, in map axes. Neither velocity alone is enough: a body's
    ///         own is relative to the grid it stands on, and the portal may be riding a grid of its own.
    /// </summary>
    private Vector2 GetVelocityRelativeTo(EntityUid portalUid, Entity<TransformComponent, PhysicsComponent> entity)
    {
        var entityVelocity = _physicsSystem.GetMapLinearVelocity(entity.Owner, component: entity.Comp2, xform: entity.Comp1);
        return entityVelocity - GetPortalVelocityAt(portalUid, _transformSystem.GetWorldPosition(entity.Comp1));
    }

    /// <summary>
    ///     Gives an entity the velocity that looks like <paramref name="relativeVelocity"/> from a portal, whatever
    ///         either of them stands on. The entity has to be where it is going to be already.
    /// </summary>
    private void SetVelocityRelativeTo(EntityUid portalUid, Entity<TransformComponent, PhysicsComponent> entity, Vector2 relativeVelocity)
    {
        var change = relativeVelocity - GetVelocityRelativeTo(portalUid, entity);
        _physicsSystem.SetLinearVelocity(entity.Owner, entity.Comp2.LinearVelocity + change, body: entity.Comp2);
    }

    /// <summary>
    ///     The map velocity of a point carried along with a portal, turning with it if its grid turns.
    /// </summary>
    /// <remarks>
    ///     Not the engine's overload for coordinates, which leaves the turning out.
    /// </remarks>
    private Vector2 GetPortalVelocityAt(EntityUid portalUid, Vector2 worldPosition)
    {
        var (linearVelocity, angularVelocity) = _physicsSystem.GetMapVelocities(portalUid);
        return linearVelocity + Vector2Helpers.Cross(angularVelocity, worldPosition - _transformSystem.GetWorldPosition(portalUid));
    }
}
