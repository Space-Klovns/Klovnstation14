using System.Threading;
using Content.Server.Power.Pow3r;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenPowerScenarioSystem
{
    private sealed class Model
    {
        internal readonly PowerState State = new();
        internal readonly Dictionary<long, PowerState.Load> Loads = new();
        internal readonly Dictionary<long, (PowerState.Supply State, KsProcgenPowerSupplyState Fact)> Sources = new();
        internal required IReadOnlyList<KsProcgenPowerScenarioLoad> Demands;
    }

    private static string? Clone(IReadOnlyList<KsProcgenPowerNetworkInventory> inventory, KsProcgenPowerLoadScenario scenario,
        int maximumNodes, Func<int, bool> spend, CancellationToken cancellationToken, out Model? model)
    {
        model = null;
        if (inventory.Count > maximumNodes || scenario.Loads.Count > maximumNodes) return "PowerScenarioNodeBudget";
        var result = new Model { Demands = scenario.Loads };
        var networks = new Dictionary<long, PowerState.Network>();
        var demands = new Dictionary<long, KsProcgenPowerScenarioLoad>();
        var sources = new HashSet<long>();
        var batteries = new Dictionary<long, (KsProcgenPowerBatteryState Fact, PowerState.Battery State)>();
        var nodes = 0;
        foreach (var demand in scenario.Loads)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!spend(1)) return "PowerScenarioWorkBudget";
            if (!Valid(demand.RequestedWatts) || !demands.TryAdd(demand.LoadNodeId, demand)) return "PowerScenarioLoadBindingInvalid";
        }
        foreach (var network in inventory)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!spend(1)) return "PowerScenarioWorkBudget";
            if (++nodes > maximumNodes) return "PowerScenarioNodeBudget";
            var copy = new PowerState.Network();
            ref var slot = ref result.State.Networks.Allocate(out var id);
            copy.Id = id; slot = copy;
            if (!networks.TryAdd(network.NetworkId, copy)) return "PowerScenarioNetworkDuplicate";
        }
        foreach (var network in inventory)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var copy = networks[network.NetworkId];
            foreach (var source in network.Sources)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!spend(1)) return "PowerScenarioWorkBudget";
                if (++nodes > maximumNodes) return "PowerScenarioNodeBudget";
                if (!sources.Add(source.NodeId) || !Valid(source.MaximumWatts) || !Valid(source.RampWatts) ||
                    !Valid(source.RampTargetWatts) || !Valid(source.RampWattsPerSecond) || !Valid(source.RampToleranceWatts))
                    return "PowerScenarioSourceStateInvalid";
                var state = new PowerState.Supply
                {
                    Enabled = source.Enabled, Paused = false, MaxSupply = source.MaximumWatts,
                    SupplyRampPosition = source.RampWatts, SupplyRampTarget = source.RampTargetWatts,
                    SupplyRampRate = source.RampWattsPerSecond, SupplyRampTolerance = source.RampToleranceWatts,
                    LinkedNetwork = copy.Id,
                };
                ref var slot = ref result.State.Supplies.Allocate(out var id);
                state.Id = id; slot = state; copy.Supplies.Add(id);
                if (source.LocalSolidFuel is { } fuel && fuel.SourceUid != source.OwnerUid) return "PowerScenarioFuelSourceBindingInvalid";
                if (source.LocalChemicalFuel is { } chemical && chemical.SourceUid != source.OwnerUid)
                    return "PowerScenarioFuelSourceBindingInvalid";
                result.Sources.Add(source.NodeId, (state, source));
            }
            foreach (var load in network.Loads)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!spend(1)) return "PowerScenarioWorkBudget";
                if (++nodes > maximumNodes) return "PowerScenarioNodeBudget";
                if (!demands.TryGetValue(load.NodeId, out var demand) || demand.NetworkId != network.NetworkId ||
                    demand.Enabled != load.Enabled || demand.ObservedPaused != load.Paused || demand.ObservedDesiredWatts != load.SolverDesiredWatts)
                    return "PowerScenarioLoadBindingInvalid";
                var state = new PowerState.Load { Enabled = load.Enabled, Paused = false, DesiredPower = demand.RequestedWatts, LinkedNetwork = copy.Id };
                if (!result.Loads.TryAdd(load.NodeId, state)) return "PowerScenarioLoadDuplicate";
                ref var slot = ref result.State.Loads.Allocate(out var id);
                state.Id = id; slot = state; copy.Loads.Add(id);
            }
            foreach (var battery in network.ChargingBatteries)
            {
                var issue = BindBattery(battery, copy, charge: true);
                if (issue != null) return issue;
            }
            foreach (var battery in network.DischargingBatteries)
            {
                var issue = BindBattery(battery, copy, charge: false);
                if (issue != null) return issue;
            }
        }
        if (result.Loads.Count != demands.Count) return "PowerScenarioLoadBindingInvalid";
        var graphIssue = Group(result.State, spend, cancellationToken);
        if (graphIssue != null) return graphIssue;
        model = result;
        return null;

        string? BindBattery(KsProcgenPowerBatteryState fact, PowerState.Network network, bool charge)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!spend(1)) return "PowerScenarioWorkBudget";
            if (!batteries.TryGetValue(fact.NodeId, out var battery))
            {
                if (++nodes > maximumNodes) return "PowerScenarioNodeBudget";
                if (!Valid(fact.CapacityJoules) || !Valid(fact.StoredJoules) || fact.StoredJoules > fact.CapacityJoules ||
                    !Valid(fact.MaximumChargeWatts) || !Valid(fact.MaximumSupplyWatts) || !Valid(fact.MaximumThroughputWatts) ||
                    !Valid(fact.Efficiency) || fact.Enabled && fact.CanCharge &&
                    (fact.Efficiency == 0f || !float.IsFinite(1f / fact.Efficiency)) ||
                    !Valid(fact.RampWatts) || !Valid(fact.RampWattsPerSecond) || !Valid(fact.RampToleranceWatts) ||
                    !float.IsFinite(fact.RampTargetWatts) || !Valid(fact.DownstreamDemandWatts) || !Valid(fact.LastReceivedWatts))
                    return "PowerScenarioBatteryStateInvalid";
                // Native pow3r currently never reads this positive limit. Do not advertise a
                // capacity model which appears to enforce it merely because the field was copied.
                if (fact.MaximumThroughputWatts != 0f) return "PowerScenarioThroughputLimitUnsupported";
                if (fact.ComponentCapacityJoules.HasValue != fact.ComponentStoredJoules.HasValue ||
                    fact.ComponentCapacityJoules.HasValue != fact.ComponentChargeRateWatts.HasValue)
                    return "PowerScenarioBatteryComponentSnapshotIncomplete";
                if (fact.ComponentChargeRateWatts is { } rate && rate != 0f)
                    return "PowerScenarioBatteryChargeRateUnsupported";
                var capacity = fact.ComponentCapacityJoules ?? fact.CapacityJoules;
                var stored = fact.ComponentStoredJoules ?? fact.StoredJoules;
                if (!Valid(capacity) || !Valid(stored) || stored > capacity) return "PowerScenarioBatteryStateInvalid";
                var state = new PowerState.Battery
                {
                    Enabled = fact.Enabled, Paused = false, CanCharge = fact.CanCharge, CanDischarge = fact.CanDischarge,
                    Capacity = capacity, CurrentStorage = stored, MaxChargeRate = fact.MaximumChargeWatts,
                    MaxSupply = fact.MaximumSupplyWatts, MaxThroughput = fact.MaximumThroughputWatts, Efficiency = fact.Efficiency,
                    SupplyRampPosition = fact.RampWatts, SupplyRampRate = fact.RampWattsPerSecond,
                    SupplyRampTolerance = fact.RampToleranceWatts, SupplyRampTarget = fact.RampTargetWatts,
                    LoadingNetworkDemand = fact.DownstreamDemandWatts, CurrentReceiving = fact.LastReceivedWatts,
                };
                ref var slot = ref result.State.Batteries.Allocate(out var id);
                state.Id = id; slot = state;
                battery = (fact, state); batteries.Add(fact.NodeId, battery);
            }
            else if (battery.Fact != fact) return "PowerScenarioBatterySnapshotConflict";
            if (charge)
            {
                if (battery.State.LinkedNetworkCharging != default) return "PowerScenarioBatteryRoleDuplicate";
                battery.State.LinkedNetworkCharging = network.Id;
                network.BatteryLoads.Add(battery.State.Id);
            }
            else
            {
                if (battery.State.LinkedNetworkDischarging != default) return "PowerScenarioBatteryRoleDuplicate";
                battery.State.LinkedNetworkDischarging = network.Id;
                network.BatterySupplies.Add(battery.State.Id);
            }
            return null;
        }
    }

    // Native depth discovery recurses and permits loops which its Debug group validator rejects.
    // Build a bounded acyclic grouping explicitly; native Tick still performs all power arithmetic.
    private static string? Group(PowerState state, Func<int, bool> spend, CancellationToken cancellationToken)
    {
        var children = new Dictionary<PowerState.Network, HashSet<PowerState.Network>>();
        var parents = new Dictionary<PowerState.Network, List<PowerState.Network>>();
        var remaining = new Dictionary<PowerState.Network, int>();
        foreach (var network in state.Networks.Values)
        {
            if (!spend(1)) return "PowerScenarioWorkBudget";
            children.Add(network, new()); parents.Add(network, new());
        }
        foreach (var battery in state.Batteries.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!spend(1)) return "PowerScenarioWorkBudget";
            if (battery.LinkedNetworkCharging == default || battery.LinkedNetworkDischarging == default) continue;
            var input = state.Networks[battery.LinkedNetworkCharging];
            var output = state.Networks[battery.LinkedNetworkDischarging];
            if (ReferenceEquals(input, output)) return "PowerScenarioConverterCycleUnsupported";
            if (children[input].Add(output)) parents[output].Add(input);
        }
        var queue = new Queue<PowerState.Network>();
        foreach (var (network, descendants) in children)
        {
            if (!spend(1)) return "PowerScenarioWorkBudget";
            network.Height = 0; remaining.Add(network, descendants.Count);
            if (descendants.Count == 0) queue.Enqueue(network);
        }
        var processed = 0;
        var groups = new List<List<PowerState.Network>>();
        while (queue.TryDequeue(out var network))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!spend(1)) return "PowerScenarioWorkBudget";
            processed++;
            while (groups.Count <= network.Height) groups.Add(new());
            groups[network.Height].Add(network);
            foreach (var parent in parents[network])
            {
                if (!spend(1)) return "PowerScenarioWorkBudget";
                parent.Height = Math.Max(parent.Height, network.Height + 1);
                if (--remaining[parent] == 0) queue.Enqueue(parent);
            }
        }
        if (processed != state.Networks.Count) return "PowerScenarioConverterCycleUnsupported";
        state.GroupedNets = groups;
        return null;
    }
}
