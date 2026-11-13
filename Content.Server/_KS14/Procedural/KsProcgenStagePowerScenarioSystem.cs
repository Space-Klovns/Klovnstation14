using System.Threading;
using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Procedural;

/// <summary>Headless scenario entry for retained initialized scenes. Results model their historical initial receipt.</summary>
public sealed partial class KsProcgenStagePowerScenarioSystem : EntitySystem
{
    [Dependency] private KsProcgenStageOwnershipSystem _ownership = default!;
    [Dependency] private KsProcgenPreviewOperationSystem _operations = default!;
    [Dependency] private KsProcgenPowerScenarioSystem _scenarios = default!;

    public KsProcgenPowerScenarioResult EvaluateInitial(KsProcgenStageHandle stage, KsProcgenPowerLoadScenarioKind kind,
        KsProcgenPowerScenarioOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new();
        var (receipt, plan) = stage switch
        {
            KsProcgenOwnedStage owned => (owned.InitialElectrical, owned.Electrical),
            KsProcgenHybridStage hybrid => (hybrid.InitialElectrical, hybrid.ElectricalPlacement?.Plan),
            _ => ((KsProcgenInitialElectricalReceipt?) null, (KsProcgenElectricalPlan?) null),
        };
        KsProcgenPowerScenarioResult Fail(string code) => new(KsProcgenPowerScenarioStatus.Unsupported, code,
            receipt?.PlanHash ?? 0, kind, 0, plan?.Profile.StartupTicks ?? 0, plan?.Profile.ObservationTicks ?? 0,
            options.StepSeconds, plan?.Profile.AllowBatteryOnly ?? false, null, null)
            { RelativeTolerance = options.RelativeTolerance, WorkLimit = options.MaximumWork, NodeLimit = options.MaximumNodes,
                ModelsLocalSolidFuel = options.ModelLocalSolidFuel, ModelsLocalChemicalFuel = options.ModelLocalChemicalFuel,
                InputVerifiedAtTick = receipt?.VerifiedAtTick ?? default, InputVerifiedAtTime = receipt?.VerifiedAtTime ?? default };
        if (!_ownership.Owns(stage) || stage.InitializationPhase != KsProcgenStageInitializationPhase.Initialized ||
            receipt == null || plan == null || receipt.PlanHash != plan.PlanHash || _ownership.PauseIssue(stage, "PowerScenario") != null)
            return Fail("PowerScenarioInitializedOwnerRequired");
        if (!_operations.TryEnter(this)) return Fail("PowerScenarioOperationActive");
        try
        {
            var result = _scenarios.Evaluate(receipt, plan.Profile, kind, options, cancellationToken);
            if (!_ownership.Owns(stage) || stage.InitializationPhase != KsProcgenStageInitializationPhase.Initialized ||
                _ownership.PauseIssue(stage, "PowerScenario") != null)
                return result with { Status = KsProcgenPowerScenarioStatus.Unsupported, IssueCode = "PowerScenarioOwnerDrift",
                    InitialCharge = null, EmptyStart = null };
            return result;
        }
        finally { _operations.Exit(this); }
    }
}
