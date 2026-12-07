using Robust.Shared.Timing;

namespace Content.Server._KS14.Procedural;

public enum KsProcgenPowerScenarioInput : byte { InitialReceipt, CurrentObservation }

public enum KsProcgenPowerScenarioStatus : byte { ModeledSatisfied, ModeledRejected, Unsupported, BudgetExceeded, Cancelled, EngineFailure }

/// <summary>Separate from the generation job allowance; inspection and detached modeling share this allowance.</summary>
public sealed record KsProcgenPowerScenarioOptions
{
    internal const int DefaultMaximumWork = 4_194_304;
    public int MaximumWork { get; init; } = DefaultMaximumWork;
    public int MaximumNodes { get; init; } = 1024;
    public float StepSeconds { get; init; } = 1f / 60f;
    public float RelativeTolerance { get; init; } = 0.0001f;
    public bool ModelLocalSolidFuel { get; init; }
    public bool ModelLocalChemicalFuel { get; init; }
}

public sealed record KsProcgenPowerScenarioDelivery(long NativeLoadId, float RequiredWatts, float MinimumReceivedWatts,
    bool Enabled, bool Satisfied);

public sealed record KsProcgenPowerScenarioObservation(bool EmptyStart, bool AllLoadsSatisfied,
    IReadOnlyList<KsProcgenPowerScenarioDelivery> Deliveries, double StartingBatteryJoules, double EndingBatteryJoules)
{
    public IReadOnlyList<KsProcgenPowerScenarioFuel> Fuel { get; init; } = [];
    public IReadOnlyList<KsProcgenPowerScenarioChemicalFuel> ChemicalFuel { get; init; } = [];
}

/// <summary>Native arithmetic on detached state with explicit source assumptions. Never live operating evidence.</summary>
public sealed record KsProcgenPowerScenarioResult(KsProcgenPowerScenarioStatus Status, string? IssueCode,
    ulong PlanHash, KsProcgenPowerLoadScenarioKind Kind, int Work, int StartupTicks, int ObservationTicks,
    float StepSeconds, bool AllowBatteryOnly, KsProcgenPowerScenarioObservation? InitialCharge,
    KsProcgenPowerScenarioObservation? EmptyStart)
{
    public KsProcgenPowerScenarioInput InputKind { get; init; }
    public int InspectionWork { get; init; }
    public float RelativeTolerance { get; init; }
    public int WorkLimit { get; init; }
    public int NodeLimit { get; init; }
    public GameTick InputVerifiedAtTick { get; init; }
    public TimeSpan InputVerifiedAtTime { get; init; }
    public bool ModelsUnpausedOperation => true;
    public bool ProjectsCapturedBatteryPreSync => true;
    public bool BatteryDependent => InitialCharge?.AllLoadsSatisfied == true && EmptyStart?.AllLoadsSatisfied == false;
    public bool ModelsLocalSolidFuel { get; init; }
    public bool ModelsLocalChemicalFuel { get; init; }
    public bool UsesConstantCapturedSourceLimits => !ModelsLocalSolidFuel && !ModelsLocalChemicalFuel;
    public bool ElectricalSupplyVerified => false;
}
