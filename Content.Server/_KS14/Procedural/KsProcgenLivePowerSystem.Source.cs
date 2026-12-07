using Content.Server.Power.Components;
using Content.Server.Power.NodeGroups;
using Content.Server.Power.Pow3r;
using Content.Shared.Power;

namespace Content.Server._KS14.Procedural;

/// <summary>Energy evidence for one observed source-to-receiver path over the accepted sample window.</summary>
internal sealed record KsProcgenLivePowerSourceWindow(EntityUid Apc, EntityUid Substation, double SourceJoules,
    double SubstationFlowJoules, double ApcFlowJoules, double SubstationChargeChange, double ApcChargeChange)
{
    private const double JouleTolerance = 0.0001;
    public bool SourceSustained => SourceJoules > 0 && SubstationFlowJoules >= -JouleTolerance &&
        ApcFlowJoules >= -JouleTolerance && SubstationChargeChange >= -JouleTolerance &&
        ApcChargeChange >= -JouleTolerance;
}

public sealed partial class KsProcgenLivePowerSystem
{
    private readonly record struct SourcePath(EntityUid Apc, EntityUid Substation, PowerNet Medium, PowerNet High,
        PowerSupplierComponent Source, PowerNetworkBatteryComponent ApcBattery, PowerNetworkBatteryComponent SubstationBattery);
    private readonly record struct SourceSample(EntityUid Apc, EntityUid Substation, double SourceJoules,
        double SubstationFlow, double ApcFlow, float SubstationCharge, float ApcCharge);

    private sealed class SourceAccumulator
    {
        private SourceSample? _first;
        private SourceSample _last;
        private double _sourceJoules;
        private double _substationFlow;
        private double _apcFlow;

        public void Add(SourceSample sample)
        {
            _first ??= sample;
            _last = sample;
            _sourceJoules += sample.SourceJoules;
            _substationFlow += sample.SubstationFlow;
            _apcFlow += sample.ApcFlow;
        }

        public KsProcgenLivePowerSourceWindow? Finish() => _first is { } first
            ? new(first.Apc, first.Substation, _sourceJoules, _substationFlow, _apcFlow,
                (double) _last.SubstationCharge - first.SubstationCharge, (double) _last.ApcCharge - first.ApcCharge)
            : null;
    }

    private bool TryReadSourceSample(EntityUid grid, ApcNet low, EntityUid sourceUid, float frameTime, Binding binding)
    {
        // A radial proof requires one native feed on each tier and no supplemental feeds.
        if (!float.IsFinite(frameTime) || frameTime <= 0 || low.Apcs.Count != 1 ||
            low.NetworkNode.Supplies.Count != 0 || low.NetworkNode.BatterySupplies.Count != 1)
            return false;

        var apc = low.Apcs[0];
        if (apc.Voltage != Voltage.Apc || !ReferenceEquals(apc.Net, low) ||
            !TryReadConverter(apc.Owner, grid, low.NetworkNode, Voltage.Medium, out var medium, out var apcBattery) ||
            medium!.NetworkNode.Supplies.Count != 0 || medium.NetworkNode.BatterySupplies.Count != 1 ||
            medium.Dischargers.Count != 1 || medium.Dischargers[0].Voltage != Voltage.Medium ||
            !ReferenceEquals(medium.Dischargers[0].Net, medium))
            return false;

        var substation = medium.Dischargers[0].Owner;
        if (!TryReadConverter(substation, grid, medium.NetworkNode, Voltage.High, out var high, out var substationBattery) ||
            high!.Suppliers.Count != 1 || high.NetworkNode.Supplies.Count != 1 ||
            high.NetworkNode.BatterySupplies.Count != 0 || !TryGetMember(grid, sourceUid, out _) ||
            !TryComp(sourceUid, out PowerSupplierComponent? source) || source.Voltage != Voltage.High ||
            !ReferenceEquals(high.Suppliers[0], source) || !ReferenceEquals(source.Net, high) ||
            source.NetworkSupply.Paused || source.NetworkSupply.LinkedNetwork != high.NetworkNode.Id ||
            high.NetworkNode.Supplies[0] != source.NetworkSupply.Id || !ValidScalar(source.CurrentSupply))
            return false;

        var path = new SourcePath(apc.Owner, substation, medium, high, source, apcBattery!, substationBattery!);
        if (binding.SourcePath is { } previous && previous != path)
            return false;
        binding.SourcePath = path;

        // Disabled native suppliers can retain old state until the solver clears it. They provide
        // zero credited energy, even if the downstream converters can still serve their loads.
        binding.SourceSample = new(apc.Owner, substation, source.Enabled ? (double) source.CurrentSupply * frameTime : 0,
            NetEnergy(substationBattery!, frameTime), NetEnergy(apcBattery!, frameTime),
            substationBattery!.NetworkBattery.CurrentStorage, apcBattery!.NetworkBattery.CurrentStorage);
        return true;
    }

    private bool TryReadConverter(EntityUid uid, EntityUid grid, PowerState.Network output, Voltage intakeVoltage,
        out PowerNet? input, out PowerNetworkBatteryComponent? battery)
    {
        input = null;
        battery = null;
        if (!TryGetMember(grid, uid, out _) || !TryComp(uid, out BatteryChargerComponent? charger) ||
            charger.Voltage != intakeVoltage || charger.Net is not PowerNet upstream || upstream.Removed ||
            !TryComp(uid, out PowerNetworkBatteryComponent? installed) || installed.NetworkBattery.Paused ||
            installed.NetworkBattery.LinkedNetworkCharging != upstream.NetworkNode.Id ||
            installed.NetworkBattery.LinkedNetworkDischarging != output.Id ||
            output.BatterySupplies[0] != installed.NetworkBattery.Id ||
            !ValidScalar(installed.CurrentReceiving) || !ValidScalar(installed.CurrentSupply) ||
            !ValidScalar(installed.NetworkBattery.CurrentStorage) || !ValidScalar(installed.Efficiency) ||
            installed.Efficiency > 1)
            return false;

        // Charging backlinks are bounded so a malformed or very large station net cannot
        // monopolize a power observation tick.
        const int maximumChargers = 128;
        var charging = upstream.NetworkNode.BatteryLoads;
        if (charging.Count > maximumChargers || !charging.Contains(installed.NetworkBattery.Id))
            return false;

        input = upstream;
        battery = installed;
        return true;
    }

    private static double NetEnergy(PowerNetworkBatteryComponent converter, float seconds) =>
        ((double) converter.CurrentReceiving * converter.Efficiency - converter.CurrentSupply) * seconds;

    private static bool ValidScalar(float value) => float.IsFinite(value) && value >= 0;
}
