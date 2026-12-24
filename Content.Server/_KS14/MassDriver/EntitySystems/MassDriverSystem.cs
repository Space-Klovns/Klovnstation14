using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Shared._KS14.MassDriver.Components;
using Content.Shared._KS14.MassDriver.EntitySystems;
using Content.Shared._KS14.MassDriver;
using Content.Shared.DeviceLinking.Events;

namespace Content.Server._KS14.MassDriver.EntitySystems;

public sealed partial class MassDriverSystem : SharedMassDriverSystem
{
    [Dependency] private PowerReceiverSystem _powerReceiver = default!;

    #region DeviceLinking

    /// <summary>
    /// Handle new link to add mass driver in mass driver console component
    /// </summary>
    /// <param name="uid">Mass Driver Console</param>
    /// <param name="component">Mass Driver Console Component</param>
    /// <param name="args">Event arguments</param>
    [SubscribeLocalEvent]
    private void OnNewLink(EntityUid uid, MassDriverConsoleComponent component, NewLinkEvent args)
    {
        if (!TryComp<MassDriverComponent>(args.Sink, out var driver))
            return;

        component.MassDrivers.Add(args.Sink);

        driver.Console = uid;
        Dirty(uid, component);
    }

    /// <summary>
    /// Handle disconnecting to remove mass driver from mass driver console component
    /// </summary>
    /// <param name="uid">Mass Driver Console</param>
    /// <param name="component">Mass Driver Console Component</param>
    /// <param name="args">Event arguments</param>
    [SubscribeLocalEvent]
    private void OnPortDisconnected(EntityUid uid, MassDriverConsoleComponent component, PortDisconnectedEvent args)
    {
        if (args.Port != component.LinkingPort || !component.MassDrivers.Contains(args.Sink))
            return;

        if (TryComp<MassDriverComponent>(args.Sink, out var driver))
            driver.Console = null;

        component.MassDrivers.Remove(args.Sink);
        Dirty(uid, component);
    }

    /// <summary>
    /// Handle signal receive, for launch some objects.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnSignalReceived(Entity<MassDriverComponent> entity, ref SignalReceivedEvent args)
    {
        if (args.Port == entity.Comp.LaunchPort && entity.Comp.Mode == MassDriverMode.Manual)
            TryStart(entity.Owner);
    }

    #endregion

    #region Logic

    /// <summary>
    ///     Sets the driver running, unless it has no power.
    /// </summary>
    private void TryStart(EntityUid driverUid)
    {
        if (HasComp<MassDriverComponent>(driverUid) && _powerReceiver.IsPowered(driverUid))
            EnsureComp<ActiveMassDriverComponent>(driverUid);
    }

    /// <summary>
    ///     However the driver stops, by its mode, its power or having nothing left to throw, its launch ends with it.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnActiveShutdown(Entity<ActiveMassDriverComponent> entity, ref ComponentShutdown args)
    {
        if (!TerminatingOrDeleted(entity.Owner) && TryComp<MassDriverComponent>(entity.Owner, out var massDriverComponent))
            EndLaunch((entity.Owner, massDriverComponent));
    }

    /// <summary>
    /// Change power load of mass driver
    /// </summary>
    public override void ChangePowerLoad(EntityUid uid, MassDriverComponent component, float powerLoad)
    {
        if (TryComp<ApcPowerReceiverComponent>(uid, out var receiver))
            _powerReceiver.SetLoad(uid, powerLoad);
    }

    #endregion

    #region UI

    protected override void OnDriverModeChanged(Entity<MassDriverComponent> driver)
    {
        if (driver.Comp.Mode == MassDriverMode.Auto)
            TryStart(driver.Owner);
        else
            RemComp<ActiveMassDriverComponent>(driver.Owner);
    }

    /// <summary>
    /// Handle launch button, so we can launch entity
    /// </summary>
    [SubscribeLocalEvent]
    private void OnLaunch(Entity<MassDriverConsoleComponent> console, ref MassDriverLaunchMessage args)
    {
        foreach (var massDriverUid in console.Comp.MassDrivers)
            TryStart(massDriverUid);
    }

    #endregion
}
