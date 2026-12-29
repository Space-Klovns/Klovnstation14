using Content.Shared._KS14.ZLevel;
using Content.Shared._KS14.ZLevel.Elevators;
using Robust.Server.GameObjects;

namespace Content.Server._KS14.ZLevel.Elevators;

/// <summary>
///     The consoles that show where an elevator is and send it to a chosen floor.
/// </summary>
public sealed partial class ZLevelElevatorControllerSystem : EntitySystem
{
    [Dependency] private KsZLevelSystem _zLevelSystem = default!;
    [Dependency] private UserInterfaceSystem _userInterfaceSystem = default!;
    [Dependency] private ZLevelElevatorSystem _elevatorSystem = default!;

    private readonly List<Entity<KsZLevelComponent>> _stackEntities = [];
    private readonly List<ZLevelElevatorFloor> _floors = [];

    [SubscribeLocalEvent]
    private void OnControllerUiOpened(Entity<ZLevelElevatorControllerComponent> entity, ref BoundUIOpenedEvent args)
    {
        UpdateControllerUi(entity);
    }

    [SubscribeLocalEvent]
    private void OnControllerSelectFloor(Entity<ZLevelElevatorControllerComponent> entity, ref ZLevelElevatorSelectFloorMessage args)
    {
        if (!_elevatorSystem.TryResolveElevator(entity.Owner, entity.Comp.ShaftId, out var elevatorEntity))
            return;

        var zLevelUid = GetEntity(args.ZLevel);

        // Everything here comes off the wire, so the z-level has to be re-checked rather than trusted:
        //      TryCallToZLevel refuses anything outside the elevator's own stack, which is what stops a
        //      crafted message parking the lift against a z-level it can never reach.
        _elevatorSystem.TryCallToZLevel(elevatorEntity.Value, zLevelUid);

        UpdateControllerUi(entity);
    }

    /// <summary>
    ///     Brings every open console that means this elevator up to date with it.
    /// </summary>
    public void RefreshControllers(EntityUid elevatorUid)
    {
        var enumerator = EntityQueryEnumerator<ZLevelElevatorControllerComponent>();
        while (enumerator.MoveNext(out var uid, out var controllerComponent))
        {
            if (!_elevatorSystem.TryResolveElevator(uid, controllerComponent.ShaftId, out var resolvedEntity) ||
                resolvedEntity.Value.Owner != elevatorUid)
                continue;

            UpdateControllerUi((uid, controllerComponent));
        }
    }

    /// <summary>
    ///     Pushes the floor list and the elevator's current position to whoever has the console open.
    /// </summary>
    private void UpdateControllerUi(Entity<ZLevelElevatorControllerComponent> entity)
    {
        if (!_userInterfaceSystem.IsUiOpen(entity.Owner, ZLevelElevatorControllerUiKey.Key))
            return;

        _floors.Clear();

        if (!_elevatorSystem.TryResolveElevator(entity.Owner, entity.Comp.ShaftId, out var elevatorEntity) ||
            !_elevatorSystem.TryGetElevatorZLevel(elevatorEntity.Value.Owner, out var currentZLevelEntity) ||
            !_zLevelSystem.TryGetStack(currentZLevelEntity.Value.Owner, _stackEntities))
        {
            _userInterfaceSystem.SetUiState(
                entity.Owner,
                ZLevelElevatorControllerUiKey.Key,
                new ZLevelElevatorControllerState([], null, ZLevelElevatorDirection.Idle, moving: false)
            );
            return;
        }

        // The floor list is the stack, because a map is saved standalone and only joins a stack at runtime -
        //      there is nothing an elevator could have been told about its floors when it was drawn.
        for (var index = 0; index < _stackEntities.Count; index++)
        {
            var stackEntity = _stackEntities[index];

            _floors.Add(new ZLevelElevatorFloor(
                GetNetEntity(stackEntity.Owner),
                index + 1,
                _elevatorSystem.IsCalledTo(elevatorEntity.Value, stackEntity.Owner),
                _elevatorSystem.IsFootprintObstructed(elevatorEntity.Value.Owner, stackEntity)
            ));
        }

        // The floor a crossing reports is the one it set out from, not the gap it is riding - a gap is on no
        //      stack, so sending it here would match none of the floors above and the panel would show the
        //      lift as being nowhere at all for the length of every ride. TryGetZLevelBelow resolves a gap to
        //      the z-level it is anchored to, which is that floor; on a real z-level it is left alone.
        var reportedZLevelUid = currentZLevelEntity.Value.Owner;
        if (_zLevelSystem.IsGap(reportedZLevelUid) &&
            _zLevelSystem.TryGetZLevelBelow(reportedZLevelUid, out var anchorZLevelEntity))
            reportedZLevelUid = anchorZLevelEntity.Value.Owner;

        _userInterfaceSystem.SetUiState(
            entity.Owner,
            ZLevelElevatorControllerUiKey.Key,
            new ZLevelElevatorControllerState(
                [.. _floors],
                GetNetEntity(reportedZLevelUid),
                elevatorEntity.Value.Comp.Direction,
                _elevatorSystem.IsTravelling(elevatorEntity.Value.Owner)
            )
        );
    }
}
