using System.Linq;
using System.Numerics;
using System.Threading;
using Content.Server.NodeContainer.Nodes;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Server.Power.NodeGroups;
using Content.Server.Power.Nodes;
using Content.Shared._KS14.Procedural;
using Content.Shared.Doors.Components;
using Content.Shared.NodeContainer;
using Content.Shared.NodeContainer.NodeGroups;
using Content.Shared.Power;
using Content.Shared.Power.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics;

namespace Content.Server._KS14.Procedural;

internal sealed record KsProcgenHostedElectricalObservation(int CableCells, int Converters, int Providers,
    int Networks, int Work, string? IssueCode)
{
    internal IReadOnlyList<KsProcgenElectricalConnectionState> Connections { get; init; } = [];
    internal KsProcgenPowerScenarioResult? Nominal { get; init; }
    internal KsProcgenPowerScenarioResult? DeclaredPeak { get; init; }
}

public sealed partial class KsProcgenOwnedElectricalSystem
{
    [Dependency] private KsProcgenPowerScenarioSystem _hostPowerScenarios = default!;
    [Dependency] private BatterySystem _hostBatteries = default!;

    private Node? FindAuditedPowerNode(EntityUid uid, KsProcgenElectricalVoltage voltage, bool cable)
    {
        if (!TryComp(uid, out NodeContainerComponent? container))
            return null;
        var group = voltage == KsProcgenElectricalVoltage.High ? NodeGroupID.HVPower :
            voltage == KsProcgenElectricalVoltage.Medium ? NodeGroupID.MVPower : NodeGroupID.Apc;
        var type = cable ? typeof(CableNode) : typeof(CableDeviceNode);
        var candidates = container.Nodes.Values.Where(node => node.NodeGroupID == group && node.GetType() == type).Take(2).ToArray();
        return candidates.Length == 1 && candidates[0].NodeGroup != null ? candidates[0] : null;
    }

    internal KsProcgenHostedElectricalObservation InspectHostedTopology(EntityUid grid, IReadOnlyList<EntityUid> members,
        KsProcgenOwnedScene scene, KsProcgenElectricalPlan plan, IReadOnlyList<EntityUid> generated,
        IReadOnlyList<IReadOnlyDictionary<string, EntityUid>> assemblies, Func<bool> ownsFrame,
        int maximumWork, CancellationToken cancellationToken, KsProcgenSourceWorkLedger? sourceWork)
    {
        var work = 0;
        var cablesObserved = 0;
        var convertersObserved = 0;
        var providersObserved = 0;
        var networks = 0;
        KsProcgenHostedElectricalObservation Result(string? issue) =>
            new(cablesObserved, convertersObserved, providersObserved, networks, work, issue);
        bool Spend(int amount = 1)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (amount < 0 || amount > maximumWork - work)
                return false;
            work += amount;
            return true;
        }

        if (!ownsFrame())
            return Result("HostedElectricalFrameDrift");
        var topology = _nodes.KsRebuildOwnedPowerNodes(grid, members, maximumWork, cancellationToken: cancellationToken);
        if (!Spend(topology.Work))
            return Result("HostedElectricalWorkBudget");
        if (topology.IssueCode != null || !ownsFrame())
            return Result(topology.IssueCode ?? "HostedElectricalFrameDrift");

        var bindings = new Dictionary<string, EntityUid>(StringComparer.Ordinal);
        for (var i = 0; i < scene.Entities.Count; i++)
        {
            if (!Spend())
                return Result("HostedElectricalWorkBudget");
            if (scene.Entities[i].ElectricalMemberId is { } id && !bindings.TryAdd(id, generated[i]))
                return Result("HostedElectricalDuplicateBinding");
        }
        for (var i = 0; i < scene.Assemblies.Count; i++)
        foreach (var member in scene.Assemblies[i].Bindings)
        {
            if (!Spend())
                return Result("HostedElectricalWorkBudget");
            if (!assemblies[i].TryGetValue(member.MemberId, out var uid) ||
                !bindings.TryAdd(scene.Assemblies[i].RegionId + "/" + member.MemberId, uid))
                return Result("HostedElectricalDuplicateBinding");
        }

        var cables = new Dictionary<(Vector2i Cell, KsProcgenElectricalVoltage Voltage), EntityUid>();
        foreach (var uid in members)
        {
            if (!Spend())
                return Result("HostedElectricalWorkBudget");
            if (!TryComp(uid, out CableComponent? cable))
                continue;
            var voltage = cable.CableType switch
            {
                CableType.HighVoltage => KsProcgenElectricalVoltage.High,
                CableType.MediumVoltage => KsProcgenElectricalVoltage.Medium,
                CableType.Apc => KsProcgenElectricalVoltage.Low,
                _ => (KsProcgenElectricalVoltage?) null,
            };
            var transform = Transform(uid);
            if (voltage is not { } tier || !transform.Anchored || transform.ParentUid != grid ||
                !cables.TryAdd((Cell(uid), tier), uid))
                return Result("HostedElectricalCableMembershipDrift");
        }
        if (!Spend(cables.Count * 6))
            return Result("HostedElectricalWorkBudget");
        foreach (var tier in Enum.GetValues<KsProcgenElectricalVoltage>())
        {
            var nativeGroups = new HashSet<object>();
            var cells = cables.Keys.Where(key => key.Voltage == tier).Select(key => key.Cell).ToHashSet();
            foreach (var component in KsProcgenGeometry.ConnectedComponents(cells, cancellationToken))
            {
                var root = FindAuditedPowerNode(cables[(component[0], tier)], tier, true)?.NodeGroup;
                if (root == null || !nativeGroups.Add(root) || component.Any(cell =>
                        !ReferenceEquals(root, FindAuditedPowerNode(cables[(cell, tier)], tier, true)?.NodeGroup)))
                    return Result("HostedElectricalCableComponentDrift");
            }
        }
        var roots = new HashSet<object>();
        foreach (var device in plan.Devices)
        {
            if (!Spend())
                return Result("HostedElectricalWorkBudget");
            if (!bindings.TryGetValue(device.Id, out var uid) || Cell(uid) != device.Cell)
                return Result("HostedElectricalDeviceBindingDrift");
            var other = device.Substation ? KsProcgenElectricalVoltage.High : KsProcgenElectricalVoltage.Low;
            foreach (var voltage in new[] { KsProcgenElectricalVoltage.Medium, other })
            {
                if (!cables.TryGetValue((device.Cell, voltage), out var cable) ||
                    FindAuditedPowerNode(cable, voltage, true) is not { } wire ||
                    FindAuditedPowerNode(uid, voltage, false) is not { } converter || !ReferenceEquals(wire.NodeGroup, converter.NodeGroup))
                    return Result("HostedElectricalConverterWireMissing");
                if (device.Substation || voltage == KsProcgenElectricalVoltage.Low)
                    roots.Add(converter.NodeGroup!);
            }
            if (plan.Profile.InitialChargeFraction is { } fraction)
            {
                if (!TryComp(uid, out BatteryComponent? battery) || !float.IsFinite(battery.MaxCharge) || battery.MaxCharge <= 0f)
                    return Result("HostedElectricalConverterChargeUnavailable");
                var charge = battery.MaxCharge * fraction;
                _hostBatteries.SetCharge((uid, battery), charge);
                if (_hostBatteries.GetCharge((uid, battery)) != charge || !ownsFrame())
                    return Result("HostedElectricalConverterChargeDrift");
            }
            convertersObserved++;
        }
        foreach (var cable in plan.Cables)
        {
            if (!Spend())
                return Result("HostedElectricalWorkBudget");
            if (!cables.TryGetValue((cable.Cell, cable.Voltage), out var uid) ||
                MetaData(uid).EntityPrototype?.ID != cable.PrototypeId ||
                FindAuditedPowerNode(uid, cable.Voltage, true) is not { } wire || !roots.Contains(wire.NodeGroup!))
                return Result("HostedElectricalCableNetworkDrift");
            cablesObserved++;
        }
        var connections = new List<KsProcgenElectricalConnectionState>();
        var nativeLoadIds = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var consumer in plan.Consumers)
        {
            if (!Spend())
                return Result("HostedElectricalWorkBudget");
            if (consumer.PreservedDoor && !Spend(members.Count))
                return Result("HostedElectricalWorkBudget");
            EntityUid uid;
            if (consumer.PreservedDoor)
            {
                var doors = members.Where(candidate => HasComp<DoorComponent>(candidate) &&
                    Transform(candidate).ParentUid == grid && Transform(candidate).Anchored &&
                    Vector2.DistanceSquared(Transform(candidate).LocalPosition, consumer.Position) <=
                        PhysicsConstants.LinearSlop * PhysicsConstants.LinearSlop &&
                    MetaData(candidate).EntityPrototype?.ID == consumer.PrototypeId).Take(2).ToArray();
                if (doors.Length != 1 || generated.Contains(doors[0]))
                    return Result("HostedElectricalPreservedDoorBindingDrift");
                uid = doors[0];
            }
            else if (!bindings.TryGetValue(consumer.ConsumerId, out uid))
                return Result("HostedElectricalProviderAssignmentDrift");
            if (!cables.TryGetValue((consumer.ProviderCell, KsProcgenElectricalVoltage.Low), out var expected) ||
                !TryComp(uid, out ExtensionCableReceiverComponent? receiver) || receiver.Provider is not { } provider ||
                !receiver.Connectable || !TryComp(provider.Owner, out ExtensionCableProviderComponent? extension) ||
                !ReferenceEquals(extension, provider.Comp) || !extension.Connectable ||
                !TryComp(provider.Owner, out ApcPowerProviderComponent? source) || !TryComp(uid, out ApcPowerReceiverComponent? power) ||
                !Transform(uid).Anchored || Transform(uid).ParentUid != grid ||
                !ReferenceEquals(power.Provider, source) || source.Net is not ApcNet net || !roots.Contains(net) ||
                !net.Providers.Contains(source) || !net.Apcs.Any() || !float.IsFinite(power.Load) || power.Load < 0f)
                return Result("HostedElectricalProviderAssignmentDrift");

            // Native startup may attach to a different cable on the same APC circuit. Keep the
            // actual provider for readback, and require both cells to belong to the planned circuit.
            if (!cables.TryGetValue((Cell(provider.Owner), KsProcgenElectricalVoltage.Low), out var installed) ||
                installed != provider.Owner ||
                !ReferenceEquals(FindAuditedPowerNode(installed, KsProcgenElectricalVoltage.Low, true)?.NodeGroup, net) ||
                !ReferenceEquals(FindAuditedPowerNode(expected, KsProcgenElectricalVoltage.Low, true)?.NodeGroup, net) ||
                !KsProcgenElectricalReach.WithinRange(Transform(installed).LocalPosition, Transform(uid).LocalPosition,
                    extension.TransferRange, receiver.ReceptionRange))
                return Result("HostedElectricalProviderCircuitDrift");
            if (!Spend(extension.LinkedReceivers.Count + source.LinkedReceivers.Count))
                return Result("HostedElectricalWorkBudget");
            if (extension.LinkedReceivers.Count(entry => entry.Owner == uid && ReferenceEquals(entry.Comp, receiver)) != 1 ||
                source.LinkedReceivers.Count(entry => ReferenceEquals(entry, power)) != 1)
                return Result("HostedElectricalProviderBacklinkDrift");
            if (consumer.PreservedDoor && power.Load != consumer.NominalWatts)
                return Result("HostedElectricalPreservedDoorLoadDrift");
            if (!nativeLoadIds.TryAdd(consumer.ConsumerId, power.NetworkLoad.Id.Combined))
                return Result("HostedElectricalLoadBindingDrift");
            connections.Add(new(consumer.ConsumerId, uid, installed, power.Load, consumer.NominalWatts, consumer.PeakWatts,
                extension.TransferRange, receiver.ReceptionRange));
            providersObserved++;
        }
        var reconnect = _powerNetworks.KsReadOwnedPowerInventory(grid, members, maximumWork - work,
            reconnect: true, cancellationToken: cancellationToken);
        if (!Spend(reconnect.Work))
            return Result("HostedElectricalWorkBudget");
        networks = reconnect.NetworkCount;
        if (reconnect.IssueCode != null || !ownsFrame())
            return Result(reconnect.IssueCode ?? "HostedElectricalFrameDrift");
        var scenarioIssue = KsProcgenPowerLoadScenarioBuilder.TryBuild(reconnect.Inventory, connections, nativeLoadIds,
            plan.Profile.DemandMargin, Spend, cancellationToken, out var loadScenarios);
        if (scenarioIssue != null)
            return Result(scenarioIssue);
        var receipt = new KsProcgenInitialElectricalReceipt(plan.PlanHash, connections, cablesObserved, convertersObserved,
            work, _timing.CurTick, _timing.CurTime, inventory: reconnect.Inventory, loadScenarios: loadScenarios);
        var (nominal, peak) = _hostPowerScenarios.EvaluateHostedScenarios(receipt, plan.Profile, sourceWork, cancellationToken);
        if (!ownsFrame())
            return Result("HostedElectricalFrameDrift");
        var powerIssue = nominal.Status == KsProcgenPowerScenarioStatus.BudgetExceeded ||
            peak?.Status == KsProcgenPowerScenarioStatus.BudgetExceeded ? "HostedPowerScenarioBudget" : null;
        return Result(powerIssue) with { Nominal = nominal, DeclaredPeak = peak, Connections = connections.AsReadOnly() };

        Vector2i Cell(EntityUid uid)
        {
            var position = Transform(uid).LocalPosition;
            return new((int) MathF.Floor(position.X), (int) MathF.Floor(position.Y));
        }
    }
}
