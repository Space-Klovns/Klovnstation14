using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Access.Systems;
using Content.Shared.Body.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Events;
using Content.Shared.Damage;
using Content.Shared.Emag.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Popups;
using Robust.Shared.Containers;

namespace Content.Shared._KS14.WallHealer;

public sealed partial class KsWallHealerSystem
{
    /// <summary>
    ///     One treatment of the patient whose hand is in: as much as each pool can give, up to what the patient needs and
    ///         what their ID card allows. A <paramref name="quiet"/> treatment says nothing and isn't counted: the one
    ///         given as a hand goes in, whose message would land on top of the one for putting it in.
    /// </summary>
    private void Treat(Entity<KsWallHealerComponent> healer, EntityUid patient, bool quiet = false)
    {
        // Treatment draws on what the pools hold, not on a recharge still being worked out.
        StopRecharging(healer);

        // Unpowered, it just sits there, and the wait isn't started.
        if (!_powerReceiverSystem.IsPowered(healer.Owner))
            return;

        healer.Comp.NextTreatment = _gameTiming.CurTime + healer.Comp.TreatmentInterval;
        if (!quiet)
            healer.Comp.TreatmentCount++;

        Dirty(healer);

        if (!_injurableQuery.TryComp(patient, out var injurableComponent)
            || injurableComponent.DamageContainer is not { } damageContainer
            || !healer.Comp.TreatableDamageContainers.Contains(damageContainer))
        {
            FailTreatment(healer, patient, "ks-wall-healer-not-organic");
            return;
        }

        var injectEvent = new TargetBeforeInjectEvent(patient, healer, patient);
        RaiseLocalEvent(patient, ref injectEvent);
        if (injectEvent.Cancelled)
        {
            FailTreatment(healer, patient, "ks-wall-healer-blocked");
            return;
        }

        if (_emagSystem.CheckFlag(healer, EmagType.Interaction))
        {
            // A copy, as damage modifiers scale the specifier they are given in place.
            _damageableSystem.ChangeDamage(patient, new DamageSpecifier(healer.Comp.EmaggedDamage), interruptsDoAfters: false, origin: healer);
            _forensicsSystem.TransferDna(healer, patient);
            _audioSystem.PlayPredicted(healer.Comp.EmaggedSound, healer, patient);

            if (ShouldGiveFeedback(healer.Comp.TreatmentCount, healer.Comp.SuccessFeedbackInterval))
                _popupSystem.PopupEntity(KsPopupMessage.Create("ks-wall-healer-emagged-treatment"), patient, patient, type: PopupType.MediumCaution);

            return;
        }

        // What each pool would give, before the ID card has its say.
        var amounts = new float[healer.Comp.Pools.Count];
        var total = 0f;
        var anyEmptyPoolNeeded = false;
        for (var i = 0; i < amounts.Length; i++)
        {
            var pool = healer.Comp.Pools[i];
            var needed = GetNeeded(pool, patient);
            if (needed <= 0f)
                continue;

            var available = GetPoolAmount(healer, i);
            if (available <= 0f)
                anyEmptyPoolNeeded = true;

            amounts[i] = MathF.Min(pool.Capacity * healer.Comp.TreatmentFraction, MathF.Min(available, needed));
            total += amounts[i];
        }

        if (total <= 0f)
        {
            if (anyEmptyPoolNeeded)
                FailTreatment(healer, patient, "ks-wall-healer-needs-recharge");
            else
                FailTreatment(healer, patient, "ks-wall-healer-healthy", fromPatient: true);
            return;
        }

        Entity<KsWallHealerAllowanceComponent>? allowance = null;
        if (healer.Comp.RequiresIdCard || healer.Comp.Allowance != null)
        {
            var hasIdCard = _idCardSystem.TryFindIdCard(patient, out var idCard);
            if (!hasIdCard && healer.Comp.RequiresIdCard)
            {
                FailTreatment(healer, patient, "ks-wall-healer-no-id");
                return;
            }

            if (hasIdCard && healer.Comp.Allowance is { } allowanceId)
            {
                allowance = ResolveAllowance(idCard);

                // Only the server adds the allowance, so a client's first prediction for a card goes unlimited.
                if (allowance is { } allowanceEntity)
                {
                    var remaining = GetRemainingAllowance(allowanceEntity, allowanceId);
                    if (remaining <= 0f)
                    {
                        FailTreatment(healer, patient, "ks-wall-healer-allowance-spent", arguments: [("card", idCard.Owner)]);
                        return;
                    }

                    if (total > remaining)
                    {
                        var scale = remaining / total;
                        for (var i = 0; i < amounts.Length; i++)
                            amounts[i] *= scale;
                    }
                }
            }
        }

        var treated = 0f;
        for (var i = 0; i < amounts.Length; i++)
        {
            if (amounts[i] <= 0f)
                continue;

            var given = Give(healer.Comp.Pools[i], patient, amounts[i], healer);
            healer.Comp.PoolAmounts[i] = MathF.Max(GetPoolAmount(healer, i) - given, 0f);
            treated += given;
        }

        if (treated <= 0f)
        {
            FailTreatment(healer, patient, "ks-wall-healer-healthy", fromPatient: true);
            return;
        }

        if (allowance is { } spentAllowance && healer.Comp.Allowance is { } spentAllowanceId)
            SpendAllowance(spentAllowance, spentAllowanceId, treated);

        Dirty(healer);
        RaisePoolsChanged(healer);
        _forensicsSystem.TransferDna(healer, patient);
        _audioSystem.PlayPredicted(healer.Comp.TreatedSound, healer, patient);

        if (ShouldGiveFeedback(healer.Comp.TreatmentCount, healer.Comp.SuccessFeedbackInterval))
            _popupSystem.PopupEntity(KsPopupMessage.Create("ks-wall-healer-treated"), patient, patient);
    }

    /// <summary>
    ///     A treatment that did nothing: the station's refusal shows over the station, unless
    ///         <paramref name="fromPatient"/>, for something about the patient themselves.
    /// </summary>
    private void FailTreatment(Entity<KsWallHealerComponent> healer,
        EntityUid patient,
        string messageId,
        (string, object)[]? arguments = null,
        bool fromPatient = false)
    {
        arguments ??= [];
        _audioSystem.PlayPredicted(healer.Comp.FailedSound, healer, patient);

        if (!ShouldGiveFeedback(healer.Comp.TreatmentCount, healer.Comp.FailureFeedbackInterval))
            return;

        var messageArguments = new (string, object)[arguments.Length + 1];
        messageArguments[0] = ("healer", healer.Owner);
        arguments.CopyTo(messageArguments, 1);
        _popupSystem.PopupEntity(KsPopupMessage.Create(messageId, messageArguments), fromPatient ? patient : healer.Owner, patient);
    }

    /// <summary>
    ///     Feedback on the first of every <paramref name="interval"/> counted treatments, so a patient isn't told the
    ///         same thing every few seconds; none before the first counted one.
    /// </summary>
    private static bool ShouldGiveFeedback(int treatmentCount, int interval)
    {
        return treatmentCount > 0 && (interval <= 1 || (treatmentCount - 1) % interval == 0);
    }

    /// <summary>
    ///     How much of what <paramref name="pool"/> treats <paramref name="patient"/> is missing.
    /// </summary>
    private float GetNeeded(KsWallHealerPool pool, EntityUid patient)
    {
        switch (pool)
        {
            case KsWallHealerDamagePool damagePool:
            {
                if (!_damageableQuery.TryComp(patient, out var damageableComponent))
                    return 0f;

                var needed = 0f;
                var damage = _damageableSystem.GetPositiveDamage((patient, damageableComponent));
                foreach (var damageType in damagePool.DamageTypes)
                {
                    if (damage.DamageDict.TryGetValue(damageType, out var value))
                        needed += (float)value;
                }

                return needed;
            }
            case KsWallHealerBloodPool bloodPool:
            {
                if (!_bloodstreamQuery.TryComp(patient, out var bloodstreamComponent))
                    return 0f;

                var missingLevel = bloodPool.TargetBloodLevel - GetPreciseBloodLevel((patient, bloodstreamComponent));
                return MathF.Max(missingLevel, 0f) * (float)bloodstreamComponent.BloodReferenceSolution.Volume;
            }
            default:
                Log.Error($"{nameof(KsWallHealerSystem)} doesn't know how to treat with a {pool.GetType().Name}.");
                return 0f;
        }
    }

    /// <summary>
    ///     Gives <paramref name="patient"/> up to <paramref name="amount"/> from <paramref name="pool"/>, returning how
    ///         much it actually gave.
    /// </summary>
    private float Give(KsWallHealerPool pool, EntityUid patient, float amount, EntityUid healer)
    {
        switch (pool)
        {
            case KsWallHealerDamagePool damagePool:
            {
                if (!_damageableQuery.TryComp(patient, out var damageableComponent))
                    return 0f;

                // Split between the pool's types by how much of each there is, as tg's adjust_*_loss spreads it.
                var damage = _damageableSystem.GetPositiveDamage((patient, damageableComponent));
                var poolDamage = 0f;
                foreach (var damageType in damagePool.DamageTypes)
                {
                    if (damage.DamageDict.TryGetValue(damageType, out var value))
                        poolDamage += (float)value;
                }

                if (poolDamage <= 0f)
                    return 0f;

                var healing = new DamageSpecifier();
                foreach (var damageType in damagePool.DamageTypes)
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
            case KsWallHealerBloodPool bloodPool:
            {
                if (!_bloodstreamQuery.TryComp(patient, out var bloodstreamComponent))
                    return 0f;

                var levelBefore = GetPreciseBloodLevel((patient, bloodstreamComponent));
                _bloodstreamSystem.TryRegulateBloodLevel((patient, bloodstreamComponent), FixedPoint2.New(amount), bloodPool.TargetBloodLevel);
                var levelAfter = GetPreciseBloodLevel((patient, bloodstreamComponent));

                return MathF.Max(levelAfter - levelBefore, 0f) * (float)bloodstreamComponent.BloodReferenceSolution.Volume;
            }
            default:
                return 0f;
        }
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

    /// <summary>
    ///     How much a pool holds now, after what it has recharged since <see cref="KsWallHealerComponent.RechargeStart"/>.
    /// </summary>
    public float GetPoolAmount(Entity<KsWallHealerComponent> healer, int poolIndex)
    {
        if (poolIndex >= healer.Comp.PoolAmounts.Count)
            return 0f;

        var amount = healer.Comp.PoolAmounts[poolIndex];
        if (healer.Comp.RechargeStart is not { } rechargeStart || healer.Comp.RechargeRate <= 0f)
            return amount;

        var capacity = healer.Comp.Pools[poolIndex].Capacity;
        var recharged = capacity * healer.Comp.RechargeRate * (float)(_gameTiming.CurTime - rechargeStart).TotalSeconds;

        // Never down to capacity, if it somehow holds more.
        return MathF.Max(amount, MathF.Min(amount + MathF.Max(recharged, 0f), capacity));
    }

    /// <summary>
    ///     Starts the pools recharging from what they hold now, unless they already are. On the server, marks the station
    ///         to chime once they are full.
    /// </summary>
    private void StartRecharging(Entity<KsWallHealerComponent> healer)
    {
        if (healer.Comp.RechargeStart != null || GetRechargeTime(healer) is not { } rechargeTime)
            return;

        healer.Comp.RechargeStart = _gameTiming.CurTime;
        Dirty(healer);
        WatchRecharge(healer, rechargeTime);
    }

    /// <summary>
    ///     On the server, marks the station to finish recharging after <paramref name="rechargeTime"/>.
    /// </summary>
    private void WatchRecharge(Entity<KsWallHealerComponent> healer, TimeSpan rechargeTime)
    {
        if (_netManager.IsServer)
            EnsureComp<KsActiveWallHealerComponent>(healer).RechargedAt = _gameTiming.CurTime + rechargeTime;
    }

    /// <summary>
    ///     How long the pools take to fill from what they hold now, or null if they are full or never refill. The pool
    ///         furthest from full decides.
    /// </summary>
    private TimeSpan? GetRechargeTime(Entity<KsWallHealerComponent> healer)
    {
        if (healer.Comp.RechargeRate <= 0f)
            return null;

        var secondsToFull = 0f;
        for (var i = 0; i < healer.Comp.Pools.Count && i < healer.Comp.PoolAmounts.Count; i++)
        {
            var capacity = healer.Comp.Pools[i].Capacity;
            if (capacity > 0f)
                secondsToFull = MathF.Max(secondsToFull, (capacity - GetPoolAmount(healer, i)) / (capacity * healer.Comp.RechargeRate));
        }

        return secondsToFull > 0f ? TimeSpan.FromSeconds(secondsToFull) : null;
    }

    /// <summary>
    ///     Stops the pools recharging, keeping what they have recharged so far.
    /// </summary>
    private void StopRecharging(Entity<KsWallHealerComponent> healer)
    {
        if (healer.Comp.RechargeStart == null)
            return;

        for (var i = 0; i < healer.Comp.PoolAmounts.Count; i++)
            healer.Comp.PoolAmounts[i] = GetPoolAmount(healer, i);

        healer.Comp.RechargeStart = null;
        Dirty(healer);

        // The update drops the mark once there's no patient either.
        if (_activeQuery.TryComp(healer, out var activeComponent))
            activeComponent.RechargedAt = null;
    }

    /// <summary>
    ///     How full a pool is, from 0 to 1.
    /// </summary>
    public float GetPoolFill(Entity<KsWallHealerComponent> healer, int poolIndex)
    {
        var capacity = healer.Comp.Pools[poolIndex].Capacity;
        return capacity <= 0f ? 0f : Math.Clamp(GetPoolAmount(healer, poolIndex) / capacity, 0f, 1f);
    }

    private void RaisePoolsChanged(Entity<KsWallHealerComponent> healer)
    {
        var ev = new KsWallHealerPoolsChangedEvent();
        RaiseLocalEvent(healer, ref ev);
    }
}
