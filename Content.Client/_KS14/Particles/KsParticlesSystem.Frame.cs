using System.Numerics;
using Content.Shared._KS14.Particles;
using Robust.Shared.Map;

namespace Content.Client._KS14.Particles;

/// <summary>
///     Keeps an emitter's frame, where it is and how it is turned, up to date with its entity.
/// </summary>
public sealed partial class KsParticlesSystem
{
    /// <summary>
    ///     Where the emitter is this frame, for spawning into the world and for drawing.
    /// </summary>
    private void UpdateFrame(KsParticlesComponent particlesComponent, KsParticleEmitterComponent emitterComponent, KsParticlesPrototype prototype, TransformComponent transformComponent)
    {
        SetMap(emitterComponent, prototype, transformComponent.MapID);

        var (worldPosition, worldRotation) = TransformSystem.GetWorldPositionRotation(transformComponent);

        // Not following the entity means square to the grid it stands on, as sprites are drawn and as the eye is
        //      turned, not square to the map: a station grid is usually turned, and "up" is the grid's up (#453).
        var rotation = prototype.FollowRotation
            ? worldRotation
            : transformComponent.GridUid is { } gridUid ? TransformSystem.GetWorldRotation(gridUid) : Angle.Zero;
        rotation += particlesComponent.Rotation;

        var origin = worldPosition + rotation.RotateVec(particlesComponent.Offset) +
            worldRotation.RotateVec(particlesComponent.RotatingOffset);
        if (emitterComponent.Origin == origin && emitterComponent.Rotation.Theta == rotation.Theta &&
            emitterComponent.FrameScale == particlesComponent.Scale)
            return;

        emitterComponent.Rotation = rotation;
        emitterComponent.Origin = origin;
        emitterComponent.FrameScale = particlesComponent.Scale;
        emitterComponent.BoundsDirty = true;
        emitterComponent.Matrix = prototype.Space == KsParticleSpace.Local
            ? prototype.Transform * Matrix3Helpers.CreateTransform(emitterComponent.Origin, rotation, new Vector2(particlesComponent.Scale))
            : Matrix3x2.Identity;
    }

    /// <summary>
    ///     Takes the emitter to the map its entity is on. Particles in the world stay behind when the entity leaves one,
    ///         and the emitter draws on a single map, so they go: kept, they would show at the same place on the new map.
    /// </summary>
    private static void SetMap(KsParticleEmitterComponent emitterComponent, KsParticlesPrototype prototype, MapId mapId)
    {
        if (emitterComponent.MapId == mapId)
            return;

        // Nullspace is an emitter that has had no frame yet, whose particles were spawned on the map it is on.
        if (emitterComponent.MapId != MapId.Nullspace && prototype.Space == KsParticleSpace.World)
        {
            emitterComponent.Alive = 0;
            emitterComponent.BoundsDirty = true;
        }

        emitterComponent.MapId = mapId;
    }
}
