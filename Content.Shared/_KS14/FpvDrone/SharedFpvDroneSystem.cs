using Content.Shared._KS14.PopupLocalization;
using Content.Shared._KS14.RemoteDrone;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.DeviceLinking;
using Content.Shared.DeviceLinking.Events;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.IdentityManagement;
using Content.Shared.Item;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Content.Shared.Power;
using Content.Shared.Power.Components;
using Content.Shared.PowerCell;
using Content.Shared.PowerCell.Components;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Network;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.Shared._KS14.FpvDrone;

public abstract partial class SharedFpvDroneSystem : EntitySystem
{
    [Dependency] private SharedDeviceLinkSystem _deviceLinkSystem = default!;
    [Dependency] private SharedMoverController _moverController = default!;
    [Dependency] private SharedPhysicsSystem _physicsSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedHandsSystem _handsSystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private SharedAppearanceSystem _appearanceSystem = default!;
    [Dependency] private PowerCellSystem _powerCellSystem = default!;
    [Dependency] private RemoteDroneSystem _droneControllerSystem = default!;
    [Dependency] private ItemSlotsSystem _itemSlotsSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private INetManager _netManager = default!;

    /// <summary>
    ///     Minimum charge for an FPV to work.
    /// </summary>
    public const float ChargeThreshold = 0.5f;

    [SubscribeLocalEvent]
    private void OnFpvMapInit(Entity<FpvDroneComponent> entity, ref MapInitEvent args)
    {
        _deviceLinkSystem.EnsureSinkPorts(entity.Owner, entity.Comp.DropStoragePort);
    }

    [SubscribeLocalEvent]
    private void OnFpvSignalReceived(Entity<FpvDroneComponent> entity, ref SignalReceivedEvent args)
    {
        if (args.Port != entity.Comp.DropStoragePort.ToString())
            return;

        if (!_containerSystem.TryGetContainer(entity.Owner, entity.Comp.EmptiedContainerId, out var container))
            return;

        var removedEntities = _containerSystem.EmptyContainer(container, force: true);
        if (removedEntities.Count != 0)
            _popupSystem.PopupEntity(KsPopupMessage.Create("fpv-drone-payload-dropped", ("name", Identity.Entity(entity.Owner, EntityManager))), entity.Owner, PopupType.MediumCaution);
    }

    [SubscribeLocalEvent]
    private void OnFpvLinked(Entity<FpvDroneComponent> entity, ref RemoteDroneLinkedEvent args)
    {
        // Maps saved before the component was left out of saves still have it.
        var fpvControllerComponent = EnsureComp<FpvDroneControllerComponent>(args.ControllerEntity);
        fpvControllerComponent.HasSufficientCharge = _powerCellSystem.HasCharge(entity.Owner, ChargeThreshold);
        Dirty(args.ControllerEntity.Owner, fpvControllerComponent);
    }

    [SubscribeLocalEvent]
    private void OnFpvUnlinked(Entity<FpvDroneComponent> entity, ref RemoteDroneUnlinkedEvent args)
    {
        RemComp<FpvDroneControllerComponent>(args.ControllerEntity);
    }

    [SubscribeLocalEvent]
    private void OnFpvCellChanged(Entity<FpvDroneComponent> entity, ref PowerCellChangedEvent args)
    {
        if (args.Ejected)
            TryUpdateFpvChargeState(entity, false);
        else
            TryUpdateFpvChargeState(entity, _powerCellSystem.HasCharge(entity.Owner, ChargeThreshold));
    }

    [SubscribeLocalEvent]
    private void OnFpvBatteryStateChanged(Entity<FpvDroneComponent> entity, ref BatteryStateChangedEvent args)
    {
        TryUpdateFpvChargeState(entity, args.NewState != BatteryState.Empty);
    }

    private void TryUpdateFpvChargeState(EntityUid droneUid, bool hasSufficientCharge)
    {
        if (!_droneControllerSystem.ResolveDroneAndController(droneUid, out _, out var controllerEntity))
            return;

        if (!TryComp<FpvDroneControllerComponent>(controllerEntity, out var fpvControllerComponent))
            return;

        fpvControllerComponent.HasSufficientCharge = hasSufficientCharge;
        Dirty(controllerEntity.Value.Owner, fpvControllerComponent);
    }

    [SubscribeLocalEvent]
    private void OnFpvPowerCellEmpty(Entity<FpvDroneComponent> entity, ref PowerCellSlotEmptyEvent args)
    {
        if (!_droneControllerSystem.ResolveDroneAndController(entity.Owner, out _, out var controllerEntity) ||
            !controllerEntity.Value.Comp.Controlling)
            return;

        _droneControllerSystem.TryStopControlling(controllerEntity.Value);
    }

    [SubscribeLocalEvent]
    private void OnFpvAttemptPickup(Entity<FpvDroneComponent> entity, ref GettingPickedUpAttemptEvent args)
    {
        if (!_droneControllerSystem.ResolveDroneAndController(entity.Owner, out _, out var controllerEntity) ||
            !controllerEntity.Value.Comp.Controlling)
            return;

        // Only cancel if the drone is currently being controlled.
        args.Cancel();
    }

    [SubscribeLocalEvent]
    private void OnFpvAttemptControl(Entity<FpvDroneComponent> entity, ref RemoteDroneAttemptControlEvent args)
    {
        if (!TryComp<FpvDroneControllerComponent>(args.ControllerEntity, out var fpvControllerComponent))
        {
            args.Cancelled = true;
            return;
        }

        args.Cancelled |= !fpvControllerComponent.HasSufficientCharge;
    }

    [SubscribeLocalEvent]
    private void OnFpvControlStarted(Entity<FpvDroneComponent> entity, ref RemoteDroneControlStartedEvent args)
    {
        if (!TryComp<PhysicsComponent>(entity, out var physicsComponent))
        {
            Log.Error($"Tried to handle RemoteDroneControlStartedEvent for FpvDroneComponent on an entity {ToPrettyString(entity.Owner)} without PhysicsComponent.");
            return;
        }

        DropFromHands(entity.Owner);

        _moverController.SetRelay(args.ControllerEntity.Comp.UserUid!.Value, entity.Owner);
        SetFlying((entity.Owner, entity.Comp, physicsComponent), true);
        DisconnectFeed(args.ControllerEntity.Owner);
        UpdateFpvSurveillance(entity);
    }

    // Does nothing on client
    protected virtual void UpdateFpvSurveillance(Entity<FpvDroneComponent> entity) { }

    /// <summary>
    ///     Takes whatever picture <paramref name="controllerUid"/>, the drone's controller, shows off it. Does nothing on
    ///         the client.
    /// </summary>
    protected virtual void DisconnectFeed(EntityUid controllerUid) { }

    [SubscribeLocalEvent]
    private void OnFpvControlEnded(Entity<FpvDroneComponent> entity, ref RemoteDroneControlEndedEvent args)
    {
        if (!TryComp<PhysicsComponent>(entity, out var physicsComponent))
        {
            Log.Error($"Tried to handle RemoteDroneControlEndedEvent for FpvDroneComponent on an entity {ToPrettyString(entity.Owner)} without PhysicsComponent.");
            return;
        }

        // Clean up relay components
        if (args.ControllerEntity.Comp.UserUid is { } userUid &&
            !Deleted(userUid))
            RemCompDeferred<RelayInputMoverComponent>(userUid);

        RemCompDeferred<MovementRelayTargetComponent>(entity.Owner);

        SetFlying((entity.Owner, entity.Comp, physicsComponent), false);
        DisconnectFeed(args.ControllerEntity.Owner);
    }

    /// <summary>
    ///     Everything about the drone itself that flying switches on, and landing off again.
    /// </summary>
    private void SetFlying(Entity<FpvDroneComponent, PhysicsComponent> drone, bool flying)
    {
        _physicsSystem.SetBodyStatus(drone.Owner, drone.Comp2, flying ? BodyStatus.InAir : BodyStatus.OnGround);
        SetFlightSound((drone.Owner, drone.Comp1), flying);

        if (TryComp<FlyBySoundComponent>(drone.Owner, out var flyBySoundComponent))
        {
            flyBySoundComponent.Prob = flying ? drone.Comp1.FlybySoundProbability : 0f;
            Dirty(drone.Owner, flyBySoundComponent);
        }

        _powerCellSystem.SetDrawEnabled(drone.Owner, flying);
        if (TryComp<PowerCellSlotComponent>(drone.Owner, out var powerCellSlotComponent))
            _itemSlotsSystem.SetLock(drone.Owner, powerCellSlotComponent.CellSlotId, flying);

        _appearanceSystem.SetData(drone.Owner, FpvDroneVisuals.Active, flying);
    }

    private void SetFlightSound(Entity<FpvDroneComponent> drone, bool playing)
    {
        if (!playing)
        {
            QueueDel(drone.Comp.AudioUid);
            drone.Comp.AudioUid = null;
        }
        else if (_netManager.IsServer)
        {
            drone.Comp.AudioUid ??= _audioSystem.PlayPvs(drone.Comp.AudioSpecifier, drone.Owner)?.Entity;
        }
    }

    /// <summary>
    ///     Drops the drone out of whichever hand holds it, if any does.
    /// </summary>
    private void DropFromHands(EntityUid droneUid)
    {
        if (!_containerSystem.TryGetContainingContainer(droneUid, out var container) ||
            !TryComp<HandsComponent>(container.Owner, out var handsComponent))
        {
            return;
        }

        foreach (var handId in _handsSystem.EnumerateHands((container.Owner, handsComponent)))
        {
            if (_handsSystem.GetHeldItem((container.Owner, handsComponent), handId) == droneUid)
                _handsSystem.TryDrop(container.Owner, handId, checkActionBlocker: false);
        }
    }
}
