using System.Threading;
using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Procedural;

/// <summary>Headless scenario entry for retained initialized scenes. Results explicitly identify historical or freshly inspected inputs.</summary>
public sealed partial class KsProcgenStagePowerScenarioSystem : EntitySystem
{
    [Dependency] private KsProcgenStageOwnershipSystem _ownership = default!;
    [Dependency] private KsProcgenPreviewOperationSystem _operations = default!;
    [Dependency] private KsProcgenPowerScenarioSystem _scenarios = default!;
    [Dependency] private KsProcgenOwnedElectricalSystem _electrical = default!;
    [Dependency] private KsProcgenHybridStageSystem _hybrid = default!;

    public KsProcgenPowerScenarioResult EvaluateInitial(KsProcgenStageHandle stage, KsProcgenPowerLoadScenarioKind kind,
        KsProcgenPowerScenarioOptions? options = null, CancellationToken cancellationToken = default)
        => Evaluate(stage, kind, options ?? new(), captureCurrent: false, cancellationToken: cancellationToken);

    /// <summary>
    /// Reinspect native topology and source state without reconnecting, ticking or changing the initial
    /// receipt. The forecast spends one allowance on inspection plus detached solver work. Existing
    /// source-scene audit allowances still apply; this call never refills generation work.
    /// </summary>
    public KsProcgenPowerScenarioResult EvaluateCurrent(KsProcgenStageHandle stage, KsProcgenPowerLoadScenarioKind kind,
        KsProcgenPowerScenarioOptions? options = null, CancellationToken cancellationToken = default)
        => Evaluate(stage, kind, options ?? new(), captureCurrent: true, cancellationToken: cancellationToken);

    private KsProcgenPowerScenarioResult Evaluate(KsProcgenStageHandle stage, KsProcgenPowerLoadScenarioKind kind,
        KsProcgenPowerScenarioOptions options, bool captureCurrent, CancellationToken cancellationToken)
    {
        var (initialReceipt, plan) = stage switch
        {
            KsProcgenOwnedStage owned => (owned.InitialElectrical, owned.Electrical),
            KsProcgenHybridStage hybrid => (hybrid.InitialElectrical, hybrid.ElectricalPlacement?.Plan),
            _ => ((KsProcgenInitialElectricalReceipt?) null, (KsProcgenElectricalPlan?) null),
        };
        var receipt = captureCurrent ? null : initialReceipt;
        var inspectionWork = 0;
        var inputKind = captureCurrent ? KsProcgenPowerScenarioInput.CurrentObservation : KsProcgenPowerScenarioInput.InitialReceipt;
        KsProcgenPowerScenarioResult Fail(string code, KsProcgenPowerScenarioStatus status = KsProcgenPowerScenarioStatus.Unsupported) => new(status, code,
            plan?.PlanHash ?? 0, kind, inspectionWork, plan?.Profile.StartupTicks ?? 0, plan?.Profile.ObservationTicks ?? 0,
            options.StepSeconds, plan?.Profile.AllowBatteryOnly ?? false, null, null)
            { RelativeTolerance = options.RelativeTolerance, WorkLimit = options.MaximumWork, NodeLimit = options.MaximumNodes,
                ModelsLocalSolidFuel = options.ModelLocalSolidFuel, ModelsLocalChemicalFuel = options.ModelLocalChemicalFuel,
                InputKind = inputKind, InspectionWork = inspectionWork,
                InputVerifiedAtTick = receipt?.VerifiedAtTick ?? default, InputVerifiedAtTime = receipt?.VerifiedAtTime ?? default };
        if (!_ownership.Owns(stage) || stage.InitializationPhase != KsProcgenStageInitializationPhase.Initialized ||
            initialReceipt == null || plan == null || initialReceipt.PlanHash != plan.PlanHash || _ownership.PauseIssue(stage, "PowerScenario") != null)
            return Fail("PowerScenarioInitializedOwnerRequired");
        if (!_operations.TryEnter(this)) return Fail("PowerScenarioOperationActive");
        try
        {
            if (!KsProcgenPowerScenarioSystem.ValidOptions(plan.Profile, kind, options))
                return Fail("PowerScenarioOptionsInvalid");
            cancellationToken.ThrowIfCancellationRequested();
            if (captureCurrent)
            {
                var maximumInspectionWork = Math.Min(1_000_000, options.MaximumWork);
                string? issue;
                switch (stage)
                {
                    case KsProcgenOwnedStage owned:
                        issue = _electrical.Inspect(owned, initialReceipt, rebuildIfNeeded: false, maximumInspectionWork,
                            out receipt, out inspectionWork, cancellationToken: cancellationToken, captureObservation: true);
                        break;
                    case KsProcgenHybridStage hybrid:
                        issue = _electrical.Inspect(_hybrid.ElectricalScene(hybrid), initialReceipt, rebuildIfNeeded: false,
                            maximumInspectionWork, out receipt, out inspectionWork, cancellationToken: cancellationToken,
                            captureObservation: true);
                        break;
                    default:
                        return Fail("PowerScenarioInitializedOwnerRequired");
                }
                if (issue != null)
                    return Fail(issue, status: issue.EndsWith("WorkBudget", StringComparison.Ordinal)
                        ? KsProcgenPowerScenarioStatus.BudgetExceeded : KsProcgenPowerScenarioStatus.Unsupported);
                if (receipt == null) return Fail("PowerScenarioObservationUnavailable");
            }
            var remainingOptions = options with { MaximumWork = options.MaximumWork - inspectionWork };
            var result = _scenarios.Evaluate(receipt!, plan.Profile, kind, remainingOptions, cancellationToken);
            result = result with { Work = inspectionWork + result.Work, WorkLimit = options.MaximumWork,
                InputKind = inputKind, InspectionWork = inspectionWork };
            if (!_ownership.Owns(stage) || stage.InitializationPhase != KsProcgenStageInitializationPhase.Initialized ||
                _ownership.PauseIssue(stage, "PowerScenario") != null)
                return result with { Status = KsProcgenPowerScenarioStatus.Unsupported, IssueCode = "PowerScenarioOwnerDrift",
                    InitialCharge = null, EmptyStart = null };
            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        { return Fail("PowerScenarioCancelled", status: KsProcgenPowerScenarioStatus.Cancelled); }
        catch (Exception exception)
        {
            Log.Debug($"Power scenario input inspection failed: {exception}");
            return Fail("PowerScenarioInspectionFailure", status: KsProcgenPowerScenarioStatus.EngineFailure);
        }
        finally { _operations.Exit(this); }
    }
}
