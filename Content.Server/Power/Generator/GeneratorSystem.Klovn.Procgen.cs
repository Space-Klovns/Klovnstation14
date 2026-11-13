using Content.Server._KS14.Procedural;
using Content.Shared.Materials.OreSilo;
using Content.Shared.Power.Generator;

namespace Content.Server.Power.Generator;

public sealed partial class GeneratorSystem
{
    internal KsProcgenSolidFuelState? KsReadLocalSolidFuel(EntityUid uid)
    {
        if (!TryComp<FuelGeneratorComponent>(uid, out var generator) ||
            !TryComp<SolidFuelGeneratorAdapterComponent>(uid, out var adapter)) return null;
        var material = adapter.FuelMaterial.Id;
        var amount = 0;
        string? issue = null;
        if (HasComp<ChemicalFuelGeneratorAdapterComponent>(uid) || HasComp<OreSiloClientComponent>(uid))
            issue = "PowerScenarioMixedFuelAdapterUnsupported";
        else if (!_materialStorage.KsTryReadLocalMaterial(uid, material, out amount))
            issue = "PowerScenarioLocalFuelStorageUnavailable";
        var inverse = 1f / CalcFuelEfficiency(generator.TargetPower, generator.OptimalPower, generator);
        if (!float.IsFinite(adapter.FractionalMaterial) || adapter.FractionalMaterial < 0f ||
            !float.IsFinite(adapter.Multiplier) || adapter.Multiplier <= 0f ||
            !float.IsFinite(generator.TargetPower) || generator.TargetPower < 0f ||
            !float.IsFinite(generator.OptimalBurnRate) || generator.OptimalBurnRate < 0f ||
            !float.IsFinite(inverse) || inverse < 0f) issue ??= "PowerScenarioFuelCurveUnsupported";
        return new(uid, generator.On, Transform(uid).Anchored, material, amount, adapter.FractionalMaterial,
            adapter.Multiplier, generator.TargetPower, generator.OptimalBurnRate, inverse, issue);
    }

    /// <summary>Apply the existing native fractional-solid-fuel arithmetic to copied scalars only.</summary>
    internal KsProcgenSolidFuelStep KsStepLocalSolidFuel(KsProcgenSolidFuelState snapshot, float stepSeconds)
    {
        if (snapshot.IssueCode != null) return new(snapshot, false, snapshot.IssueCode);
        if (!snapshot.On) return new(snapshot, false, null);
        if (!snapshot.Anchored) return new(snapshot, false, "PowerScenarioFuelSourceUnanchored");
        if (!float.IsFinite(stepSeconds) || stepSeconds <= 0f) return new(snapshot, false, "PowerScenarioFuelStepInvalid");
        var fuel = (snapshot.FractionalMaterial + (float) snapshot.MaterialUnits) * snapshot.MaterialMultiplier;
        if (!float.IsFinite(fuel) || fuel < 0f) return new(snapshot, false, "PowerScenarioFuelArithmeticUnsupported");
        if (fuel == 0f) return new(snapshot with { On = false }, false, null);
        // Match GeneratorSystem.Update's operation order and the existing solid adapter handler.
        var burn = snapshot.OptimalBurnRate * stepSeconds * snapshot.InverseFuelEfficiency;
        var projected = snapshot.FractionalMaterial - burn / snapshot.MaterialMultiplier;
        if (!float.IsFinite(burn) || burn < 0f || !float.IsFinite(projected) || projected <= -(float) int.MaxValue)
            return new(snapshot, false, "PowerScenarioFuelArithmeticUnsupported");
        var fraction = snapshot.FractionalMaterial;
        var removed = RemoveFractionalFuel(ref fraction, burn, snapshot.MaterialMultiplier, snapshot.MaterialUnits);
        return new(snapshot with { FractionalMaterial = fraction, MaterialUnits = snapshot.MaterialUnits - removed }, true, null);
    }
}
