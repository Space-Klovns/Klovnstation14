using Content.Server._KS14.ZLevel.Environment;
using Content.Server.Administration.Managers;
using Content.Server.Mapping;
using Content.Shared._KS14.ZLevel;
using Content.Shared._KS14.ZLevel.Mapping;
using Content.Shared.Administration;
using Robust.Server.Player;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.ZLevel.Mapping;

/// <summary>
///     Answers a mapper's requests to move between z-levels and to change how they are stacked. A request from anyone
///         without <see cref="AdminFlags.Mapping"/>, or that names something that is not a map, is dropped.
/// </summary>
public sealed partial class KsZLevelMappingSystem : EntitySystem
{
    [Dependency] private IAdminManager _adminManager = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private KsZLevelEnvironmentSystem _zLevelEnvironmentSystem = default!;
    [Dependency] private KsZLevelSystem _zLevelSystem = default!;
    [Dependency] private MappingSystem _mappingSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    [Dependency] private EntityQuery<KsZLevelComponent> _zLevelQuery = default!;

    [SubscribeNetworkEvent]
    private void OnJump(KsZLevelMappingJumpEvent ev, EntitySessionEventArgs args)
    {
        if (!TryGetRequestedMap(args, ev.Map, out var mapUid) ||
            args.SenderSession.AttachedEntity is not { } requesterUid)
            return;

        JumpTo(requesterUid, mapUid);
    }

    [SubscribeNetworkEvent]
    private void OnCreateLevel(KsZLevelMappingCreateLevelEvent ev, EntitySessionEventArgs args)
    {
        if (!TryGetRequestedMap(args, ev.Map, out var mapUid))
            return;

        var zLevelEntity = EnsureZLevel(mapUid);

        // Made as the map it is made from is: a map being mapped on is paused and not map-initialised, and one that
        //      was initialised, as a round's is, has the new level initialised with it.
        var mapId = Comp<MapComponent>(mapUid).MapId;
        var newMapUid = _zLevelEnvironmentSystem.CreateZLevel(zLevelEntity, ev.Above, _mapSystem.IsInitialized(mapUid));
        _mapSystem.SetPaused(newMapUid, _mapSystem.IsPaused(mapId));

        if (args.SenderSession.AttachedEntity is { } requesterUid)
            JumpTo(requesterUid, newMapUid);
    }

    [SubscribeNetworkEvent]
    private void OnMoveLevel(KsZLevelMappingMoveLevelEvent ev, EntitySessionEventArgs args)
    {
        if (TryGetRequestedZLevel(args, ev.Map, out var zLevelEntity) &&
            _zLevelSystem.TryMoveInStack(zLevelEntity.AsNullable(), ev.Up))
            _zLevelEnvironmentSystem.SettleStackBackdrop(zLevelEntity.Owner);
    }

    [SubscribeNetworkEvent]
    private void OnDetachLevel(KsZLevelMappingDetachLevelEvent ev, EntitySessionEventArgs args)
    {
        if (!TryGetRequestedZLevel(args, ev.Map, out var zLevelEntity))
            return;

        if (!TryGetNeighbour(zLevelEntity, out var neighbourUid))
            return;

        _mappingSystem.KsLevelLeavingStack(zLevelEntity.Owner, deleted: false);
        _zLevelSystem.DetachFromStack(zLevelEntity.AsNullable());

        // The level taken out may have been the bottom, and the only one with a backdrop.
        _zLevelEnvironmentSystem.SettleStackBackdrop(neighbourUid, backdropMapUid: zLevelEntity.Owner);
    }

    [SubscribeNetworkEvent]
    private void OnLinkLevel(KsZLevelMappingLinkLevelEvent ev, EntitySessionEventArgs args)
    {
        if (!TryGetRequestedMap(args, ev.Map, out var mapUid) ||
            !TryGetEntity(ev.Other, out var otherUid) ||
            otherUid == mapUid ||
            !HasComp<MapComponent>(otherUid) ||
            _zLevelQuery.TryComp(otherUid, out var otherComponent) && otherComponent.AssociatedStack.Count > 1)
            return;

        // Only a map in the state the stack is in: a round's running map linked into a paused, uninitialised mapping
        //      stack would be saved into the mapping file as it is, and unpaused alongside maps that never were.
        if (_mapSystem.IsInitialized(otherUid.Value) != _mapSystem.IsInitialized(mapUid) ||
            _mapSystem.IsPaused(otherUid.Value) != _mapSystem.IsPaused(mapUid))
            return;

        _mappingSystem.KsLevelJoiningStack(otherUid.Value, mapUid);

        var zLevelEntity = EnsureZLevel(mapUid);
        var otherEntity = EnsureZLevel(otherUid.Value);

        if (ev.Above)
            _zLevelSystem.AddZLevelAboveStack(zLevelEntity.AsNullable(), otherEntity.AsNullable());
        else
            _zLevelSystem.AddZLevelUnderStack(zLevelEntity.AsNullable(), otherEntity.AsNullable());

        _zLevelEnvironmentSystem.SettleStackBackdrop(mapUid);
    }

    [SubscribeNetworkEvent]
    private void OnDeleteLevel(KsZLevelMappingDeleteLevelEvent ev, EntitySessionEventArgs args)
    {
        // A level on its own is the map being mapped on, not one of a stack to take a level out of.
        if (!TryGetRequestedZLevel(args, ev.Map, out var zLevelEntity) ||
            zLevelEntity.Comp.AssociatedStack.Count <= 1)
            return;

        if (!TryGetNeighbour(zLevelEntity, out var neighbourUid))
            return;

        // The bottom's backdrop goes to the level that becomes the bottom. It is taken out of the stack only once it is
        //      deleted, at the end of the tick, so this can't wait for that.
        if (!_zLevelSystem.TryGetZLevelBelow(zLevelEntity.AsNullable(), out _))
            _zLevelEnvironmentSystem.CopyBackdrop(zLevelEntity.Owner, neighbourUid);

        // Whoever is attached to something on it, not only whoever asked: what is left on it goes with it.
        foreach (var session in _playerManager.Sessions)
        {
            if (session.AttachedEntity is { } attachedUid && Transform(attachedUid).MapUid == zLevelEntity.Owner)
                JumpTo(attachedUid, neighbourUid);
        }

        _mappingSystem.KsLevelLeavingStack(zLevelEntity.Owner, deleted: true);
        QueueDel(zLevelEntity.Owner);
    }

    [SubscribeNetworkEvent]
    private void OnSetDepth(KsZLevelMappingSetDepthEvent ev, EntitySessionEventArgs args)
    {
        // A client can send any float. The network flushes a NaN to 0 before it gets here, which SetDepth clamps; an
        //      infinity is not flushed, and is refused here.
        if (float.IsFinite(ev.Depth) && TryGetRequestedZLevel(args, ev.Map, out var zLevelEntity))
            _zLevelSystem.SetDepth(zLevelEntity.AsNullable(), ev.Depth);
    }

    /// <summary>
    ///     Moves <paramref name="entityUid"/> to where it already is in the world, but on <paramref name="mapUid"/>.
    /// </summary>
    private void JumpTo(EntityUid entityUid, EntityUid mapUid)
    {
        var position = _transformSystem.GetWorldPosition(entityUid);
        _transformSystem.SetMapCoordinates(entityUid, new MapCoordinates(position, Comp<MapComponent>(mapUid).MapId));
    }

    /// <summary>
    ///     The level directly below <paramref name="zLevelEntity"/>, or if it is the bottom, the one directly above.
    /// </summary>
    private bool TryGetNeighbour(Entity<KsZLevelComponent> zLevelEntity, out EntityUid neighbourUid)
    {
        if (_zLevelSystem.TryGetZLevelBelow(zLevelEntity.AsNullable(), out var belowEntity))
        {
            neighbourUid = belowEntity.Value.Owner;
            return true;
        }

        if (_zLevelSystem.TryGetZLevelAbove(zLevelEntity.AsNullable(), out var aboveEntity))
        {
            neighbourUid = aboveEntity.Value.Owner;
            return true;
        }

        neighbourUid = default;
        return false;
    }

    private Entity<KsZLevelComponent> EnsureZLevel(EntityUid mapUid)
    {
        return (mapUid, EnsureComp<KsZLevelComponent>(mapUid));
    }

    /// <summary>
    ///     Whether the request is from a mapper, and names a map.
    /// </summary>
    private bool TryGetRequestedMap(EntitySessionEventArgs args, NetEntity netMap, out EntityUid mapUid)
    {
        mapUid = default;
        if (!_adminManager.HasAdminFlag(args.SenderSession, AdminFlags.Mapping) ||
            !TryGetEntity(netMap, out var uid) ||
            !HasComp<MapComponent>(uid))
            return false;

        mapUid = uid.Value;
        return true;
    }

    /// <summary>
    ///     Whether the request is from a mapper, and names a map that is a z-level.
    /// </summary>
    private bool TryGetRequestedZLevel(
        EntitySessionEventArgs args,
        NetEntity netMap,
        out Entity<KsZLevelComponent> zLevelEntity)
    {
        zLevelEntity = default;
        if (!TryGetRequestedMap(args, netMap, out var mapUid) ||
            !_zLevelQuery.TryComp(mapUid, out var zLevelComponent))
            return false;

        zLevelEntity = (mapUid, zLevelComponent);
        return true;
    }
}
