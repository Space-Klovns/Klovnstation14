using System.Numerics;
using Content.Shared._KS14.BloodSpray;
using Content.Shared._KS14.Klovnmed;
using Content.Shared._KS14.Klovnmed.Dismemberment;
using Content.Shared.Body;
using Content.Shared.Body.Components;
using Content.Shared.FixedPoint;
using Robust.Shared.Collections;
using Robust.Shared.Random;

namespace Content.Server.Explosion.EntitySystems;

// This partial is for KS14s klovnmeds dismemberment

public sealed partial class ExplosionSystem
{
    [Dependency] private DismembermentSystem _dismembermentSystem = default!;
    [Dependency] private BloodSpraySystem _bloodSpraySystem = default!;

    /// <summary>
    ///     What an explosion can take off, each as likely as the others. Never the head.
    /// </summary>
    private const BodyPartType DismemberableParts = BodyPartType.Arm | BodyPartType.Hand | BodyPartType.Leg | BodyPartType.Foot;

    /// <summary>
    ///     Takes limbs off a body that a single explosion hurt by at least its <see cref="BodyComponent.DismembermentThreshold"/>.
    /// </summary>
    /// <param name="damageTaken">What the body really took, without what it is immune to, such as structural damage.</param>
    private void KsTryDismember(Entity<BodyComponent?> entity, FixedPoint2 damageTaken, float throwForce, EntityUid? cause, Vector2 worldEpicenter)
    {
        if (!TryComp(entity, out entity.Comp) ||
            !_dismembermentSystem.CanDismemberByDamage(entity, damageTaken, out var totalDamage) ||
            EntityManager.IsQueuedForDeletion(entity)) // the damage gibbed it
            return;

        HandleExplosionDamage((entity, entity.Comp), throwForce, totalDamage.Value, cause, worldEpicenter);
    }

    private void HandleExplosionDamage(Entity<BodyComponent> entity, float throwForce, float totalDamage, EntityUid? cause, Vector2 worldEpicenter)
    {
        var bodyComponent = entity.Comp;
        // Its own, as it may be inside what the explosion hit.
        var transformComponent = Transform(entity);

        var worldPosition = _transformSystem.GetWorldPosition(transformComponent);
        var positionalDelta = worldPosition - worldEpicenter;
        var distance = positionalDelta.Length();

        Vector2Helpers.Normalize(ref positionalDelta);

        // One or two, but only one from further away.
        var maximumDismemberments = Math.Min(Math.Max(1, (int)(3f / Math.Max(1f, distance))), _robustRandom.Next(1, 3));

        for (var i = 0; i < maximumDismemberments; i++)
        {
            // Only the server runs explosions, so nothing needs to be predicted here. The seeded random that prediction
            //      uses would favour some limbs, as two of its rolls for one body in one tick are much alike.
            var eligibleUids = new ValueList<EntityUid>();
            foreach (var (category, organEntity) in bodyComponent.PresentOrganCategories)
            {
                if ((OrganSearchSystem.GetPartType(category) & DismemberableParts) != 0)
                    eligibleUids.Add(organEntity.Owner);
            }

            if (eligibleUids.Count == 0)
                break;

            _dismembermentSystem.DismemberPart((entity.Owner, transformComponent), _robustRandom.Pick(eligibleUids), direction: positionalDelta, throwSpeed: KsItemThrowSpeed(throwForce), cause: cause);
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
