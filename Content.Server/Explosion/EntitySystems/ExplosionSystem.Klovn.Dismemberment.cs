using System.Numerics;
using Content.Shared._KS14.BloodSpray;
using Content.Shared._KS14.Klovnmed;
using Content.Shared._KS14.Klovnmed.Dismemberment;
using Content.Shared._KS14.Random.Helpers;
using Content.Shared.Body;
using Content.Shared.Body.Components;
using Content.Shared.FixedPoint;

namespace Content.Server.Explosion.EntitySystems;

// This partial is for KS14s klovnmeds dismemberment

public sealed partial class ExplosionSystem
{
    [Dependency] private DismembermentSystem _dismembermentSystem = default!;
    [Dependency] private BloodSpraySystem _bloodSpraySystem = default!;

    private readonly float[] _dismembermentTargetDistanceKeys = [0f, 1.25f, 2.5f, 7.5f]; // should be same length as below
    private readonly BodyPartType[] _dismembermentTargetDistanceValues = [BodyPartType.Leg, BodyPartType.Hand, BodyPartType.Arm, BodyPartType.Head]; // should be same length as above

    /// <summary>
    ///     Takes limbs off a body that a single explosion hurt by at least its <see cref="BodyComponent.DismembermentThreshold"/>.
    /// </summary>
    /// <param name="damageTaken">What the body really took, without what it is immune to, such as structural damage.</param>
    private void KsTryDismember(Entity<BodyComponent?> entity, FixedPoint2 damageTaken, float throwForce, EntityUid? cause, Vector2 worldEpicenter)
    {
        if (!_dismembermentSystem.CanDismemberByDamage(entity, damageTaken, out var totalDamage) ||
            EntityManager.IsQueuedForDeletion(entity)) // the damage gibbed it
            return;

        HandleExplosionDamage(entity, throwForce, totalDamage.Value, cause, worldEpicenter);
    }

    // holy hardcoding
    private void HandleExplosionDamage(Entity<BodyComponent?> entity, float throwForce, float totalDamage, EntityUid? cause, Vector2 worldEpicenter)
    {
        // Its own, as it may be inside what the explosion hit.
        var transformComponent = Transform(entity);

        var worldPosition = _transformSystem.GetWorldPosition(transformComponent);
        var positionalDelta = worldPosition - worldEpicenter;
        var distance = positionalDelta.Length();

        var eligiblePartTypeField = BodyPartType.Other;

        // point is that the further you get from epicenter the higher the potential damage area goes
        for (var i = 0; i < _dismembermentTargetDistanceValues.Length; i++)
        {
            if (distance < _dismembermentTargetDistanceKeys[i])
                break;

            eligiblePartTypeField |= _dismembermentTargetDistanceValues[i];
        }

        if (eligiblePartTypeField == BodyPartType.Other)
            return;

        Vector2Helpers.Normalize(ref positionalDelta);

        // maximum of 1 to (1 to 2) maximum number of dismemberments

        var distanceWithMinimumOne = Math.Max(1f, distance);
        var predictedRandom = KsSharedRandomExtensions.RandomWithHashCodeCombinedSeed(
            (int)_timing.CurTick.Value,
            KsSharedRandomExtensions.GetNetId(entity.Owner, EntityManager),
            (int)totalDamage
        );

        // maximum potential dismemberments gets lower with distance
        var maximumDismemberments = Math.Min(Math.Max(1, (int)(3f / distanceWithMinimumOne)), predictedRandom.Next(1, 3)); // IDFK

        for (var i = 0; i < maximumDismemberments; i++)
        {
            _dismembermentSystem.TryDismemberRandomBodyPartOfType(
                (entity, entity.Comp, transformComponent),
                eligiblePartTypeField,
                out _,
                direction: positionalDelta,
                throwSpeed: KsItemThrowSpeed(throwForce),
                cause: cause
            );
        }

        if (TryComp<BloodstreamComponent>(entity.Owner, out var bloodstreamComponent))
        {
            _bloodSpraySystem.HandleBleedEffects(
                (entity.Owner, bloodstreamComponent),
                totalDamage,
                positionalDelta
            );
        }
    }
}
