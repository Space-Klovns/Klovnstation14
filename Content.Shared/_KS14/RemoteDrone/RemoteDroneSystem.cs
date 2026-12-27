using Content.Shared._KS14.Examine;
using Content.Shared._KS14.PopupLocalization;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Content.Shared.DeviceLinking;
using Content.Shared.DeviceLinking.Events;
using Content.Shared.Examine;
using Content.Shared.Popups;
using Content.Shared.SurveillanceCamera;
using Content.Shared.UserInterface;
using Robust.Shared.Timing;
using Robust.Shared.Utility;
using DependencyAttribute = Robust.Shared.IoC.DependencyAttribute;

namespace Content.Shared._KS14.RemoteDrone;

public sealed partial class RemoteDroneSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private SharedDeviceLinkSystem _sharedDeviceLinkSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;

    [Dependency] private EntityQuery<RemoteDroneComponent> _droneQuery = default!;

    public override void Initialize()
    {
        base.Initialize();

        Subs.BuiEvents<RemoteDroneControllerComponent>(SurveillanceCameraMonitorUiKey.Key, subs =>
        {
            subs.Event<BoundUIClosedEvent>(OnInterfaceClosed);
        });
    }

    #region Events

    [SubscribeLocalEvent]
    private void OnInterfaceOpenedAttempt(Entity<RemoteDroneControllerComponent> entity, ref ActivatableUIOpenAttemptEvent args)
    {
        if (entity.Comp.Controlling)
        {
            args.Cancel();
            if (!args.Silent)
                _popupSystem.PopupEntity(KsPopupMessage.Create("remote-drone-controller-already-in-use"), entity.Owner, args.User);

            return;
        }

        if (entity.Comp.LinkedDroneUid is not { } droneUid)
        {
            args.Cancel();
            if (!args.Silent)
                _popupSystem.PopupEntity(KsPopupMessage.Create("remote-drone-controller-no-linked-drone"), entity.Owner, args.User);

            return;
        }

        if (AttemptControlDroneWasCancelled(entity, droneUid, args.User))
        {
            args.Cancel();
            if (!args.Silent)
                _popupSystem.PopupEntity(KsPopupMessage.Create("remote-drone-controller-bad-connection"), entity.Owner, args.User, PopupType.SmallCaution);

            return;
        }
    }

    [SubscribeLocalEvent]
    private void OnInterfaceOpened(Entity<RemoteDroneControllerComponent> entity, ref AfterActivatableUIOpenEvent args)
    {
        if (!_gameTiming.IsFirstTimePredicted)
            return;

        TryStartControlling(entity, args.User);
    }

    private void OnInterfaceClosed(Entity<RemoteDroneControllerComponent> entity, ref BoundUIClosedEvent args)
    {
        if (!_gameTiming.IsFirstTimePredicted)
            return;

        if (args.Actor != entity.Comp.UserUid)
            return;

        if (!TryComp<ActivatableUIComponent>(entity, out var activatableUiComponent) ||
            !args.UiKey.Equals(activatableUiComponent.Key))
            return;

        TryStopControlling(entity);
    }

    // Drones can only link to drone controllers
    [SubscribeLocalEvent]
    private void OnDroneLinkAttempt(Entity<RemoteDroneComponent> entity, ref LinkAttemptEvent args)
    {
        if (args.SinkPort != entity.Comp.SinkPort.ToString())
            return;

        if (HasComp<RemoteDroneControllerComponent>(args.Source))
            return;

        args.Cancel();
    }

    // A controller's port goes to a drone's control port and nowhere else. Only refuses: the sink may still refuse too, so
    //      both ends are written once the link is there.
    [SubscribeLocalEvent]
    private void OnControllerLinkAttempt(Entity<RemoteDroneControllerComponent> entity, ref LinkAttemptEvent args)
    {
        if (args.SourcePort != entity.Comp.SourcePort.ToString())
            return;

        if (!_droneQuery.TryGetComponent(args.Sink, out var droneComponent) ||
            args.SinkPort != droneComponent.SinkPort.ToString())
            args.Cancel();
    }

    /// <summary>
    ///     A controller has one drone and a drone one controller, the last linked: whatever either was linked to before is
    ///         unlinked first, its device link with it.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnControllerLinked(Entity<RemoteDroneControllerComponent> entity, ref NewLinkEvent args)
    {
        if (args.SourcePort != entity.Comp.SourcePort.ToString() ||
            !_droneQuery.TryGetComponent(args.Sink, out var droneComponent))
            return;

        if (entity.Comp.LinkedDroneUid is { } oldDroneUid && oldDroneUid != args.Sink)
            _sharedDeviceLinkSystem.RemoveSinkFromSource(entity.Owner, oldDroneUid);

        if (droneComponent.LinkedControllerUid is { } oldControllerUid && oldControllerUid != entity.Owner)
            _sharedDeviceLinkSystem.RemoveSinkFromSource(oldControllerUid, args.Sink);

        Link(entity, (args.Sink, droneComponent));
    }

    /// <summary>
    ///     Writes both ends of a link that the device link between the two stands for.
    /// </summary>
    private void Link(Entity<RemoteDroneControllerComponent> controllerEntity, Entity<RemoteDroneComponent> droneEntity)
    {
        controllerEntity.Comp.LinkedDroneUid = droneEntity.Owner;
        Dirty(controllerEntity);
        droneEntity.Comp.LinkedControllerUid = controllerEntity.Owner;
        Dirty(droneEntity);

        var linkEvent = new RemoteDroneLinkedEvent(controllerEntity, droneEntity);
        RaiseLocalEvent(controllerEntity, ref linkEvent);
        RaiseLocalEvent(droneEntity, ref linkEvent);
    }

    /// <summary>
    ///     Links a pair whose device link is there already, as on a loaded map: a save keeps only the device link. Called
    ///         as each of the two starts, and links them once both have.
    /// </summary>
    private void RestoreLink(Entity<RemoteDroneControllerComponent> controllerEntity, EntityUid droneUid)
    {
        if (controllerEntity.Comp.LinkedDroneUid != null ||
            controllerEntity.Comp.LifeStage < ComponentLifeStage.Starting ||
            !_droneQuery.TryGetComponent(droneUid, out var droneComponent) ||
            droneComponent.LinkedControllerUid != null ||
            droneComponent.LifeStage < ComponentLifeStage.Starting ||
            !_sharedDeviceLinkSystem.GetLinks(controllerEntity.Owner, droneUid).Contains((controllerEntity.Comp.SourcePort, droneComponent.SinkPort)))
            return;

        Link(controllerEntity, (droneUid, droneComponent));
    }

    [SubscribeLocalEvent]
    private void OnControllerUnlinked(Entity<RemoteDroneControllerComponent> entity, ref PortDisconnectedEvent args)
    {
        if (args.Port != entity.Comp.SourcePort.ToString())
            return;

        Unlink(entity, args.Sink);
    }

    /// <summary>
    ///     Clears each end that names the other, and ends the flight if there was one. Does nothing if neither does: a
    ///         deleted drone or controller is unlinked by its own shutdown, then again by its device link's.
    /// </summary>
    private void Unlink(Entity<RemoteDroneControllerComponent> controllerEntity, EntityUid droneUid)
    {
        if (_droneQuery.TryGetComponent(droneUid, out var droneComponent) &&
            droneComponent.LinkedControllerUid == controllerEntity.Owner)
        {
            droneComponent.LinkedControllerUid = null;
            Dirty(droneUid, droneComponent);
        }

        if (controllerEntity.Comp.LinkedDroneUid != droneUid)
            return;

        var unlinkEvent = new RemoteDroneUnlinkedEvent(controllerEntity, droneUid);
        RaiseLocalEvent(controllerEntity, ref unlinkEvent);
        RaiseLocalEvent(droneUid, ref unlinkEvent);

        // Needs the drone still named.
        TryStopControlling(controllerEntity);
        controllerEntity.Comp.LinkedDroneUid = null;
        Dirty(controllerEntity);
    }

    [SubscribeLocalEvent]
    private void OnControllerStartup(Entity<RemoteDroneControllerComponent> entity, ref ComponentStartup args)
    {
        _sharedDeviceLinkSystem.EnsureSourcePorts(entity, entity.Comp.SourcePort);

        if (!TryComp<DeviceLinkSourceComponent>(entity, out var sourceComponent))
            return;

        foreach (var sinkUid in sourceComponent.LinkedPorts.Keys)
        {
            RestoreLink(entity, sinkUid);
        }
    }

    [SubscribeLocalEvent]
    private void OnDroneStartup(Entity<RemoteDroneComponent> entity, ref ComponentStartup args)
    {
        _sharedDeviceLinkSystem.EnsureSinkPorts(entity, entity.Comp.SinkPort);

        if (!TryComp<DeviceLinkSinkComponent>(entity, out var sinkComponent))
            return;

        foreach (var sourceUid in sinkComponent.LinkedSources)
        {
            if (TryComp<RemoteDroneControllerComponent>(sourceUid, out var controllerComponent))
                RestoreLink((sourceUid, controllerComponent), entity);
        }
    }

    [SubscribeLocalEvent]
    private void OnDroneExamined(Entity<RemoteDroneComponent> entity, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        using (args.PushKsGroup(nameof(RemoteDroneComponent), KsExaminePriority.State))
        {
            args.PushMarkup(Loc.GetString("remote-drone-examine-linked",
                ("linked", entity.Comp.LinkedControllerUid is not null)));
        }
    }

    [SubscribeLocalEvent]
    private void OnControllerExamined(Entity<RemoteDroneControllerComponent> entity, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        using (args.PushKsGroup(nameof(RemoteDroneControllerComponent), KsExaminePriority.State))
        {
            args.PushMarkup(Loc.GetString("remote-drone-controller-examine-linked",
                ("linked", entity.Comp.LinkedDroneUid is not null)));
        }
    }

    [SubscribeLocalEvent]
    private void OnControllerShutdown(Entity<RemoteDroneControllerComponent> entity, ref ComponentShutdown args)
    {
        if (entity.Comp.LinkedDroneUid is not { } linkedDroneUid)
            return;

        Unlink(entity, linkedDroneUid);
    }

    [SubscribeLocalEvent]
    private void OnDroneShutdown(Entity<RemoteDroneComponent> entity, ref ComponentShutdown args)
    {
        if (entity.Comp.LinkedControllerUid is not { } linkedControllerUid)
            return;

        // Gone or, on a client, never sent to it: nothing to clear there.
        if (TryComp<RemoteDroneControllerComponent>(linkedControllerUid, out var controllerComponent))
            Unlink((linkedControllerUid, controllerComponent), entity);
    }

    #endregion

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool ResolveDroneLink(in Entity<RemoteDroneControllerComponent> controllerEntity, [NotNullWhen(true)] out EntityUid? linkedDroneUid)
    {
        if (controllerEntity.Comp.LinkedDroneUid is not { } lDU)
        {
            DebugTools.Assert($"Tried to resolve a drone link for controller `{ToPrettyString(controllerEntity.Owner)}` that has no linked drone.");

            linkedDroneUid = null;
            return false;
        }

        linkedDroneUid = lDU;
        return true;
    }

    /// <returns>Whether RemoteDroneAttemptControlEvent was cancelled.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool AttemptControlDroneWasCancelled(Entity<RemoteDroneControllerComponent> controllerEntity, EntityUid droneUid, EntityUid userUid)
    {
        var attemptEvent = new RemoteDroneAttemptControlEvent(controllerEntity, droneUid, userUid);
        RaiseLocalEvent(controllerEntity, ref attemptEvent);
        RaiseLocalEvent(droneUid, ref attemptEvent);

        return attemptEvent.Cancelled;
    }

    /// <summary>
    ///     Assumes the controller is currently linked to a drone. Calls necessary
    ///         before-control-changed methods before raising events. Will dirty the controller entity.
    /// </summary>
    /// <returns>Whether there was success.</returns>
    public bool TryStartControlling(Entity<RemoteDroneControllerComponent> controllerEntity, EntityUid userUid)
    {
        if (controllerEntity.Comp.Controlling)
            return false;

        if (!ResolveDroneLink(controllerEntity, out var droneUid))
            return false;

        if (AttemptControlDroneWasCancelled(controllerEntity, droneUid.Value, userUid))
        {
            _popupSystem.PopupEntity(KsPopupMessage.Create("remote-drone-controller-bad-connection"), controllerEntity.Owner, userUid, PopupType.SmallCaution);
            return false;
        }

        controllerEntity.Comp.Controlling = true;
        controllerEntity.Comp.UserUid = userUid;

        var controlEvent = new RemoteDroneControlStartedEvent(controllerEntity, droneUid.Value);
        RaiseLocalEvent(controllerEntity, ref controlEvent);
        RaiseLocalEvent(droneUid.Value, ref controlEvent);

        Dirty(controllerEntity);
        return true;
    }

    /// <inheritdoc cref="TryStartControlling(Entity{RemoteDroneControllerComponent}, EntityUid)"/>
    public bool TryStopControlling(Entity<RemoteDroneControllerComponent> controllerEntity)
    {
        if (!controllerEntity.Comp.Controlling)
            return false;

        if (!ResolveDroneLink(controllerEntity, out var droneUid))
            return false;

        var controlEvent = new RemoteDroneControlEndedEvent(controllerEntity, droneUid.Value);
        RaiseLocalEvent(controllerEntity, ref controlEvent);
        RaiseLocalEvent(droneUid.Value, ref controlEvent);

        controllerEntity.Comp.Controlling = false;
        controllerEntity.Comp.UserUid = null;

        Dirty(controllerEntity);
        return true;
    }

    /// <summary>
    ///    Resolves the drone controller entity for a given drone UID.
    /// </summary>
    /// <returns>Whether both drone component and controller entity were successfully resolved.</returns>
    public bool ResolveDroneAndController(EntityUid droneUid, [MaybeNullWhen(false)] out RemoteDroneComponent droneComponent, [NotNullWhen(true)] out Entity<RemoteDroneControllerComponent>? controllerEntity)
    {
        if (!_droneQuery.TryGetComponent(droneUid, out droneComponent) ||
            droneComponent.LinkedControllerUid is not { } lCU ||
            !TryComp<RemoteDroneControllerComponent>(lCU, out var droneControllerComponent))
        {
            controllerEntity = null;
            return false;
        }

        controllerEntity = (lCU, droneControllerComponent);
        return true;
    }
}
