using Content.Server._KS14.Avaria;
using Content.Server.Body.Components;
using Content.Shared.Atmos;
using Content.Shared.Body;
using Content.Shared.Body.Components;
using Content.Shared.EntityConditions.Conditions.Body;

namespace Content.Server.Body.Systems;

public sealed partial class RespiratorSystem
{
    private static readonly MetabolizerTypeCondition KsOxygenBreather = new()
    {
        Type = ["Human", "Animal", "Rat", "Plant", "Arachnid", "Moth"],
    };
    private static readonly MetabolizerTypeCondition KsVoxBreather = new() { Type = ["Vox"] };
    private static readonly MetabolizerTypeCondition KsSlimeBreather = new() { Type = ["Slime"] };

    public float KsGetBreathVolume(EntityUid uid, RespiratorComponent respirator)
    {
        var multiplier = TryComp<KsAirConsumptionComponent>(uid, out var consumption)
            ? Math.Max(0.01f, consumption.Multiplier)
            : 1f;
        return respirator.BreathVolume * multiplier;
    }

    private void KsConsumeAdditionalBreathingGas(Entity<LungComponent> lung, OrganComponent organ)
    {
        if (organ.Body is not { } body || !TryComp<KsAirConsumptionComponent>(body, out var consumption) ||
            consumption.Multiplier <= 1f)
            return;

        Gas input;
        Gas output;
        if (_entityConditions.TryCondition(lung.Owner, KsOxygenBreather))
            (input, output) = (Gas.Oxygen, Gas.CarbonDioxide);
        else if (_entityConditions.TryCondition(lung.Owner, KsVoxBreather))
            (input, output) = (Gas.Nitrogen, Gas.Ammonia);
        else if (_entityConditions.TryCondition(lung.Owner, KsSlimeBreather))
            (input, output) = (Gas.Nitrogen, Gas.NitrousOxide);
        else
            return;

        var amount = lung.Comp.Air.GetMoles(input);
        if (amount <= 0f)
            return;

        // The regular lung solution has a finite capacity; process the remaining breathing gas in the
        // larger breath without changing pressure or bypassing the normal breathing effects.
        lung.Comp.Air.AdjustMoles(input, -amount);
        lung.Comp.Air.AdjustMoles(output, amount);
    }
}
