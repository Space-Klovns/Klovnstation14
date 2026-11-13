using System.Threading;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenPowerScenarioSystem
{
    private sealed class FuelModels
    {
        internal readonly Dictionary<long, KsProcgenSolidFuelState> Solid = new();
        internal readonly Dictionary<long, KsProcgenChemicalFuelState> Chemical = new();
    }

    private static FuelModels PrepareFuel(Model model, KsProcgenPowerScenarioOptions options)
    {
        var result = new FuelModels();
        if (!options.ModelLocalSolidFuel && !options.ModelLocalChemicalFuel) return result;
        foreach (var (id, source) in model.Sources)
        {
            if (options.ModelLocalSolidFuel && source.Fact.LocalSolidFuel is { } solid)
            {
                if (solid.IssueCode != null) throw new ScenarioSourceException(solid.IssueCode);
                result.Solid.Add(id, solid);
            }
            else if (options.ModelLocalChemicalFuel && source.Fact.LocalChemicalFuel is { } chemical)
            {
                if (chemical.IssueCode != null) throw new ScenarioSourceException(chemical.IssueCode);
                result.Chemical.Add(id, chemical);
            }
            else throw new ScenarioSourceException("PowerScenarioFuelSourceAdapterUnsupported");
        }
        return result;
    }

    private void StepFuel(Model model, FuelModels fuel, float stepSeconds, CancellationToken cancellationToken)
    {
        foreach (var (id, source) in model.Sources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (fuel.Solid.TryGetValue(id, out var solid))
            {
                var step = _fuelSources.KsStepLocalSolidFuel(solid, stepSeconds);
                if (step.IssueCode != null) throw new ScenarioSourceException(step.IssueCode);
                fuel.Solid[id] = step.State;
                source.State.Enabled = step.Supplies;
                source.State.MaxSupply = step.Supplies ? solid.TargetWatts : 0f;
            }
            else if (fuel.Chemical.TryGetValue(id, out var chemical))
            {
                var step = _fuelSources.KsStepLocalChemicalFuel(chemical, stepSeconds);
                if (step.IssueCode != null) throw new ScenarioSourceException(step.IssueCode);
                fuel.Chemical[id] = step.State;
                source.State.Enabled = step.Supplies;
                source.State.MaxSupply = step.Supplies ? chemical.TargetWatts : 0f;
            }
        }
    }
}
