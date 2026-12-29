using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;

namespace Content.Shared._KS14.WallHealer;

/// <summary>
///     What each kind of <see cref="KsWallHealerPool"/> does to a patient. How much of a pool is left, and who may have
///         it, is up to <see cref="KsWallHealerSystem"/>.
/// </summary>
/// <remarks>
///     A new kind of pool needs a case in both <see cref="GetNeeded"/> and <see cref="Give"/>.
/// </remarks>
public sealed partial class KsWallHealerPoolSystem : EntitySystem
{
    [Dependency] private DamageableSystem _damageableSystem = default!;
    [Dependency] private SharedBloodstreamSystem _bloodstreamSystem = default!;
    [Dependency] private SharedSolutionContainerSystem _solutionContainerSystem = default!;

    [Dependency] private EntityQuery<BloodstreamComponent> _bloodstreamQuery = default!;
    [Dependency] private EntityQuery<DamageableComponent> _damageableQuery = default!;

    /// <summary>
    ///     How much of what <paramref name="pool"/> treats <paramref name="patient"/> is missing.
    /// </summary>
    public float GetNeeded(KsWallHealerPool pool, EntityUid patient)
    {
        switch (pool)
        {
            case KsWallHealerDamagePool damagePool:
                return GetNeededHealing(damagePool, patient);
            case KsWallHealerBloodPool bloodPool:
                return GetNeededBlood(bloodPool, patient);
            default:
                Log.Error($"{nameof(KsWallHealerPoolSystem)} doesn't know how to treat with a {pool.GetType().Name}.");
                return 0f;
        }
    }

    /// <summary>
    ///     Gives <paramref name="patient"/> up to <paramref name="amount"/> from <paramref name="pool"/>, returning how
    ///         much it actually gave.
    /// </summary>
    public float Give(KsWallHealerPool pool, EntityUid patient, float amount, EntityUid healer)
    {
        return pool switch
        {
            KsWallHealerDamagePool damagePool => Heal(damagePool, patient, amount, healer),
            KsWallHealerBloodPool bloodPool => GiveBlood(bloodPool, patient, amount),
            // Never needed, so never given: GetNeeded has logged it.
            _ => 0f,
        };
    }

    private float GetNeededHealing(KsWallHealerDamagePool pool, EntityUid patient)
    {
        return _damageableQuery.TryComp(patient, out var damageableComponent)
            ? GetPoolDamage(pool, _damageableSystem.GetPositiveDamage((patient, damageableComponent)))
            : 0f;
    }

    private float Heal(KsWallHealerDamagePool pool, EntityUid patient, float amount, EntityUid healer)
    {
        if (!_damageableQuery.TryComp(patient, out var damageableComponent))
            return 0f;

        // Split between the pool's types by how much of each there is, as tg's adjust_*_loss spreads it.
        var damage = _damageableSystem.GetPositiveDamage((patient, damageableComponent));
        var poolDamage = GetPoolDamage(pool, damage);
        if (poolDamage <= 0f)
            return 0f;

        var healing = new DamageSpecifier();
        foreach (var damageType in pool.DamageTypes)
        {
            if (damage.DamageDict.TryGetValue(damageType, out var value))
                healing.DamageDict[damageType] = FixedPoint2.New(-(float)value / poolDamage * amount);
        }

        var change = _damageableSystem.ChangeDamage((patient, damageableComponent),
            healing,
            ignoreResistances: true,
            interruptsDoAfters: false,
            origin: healer);

        return MathF.Max(-(float)change.GetTotal(), 0f);
    }

    /// <summary>
    ///     How much of <paramref name="damage"/> is of the pool's types.
    /// </summary>
    private static float GetPoolDamage(KsWallHealerDamagePool pool, DamageSpecifier damage)
    {
        var poolDamage = 0f;
        foreach (var damageType in pool.DamageTypes)
        {
            if (damage.DamageDict.TryGetValue(damageType, out var value))
                poolDamage += (float)value;
        }

        return poolDamage;
    }

    private float GetNeededBlood(KsWallHealerBloodPool pool, EntityUid patient)
    {
        if (!_bloodstreamQuery.TryComp(patient, out var bloodstreamComponent))
            return 0f;

        var missingLevel = pool.TargetBloodLevel - GetPreciseBloodLevel((patient, bloodstreamComponent));
        return MathF.Max(missingLevel, 0f) * (float)bloodstreamComponent.BloodReferenceSolution.Volume;
    }

    private float GiveBlood(KsWallHealerBloodPool pool, EntityUid patient, float amount)
    {
        if (!_bloodstreamQuery.TryComp(patient, out var bloodstreamComponent))
            return 0f;

        var levelBefore = GetPreciseBloodLevel((patient, bloodstreamComponent));
        _bloodstreamSystem.TryRegulateBloodLevel((patient, bloodstreamComponent), FixedPoint2.New(amount), pool.TargetBloodLevel);
        var levelAfter = GetPreciseBloodLevel((patient, bloodstreamComponent));

        return MathF.Max(levelAfter - levelBefore, 0f) * (float)bloodstreamComponent.BloodReferenceSolution.Volume;
    }

    /// <summary>
    ///     The patient's blood level as a fraction of normal volume, like
    ///         <see cref="SharedBloodstreamSystem.GetBloodLevel"/> but without rounding to a <see cref="FixedPoint2"/>:
    ///         at hundredths of a 600u bloodstream that is 6u, more than one treatment restores.
    /// </summary>
    private float GetPreciseBloodLevel(Entity<BloodstreamComponent> patient)
    {
        var referenceSolution = patient.Comp.BloodReferenceSolution;
        if (referenceSolution.Volume <= FixedPoint2.Zero
            || !_solutionContainerSystem.TryGetSolution(patient.Owner, patient.Comp.BloodSolutionName, out _, out var bloodSolution))
            return 0f;

        var level = patient.Comp.MaxVolumeModifier;
        foreach (var (reagentId, referenceQuantity) in referenceSolution.Contents)
        {
            if (referenceQuantity > FixedPoint2.Zero)
                level = MathF.Min(level, (float)bloodSolution.GetTotalPrototypeQuantity(reagentId.Prototype) / (float)referenceQuantity);
        }

        return level;
    }
}
