using System.Linq;
using System.Threading;
using Content.Server._KS14.Procedural;
using Content.Shared.Chemistry.Reaction;
using Content.Shared.FixedPoint;
using Content.Shared.Power.Generator;

namespace Content.Server.Power.Generator;

public sealed partial class GeneratorSystem
{
    internal KsProcgenChemicalFuelState? KsReadLocalChemicalFuel(EntityUid uid, Func<int, bool> spend, CancellationToken cancellationToken)
    {
        if (!TryComp<FuelGeneratorComponent>(uid, out var generator) ||
            !TryComp<ChemicalFuelGeneratorAdapterComponent>(uid, out var adapter)) return null;
        KsProcgenChemicalFuelState Fail(string code) => new(uid, null, generator.On, Transform(uid).Anchored, false,
            0f, generator.TargetPower, generator.OptimalBurnRate, 0f, [], code);
        if (!spend(1)) return Fail("OwnedPowerWorkBudget");
        if (HasComp<SolidFuelGeneratorAdapterComponent>(uid)) return Fail("PowerScenarioMixedFuelAdapterUnsupported");
        if (adapter.Reagents == null || adapter.FractionalReagents == null || adapter.Reagents.Count > 32 ||
            adapter.FractionalReagents.Count > 32) return Fail("PowerScenarioChemicalFuelBudget");
        if (!_solutionContainer.KsTryReadLocalFuelSolution(uid, adapter.SolutionName, 128, out var entity))
            return Fail("PowerScenarioLocalFuelSolutionUnavailable");
        var local = entity!.Value;
        if (adapter.Solution is { } cached && (cached.Owner != local.Owner || !ReferenceEquals(cached.Comp, local.Comp)))
            return Fail("PowerScenarioFuelSolutionCacheDrift");
        var solution = local.Comp.Solution;
        if (!float.IsFinite(solution.Temperature) || solution.Temperature <= 0f) return Fail("PowerScenarioChemicalFuelStateInvalid");
        var amounts = new Dictionary<string, int>(StringComparer.Ordinal);
        var present = new HashSet<string>(StringComparer.Ordinal);
        var clogged = false;
        long volume = 0;
        if (solution.Volume.Value < 0 || solution.MaxVolume.Value < 0 || solution.Volume > solution.MaxVolume)
            return Fail("PowerScenarioChemicalSolutionVolumeUnsupported");
        foreach (var quantity in solution.Contents)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!spend(1)) return Fail("OwnedPowerWorkBudget");
            if (quantity.Reagent.Data is not { Count: 0 } || quantity.Quantity.Value < 0)
                return Fail("PowerScenarioChemicalReagentDataUnsupported");
            var id = quantity.Reagent.Prototype.Id;
            if (string.IsNullOrEmpty(id) || id.Length > 128) return Fail("PowerScenarioChemicalFuelStateInvalid");
            volume += quantity.Quantity.Value;
            if (volume > int.MaxValue) return Fail("PowerScenarioChemicalSolutionVolumeUnsupported");
            var total = (long) amounts.GetValueOrDefault(id) + quantity.Quantity.Value;
            if (total > int.MaxValue) return Fail("PowerScenarioChemicalFuelStateInvalid");
            amounts[id] = (int) total;
            present.Add(id);
            if (!adapter.Reagents.ContainsKey(quantity.Reagent.Prototype)) clogged = true;
        }
        if (volume != solution.Volume.Value) return Fail("PowerScenarioChemicalSolutionVolumeUnsupported");
        if (solution.CanReact && generator.On && !clogged)
        {
            var count = 0;
            foreach (var reaction in ProtoMan.EnumeratePrototypes<ReactionPrototype>())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (++count > 4096 || reaction.Reactants == null || reaction.Reactants.Count > 128)
                    return Fail("PowerScenarioReactionCatalogBudget");
                if (!spend(1 + reaction.Reactants.Count)) return Fail("OwnedPowerWorkBudget");
                if (solution.Temperature < reaction.MinimumTemperature || solution.Temperature > reaction.MaximumTemperature) continue;
                // Removing fuel cannot introduce a missing reactant. Ignore amount/mixer gates
                // conservatively: any potentially available reaction needs the wider live adapter.
                if (reaction.Reactants.All(pair => pair.Value.Amount <= FixedPoint2.Zero || present.Contains(pair.Key.Id)))
                    return Fail("PowerScenarioReactiveChemicalFuelUnsupported");
            }
        }
        var rows = new List<KsProcgenChemicalFuelReagent>();
        foreach (var (id, multiplier) in adapter.Reagents)
        {
            if (!spend(1)) return Fail("OwnedPowerWorkBudget");
            var fraction = adapter.FractionalReagents.GetValueOrDefault(id);
            if (!float.IsFinite(multiplier) || multiplier <= 0f || !float.IsFinite(fraction) || fraction < 0f ||
                string.IsNullOrEmpty(id.Id) || id.Id.Length > 128) return Fail("PowerScenarioChemicalFuelStateInvalid");
            rows.Add(new(id.Id, amounts.GetValueOrDefault(id.Id), fraction, multiplier));
        }
        var inverse = 1f / CalcFuelEfficiency(generator.TargetPower, generator.OptimalPower, generator);
        if (!float.IsFinite(generator.TargetPower) || generator.TargetPower < 0f ||
            !float.IsFinite(generator.OptimalBurnRate) || generator.OptimalBurnRate < 0f || !float.IsFinite(inverse) || inverse < 0f)
            return Fail("PowerScenarioFuelCurveUnsupported");
        return new(uid, local.Owner, generator.On, Transform(uid).Anchored, clogged, solution.Temperature, generator.TargetPower,
            generator.OptimalBurnRate, inverse, Array.AsReadOnly(rows.ToArray()), null);
    }

    internal KsProcgenChemicalFuelStep KsStepLocalChemicalFuel(KsProcgenChemicalFuelState snapshot, float stepSeconds)
    {
        if (snapshot.IssueCode != null) return new(snapshot, false, snapshot.IssueCode);
        if (!snapshot.On) return new(snapshot, false, null);
        if (!snapshot.Anchored) return new(snapshot, false, "PowerScenarioFuelSourceUnanchored");
        if (!float.IsFinite(stepSeconds) || stepSeconds <= 0f || snapshot.Reagents.Count > 32)
            return new(snapshot, false, "PowerScenarioFuelStepInvalid");
        var epsilon = FixedPoint2.Epsilon.Float();
        var fuel = 0f;
        var total = 0f;
        foreach (var reagent in snapshot.Reagents)
        {
            var amount = FixedPoint2.FromCents(reagent.AmountCents).Float();
            fuel += (amount + reagent.FractionalCents * epsilon) * reagent.Multiplier;
            // This deliberately preserves ChemicalUseFuel's raw fractional-unit convention.
            total += amount; total += reagent.FractionalCents;
        }
        if (!float.IsFinite(fuel) || fuel < 0f || !float.IsFinite(total) || total < 0f)
            return new(snapshot, false, "PowerScenarioFuelArithmeticUnsupported");
        if (fuel == 0f || snapshot.Clogged) return new(snapshot with { On = false }, false, null);
        if (total == 0f) return new(snapshot, true, null);
        var burn = snapshot.OptimalBurnRate * stepSeconds * snapshot.InverseFuelEfficiency;
        if (!float.IsFinite(burn) || burn < 0f) return new(snapshot, false, "PowerScenarioFuelArithmeticUnsupported");
        var rows = new List<KsProcgenChemicalFuelReagent>();
        foreach (var reagent in snapshot.Reagents)
        {
            var amount = FixedPoint2.FromCents(reagent.AmountCents).Float();
            var ratio = (reagent.FractionalCents + amount) / total;
            var used = burn * ratio;
            var multiplier = reagent.Multiplier * epsilon;
            var projected = reagent.FractionalCents - used / multiplier;
            if (!float.IsFinite(projected) || projected <= -(float) int.MaxValue || multiplier <= 0f)
                return new(snapshot, false, "PowerScenarioFuelArithmeticUnsupported");
            var fraction = reagent.FractionalCents;
            var removed = RemoveFractionalFuel(ref fraction, used, multiplier, reagent.AmountCents);
            rows.Add(reagent with { AmountCents = reagent.AmountCents - removed, FractionalCents = fraction });
        }
        return new(snapshot with { Reagents = Array.AsReadOnly(rows.ToArray()) }, true, null);
    }
}
