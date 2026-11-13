using System.Linq;

namespace Content.Server._KS14.Procedural;

/// <summary>Native solver state at observation time, not a sustained supply or fuel certificate.</summary>
public sealed record KsProcgenPowerSupplyState(long NodeId, bool Enabled, bool Paused,
    float MaximumWatts, float RampWatts, float RampTargetWatts, float LastDeliveredWatts,
    float RampWattsPerSecond, float RampToleranceWatts, EntityUid OwnerUid, string PrototypeId,
    KsProcgenSolidFuelState? LocalSolidFuel, KsProcgenChemicalFuelState? LocalChemicalFuel);

public sealed record KsProcgenPowerLoadState(long NodeId, bool Enabled, bool Paused,
    float SolverDesiredWatts, float LastReceivedWatts);

/// <summary>Stored joules and converter limits stay separate from non-battery power sources.</summary>
public sealed record KsProcgenPowerBatteryState(long NodeId, bool Enabled, bool Paused, bool CanCharge,
    bool CanDischarge, float CapacityJoules, float StoredJoules, float MaximumChargeWatts,
    float MaximumSupplyWatts, float MaximumThroughputWatts, float Efficiency,
    float RampWatts, float LastReceivedWatts, float LastDeliveredWatts, float RampWattsPerSecond,
    float RampToleranceWatts, float RampTargetWatts, float DownstreamDemandWatts,
    float? ComponentCapacityJoules, float? ComponentStoredJoules, float? ComponentChargeRateWatts);

/// <summary>Immutable observed members of one inspected private native network. IDs are diagnostics, not replay authority.</summary>
public sealed class KsProcgenPowerNetworkInventory
{
    internal KsProcgenPowerNetworkInventory(long networkId, bool lowVoltage,
        IEnumerable<KsProcgenPowerSupplyState> sources, IEnumerable<KsProcgenPowerLoadState> loads,
        IEnumerable<KsProcgenPowerBatteryState> charging, IEnumerable<KsProcgenPowerBatteryState> discharging)
    {
        NetworkId = networkId; LowVoltage = lowVoltage;
        Sources = Array.AsReadOnly(sources.ToArray()); Loads = Array.AsReadOnly(loads.ToArray());
        ChargingBatteries = Array.AsReadOnly(charging.ToArray()); DischargingBatteries = Array.AsReadOnly(discharging.ToArray());
    }

    public long NetworkId { get; }
    public bool LowVoltage { get; }
    public IReadOnlyList<KsProcgenPowerSupplyState> Sources { get; }
    public IReadOnlyList<KsProcgenPowerLoadState> Loads { get; }
    public IReadOnlyList<KsProcgenPowerBatteryState> ChargingBatteries { get; }
    public IReadOnlyList<KsProcgenPowerBatteryState> DischargingBatteries { get; }
    public bool OperatingSupplyVerified => false;
}
