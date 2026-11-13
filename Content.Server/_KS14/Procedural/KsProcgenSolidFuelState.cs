namespace Content.Server._KS14.Procedural;

/// <summary>Read-only built-in local-solid-fuel inputs. Not a certificate for custom fuel/clog/exhaust handlers.</summary>
public sealed record KsProcgenSolidFuelState(EntityUid SourceUid, bool On, bool Anchored, string MaterialId,
    int MaterialUnits, float FractionalMaterial, float MaterialMultiplier, float TargetWatts,
    float OptimalBurnRate, float InverseFuelEfficiency, string? IssueCode);

public sealed record KsProcgenSolidFuelStep(KsProcgenSolidFuelState State, bool Supplies, string? IssueCode);

public sealed record KsProcgenPowerScenarioFuel(long NativeSourceId, EntityUid SourceUid, string MaterialId,
    int RemainingMaterialUnits, float RemainingFraction, bool OnAtEnd);
