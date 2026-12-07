using System.Linq;
using System.Threading;
using Content.Server.Power.Pow3r;
using Content.Server.Power.Generator;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Threading;

namespace Content.Server._KS14.Procedural;

/// <summary>Execute native power arithmetic on private dense-ID copies, never the world's PowerState.</summary>
public sealed partial class KsProcgenPowerScenarioSystem : EntitySystem
{
    [Dependency] private IParallelManager _parallel = default!;
    [Dependency] private GeneratorSystem _fuelSources = default!;

    internal (KsProcgenPowerScenarioResult Nominal, KsProcgenPowerScenarioResult? DeclaredPeak) EvaluateHostedScenarios(
        KsProcgenInitialElectricalReceipt receipt, KsProcgenElectricalProfile profile, KsProcgenSourceWorkLedger? sourceWork,
        CancellationToken cancellationToken)
    {
        var remaining = sourceWork?.Remaining(KsProcgenSourceWorkKind.HostedPowerScenarioWork) ??
            KsProcgenPowerScenarioOptions.DefaultMaximumWork;
        var nominal = EvaluateScenario(KsProcgenPowerLoadScenarioKind.Nominal);
        var peak = nominal.Status == KsProcgenPowerScenarioStatus.BudgetExceeded
            ? null : EvaluateScenario(KsProcgenPowerLoadScenarioKind.DeclaredPeak);
        return (nominal, peak);

        KsProcgenPowerScenarioResult EvaluateScenario(KsProcgenPowerLoadScenarioKind kind)
        {
            var options = new KsProcgenPowerScenarioOptions { MaximumWork = remaining };
            var scenario = Evaluate(receipt, profile, kind, options, cancellationToken);
            remaining -= scenario.Work;
            sourceWork?.ChargeExecuted(KsProcgenSourceWorkKind.HostedPowerScenarioWork, scenario.Work);
            cancellationToken.ThrowIfCancellationRequested();
            return scenario;
        }
    }

    internal KsProcgenPowerScenarioResult Evaluate(KsProcgenInitialElectricalReceipt receipt,
        KsProcgenElectricalProfile profile, KsProcgenPowerLoadScenarioKind kind, KsProcgenPowerScenarioOptions options,
        CancellationToken cancellationToken)
    {
        var used = 0;
        KsProcgenPowerScenarioResult Result(KsProcgenPowerScenarioStatus status, string? code,
            KsProcgenPowerScenarioObservation? initial = null, KsProcgenPowerScenarioObservation? empty = null) =>
            new(status, code, receipt.PlanHash, kind, used, profile.StartupTicks, profile.ObservationTicks,
                options.StepSeconds, profile.AllowBatteryOnly, initial, empty)
                { InputVerifiedAtTick = receipt.VerifiedAtTick, InputVerifiedAtTime = receipt.VerifiedAtTime,
                    RelativeTolerance = options.RelativeTolerance, WorkLimit = options.MaximumWork, NodeLimit = options.MaximumNodes,
                    ModelsLocalSolidFuel = options.ModelLocalSolidFuel, ModelsLocalChemicalFuel = options.ModelLocalChemicalFuel };
        bool Spend(int amount)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (amount < 0 || amount > options.MaximumWork - used) return false;
            used += amount; return true;
        }
        if (!ValidOptions(profile, kind, options))
            return Result(KsProcgenPowerScenarioStatus.Unsupported, "PowerScenarioOptionsInvalid");
        var scenario = kind == KsProcgenPowerLoadScenarioKind.Nominal ? receipt.LoadScenarios?.Nominal : receipt.LoadScenarios?.DeclaredPeak;
        if (scenario == null || !scenario.DemandBindingsComplete || scenario.DemandMargin != profile.DemandMargin)
            return Result(KsProcgenPowerScenarioStatus.Unsupported, scenario?.IssueCode ?? "PowerScenarioDemandUnavailable");
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var issue = Clone(receipt.Inventory, scenario, options.MaximumNodes, Spend, cancellationToken, out var initialModel);
            if (issue != null) return Result(Status(issue), issue);
            issue = Clone(receipt.Inventory, scenario, options.MaximumNodes, Spend, cancellationToken, out var emptyModel);
            if (issue != null) return Result(Status(issue), issue);
            var initialState = initialModel!;
            var emptyState = emptyModel!;
            foreach (var battery in emptyState.State.Batteries.Values)
            {
                battery.CurrentStorage = 0f;
                battery.CurrentReceiving = 0f;
                battery.CurrentSupply = 0f;
            }
            // Reserve both full windows before the first solver step. Native Tick is not internally
            // cancellable; node bounds and checks between steps bound this detached synchronous job.
            var nodes = initialState.State.Networks.Count + initialState.State.Loads.Count +
                initialState.State.Supplies.Count + initialState.State.Batteries.Count;
            var entries = receipt.Inventory.Sum(network => (long) network.Loads.Count + network.Sources.Count +
                network.ChargingBatteries.Count + network.DischargingBatteries.Count);
            var chemicalEntries = options.ModelLocalChemicalFuel ? receipt.Inventory.Sum(network =>
                network.Sources.Sum(source => (long) (source.LocalChemicalFuel?.Reagents.Count ?? 0))) : 0L;
            var perTick = 32L * ((long) nodes + entries + chemicalEntries + 1);
            var required = 2L * ((long) profile.StartupTicks + profile.ObservationTicks) * perTick;
            if (required > int.MaxValue || !Spend((int) required)) return Result(KsProcgenPowerScenarioStatus.BudgetExceeded, "PowerScenarioWorkBudget");
            var initial = Run(initialState, profile, options, emptyStart: false, cancellationToken);
            var empty = Run(emptyState, profile, options, emptyStart: true, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            var satisfied = initial.AllLoadsSatisfied && (profile.AllowBatteryOnly || empty.AllLoadsSatisfied);
            return Result(satisfied ? KsProcgenPowerScenarioStatus.ModeledSatisfied : KsProcgenPowerScenarioStatus.ModeledRejected,
                satisfied ? null : initial.AllLoadsSatisfied ? "PowerScenarioBatteryDependent" : "PowerScenarioLoadUnmet",
                initial: initial, empty: empty);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        { return Result(KsProcgenPowerScenarioStatus.Cancelled, "PowerScenarioCancelled"); }
        catch (ScenarioSourceException exception)
        { return Result(KsProcgenPowerScenarioStatus.Unsupported, exception.Code); }
        catch (ScenarioNumericException)
        { return Result(KsProcgenPowerScenarioStatus.Unsupported, "PowerScenarioNumericStateUnsupported"); }
        catch (Exception exception)
        {
            Log.Debug($"Detached power scenario failed: {exception}");
            return Result(KsProcgenPowerScenarioStatus.EngineFailure, "PowerScenarioNativeFailure");
        }
    }

    internal static bool ValidOptions(KsProcgenElectricalProfile profile, KsProcgenPowerLoadScenarioKind kind,
        KsProcgenPowerScenarioOptions options) =>
        Enum.IsDefined(kind) && options.MaximumWork is >= 0 and <= 67_108_864 && options.MaximumNodes is >= 1 and <= 4096 &&
        float.IsFinite(options.StepSeconds) && options.StepSeconds is > 0f and <= 1f &&
        float.IsFinite(options.RelativeTolerance) && options.RelativeTolerance is >= 0f and <= 0.01f &&
        profile.StartupTicks is >= 0 and <= 3600 && profile.ObservationTicks is >= 1 and <= 3600;

    private static KsProcgenPowerScenarioStatus Status(string issue) => issue is "PowerScenarioWorkBudget" or "PowerScenarioNodeBudget"
        ? KsProcgenPowerScenarioStatus.BudgetExceeded : KsProcgenPowerScenarioStatus.Unsupported;

    private sealed class ScenarioNumericException : Exception { }
    private sealed class ScenarioSourceException(string code) : Exception(code) { internal readonly string Code = code; }

    private KsProcgenPowerScenarioObservation Run(Model model, KsProcgenElectricalProfile profile,
        KsProcgenPowerScenarioOptions options, bool emptyStart, CancellationToken cancellationToken)
    {
        var solver = new BatteryRampPegSolver(disableParallel: true);
        solver.Validate(model.State);
        var minimum = model.Loads.Keys.ToDictionary(id => id, _ => float.PositiveInfinity);
        var starting = model.State.Batteries.Values.Sum(battery => (double) battery.CurrentStorage);
        var fuelStates = PrepareFuel(model, options);
        for (var tick = 0; tick < profile.StartupTicks + profile.ObservationTicks; tick++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            StepFuel(model, fuelStates, options.StepSeconds, cancellationToken);
            solver.Tick(options.StepSeconds, model.State, _parallel);
            foreach (var network in model.State.Networks.Values)
                if (!Valid(network.LastCombinedLoad) || !Valid(network.LastCombinedSupply) || !Valid(network.LastCombinedMaxSupply))
                    throw new ScenarioNumericException();
            foreach (var source in model.State.Supplies.Values)
                if (!Valid(source.CurrentSupply) || !Valid(source.SupplyRampPosition) || !Valid(source.SupplyRampTarget))
                    throw new ScenarioNumericException();
            foreach (var battery in model.State.Batteries.Values)
                if (!Valid(battery.CurrentStorage) || battery.CurrentStorage > battery.Capacity ||
                    !Valid(battery.CurrentSupply) || !Valid(battery.CurrentReceiving)) throw new ScenarioNumericException();
            foreach (var (id, load) in model.Loads)
            {
                if (!Valid(load.ReceivingPower)) throw new ScenarioNumericException();
                if (tick >= profile.StartupTicks) minimum[id] = Math.Min(minimum[id], load.ReceivingPower);
            }
        }
        var deliveries = model.Demands.Select(demand => new KsProcgenPowerScenarioDelivery(demand.LoadNodeId,
            demand.RequestedWatts, minimum[demand.LoadNodeId], demand.Enabled,
            (demand.Enabled || demand.RequestedWatts == 0f) && (double) minimum[demand.LoadNodeId] >=
                (double) demand.RequestedWatts * (1.0 - (double) options.RelativeTolerance))).ToArray();
        return new(emptyStart, deliveries.All(delivery => delivery.Satisfied), Array.AsReadOnly(deliveries), starting,
            model.State.Batteries.Values.Sum(battery => (double) battery.CurrentStorage))
            {
                Fuel = Array.AsReadOnly(fuelStates.Solid.Select(pair => new KsProcgenPowerScenarioFuel(pair.Key,
                    pair.Value.SourceUid, pair.Value.MaterialId, pair.Value.MaterialUnits, pair.Value.FractionalMaterial, pair.Value.On)).ToArray()),
                ChemicalFuel = Array.AsReadOnly(fuelStates.Chemical.Select(pair => new KsProcgenPowerScenarioChemicalFuel(pair.Key,
                    pair.Value.SourceUid, pair.Value.SolutionUid, pair.Value.On, pair.Value.Clogged, pair.Value.Reagents)).ToArray()),
            };
    }

    private static bool Valid(float value) => float.IsFinite(value) && value >= 0f;
}
