using Content.Server._KS14.Fluidmos;
using Content.Server.Atmos.EntitySystems;
using Content.Server.NodeContainer.EntitySystems;
using Content.Server.NodeContainer.Nodes;
using Content.Server.Power.EntitySystems;
using Content.Shared._KS14.Atmos.ThresholdGate;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;

namespace Content.Server._KS14.Atmos.ThresholdGate;

/// <summary>
///     Runs <see cref="KsThresholdGateComponent"/>s: while its inlet passes its criteria, the gate equalizes one way
///         like a passive gate.
/// </summary>
public sealed partial class KsThresholdGateSystem : KsSharedThresholdGateSystem
{
    [Dependency] private AtmosphereSystem _atmosphereSystem = default!;
    [Dependency] private Content.Server._KS14.Atmos.KsTransferThermoSystem _transferThermoSystem = default!;
    [Dependency] private KsLiquidFlowSystem _liquidFlowSystem = default!;
    [Dependency] private NodeContainerSystem _nodeContainerSystem = default!;
    [Dependency] private PowerReceiverSystem _powerReceiverSystem = default!;

    [SubscribeLocalEvent]
    private void OnDeviceUpdate(Entity<KsThresholdGateComponent> entity, ref AtmosDeviceUpdateEvent args)
    {
        SetFlowing(entity, Flow(entity, args.dt));
        SendInletState(entity);
    }

    // By value, as this event is a class: Entity<T> handlers can't take it.
    [SubscribeLocalEvent]
    private void OnUiOpened(EntityUid uid, KsThresholdGateComponent component, BoundUIOpenedEvent args)
    {
        if (args.UiKey is KsThresholdGateUiKey)
            SendInletState((uid, component));
    }

    /// <summary>
    ///     Tells an open window what the inlet holds, which the gate's own state doesn't carry.
    /// </summary>
    private void SendInletState(Entity<KsThresholdGateComponent> entity)
    {
        if (!UserInterfaceSystem.IsUiOpen(entity.Owner, KsThresholdGateUiKey.Key) ||
            !_nodeContainerSystem.TryGetNode(entity.Owner, entity.Comp.InletName, out PipeNode? inlet))
            return;

        UserInterfaceSystem.SetUiState(entity.Owner, KsThresholdGateUiKey.Key, new KsThresholdGateBuiState(inlet.Air.Temperature, inlet.Air.Pressure));
    }

    private bool Flow(Entity<KsThresholdGateComponent> entity, float deltaTime)
    {
        if (!entity.Comp.Enabled ||
            !_powerReceiverSystem.IsPowered(entity.Owner) ||
            !_nodeContainerSystem.TryGetNodes(entity.Owner, entity.Comp.InletName, entity.Comp.OutletName, out PipeNode? inlet, out PipeNode? outlet))
            return false;

        if (!Passes(entity.Comp, inlet.Air.Temperature, inlet.Air.Pressure))
            return false;

        var inletPressure = inlet.Air.Pressure;
        var outletPressure = outlet.Air.Pressure;
        var gasMoved = false;

        if (inletPressure > outletPressure)
        {
            var transferFraction = _atmosphereSystem.FractionToEqualizePressure(inlet.Air, outlet.Air);
            var removed = inlet.Air.RemoveRatio(transferFraction, includeLiquid: false);
            gasMoved = removed.TransferMoles > 0f;
            _transferThermoSystem.Apply(removed, inletPressure, outletPressure, doesWork: false);
            _atmosphereSystem.Merge(outlet.Air, removed);
        }

        var liquidMoved = _liquidFlowSystem.Transfer(inlet.Air, outlet.Air, entity.Comp.LiquidConductance, deltaTime);
        return gasMoved || liquidMoved > 0f;
    }
}
