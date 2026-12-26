using Robust.Shared.Physics.Components;

namespace Content.Shared._Trauma.Projectiles;

public sealed partial class PredictedProjectileSystem
{
    /// <summary>
    ///     A round pushes what is lying down, by its momentum.
    /// </summary>
    private void KsPushDowned(EntityUid target, PhysicsComponent projectileBody)
    {
        if (_net.IsServer &&
            projectileBody.FixturesMass > float.Epsilon &&
            _standingStateSystem.IsDown(target))
            _physicsSystem.ApplyLinearImpulse(target, projectileBody.Momentum * _gunImpulse);
    }
}
