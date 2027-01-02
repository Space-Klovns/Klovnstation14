using System.Numerics;
using Content.Shared._KS14.Klovnmed.Dismemberment;
using Content.Shared._KS14.Random.Helpers;
using Content.Shared.Body;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Robust.Shared.Collections;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.Klovnmed.DismembermentByDamage;

public sealed partial class DismembermentByDamageSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private DismembermentSystem _dismembermentSystem = default!;
    [Dependency] private DamageableSystem _damageableSystem = default!;

    [Dependency] private EntityQuery<DismembermentByDamageComponent> _dismembermentByDamageQuery = default!;

    /// <summary>
    ///     What part of the damage accumulated is left after a second.
    /// </summary>
    public const float DecayCoefficient = 0.65f;

    /// <summary>
    ///     How long after losing a limb a body can't lose another.
    /// </summary>
    public static readonly TimeSpan FuckupCooldown = TimeSpan.FromSeconds(1);

    [SubscribeLocalEvent]
    private void OnInit(Entity<DismembermentByDamageComponent> entity, ref ComponentStartup args)
    {
        if (entity.Comp.LastUpdate != TimeSpan.MinValue)
            return;

        entity.Comp.LastUpdate = _gameTiming.CurTime;
        Dirty(entity);
    }

    [SubscribeLocalEvent]
    private void OnDamageTaken(Entity<DismembermentByDamageComponent> entity, ref DamageChangedEvent args)
    {
        // Thank you masulita
        if (!_gameTiming.IsFirstTimePredicted)
            return;

        if (!args.DamageIncreased ||
            args.DamageDelta is not { } totalDamageDelta)
            return;

        var damageDelta = SumDamage(totalDamageDelta, entity.Comp.DamageTypes);
        if (damageDelta <= entity.Comp.DeltaDamageThreshold)
            return;

        entity.Comp.LastAccumulatedDamage = LazyEvaluateAccumulatedDamageSince(entity.Comp) + damageDelta;
        entity.Comp.LastUpdate = _gameTiming.CurTime;

        if (_gameTiming.CurTime > entity.Comp.NextFuckup)
            TryFuckUp(entity, args.Origin);

        Dirty(entity);
    }

    private void TryFuckUp(Entity<DismembermentByDamageComponent> entity, EntityUid? origin = null)
    {
        if (entity.Comp.LastAccumulatedDamage < entity.Comp.AccumulatedDamageThreshold * entity.Comp.AccumulatedWeakening.Evaluate(GetWeakeningDamage(entity.AsNullable())) ||
            !TryComp<BodyComponent>(entity, out var bodyComponent))
            return;

        var eligibleUids = new ValueList<EntityUid>();
        foreach (var (category, organEntity) in bodyComponent.PresentOrganCategories)
        {
            if (!entity.Comp.OrganCategories.Contains(category))
                continue;

            eligibleUids.Add(organEntity.Owner);
        }

        if (eligibleUids.Count == 0)
            return;

        var deltaUnit = Vector2.Zero;

        // What did the damage can be gone by the time it lands, as the thrower of a spear in the air, or on another map.
        if (EntityManager.TransformQuery.TryComp(origin, out var originTransform) &&
            originTransform.MapID == Transform(entity).MapID)
        {
            deltaUnit = _transformSystem.GetWorldPosition(entity.Owner) - _transformSystem.GetWorldPosition(originTransform);
            Vector2Helpers.Normalize(ref deltaUnit);
        }

        var predictedRandom = KsSharedRandomExtensions.RandomWithHashCodeCombinedSeed(
            (int)_gameTiming.CurTick.Value,
            KsSharedRandomExtensions.GetNetId(entity.Owner, EntityManager),
            eligibleUids.Count
        );
        _dismembermentSystem.DismemberPart(entity.Owner, predictedRandom.Pick(eligibleUids), direction: deltaUnit + predictedRandom.NextVector2(1.5f), throwSpeed: 12f, cause: origin, predictedRandom: predictedRandom);

        entity.Comp.NextFuckup = _gameTiming.CurTime + FuckupCooldown;
    }

    /// <summary>
    ///     What to multiply the threshold for hacking a part off this body by, for how damaged it is
    ///         (<see cref="DismembermentByDamageComponent.Weakening"/>). Always 1 for a body without the component. Not for
    ///         limbs lost to accumulated damage, which have a curve of their own.
    /// </summary>
    public float GetThresholdMultiplier(Entity<DismembermentByDamageComponent?> entity)
    {
        if (!_dismembermentByDamageQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false))
            return 1f;

        return entity.Comp.Weakening.Evaluate(GetWeakeningDamage(entity));
    }

    /// <returns>How much of the damage on the body is of a type that weakens it, 0 without the component.</returns>
    public float GetWeakeningDamage(Entity<DismembermentByDamageComponent?> entity)
    {
        return SumWeakeningDamage(entity, _damageableSystem.GetAllDamage(entity.Owner));
    }

    /// <returns>How much of <paramref name="damage"/> is of a type that weakens the body, 0 without the component.</returns>
    public float SumWeakeningDamage(Entity<DismembermentByDamageComponent?> entity, DamageSpecifier damage)
    {
        if (!_dismembermentByDamageQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false))
            return 0f;

        return SumDamage(damage, entity.Comp.WeakeningDamageTypes);
    }

    private static float SumDamage(DamageSpecifier damage, HashSet<ProtoId<DamageTypePrototype>> types)
    {
        var sum = 0f;
        foreach (var (type, amount) in damage.DamageDict)
        {
            if (types.Contains(type))
                sum += (float)amount;
        }

        return sum;
    }

    public static float LazyEvaluateAccumulatedDamage(float accumulatedDamage, float deltaTime)
        => accumulatedDamage * MathF.Pow(DecayCoefficient, deltaTime);

    public float LazyEvaluateAccumulatedDamageSince(DismembermentByDamageComponent component)
        => LazyEvaluateAccumulatedDamage(component.LastAccumulatedDamage, (float)(_gameTiming.CurTime.TotalSeconds - component.LastUpdate.TotalSeconds));
}
