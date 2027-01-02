using System.Numerics;
using Robust.Shared.Physics.Components;

namespace Content.Shared._KS14.Portal;

public sealed partial class KsPortalTravelSystem
{
    /// <summary>
    ///     How fast an entity moves as seen from a portal, in map axes. Neither velocity alone is enough: a body's
    ///         own is relative to the grid it stands on, and the portal may be riding a grid of its own.
    /// </summary>
    public Vector2 GetVelocityRelativeTo(EntityUid portalUid, Entity<TransformComponent, PhysicsComponent> entity)
    {
        var entityVelocity = _physicsSystem.GetMapLinearVelocity(entity.Owner, component: entity.Comp2, xform: entity.Comp1);
        return entityVelocity - GetPortalVelocityAt(portalUid, _transformSystem.GetWorldPosition(entity.Comp1));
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
