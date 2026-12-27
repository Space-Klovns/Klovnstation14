using Content.Server._KS14.NPC.Doors;
using Content.Server._KS14.NPC.Squad.Tactics.Orders;
using Content.Shared.Doors.Components;
using Content.Shared._KS14.NPC;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.NPC.Squad.Tactics.Hunt;

/// <summary>
///     The room a hostile went into and the ways into it: working them out, who is in it, what stands in a way in, and sending a
///         member to its own.
/// </summary>
public sealed partial class NpcHuntEntranceSystem
{
    /// <summary>
    ///     Works out which room the hostile is in and the ways into it. Returns the grid it is on, if there is a room.
    /// </summary>
    public Entity<MapGridComponent>? PrepareRoom(NpcSquadGroup group, NpcHunt hunt)
    {
        var walkerUid = group.GetWalker(group.LeaderUid);
        var walkerCoordinates = Transform(walkerUid).Coordinates;
        var coverSettings = _squadMemberQuery.TryComp(walkerUid, out var squadMemberComponent) ? squadMemberComponent.Cover : new NpcSquadCoverSettings();

        var room = new NpcSquadCoverPlan();
        var foundRoom = _npcSquadCoverSystem.TryFindRoom(walkerUid, hunt.PredictedCoordinates, walkerCoordinates, coverSettings, room) ||
            _npcSquadCoverSystem.TryFindRoom(walkerUid, hunt.LastKnownCoordinates, walkerCoordinates, coverSettings, room);

        Entity<MapGridComponent>? grid = null;

        if (foundRoom && _npcGridSystem.TryGetGrid(room.GridUid, out var roomGrid))
        {
            grid = roomGrid;
            hunt.GridUid = room.GridUid;
            hunt.RoomTiles.UnionWith(room.RoomTiles);
            hunt.UnseenTiles.UnionWith(room.RoomTiles);

            foreach (var threshold in room.Thresholds)
            {
                hunt.ThresholdTiles.UnionWith(threshold.Tiles);

                var stagePosition = threshold.Center - threshold.InwardNormal * group.Settings.StageDistance;
                hunt.Entrances.Add(new NpcHuntEntrance(
                    new EntityCoordinates(room.GridUid, stagePosition),
                    new EntityCoordinates(room.GridUid, threshold.Center + threshold.InwardNormal * group.Settings.EntryDepth),
                    _mapSystem.TileIndicesFor(grid.Value, new EntityCoordinates(room.GridUid, stagePosition)),
                    threshold.InwardNormal.ToWorldAngle(),
                    FindDoor(grid.Value, threshold.Tiles)));
            }
        }

        return grid;
    }

    /// <summary>
    ///     The door anchored in a doorway that stands in the way, if it has one: an archway or a gap in the wall has
    ///         none. A doorway often holds more than one - an airlock over a firelock, shutters - so a shut one is
    ///         taken over an open one, and an airlock over anything else: a firelock is usually open, and an airlock
    ///         that is open now shuts itself again.
    /// </summary>
    private EntityUid? FindDoor(Entity<MapGridComponent> grid, List<Vector2i> tiles)
    {
        EntityUid? bestUid = null;
        var bestRank = -1;

        foreach (var tile in tiles)
        {
            var anchoredEnumerator = _mapSystem.GetAnchoredEntities(grid, grid.Comp, tile);
            while (anchoredEnumerator.MoveNext(out var anchoredUid))
            {
                if (!_doorQuery.TryComp(anchoredUid.Value, out var doorComponent))
                    continue;

                var rank = (doorComponent.State is DoorState.Open or DoorState.Opening ? 0 : 2) +
                    (_airlockQuery.HasComp(anchoredUid.Value) ? 1 : 0);
                if (rank <= bestRank)
                    continue;

                bestUid = anchoredUid.Value;
                bestRank = rank;
            }
        }

        return bestUid;
    }

    public bool IsInRoom(NpcHunt hunt, EntityUid uid)
    {
        if (!_npcGridSystem.TryGetGrid(hunt.GridUid, out var grid))
            return false;

        var transformComponent = Transform(uid);
        return transformComponent.GridUid == grid.Owner &&
            hunt.RoomTiles.Contains(_mapSystem.TileIndicesFor(grid, transformComponent.Coordinates));
    }

    /// <summary>
    ///     Whether <paramref name="uid"/> stands in <paramref name="hunt"/>'s room or in one of its doorways.
    /// </summary>
    public bool IsInHuntRoom(NpcHunt hunt, EntityUid uid)
    {
        if (!_npcGridSystem.TryGetGrid(hunt.GridUid, out var grid))
            return false;

        var transformComponent = Transform(uid);
        if (transformComponent.GridUid != grid.Owner)
            return false;

        var tile = _mapSystem.TileIndicesFor(grid, transformComponent.Coordinates);
        return hunt.RoomTiles.Contains(tile) || hunt.ThresholdTiles.Contains(tile);
    }

    public bool AnyoneInRoom(NpcSquadGroup group, NpcHunt hunt)
    {
        foreach (var memberUid in group.Members)
        {
            if (IsInRoom(hunt, memberUid))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     The tiles a route round the room must keep off: its floor and its doorways. A new set, for the caller to keep.
    /// </summary>
    public static HashSet<Vector2i> GetAvoidTiles(NpcHunt hunt)
    {
        var avoidTiles = new HashSet<Vector2i>(hunt.RoomTiles);
        avoidTiles.UnionWith(hunt.ThresholdTiles);
        return avoidTiles;
    }

    /// <summary>
    ///     Whether any member can get through any way in - by hand, or forcing it with what it carries.
    /// </summary>
    public bool CanAnyoneGetIn(NpcSquadGroup group, NpcHunt hunt)
    {
        foreach (var memberUid in group.Members)
        {
            foreach (var entrance in hunt.Entrances)
            {
                if (GetEntryMethod(hunt, memberUid, entrance).Usable)
                    return true;
            }
        }

        return false;
    }

    public bool AnyDoorToForce(NpcHunt hunt)
    {
        foreach (var staging in hunt.StagedMembers.Values)
        {
            if (GetDoorToForce(staging, hunt.Entrances[staging.EntranceIndex]) != null)
                return true;
        }

        return false;
    }

    /// <summary>
    ///     The door <paramref name="staging"/>'s member has to force, if it leads its way in with a tool and the door is
    ///         still shut.
    /// </summary>
    public EntityUid? GetDoorToForce(NpcHuntStaging staging, NpcHuntEntrance entrance)
    {
        if (!staging.IsLead ||
            staging.Method is NpcBreachMethod.None or NpcBreachMethod.Charge ||
            entrance.DoorUid is not { } doorUid ||
            !_doorQuery.TryComp(doorUid, out var doorComponent) ||
            doorComponent.State is DoorState.Open or DoorState.Opening)
            return null;

        return doorUid;
    }

    /// <summary>
    ///     Sends <paramref name="memberUid"/> to the spot in front of its way in <paramref name="entrance"/> (or inside it with
    ///         <paramref name="useEntry"/>), facing into the room, with an order of <paramref name="kind"/>.
    /// </summary>
    public void OrderAtEntrance(NpcSquadGroup group, EntityUid memberUid, NpcHuntEntrance entrance, NpcOrderKind kind, bool useEntry)
    {
        var coordinates = useEntry ? entrance.EntryCoordinates : entrance.StageCoordinates;
        _npcSquadOrderSystem.SetOrder(memberUid, group.IssuerUid, kind, coordinates, entrance.LocalFacing, NpcSquadOrderSystem.OrderRange, null, group.Now);
    }

    /// <summary>
    ///     <see cref="OrderAtEntrance"/> for a member that has a way in in <paramref name="hunt"/>. Returns false, and orders
    ///         nothing, for one that has not.
    /// </summary>
    public bool TryOrderAtEntrance(NpcSquadGroup group, EntityUid memberUid, NpcHunt hunt, NpcOrderKind kind, bool useEntry)
    {
        if (!hunt.StagedMembers.TryGetValue(memberUid, out var staging))
            return false;

        OrderAtEntrance(group, memberUid, hunt.Entrances[staging.EntranceIndex], kind, useEntry);
        return true;
    }
}
