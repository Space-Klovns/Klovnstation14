using System.Numerics;
using Content.Shared._KS14.Weapons.Ranged;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;

namespace Content.Shared.Weapons.Ranged.Systems;

// Partial: KsGunPushbackComponent's push, kept apart from the upstream shooting code.
public abstract partial class SharedGunSystem
{
    /// <summary>
    ///     Pushes <paramref name="user"/> back from a shot of a gun with <see cref="KsGunPushbackComponent"/>, or the grid
    ///         they stand on when they don't float.
    /// </summary>
    /// <param name="floats">Whether the shooter is pushed rather than held in place, from <see cref="ShooterImpulseEvent"/>.</param>
    /// <returns>Whether the gun has the component, so its push replaces the usual recoil.</returns>
    private bool KsTryPushback(EntityUid gunUid, Entity<PhysicsComponent> user, bool floats, EntityCoordinates fromCoordinates, EntityCoordinates toCoordinates)
    {
        if (!TryComp<KsGunPushbackComponent>(gunUid, out var pushback))
            return false;

        var fromMap = TransformSystem.ToMapCoordinates(fromCoordinates).Position;
        var toMap = TransformSystem.ToMapCoordinates(toCoordinates).Position;
        var shotDirection = (toMap - fromMap).Normalized();
        if (!float.IsFinite(shotDirection.X) || !float.IsFinite(shotDirection.Y))
            return true;

        if (floats)
        {
            Physics.ApplyLinearImpulse(user, -shotDirection * pushback.UserImpulse, body: user.Comp);
            return true;
        }

        var userTransform = Transform(user);
        if (pushback.GridImpulse != 0f && userTransform.GridUid is { } gridUid && gridUid == userTransform.ParentUid)
            KsPushGrid(gridUid, -shotDirection * pushback.GridImpulse, userTransform.LocalPosition);

        return true;
    }

    /// <summary>
    ///     Pushes the grid a shooter stands on, at their position on it. The server's alone: grids are not predicted.
    /// </summary>
    protected virtual void KsPushGrid(EntityUid gridUid, Vector2 impulse, Vector2 localPosition)
    {
    }
}
