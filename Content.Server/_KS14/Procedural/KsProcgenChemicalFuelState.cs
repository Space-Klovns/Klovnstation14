namespace Content.Server._KS14.Procedural;

public sealed record KsProcgenChemicalFuelReagent(string ReagentId, int AmountCents, float FractionalCents, float Multiplier);

/// <summary>Copied native local tank inputs; excludes redirect/access/reaction and custom reagent effects.</summary>
public sealed record KsProcgenChemicalFuelState(EntityUid SourceUid, EntityUid? SolutionUid, bool On, bool Anchored,
    bool Clogged, float TemperatureKelvin, float TargetWatts, float OptimalBurnRate, float InverseFuelEfficiency,
    IReadOnlyList<KsProcgenChemicalFuelReagent> Reagents, string? IssueCode);

public sealed record KsProcgenChemicalFuelStep(KsProcgenChemicalFuelState State, bool Supplies, string? IssueCode);

public sealed record KsProcgenPowerScenarioChemicalFuel(long NativeSourceId, EntityUid SourceUid, EntityUid? SolutionUid,
    bool OnAtEnd, bool Clogged, IReadOnlyList<KsProcgenChemicalFuelReagent> RemainingReagents);
