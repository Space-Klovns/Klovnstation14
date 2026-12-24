using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Shared._KS14.MassDriver.Components;
using Content.Shared._KS14.MassDriver.EntitySystems;
using Content.Shared._KS14.MassDriver;
using Content.Shared.DeviceLinking.Events;
using Robust.Shared.Utility;
using Robust.Shared.GameStates;

namespace Content.Server._KS14.MassDriver.EntitySystems;

public sealed partial class MassDriverSystem : SharedMassDriverSystem
{
    [Dependency] private SharedUserInterfaceSystem _ui = default!;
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
        Dirty(args.Sink, driver);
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
        {
            driver.Console = null;
            Dirty(args.Sink, driver);
        }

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

    /// <summary>
    /// Handles the component state being requested from the server.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnGetState(EntityUid uid, MassDriverComponent component, ref ComponentGetState args)
    {
        args.State = new MassDriverComponentState()
        {
            MaxThrowSpeed = component.MaxThrowSpeed,
            MaxThrowDistance = component.MaxThrowDistance,
            MinThrowSpeed = component.MinThrowSpeed,
            MinThrowDistance = component.MinThrowDistance,
            CurrentThrowSpeed = component.CurrentThrowSpeed,
            CurrentThrowDistance = component.CurrentThrowDistance,
            CurrentMassDriverMode = component.Mode,
            Console = GetNetEntity(component.Console),
            Hacked = component.Hacked
        };
    }

    /// <summary>
    /// Handle mode changing
    /// </summary>
    [SubscribeLocalEvent]
    private void OnModeChanged(EntityUid uid, MassDriverConsoleComponent component, MassDriverModeMessage args)
    {
        foreach (var massDriverNetEntity in component.MassDrivers)
        {
            var massDriverUid = massDriverNetEntity;

            if (!TryComp<MassDriverComponent>(massDriverUid, out var massDriverComponent))
                continue;

            massDriverComponent.Mode = args.Mode;
            Dirty(massDriverUid, massDriverComponent);

            if (massDriverComponent.Mode == MassDriverMode.Auto)
                TryStart(massDriverUid);
            else
                RemComp<ActiveMassDriverComponent>(massDriverUid);
        }
    }

    /// <summary>
    /// Handle launch button, so we can launch entity
    /// </summary>
    [SubscribeLocalEvent]
    private void OnLaunch(EntityUid uid, MassDriverConsoleComponent component, MassDriverLaunchMessage args)
    {
        foreach (var massDriverUid in component.MassDrivers)
            TryStart(massDriverUid);
    }

    /// <summary>
    /// Handle throw speed slider
    /// </summary>
    [SubscribeLocalEvent]
    private void OnThrowSpeedChanged(EntityUid uid, MassDriverConsoleComponent component, MassDriverThrowSpeedMessage args)
    {
        foreach (var massDriverUid in component.MassDrivers)
            if (TryComp<MassDriverComponent>(massDriverUid, out var massDriverComponent))
            {
                massDriverComponent.CurrentThrowSpeed = Math.Clamp(args.Speed, massDriverComponent.MinThrowSpeed, massDriverComponent.MaxThrowSpeed);
                Dirty(massDriverUid, massDriverComponent);
            }
    }

    /// <summary>
    /// Handle throw distance slider
    /// </summary>
    [SubscribeLocalEvent]
    private void OnThrowDistanceChanged(EntityUid uid, MassDriverConsoleComponent component, MassDriverThrowDistanceMessage args)
    {
        foreach (var massDriverUid in component.MassDrivers)
            if (TryComp<MassDriverComponent>(massDriverUid, out var massDriverComponent))
            {
                massDriverComponent.CurrentThrowDistance = Math.Clamp(args.Distance, massDriverComponent.MinThrowDistance, massDriverComponent.MaxThrowDistance);
                Dirty(massDriverUid, massDriverComponent);
            }
    }

    /// <summary>
    /// Handles the UI being opened to send the current state to the UI.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnUIOpen(EntityUid uid, MassDriverConsoleComponent component, BoundUIOpenedEvent args)
    {
        if (!_ui.HasUi(uid, MassDriverConsoleUiKey.Key))
            return;

        if (!TryComp<MassDriverComponent>(component.MassDrivers.FirstOrNull(), out var massDriver))
            return;

        var state = new MassDriverComponentState()
        {
            MaxThrowSpeed = massDriver.MaxThrowSpeed,
            MaxThrowDistance = massDriver.MaxThrowDistance,
            MinThrowSpeed = massDriver.MinThrowSpeed,
            MinThrowDistance = massDriver.MinThrowDistance,
            CurrentThrowSpeed = massDriver.CurrentThrowSpeed,
            CurrentThrowDistance = massDriver.CurrentThrowDistance,
            CurrentMassDriverMode = massDriver.Mode,
            Console = GetNetEntity(massDriver.Console),
            Hacked = massDriver.Hacked
        };

        _ui.ServerSendUiMessage(uid, MassDriverConsoleUiKey.Key, new MassDriverUpdateUIMessage(state)); // Update UI on Open
    }

    #endregion
}
