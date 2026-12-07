using System.Collections.Frozen;
using System.Linq;
using System.Threading;
using Content.Server.Power.Components;
using Content.Server.Power.Nodes;
using Content.Shared._KS14.Procedural;
using Content.Shared.NodeContainer;
using Content.Shared.NodeContainer.NodeGroups;
using Content.Shared.Power;
using Content.Shared.Power.Components;
using Content.Shared.SubFloor;
using Content.Shared.Wall;
using Robust.Shared.Maths;

namespace Content.Server._KS14.Procedural;

internal sealed record KsProcgenHostCableFact(Vector2i Cell, KsProcgenElectricalVoltage Voltage, bool AnchoredNode,
    string PrototypeId = "");
internal sealed record KsProcgenHostConverterFact(Vector2i Cell, bool Substation, bool Anchored, bool WallMounted,
    bool InputEnabled, bool OutputEnabled);
internal sealed record KsProcgenHostReceiverFact(Vector2i Cell, int Range, bool Anchored, bool Connectable);
internal sealed record KsProcgenHostTerminalFact(Vector2i Cell, Angle Rotation, NodeGroupID Group, bool Anchored);

/// <summary>Same-grid native electrical inventory. Node grouping and power availability require separate observation.</summary>
internal sealed class KsProcgenHostElectricalInventory
{
    internal KsProcgenHostElectricalInventory(IEnumerable<KsProcgenHostCableFact> cables,
        IEnumerable<KsProcgenHostConverterFact> converters, IEnumerable<KsProcgenHostReceiverFact> receivers,
        IEnumerable<KsProcgenHostTerminalFact> terminals)
    {
        Cables = cables.GroupBy(cable => cable).ToFrozenDictionary(group => group.Key, group => group.Count());
        Converters = converters.GroupBy(converter => converter).ToFrozenDictionary(group => group.Key, group => group.Count());
        Receivers = receivers.GroupBy(receiver => receiver).ToFrozenDictionary(group => group.Key, group => group.Count());
        Terminals = terminals.GroupBy(terminal => terminal).ToFrozenDictionary(group => group.Key, group => group.Count());
        var duplicates = Cables.GroupBy(entry => (entry.Key.Cell, entry.Key.Voltage))
            .Where(group => group.Sum(entry => entry.Value) > 1).Select(group => group.Key).ToHashSet();
        var eligible = Cables.Where(entry => entry.Key.AnchoredNode && !duplicates.Contains((entry.Key.Cell, entry.Key.Voltage)))
            .Select(entry => (entry.Key.Cell, entry.Key.Voltage)).ToFrozenSet();
        Candidates = eligible;
        AmbiguousCableCells = duplicates.Count;
        ConverterLandings = Converters.Where(entry =>
        {
            var device = entry.Key;
            return device.Anchored && device.InputEnabled && device.OutputEnabled &&
                eligible.Contains((device.Cell, KsProcgenElectricalVoltage.Medium)) &&
                eligible.Contains((device.Cell, device.Substation ? KsProcgenElectricalVoltage.High : KsProcgenElectricalVoltage.Low));
        }).Sum(entry => entry.Value);
    }

    internal FrozenDictionary<KsProcgenHostCableFact, int> Cables { get; }
    internal FrozenDictionary<KsProcgenHostConverterFact, int> Converters { get; }
    internal FrozenDictionary<KsProcgenHostReceiverFact, int> Receivers { get; }
    internal IReadOnlySet<(Vector2i Cell, KsProcgenElectricalVoltage Voltage)> Candidates { get; }
    internal FrozenDictionary<KsProcgenHostTerminalFact, int> Terminals { get; }
    internal int AmbiguousCableCells { get; }
    internal int ConverterLandings { get; }

    internal bool Matches(KsProcgenHostElectricalInventory other) =>
        SameCounts(Terminals, other.Terminals) && SameCounts(Cables, other.Cables) &&
        SameCounts(Converters, other.Converters) && SameCounts(Receivers, other.Receivers);

    internal bool PreservesCableLandings(KsProcgenHostElectricalInventory current) =>
        Candidates.IsSubsetOf(current.Candidates) &&
        Cables.All(entry => current.Cables.TryGetValue(entry.Key, out var count) && count == entry.Value);

    internal bool MatchesDraftLandings(KsProcgenElectricalPlan plan)
    {
        foreach (var cable in plan.Cables)
            if (!Candidates.Contains((cable.Cell, cable.Voltage)) ||
                !Cables.ContainsKey(new(cable.Cell, cable.Voltage, true, cable.PrototypeId)))
                return false;
        foreach (var device in plan.Devices)
        {
            var input = device.Substation ? KsProcgenElectricalVoltage.High : KsProcgenElectricalVoltage.Medium;
            var output = device.Substation ? KsProcgenElectricalVoltage.Medium : KsProcgenElectricalVoltage.Low;
            var expected = new KsProcgenHostConverterFact(device.Cell, device.Substation, true, device.WallMounted, true, true);
            if (!Converters.TryGetValue(expected, out var count) || count != 1 ||
                !Candidates.Contains((device.Cell, input)) || !Candidates.Contains((device.Cell, output)))
                return false;
        }
        return true;
    }

    internal IReadOnlyList<KsProcgenElectricalCable> CaptureCandidates(KsProcgenNormalizedShape shape) =>
        Array.AsReadOnly(Cables.Keys.Where(cable => cable.AnchoredNode && Candidates.Contains((cable.Cell, cable.Voltage)) &&
                !shape.ContainsVoid(cable.Cell))
            .OrderBy(cable => cable.Cell.Y).ThenBy(cable => cable.Cell.X).ThenBy(cable => cable.Voltage)
            .Select(cable => new KsProcgenElectricalCable(cable.PrototypeId, cable.Cell, cable.Voltage)).ToArray());

    internal bool PreservesSeparateNetworks(IReadOnlyList<KsProcgenElectricalCable> planned, CancellationToken cancellationToken)
    {
        foreach (var voltage in Enum.GetValues<KsProcgenElectricalVoltage>())
        {
            var existing = Candidates.Where(candidate => candidate.Voltage == voltage).Select(candidate => candidate.Cell).ToHashSet();
            var additions = planned.Where(cable => cable.Voltage == voltage && !existing.Contains(cable.Cell))
                .Select(cable => cable.Cell).ToArray();
            if (existing.Count == 0 || additions.Length == 0)
                continue;
            var oldNetworks = KsProcgenGeometry.ConnectedComponents(existing, cancellationToken);
            if (oldNetworks.Count < 2)
                continue;
            var owners = oldNetworks.SelectMany((cells, network) => cells.Select(cell => (cell, network)))
                .ToDictionary(entry => entry.cell, entry => entry.network);
            existing.UnionWith(additions);
            foreach (var component in KsProcgenGeometry.ConnectedComponents(existing, cancellationToken))
                if (component.Where(owners.ContainsKey).Select(cell => owners[cell]).Distinct().Skip(1).Any())
                    return false;
        }
        return true;
    }

    private static bool SameCounts<T>(IReadOnlyDictionary<T, int> first, IReadOnlyDictionary<T, int> second) where T : notnull =>
        first.Count == second.Count && first.All(entry => second.TryGetValue(entry.Key, out var count) && count == entry.Value);
}

public sealed partial class KsProcgenHostSnapshotSystem
{
    private bool TryReadHostElectrical(EntityUid uid, Vector2i cell, Angle rotation, bool anchored,
        List<KsProcgenHostCableFact> cables, List<KsProcgenHostConverterFact> converters,
        List<KsProcgenHostReceiverFact> receivers, List<KsProcgenHostTerminalFact> terminals, out bool underfloorCable)
    {
        underfloorCable = false;
        TryComp(uid, out NodeContainerComponent? nodes);
        if (nodes?.Nodes.Count > 64)
            return false;
        if (nodes != null)
            foreach (var node in nodes.Nodes.Values)
                if (node is CableTerminalNode)
                    terminals.Add(new(cell, rotation, node.NodeGroupID, anchored));
        if (TryComp(uid, out CableComponent? cable))
        {
            var voltage = cable.CableType switch
            {
                CableType.HighVoltage => KsProcgenElectricalVoltage.High,
                CableType.MediumVoltage => KsProcgenElectricalVoltage.Medium,
                CableType.Apc => KsProcgenElectricalVoltage.Low,
                _ => (KsProcgenElectricalVoltage?) null,
            };
            if (voltage is { } tier)
            {
                var group = tier == KsProcgenElectricalVoltage.High ? NodeGroupID.HVPower :
                    tier == KsProcgenElectricalVoltage.Medium ? NodeGroupID.MVPower : NodeGroupID.Apc;
                var valid = anchored && nodes?.Nodes.Values.Count(node =>
                    node.GetType() == typeof(CableNode) && node.NodeGroupID == group) == 1;
                cables.Add(new(cell, tier, valid, MetaData(uid).EntityPrototype?.ID ?? ""));
                underfloorCable = valid && HasComp<SubFloorHideComponent>(uid);
            }
        }
        if (TryComp(uid, out ExtensionCableReceiverComponent? receiver))
            receivers.Add(new(cell, receiver.ReceptionRange, anchored, receiver.Connectable));
        if (nodes == null || !HasComp<BatteryComponent>(uid) || !HasComp<PowerNetworkBatteryComponent>(uid) ||
            !HasComp<BatteryChargerComponent>(uid))
            return true;
        var substation = HasComp<BatteryDischargerComponent>(uid) && Has(NodeGroupID.HVPower) && Has(NodeGroupID.MVPower);
        var apc = HasComp<ApcComponent>(uid) && HasComp<ApcPowerProviderComponent>(uid) &&
            Has(NodeGroupID.MVPower) && Has(NodeGroupID.Apc);
        if (substation || apc)
        {
            var input = substation ? NodeGroupID.HVPower : NodeGroupID.MVPower;
            var output = substation ? NodeGroupID.MVPower : NodeGroupID.Apc;
            converters.Add(new(cell, substation, anchored, HasComp<WallMountComponent>(uid), Has(input, enabled: true), Has(output, enabled: true)));
        }
        return true;

        bool Has(NodeGroupID group, bool enabled = false) => nodes.Nodes.Values.Any(node =>
            node is CableDeviceNode device && node.NodeGroupID == group && (!enabled || device.Enabled));
    }
}
