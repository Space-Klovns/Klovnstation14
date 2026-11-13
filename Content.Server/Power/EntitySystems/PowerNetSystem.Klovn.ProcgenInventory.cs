using System.Threading;
using Content.Server._KS14.Procedural;
using Content.Server.Power.NodeGroups;
using Content.Server.Power.Pow3r;
using Content.Server.Power.Generator;
using Content.Shared.Power.Components;

namespace Content.Server.Power.EntitySystems;

public sealed partial class PowerNetSystem
{
    [Dependency] private GeneratorSystem _ksFuelSources = default!;
    // Called after scoped native membership inspection and before any reconnect writes. The
    // base capture allowance is reserved first; bounded chemical-source reads charge additional
    // work before reconnect writes. Snapshots publish only after final backlink proof.
    // Reads raise no entity events and never tick the solver.
    private string? KsCapturePowerInventory(IEnumerable<KsPowerNetworkPlan> plans, IReadOnlyDictionary<PowerState.Supply, EntityUid> supplyOwners,
        IReadOnlyDictionary<PowerState.Battery, EntityUid> batteryOwners, Func<int, bool> spend, CancellationToken cancellationToken, out IReadOnlyList<KsProcgenPowerNetworkInventory> inventory)
    {
        inventory = [];
        var captured = new List<KsProcgenPowerNetworkInventory>();
        static bool Valid(float value) => float.IsFinite(value) && value >= 0f;
        KsProcgenPowerBatteryState? Battery(PowerState.Battery state)
        {
            float? capacity = null; float? stored = null; float? chargeRate = null;
            if (!batteryOwners.TryGetValue(state, out var ownerUid)) return null;
            if (TryComp<BatteryComponent>(ownerUid, out var component))
            {
                if (!Valid(component.MaxCharge) || !float.IsFinite(component.ChargeRate)) return null;
                capacity = component.MaxCharge; stored = _battery.GetCharge((ownerUid, component)); chargeRate = component.ChargeRate;
                if (!Valid(stored.Value) || stored.Value > capacity.Value) return null;
            }
            return new(state.Id.Combined, state.Enabled, state.Paused, state.CanCharge, state.CanDischarge,
                state.Capacity, state.CurrentStorage, state.MaxChargeRate, state.MaxSupply, state.MaxThroughput, state.Efficiency,
                state.SupplyRampPosition, state.CurrentReceiving, state.CurrentSupply, state.SupplyRampRate,
                state.SupplyRampTolerance, state.SupplyRampTarget, state.LoadingNetworkDemand, capacity, stored, chargeRate);
        }
        static bool ValidBattery(PowerState.Battery state) =>
            Valid(state.Capacity) && Valid(state.CurrentStorage) && state.CurrentStorage <= state.Capacity &&
            Valid(state.MaxChargeRate) && Valid(state.MaxSupply) && Valid(state.MaxThroughput) &&
            Valid(state.Efficiency) && Valid(state.SupplyRampPosition) &&
            Valid(state.CurrentReceiving) && Valid(state.CurrentSupply) && Valid(state.SupplyRampRate) &&
            Valid(state.SupplyRampTolerance) && float.IsFinite(state.SupplyRampTarget) && Valid(state.LoadingNetworkDemand);
        foreach (var plan in plans)
        {
            if (cancellationToken.IsCancellationRequested) return "OwnedPowerCancelled";
            var sources = new List<KsProcgenPowerSupplyState>();
            var loads = new List<KsProcgenPowerLoadState>();
            var charging = new List<KsProcgenPowerBatteryState>();
            var discharging = new List<KsProcgenPowerBatteryState>();
            foreach (var id in plan.Supplies)
            {
                if (cancellationToken.IsCancellationRequested) return "OwnedPowerCancelled";
                var state = _powerState.Supplies[id];
                if (!Valid(state.MaxSupply) || !Valid(state.SupplyRampPosition) ||
                    !Valid(state.SupplyRampTarget) || !Valid(state.CurrentSupply) ||
                    !Valid(state.SupplyRampRate) || !Valid(state.SupplyRampTolerance)) return "OwnedPowerNumericStateUnsupported";
                if (!supplyOwners.TryGetValue(state, out var ownerUid)) return "OwnedPowerSourceSnapshotUnsupported";
                var chemical = _ksFuelSources.KsReadLocalChemicalFuel(ownerUid, spend, cancellationToken);
                if (chemical?.IssueCode == "OwnedPowerWorkBudget") return chemical.IssueCode;
                sources.Add(new(id.Combined, state.Enabled, state.Paused, state.MaxSupply,
                    state.SupplyRampPosition, state.SupplyRampTarget, state.CurrentSupply, state.SupplyRampRate, state.SupplyRampTolerance,
                    ownerUid, MetaData(ownerUid).EntityPrototype?.ID ?? string.Empty, _ksFuelSources.KsReadLocalSolidFuel(ownerUid), chemical));
            }
            foreach (var id in plan.Loads)
            {
                if (cancellationToken.IsCancellationRequested) return "OwnedPowerCancelled";
                var state = _powerState.Loads[id];
                if (!Valid(state.DesiredPower) || !Valid(state.ReceivingPower)) return "OwnedPowerNumericStateUnsupported";
                loads.Add(new(id.Combined, state.Enabled, state.Paused, state.DesiredPower, state.ReceivingPower));
            }
            foreach (var id in plan.BatteryLoads)
            {
                if (cancellationToken.IsCancellationRequested) return "OwnedPowerCancelled";
                var state = _powerState.Batteries[id];
                if (!ValidBattery(state)) return "OwnedPowerNumericStateUnsupported";
                if (Battery(state) is not { } battery) return "OwnedPowerBatterySnapshotUnsupported";
                charging.Add(battery);
            }
            foreach (var id in plan.BatterySupplies)
            {
                if (cancellationToken.IsCancellationRequested) return "OwnedPowerCancelled";
                var state = _powerState.Batteries[id];
                if (!ValidBattery(state)) return "OwnedPowerNumericStateUnsupported";
                if (Battery(state) is not { } battery) return "OwnedPowerBatterySnapshotUnsupported";
                discharging.Add(battery);
            }
            captured.Add(new(plan.Network.Id.Combined, plan.Group is ApcNet, sources, loads, charging, discharging));
        }
        inventory = captured.AsReadOnly();
        return null;
    }
}
