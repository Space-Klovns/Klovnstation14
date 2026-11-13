using System.Linq;
using System.Threading;

namespace Content.Server._KS14.Procedural;

public enum KsProcgenPowerLoadScenarioKind : byte { Nominal, DeclaredPeak }

/// <summary>Bound design demand, not delivered power. Native IDs are valid only for this inspected scene.</summary>
public sealed record KsProcgenPowerScenarioLoad(long NetworkId, long LoadNodeId, string? ConsumerId,
    EntityUid? ConsumerUid, bool Enabled, bool ObservedPaused, float ObservedDesiredWatts,
    float? DeclaredNominalWatts, float? DeclaredPeakWatts, float RequestedWatts);

public sealed class KsProcgenPowerLoadScenario
{
    internal KsProcgenPowerLoadScenario(KsProcgenPowerLoadScenarioKind kind, float margin,
        IEnumerable<KsProcgenPowerScenarioLoad> loads, string? issueCode)
    {
        Kind = kind; DemandMargin = margin; Loads = Array.AsReadOnly(loads.ToArray()); IssueCode = issueCode;
    }
    public KsProcgenPowerLoadScenarioKind Kind { get; }
    public float DemandMargin { get; }
    public IReadOnlyList<KsProcgenPowerScenarioLoad> Loads { get; }
    public string? IssueCode { get; }
    public bool DemandBindingsComplete => IssueCode == null;
    public bool ElectricalSupplyVerified => false;
}

/// <summary>Initial scene demand cases. Unknown peak data stays explicit instead of becoming nominal demand.</summary>
public sealed record KsProcgenPowerLoadScenarios(KsProcgenPowerLoadScenario Nominal,
    KsProcgenPowerLoadScenario DeclaredPeak);

internal static class KsProcgenPowerLoadScenarioBuilder
{
    internal static string? TryBuild(IReadOnlyList<KsProcgenPowerNetworkInventory> inventory,
        IReadOnlyList<KsProcgenElectricalConnectionState> connections, IReadOnlyDictionary<string, long> nativeLoadIds,
        float margin, Func<int, bool> spend, CancellationToken cancellationToken, out KsProcgenPowerLoadScenarios? scenarios)
    {
        scenarios = null;
        if (!float.IsFinite(margin) || margin < 0f) return "OwnedElectricalScenarioMarginInvalid";
        var declarations = new Dictionary<long, KsProcgenElectricalConnectionState>();
        foreach (var connection in connections)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!spend(1)) return "OwnedElectricalWorkBudget";
            if (!nativeLoadIds.TryGetValue(connection.ConsumerId, out var id) || !declarations.TryAdd(id, connection))
                return "OwnedElectricalScenarioLoadBindingDrift";
        }
        var nominal = new List<KsProcgenPowerScenarioLoad>();
        var peak = new List<KsProcgenPowerScenarioLoad>();
        var observed = new HashSet<long>();
        var matchedDeclarations = 0;
        string? nominalIssue = null;
        string? peakIssue = null;
        foreach (var network in inventory)
        {
            if (!spend(1)) return "OwnedElectricalWorkBudget";
            double networkNominal = 0.0;
            double networkPeak = 0.0;
            foreach (var load in network.Loads)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!spend(1)) return "OwnedElectricalWorkBudget";
                if (!observed.Add(load.NodeId)) return "OwnedElectricalScenarioLoadBindingDrift";
                declarations.TryGetValue(load.NodeId, out var declaration);
                if (declaration != null) matchedDeclarations++;
                if (declaration != null && declaration.ActualNominalWatts != load.SolverDesiredWatts)
                    return "OwnedElectricalScenarioLoadBindingDrift";
                var baseWatts = Math.Max((double) load.SolverDesiredWatts, (double) (declaration?.DeclaredNominalWatts ?? 0f));
                var required = baseWatts * (1.0 + (double) margin);
                if (!double.IsFinite(required) || required < 0.0 || required > (double) float.MaxValue)
                    nominalIssue ??= "PowerScenarioDemandOverflow";
                else { nominal.Add(Row((float) required)); networkNominal += required; }
                if (declaration?.DeclaredPeakWatts is not { } declaredPeak)
                {
                    peakIssue ??= "PowerScenarioPeakDemandUnavailable";
                    continue;
                }
                if (!float.IsFinite(declaredPeak) || (double) declaredPeak < baseWatts)
                {
                    peakIssue ??= "PowerScenarioPeakBelowNominal";
                    continue;
                }
                var peakWatts = (double) declaredPeak * (1.0 + (double) margin);
                if (!double.IsFinite(peakWatts) || peakWatts > (double) float.MaxValue)
                    peakIssue ??= "PowerScenarioDemandOverflow";
                else { peak.Add(Row((float) peakWatts)); networkPeak += peakWatts; }

                KsProcgenPowerScenarioLoad Row(float watts) => new(network.NetworkId, load.NodeId,
                    declaration?.ConsumerId, declaration?.Consumer, load.Enabled, load.Paused, load.SolverDesiredWatts,
                    declaration?.DeclaredNominalWatts, declaration?.DeclaredPeakWatts, watts);
            }
            if (networkNominal > (double) float.MaxValue) nominalIssue ??= "PowerScenarioNetworkDemandOverflow";
            if (networkPeak > (double) float.MaxValue) peakIssue ??= "PowerScenarioNetworkDemandOverflow";
        }
        if (matchedDeclarations != declarations.Count) return "OwnedElectricalScenarioLoadBindingDrift";
        // Never expose an incomplete subset as a complete scenario. WiredOnly generation may
        // retain an unavailable design case, but no operating-demand acceptance can consume it.
        scenarios = new(new(KsProcgenPowerLoadScenarioKind.Nominal, margin, nominalIssue == null ? nominal : [], nominalIssue),
            new(KsProcgenPowerLoadScenarioKind.DeclaredPeak, margin, peakIssue == null ? peak : [], peakIssue));
        return null;
    }
}
