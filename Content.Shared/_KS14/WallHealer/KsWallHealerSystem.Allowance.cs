using Content.Shared.Examine;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.WallHealer;

public sealed partial class KsWallHealerSystem
{
    /// <summary>
    ///     The spending on an ID card, added on the server the first time a station needs it. A client can't add a
    ///         networked component, so it gets null until the server's arrives.
    /// </summary>
    private Entity<KsWallHealerAllowanceComponent>? ResolveAllowance(EntityUid idCard)
    {
        if (TryComp<KsWallHealerAllowanceComponent>(idCard, out var allowanceComponent))
            return (idCard, allowanceComponent);

        if (_netManager.IsClient)
            return null;

        return (idCard, EnsureComp<KsWallHealerAllowanceComponent>(idCard));
    }

    /// <summary>
    ///     Cuts one treatment's <paramref name="doses"/> down to what the patient's ID card still allows, if the station
    ///         has an allowance. Refuses, telling the patient, if the card allows nothing more, or if the station
    ///         requires a card and they have none.
    /// </summary>
    /// <param name="allowance">What the treatment is to be spent from, if anything.</param>
    private bool TryLimitByAllowance(Entity<KsWallHealerComponent> healer,
        EntityUid patient,
        float[] doses,
        float totalDose,
        out Entity<KsWallHealerAllowanceComponent>? allowance)
    {
        allowance = null;
        if (!healer.Comp.RequiresIdCard && healer.Comp.Allowance == null)
            return true;

        if (!_idCardSystem.TryFindIdCard(patient, out var idCard))
        {
            if (!healer.Comp.RequiresIdCard)
                return true;

            FailTreatment(healer, patient, "ks-wall-healer-no-id");
            return false;
        }

        // Only the server adds the allowance, so a client's first prediction for a card goes unlimited.
        if (healer.Comp.Allowance is not { } allowanceId || ResolveAllowance(idCard) is not { } cardAllowance)
            return true;

        var remaining = GetRemainingAllowance(cardAllowance, allowanceId);
        if (remaining <= 0f)
        {
            FailTreatment(healer, patient, "ks-wall-healer-allowance-spent", arguments: [("card", idCard.Owner)]);
            return false;
        }

        allowance = cardAllowance;
        if (totalDose > remaining)
        {
            var scale = remaining / totalDose;
            for (var i = 0; i < doses.Length; i++)
                doses[i] *= scale;
        }

        return true;
    }

    /// <summary>
    ///     How much of <paramref name="allowance"/> is spent, after what has recovered since it was last spent.
    /// </summary>
    private float GetSpentAllowance(Entity<KsWallHealerAllowanceComponent> card, KsWallHealerAllowancePrototype allowance)
    {
        if (!card.Comp.Spending.TryGetValue(allowance.ID, out var spending) || allowance.RecoveryTime <= TimeSpan.Zero)
            return 0f;

        var recoveredFraction = (float)((_gameTiming.CurTime - spending.SpentAt) / allowance.RecoveryTime);
        return MathF.Max(spending.Spent - allowance.Limit * MathF.Max(recoveredFraction, 0f), 0f);
    }

    public float GetRemainingAllowance(Entity<KsWallHealerAllowanceComponent> card, ProtoId<KsWallHealerAllowancePrototype> allowanceId)
    {
        var allowance = _prototypeManager.Index(allowanceId);
        return MathF.Max(allowance.Limit - GetSpentAllowance(card, allowance), 0f);
    }

    private void SpendAllowance(Entity<KsWallHealerAllowanceComponent> card, ProtoId<KsWallHealerAllowancePrototype> allowanceId, float amount)
    {
        var allowance = _prototypeManager.Index(allowanceId);
        var spent = GetSpentAllowance(card, allowance) + amount;

        // Drop what has fully recovered, so the card only keeps what it is still owed.
        foreach (var otherId in new List<ProtoId<KsWallHealerAllowancePrototype>>(card.Comp.Spending.Keys))
        {
            if (!_prototypeManager.TryIndex(otherId, out var other) || GetSpentAllowance(card, other) <= 0f)
                card.Comp.Spending.Remove(otherId);
        }

        card.Comp.Spending[allowanceId] = new KsWallHealerAllowanceSpending(spent, _gameTiming.CurTime);
        Dirty(card);
    }

    [SubscribeLocalEvent]
    private void OnAllowanceUnpaused(Entity<KsWallHealerAllowanceComponent> card, ref EntityUnpausedEvent args)
    {
        // Nothing recovers while the card is paused.
        foreach (var allowanceId in new List<ProtoId<KsWallHealerAllowancePrototype>>(card.Comp.Spending.Keys))
        {
            var spending = card.Comp.Spending[allowanceId];
            card.Comp.Spending[allowanceId] = spending with { SpentAt = spending.SpentAt + args.PausedTime };
        }

        Dirty(card);
    }

    [SubscribeLocalEvent]
    private void OnAllowanceExamined(Entity<KsWallHealerAllowanceComponent> card, ref ExaminedEvent args)
    {
        using (args.PushGroup(nameof(KsWallHealerAllowanceComponent)))
        {
            foreach (var allowanceId in card.Comp.Spending.Keys)
            {
                // A fully recovered allowance is as good as never used.
                if (!_prototypeManager.TryIndex(allowanceId, out var allowance) || GetSpentAllowance(card, allowance) <= 0f)
                    continue;

                args.PushMarkup(Loc.GetString("ks-wall-healer-examine-allowance",
                    ("allowance", Loc.GetString(allowance.Name)),
                    ("remaining", GetRemainingAllowance(card, allowanceId)),
                    ("limit", allowance.Limit)));
            }
        }
    }
}
