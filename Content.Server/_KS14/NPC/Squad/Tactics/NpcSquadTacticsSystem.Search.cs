using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Squad.Tactics.Orders;
using Content.Shared._KS14.NPC;
using Content.Shared.Disposal.Components;
using Content.Shared.Doors.Components;
using Content.Shared.Storage.Components;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.NPC.Squad.Tactics;

/// <summary>
///     Searching where a lost hostile went. Two kinds of looking: going to the lockers it could be in, and where it was,
///         one at a time; and sweeping the room, until every tile of its floor has been seen from close enough. The
///         sweep is what finds someone tucked round the corner of an L-shaped room, out of sight of the door.
/// </summary>
public sealed partial class NpcSquadTacticsSystem
{
    /// <summary>
    ///     How close to a locker a member is sent: near enough to open it, without trying to stand where it is.
    /// </summary>
    private const float LockerOrderRange = 1.2f;

    /// <summary>
    ///     Two search spots closer together than this, in tiles, are one spot.
    /// </summary>
    private const float SearchPointSpacing = 1.5f;

    /// <summary>
    ///     How much further than <see cref="NpcSquadOrderSystem.OrderRange"/> from a spot that has to be got to (a disturbance's,
    ///         <see cref="IsDisturbanceSpot"/>) still counts as there: a member sent to it stops at the edge of the order's range.
    /// </summary>
    private const float SearchReachSlack = 0.5f;

    /// <summary>
    ///     How far apart, in tiles, members sweeping the room try to keep the tiles they head for, so they spread out
    ///         rather than all walking to the same corner.
    /// </summary>
    private const float SweepSpacing = 4f;

    private readonly HashSet<Entity<EntityStorageComponent>> _nearbyStorages = new();
    private readonly HashSet<Entity<DisposalUnitComponent>> _nearbyDisposals = new();
    private readonly List<(EntityUid StorageUid, NpcSearchPointKind Kind, float DistanceSquared)> _lockers = new();
    private readonly List<Vector2i> _newlySeenTiles = new();

    /// <summary>
    ///     What one member can see from where it stands, rebuilt for each member in turn. Reused.
    /// </summary>
    private readonly NpcSightField _coverageSightField = new();

    /// <summary>
    ///     What each member can see from where it stands, by its index in <see cref="NpcSquadGroup.Members"/>, for
    ///         <see cref="NpcSquadTacticsSettings.SearchCohesion"/>. Grown as needed and reused.
    /// </summary>
    private readonly List<NpcSightField> _cohesionSightFields = new();

    #region Setting up

    /// <summary>
    ///     The watch is over and the hostile has not shown itself: work out where it went - which room, and the ways
    ///         into it - and what in there needs checking, then either stack up outside or go straight in.
    /// </summary>
    private void PrepareSearch(NpcSquadGroup group, NpcHunt hunt)
    {
        var walkerUid = GetWalker(group, group.LeaderUid);
        var grid = PrepareRoom(group, hunt);

        // Nothing leads from there to here, through any door. Searching would send someone towards it to get nowhere, then
        //      have it stand there unable to plan a way, with nobody else doing anything at all.
        if (_npcChargeSiteSystem.TryPrepareSealedRoom(group, hunt, walkerUid, hunt.PredictedCoordinates))
        {
            hunt.Entrances.Clear();
            ExhaustShutOut(group, group.LeaderUid, hunt);
            return;
        }

        // Or it is they who are walled in, and every spot to search is somewhere they would only walk into a wall trying to get to.
        if (_npcChargeSiteSystem.IsSealedIn(group, walkerUid, hunt.PredictedCoordinates, besideCounts: IsBelievedInAnyLocker(group, hunt)))
        {
            SealIn(hunt, walkerUid);
            ExhaustShutOut(group, group.LeaderUid, hunt);
            return;
        }

        BuildSearchPoints(group, walkerUid, hunt, grid);

        var anyoneInside = AnyoneInRoom(group, hunt);

        // Stacking up is for a team going into a room they are not in yet. Anyone already inside, or anyone on their
        //      own, just starts looking.
        // A room every way into is shut to all of them - no access, nothing to force it with - is not getting
        //      searched: they hold outside it and give up.
        if (!anyoneInside && hunt.Entrances.Count > 0 && !CanAnyoneGetIn(group, hunt))
        {
            ExhaustShutOut(group, group.LeaderUid, hunt);
            return;
        }

        if (group.Settings.CanStackUp && group.Members.Count >= group.Settings.StackUpMinMembers && hunt.Entrances.Count > 0 && !anyoneInside)
        {
            SetPhase(hunt, NpcHuntPhase.Stage, group.Now);
            AssignEntrances(group, hunt);

            if (hunt.StagedMembers.Count > 0)
                return;
        }

        SetPhase(hunt, NpcHuntPhase.Search, group.Now);
    }

    private bool AnyoneInRoom(NpcSquadGroup group, NpcHunt hunt)
    {
        foreach (var memberUid in group.Members)
        {
            if (IsInRoom(hunt, memberUid))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Works out which room the hostile is in and the ways into it. Returns the grid it is on, if there is a room.
    /// </summary>
    private Entity<MapGridComponent>? PrepareRoom(NpcSquadGroup group, NpcHunt hunt)
    {
        var walkerUid = GetWalker(group, group.LeaderUid);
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

    /// <summary>
    ///     Whether any member can get through any way in - by hand, or forcing it with what it carries.
    /// </summary>
    private bool CanAnyoneGetIn(NpcSquadGroup group, NpcHunt hunt)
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

    /// <summary>
    ///     Where to look for lockers: the middle of the hunt's room and the radius that takes it in, or around
    ///         <paramref name="predictedMapCoordinates"/> if it was not lost in a room.
    /// </summary>
    private void GetSearchArea(NpcHunt hunt, Entity<MapGridComponent>? grid, NpcSquadTacticsSettings settings, MapCoordinates predictedMapCoordinates, out MapCoordinates searchCenter, out float searchRadius)
    {
        // Every closed locker in the room, or near where it was lost if it was not lost in a room.
        searchCenter = predictedMapCoordinates;
        searchRadius = settings.SearchRadius;

        if (grid is { } gridEntity && hunt.RoomTiles.Count > 0)
        {
            var worldMatrix = _transformSystem.GetWorldMatrix(gridEntity);
            var center = Vector2.Zero;

            foreach (var tile in hunt.RoomTiles)
            {
                center += _mapSystem.TileCenterToVector(gridEntity, tile);
            }

            center /= hunt.RoomTiles.Count;
            searchCenter = new MapCoordinates(Vector2.Transform(center, worldMatrix), predictedMapCoordinates.MapId);
            searchRadius = 0f;

            foreach (var tile in hunt.RoomTiles)
            {
                searchRadius = MathF.Max(searchRadius, (_mapSystem.TileCenterToVector(gridEntity, tile) - center).Length() + 1f);
            }
        }
    }

    /// <summary>
    ///     Adds to <see cref="_lockers"/> every <typeparamref name="T"/> in the search area that <paramref name="isWorth"/>
    ///         says is worth a look and is by the room, with its distance from where the hostile was last seen.
    /// </summary>
    private void AddHidingPlaces<T>(HashSet<Entity<T>> nearby,
        NpcSearchPointKind kind,
        NpcHunt hunt,
        Entity<MapGridComponent>? grid,
        MapCoordinates searchCenter,
        float searchRadius,
        MapCoordinates lastKnownMapCoordinates,
        Func<Entity<T>, bool> isWorth) where T : IComponent
    {
        nearby.Clear();
        _entityLookupSystem.GetEntitiesInRange(searchCenter, searchRadius, nearby, LookupFlags.Static | LookupFlags.Dynamic | LookupFlags.Uncontained);

        foreach (var place in nearby)
        {
            if (!isWorth(place) ||
                grid is { } roomGrid && hunt.RoomTiles.Count > 0 && !IsByRoom(hunt, roomGrid, place.Owner))
                continue;

            var placeMapPosition = _transformSystem.GetMapCoordinates(place.Owner).Position;
            _lockers.Add((place.Owner, kind, (placeMapPosition - lastKnownMapCoordinates.Position).LengthSquared()));
        }
    }

    /// <summary>
    ///     The spots worth checking one at a time, most likely first: lockers anyone believes it is in, then every other
    ///         closed locker it could have got into, then where it should be by now and where it was last seen. The rest
    ///         of the room is swept.
    /// </summary>
    private void BuildSearchPoints(NpcSquadGroup group, EntityUid walkerUid, NpcHunt hunt, Entity<MapGridComponent>? grid)
    {
        var lastKnownMapCoordinates = _transformSystem.ToMapCoordinates(hunt.LastKnownCoordinates);
        var predictedMapCoordinates = _transformSystem.ToMapCoordinates(hunt.PredictedCoordinates);

        // Lockers a member saw it get into, or vanish beside.
        foreach (var memberUid in group.Members)
        {
            if (hunt.TargetUid is { } targetUid &&
                _npcPerceptionSystem.TryGetContact(memberUid, targetUid, out var contact) &&
                contact.State is NpcContactState.Concealed or NpcContactState.Suspected &&
                contact.ContainerUid is { } believedStorageUid)
                AddLockerPoint(hunt, believedStorageUid);
        }

        GetSearchArea(hunt, grid, group.Settings, predictedMapCoordinates, out var searchCenter, out var searchRadius);

        _lockers.Clear();
        AddHidingPlaces(_nearbyStorages,
            NpcSearchPointKind.Locker,
            hunt,
            grid,
            searchCenter,
            searchRadius,
            lastKnownMapCoordinates,
            storage => !storage.Comp.Open && _entityStorageSystem.CanOpen(walkerUid, storage.Owner, silent: true));

        // Disposal units anyone could tell something might be in: lit up full, or with no power to light up at all.
        if (group.Settings.SearchOccupiedDisposals || group.Settings.SearchUnpoweredDisposals)
        {
            AddHidingPlaces(_nearbyDisposals,
                NpcSearchPointKind.Disposal,
                hunt,
                grid,
                searchCenter,
                searchRadius,
                lastKnownMapCoordinates,
                disposal => IsDisposalWorthSearching(disposal, group.Settings));
        }

        _lockers.Sort((a, b) => a.DistanceSquared.CompareTo(b.DistanceSquared));
        foreach (var (storageUid, kind, _) in _lockers)
        {
            AddLockerPoint(hunt, storageUid, kind);
        }

        AddSpotPoint(hunt, NpcSearchPointKind.Predicted, hunt.PredictedCoordinates);
        AddSpotPoint(hunt, NpcSearchPointKind.LastKnown, hunt.LastKnownCoordinates);

        if (hunt.SearchPoints.Count > group.Settings.MaxSearchPoints)
            hunt.SearchPoints.RemoveRange(group.Settings.MaxSearchPoints, hunt.SearchPoints.Count - group.Settings.MaxSearchPoints);
    }

    /// <summary>
    ///     Whether a disposal unit is one to empty, by what anyone could see of it: with power, its light shows whether
    ///         something is in it; with none, it shows nothing.
    /// </summary>
    private bool IsDisposalWorthSearching(Entity<DisposalUnitComponent> disposal, NpcSquadTacticsSettings settings)
    {
        if (!_powerReceiverSystem.IsPowered(disposal.Owner))
            return settings.SearchUnpoweredDisposals;

        return settings.SearchOccupiedDisposals && disposal.Comp.Container.ContainedEntities.Count > 0;
    }

    /// <summary>
    ///     <paramref name="memberUid"/> has emptied the disposal unit <paramref name="disposalUid"/>: searched, for its
    ///         squad's hunt.
    /// </summary>
    public void NoteEmptied(EntityUid memberUid, EntityUid disposalUid)
    {
        if (GetHunt(_npcSquadSystem.GetSquadOrSelf(memberUid)) is not { } hunt)
            return;

        foreach (var point in hunt.SearchPoints)
        {
            if (point.StorageUid == disposalUid)
                point.Emptied = true;
        }
    }

    private void AddLockerPoint(NpcHunt hunt, EntityUid storageUid, NpcSearchPointKind kind = NpcSearchPointKind.Locker)
    {
        foreach (var point in hunt.SearchPoints)
        {
            if (point.StorageUid == storageUid)
                return;
        }

        hunt.SearchPoints.Add(new NpcHuntSearchPoint
        {
            Kind = kind,
            Coordinates = new EntityCoordinates(storageUid, Vector2.Zero),
            StorageUid = storageUid,
        });
    }

    private void AddSpotPoint(NpcHunt hunt, NpcSearchPointKind kind, EntityCoordinates coordinates)
    {
        foreach (var point in hunt.SearchPoints)
        {
            if (point.StorageUid == null &&
                point.Coordinates.TryDistance(EntityManager, _transformSystem, coordinates, out var distance) &&
                distance < SearchPointSpacing)
                return;
        }

        hunt.SearchPoints.Add(new NpcHuntSearchPoint
        {
            Kind = kind,
            Coordinates = coordinates,
        });
    }

    /// <summary>
    ///     Whether <paramref name="uid"/> is in the room or right up against it. A wall locker is on the wall's tile,
    ///         which room detection never counts as part of the room, even though the locker opens into it.
    /// </summary>
    private bool IsByRoom(NpcHunt hunt, Entity<MapGridComponent> grid, EntityUid uid)
    {
        var transformComponent = Transform(uid);
        if (transformComponent.GridUid != grid.Owner)
            return false;

        var tile = _mapSystem.TileIndicesFor(grid, transformComponent.Coordinates);
        if (hunt.RoomTiles.Contains(tile))
            return true;

        foreach (var offset in CardinalOffsets)
        {
            if (hunt.RoomTiles.Contains(tile + offset))
                return true;
        }

        return false;
    }

    #endregion

    #region Searching

    /// <summary>
    ///     Marks every room tile a member can see from within <see cref="NpcSquadTacticsSettings.ClearRange"/> as seen.
    ///         Worked out in the grid's own frame, then put into the world with the grid's current transform, so it is
    ///         right on a moving grid too.
    /// </summary>
    private void UpdateCoverage(NpcSquadGroup group, NpcHunt hunt)
    {
        if (hunt.UnseenTiles.Count == 0 ||
            !_npcGridSystem.TryGetGrid(hunt.GridUid, out var grid))
            return;

        var gridUid = grid.Owner;
        var (_, _, worldMatrix, invWorldMatrix) = _transformSystem.GetWorldPositionRotationMatrixWithInv(gridUid);
        var clearRangeSquared = group.Settings.ClearRange * group.Settings.ClearRange;

        _newlySeenTiles.Clear();

        foreach (var memberUid in group.Members)
        {
            var memberMapCoordinates = _transformSystem.GetMapCoordinates(memberUid);
            var memberLocalPosition = Vector2.Transform(memberMapCoordinates.Position, invWorldMatrix);

            // One gathering of what could block the member's sight, then a few tests a tile, rather than a tile walk
            //      a tile: the same answers, for a fraction of the work over a room.
            _npcLineOfSightSystem.BuildSightField(memberMapCoordinates, group.Settings.ClearRange, _coverageSightField);

            foreach (var tile in hunt.UnseenTiles)
            {
                var tileLocalPosition = _mapSystem.TileCenterToVector(grid, tile);
                if ((tileLocalPosition - memberLocalPosition).LengthSquared() > clearRangeSquared)
                    continue;

                var tileMapCoordinates = new MapCoordinates(Vector2.Transform(tileLocalPosition, worldMatrix), memberMapCoordinates.MapId);
                if (_npcLineOfSightSystem.InLineOfSight(_coverageSightField, tileMapCoordinates))
                    _newlySeenTiles.Add(tile);
            }
        }

        foreach (var tile in _newlySeenTiles)
        {
            hunt.UnseenTiles.Remove(tile);
        }
    }

    /// <summary>
    ///     How much of the room's floor has been seen, from 0 to 1. A hunt with no room has nothing to sweep.
    /// </summary>
    internal static float GetCoverage(NpcHunt hunt)
    {
        return hunt.RoomTiles.Count == 0 ? 1f : 1f - hunt.UnseenTiles.Count / (float) hunt.RoomTiles.Count;
    }

    /// <summary>
    ///     Members check the lockers and spots, each the nearest one nobody else is on, and those left over sweep the
    ///         room, each heading for the nearest unseen tile away from where the others are heading. Anything any
    ///         member has seen from close enough counts as checked, so most of a room is searched just by walking into
    ///         it. Nothing left to check means the hostile is not here. Returns whether the search is over.
    /// </summary>
    private bool UpdateSearch(NpcSquadGroup group, NpcHunt hunt)
    {
        var pointsLeft = RefreshSearchPoints(group, hunt);

        UpdateSweeps(group, hunt);

        if (!pointsLeft && GetCoverage(hunt) >= group.Settings.SearchCoverage)
        {
            Exhaust(group, group.LeaderUid, hunt);
            return true;
        }

        AssignSearchPoints(group, hunt);
        AssignSweeps(group, hunt);

        foreach (var memberUid in group.Members)
        {
            OrderSearcher(group, memberUid, hunt);

            // A charge going on a locker (NpcSquadTacticsSystem.Lockers.cs): the search is on hold, and the blast gives everyone
            //      their orders from now, those already told to search included.
            if (hunt.Phase == NpcHuntPhase.Blast)
            {
                UpdateBlast(group, hunt);
                return false;
            }
        }

        return false;
    }

    /// <summary>
    ///     Marks the search points that are done - checked, or given up on - and lets go of the ones whose member is gone or
    ///         has run out of time on them. Returns whether any point is left to check.
    /// </summary>
    private bool RefreshSearchPoints(NpcSquadGroup group, NpcHunt hunt)
    {
        var pointsLeft = false;

        foreach (var point in hunt.SearchPoints)
        {
            if (point.Cleared)
                continue;

            if (point.AssigneeUid is { } assigneeUid && (!group.Members.Contains(assigneeUid) || group.Now - point.AssignedAt >= group.Settings.SearchPointTimeout))
            {
                // Gone, or could not get there: either way, nobody is checking it any more. A member that ran out of
                //      time on it is not sent back.
                point.AssigneeUid = null;
                point.Cleared = group.Members.Contains(assigneeUid);
            }

            if (!point.Cleared)
                point.Cleared = IsSearched(group, point, mustReach: IsDisturbanceSpot(hunt, point));

            if (point.Cleared)
            {
                point.AssigneeUid = null;
                continue;
            }

            pointsLeft = true;
        }

        return pointsLeft;
    }

    /// <summary>
    ///     Tells one member what to search: the spot it was given, else the tile it is sweeping towards, else - with nothing
    ///         left for it - to help look or to keep an eye on the room.
    /// </summary>
    private void OrderSearcher(NpcSquadGroup group, EntityUid memberUid, NpcHunt hunt)
    {
        if (TryGetAssignedPoint(hunt, memberUid, out var point))
        {
            // A locker it is believed to be in that nobody can open is shot open instead: see NpcSquadTacticsSystem.Lockers.cs.
            if (TryOrderLockerBreak(group, memberUid, hunt, point))
                return;

            _npcSquadOrderSystem.SetOrder(memberUid,
                group.IssuerUid,
                NpcOrderKind.Search,
                point.Coordinates,
                Angle.Zero,
                point.StorageUid == null ? NpcSquadOrderSystem.OrderRange : LockerOrderRange,
                point.StorageUid,
                group.Now);
            return;
        }

        if (hunt.Sweeps.TryGetValue(memberUid, out var sweep) && hunt.GridUid is { } gridUid)
        {
            _npcSquadOrderSystem.SetOrder(memberUid, group.IssuerUid, NpcOrderKind.Search, GetTileCoordinates(gridUid, sweep.Tile), Angle.Zero, NpcSquadOrderSystem.OrderRange, null, group.Now);
            return;
        }

        // Nothing left for it, and nowhere it could keep an eye on things from: still back where it heard the noise,
        //      with the search begun at once - out in the open, with no room to stack up on. It comes up to help look.
        //      Watching from back there watched nothing, and left one member to search alone with the rest stood about.
        if (!CanWatchSearch(hunt, memberUid, group.Settings))
        {
            _npcSquadOrderSystem.SetOrder(memberUid, group.IssuerUid, NpcOrderKind.Search, hunt.PredictedCoordinates, Angle.Zero, group.Settings.HoldAreaRange, null, group.Now);
            return;
        }

        // Nothing left for it: keep an eye on the room while the others finish.
        _npcSquadOrderSystem.OrderWatchToward(memberUid,
            group.IssuerUid,
            _transformSystem.ToMapCoordinates(hunt.PredictedCoordinates),
            _transformSystem.GetWorldRotation(memberUid),
            group.Now);
    }

    /// <summary>
    ///     Whether <paramref name="memberUid"/>, with nothing to search, is somewhere to watch the search from: in the room,
    ///         or near enough the place it is about to see it, as a member that has seen a spot from there has searched it.
    ///         A member a plan kept back has orders of its own, and watches wherever it is.
    /// </summary>
    private bool CanWatchSearch(NpcHunt hunt, EntityUid memberUid, NpcSquadTacticsSettings settings)
    {
        if (memberUid == hunt.HeldBackUid || IsInRoom(hunt, memberUid))
            return true;

        var memberMapCoordinates = _transformSystem.GetMapCoordinates(memberUid);
        var predictedMapCoordinates = _transformSystem.ToMapCoordinates(hunt.PredictedCoordinates);

        return SeesClearly(memberMapCoordinates, predictedMapCoordinates, settings);
    }

    /// <summary>
    ///     Whether something at <paramref name="from"/> has a good look at <paramref name="to"/>: within
    ///         <see cref="NpcSquadTacticsSettings.ClearRange"/>, and in sight.
    /// </summary>
    private bool SeesClearly(MapCoordinates from, MapCoordinates to, NpcSquadTacticsSettings settings)
    {
        return from.MapId == to.MapId &&
            (to.Position - from.Position).LengthSquared() <= settings.ClearRange * settings.ClearRange &&
            _npcLineOfSightSystem.InLineOfSight(from, to, settings.ClearRange);
    }

    /// <summary>
    ///     Whether <paramref name="point"/> is the spot of a disturbance: where something was heard, or where the squad was sent
    ///         (a Field Commander's orders come as disturbances), with no hostile to be seen there. Seeing it from the doorway says
    ///         nothing about what is there, and a squad that only looked at it ended its hunt at the door, or at a hole it had just
    ///         blown, and was held there.
    /// </summary>
    private static bool IsDisturbanceSpot(NpcHunt hunt, NpcHuntSearchPoint point)
    {
        return hunt.TargetUid == null && point.Kind is NpcSearchPointKind.Predicted or NpcSearchPointKind.LastKnown;
    }

    /// <summary>
    ///     Whether any member has had a good look at <paramref name="point"/>, or with <paramref name="mustReach"/>, has got to it.
    /// </summary>
    private bool IsSearched(NpcSquadGroup group, NpcHuntSearchPoint point, bool mustReach = false)
    {
        // No seeing into one: searched once a member has emptied it, or it is gone.
        if (point.Kind == NpcSearchPointKind.Disposal)
            return point.Emptied || point.StorageUid is not { } disposalUid || TerminatingOrDeleted(disposalUid);

        if (point.StorageUid is { } storageUid)
        {
            if (TerminatingOrDeleted(storageUid) || !_entityStorageQuery.TryComp(storageUid, out var storageComponent))
                return true;

            // Somebody shut it, or it is open and somebody saw inside.
            if (!storageComponent.Open)
                return false;
        }
        else if (TerminatingOrDeleted(point.Coordinates.EntityId))
        {
            return true;
        }

        var pointMapCoordinates = _transformSystem.ToMapCoordinates(point.Coordinates);

        foreach (var memberUid in group.Members)
        {
            var memberMapCoordinates = _transformSystem.GetMapCoordinates(memberUid);

            if (mustReach
                    ? memberMapCoordinates.MapId == pointMapCoordinates.MapId &&
                      (pointMapCoordinates.Position - memberMapCoordinates.Position).Length() <= NpcSquadOrderSystem.OrderRange + SearchReachSlack
                    : SeesClearly(memberMapCoordinates, pointMapCoordinates, group.Settings))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Hands each spot nobody is checking, most likely first, to the nearest member not checking anything.
    /// </summary>
    private void AssignSearchPoints(NpcSquadGroup group, NpcHunt hunt)
    {
        _freeMembers.Clear();

        foreach (var memberUid in group.Members)
        {
            if (!TryGetAssignedPoint(hunt, memberUid, out _))
                _freeMembers.Add(memberUid);
        }

        foreach (var point in hunt.SearchPoints)
        {
            if (_freeMembers.Count == 0)
                return;

            if (point.Cleared || point.AssigneeUid != null)
                continue;

            var pointMapCoordinates = _transformSystem.ToMapCoordinates(point.Coordinates);
            var bestIndex = -1;
            var bestDistanceSquared = float.MaxValue;

            for (var i = 0; i < _freeMembers.Count; i++)
            {
                var distanceSquared = (_transformSystem.GetMapCoordinates(_freeMembers[i]).Position - pointMapCoordinates.Position).LengthSquared();
                if (distanceSquared >= bestDistanceSquared)
                    continue;

                bestDistanceSquared = distanceSquared;
                bestIndex = i;
            }

            point.AssigneeUid = _freeMembers[bestIndex];
            point.AssignedAt = group.Now;
            hunt.Sweeps.Remove(_freeMembers[bestIndex]);
            _freeMembers.RemoveAt(bestIndex);
        }
    }

    /// <summary>
    ///     Drops sweeps that are done - the tile has been seen - and gives up on ones that are taking too long, which
    ///         most likely means the tile cannot be got to.
    /// </summary>
    private void UpdateSweeps(NpcSquadGroup group, NpcHunt hunt)
    {
        _freeMembers.Clear();

        foreach (var (memberUid, sweep) in hunt.Sweeps)
        {
            if (!group.Members.Contains(memberUid) || !hunt.UnseenTiles.Contains(sweep.Tile))
            {
                _freeMembers.Add(memberUid);
                continue;
            }

            if (group.Now - sweep.AssignedAt < group.Settings.SearchPointTimeout)
                continue;

            hunt.UnseenTiles.Remove(sweep.Tile);
            _freeMembers.Add(memberUid);
        }

        foreach (var memberUid in _freeMembers)
        {
            hunt.Sweeps.Remove(memberUid);
        }
    }

    /// <summary>
    ///     Sends every member with nothing else to check towards the nearest unseen tile, keeping clear of the tiles the
    ///         others are sweeping towards where it can. With <see cref="NpcSquadTacticsSettings.SearchCohesion"/>, a
    ///         tile no squadmate can see counts as that much further, so they sweep in sight of each other.
    /// </summary>
    private void AssignSweeps(NpcSquadGroup group, NpcHunt hunt)
    {
        if (hunt.UnseenTiles.Count == 0 ||
            !_npcGridSystem.TryGetGrid(hunt.GridUid, out var grid))
            return;

        var gridUid = grid.Owner;
        var (_, _, worldMatrix, invWorldMatrix) = _transformSystem.GetWorldPositionRotationMatrixWithInv(gridUid);
        var cohesive = group.Settings.SearchCohesion > 0f && group.Members.Count > 1;
        var cohesionFieldsBuilt = false;

        for (var memberIndex = 0; memberIndex < group.Members.Count; memberIndex++)
        {
            var memberUid = group.Members[memberIndex];
            if (hunt.Sweeps.ContainsKey(memberUid) || TryGetAssignedPoint(hunt, memberUid, out _))
                continue;

            // Only once some member needs a sweep, and then once for all of them.
            if (cohesive && !cohesionFieldsBuilt)
            {
                BuildCohesionSightFields(group);
                cohesionFieldsBuilt = true;
            }

            var memberMapCoordinates = _transformSystem.GetMapCoordinates(memberUid);
            var memberLocalPosition = Vector2.Transform(memberMapCoordinates.Position, invWorldMatrix);
            Vector2i? best = null;
            Vector2i? bestCrowded = null;
            var bestDistance = float.MaxValue;
            var bestCrowdedDistance = float.MaxValue;

            foreach (var tile in hunt.UnseenTiles)
            {
                var tilePosition = _mapSystem.TileCenterToVector(grid, tile);
                var distance = (tilePosition - memberLocalPosition).Length();

                if (cohesive)
                {
                    var tileMapCoordinates = new MapCoordinates(Vector2.Transform(tilePosition, worldMatrix), memberMapCoordinates.MapId);
                    if (!InSquadmatesSight(group, memberIndex, tileMapCoordinates))
                        distance += group.Settings.SearchCohesion;
                }

                if (IsNearOtherSweep(hunt, grid, tilePosition))
                {
                    if (distance < bestCrowdedDistance)
                    {
                        bestCrowdedDistance = distance;
                        bestCrowded = tile;
                    }

                    continue;
                }

                if (distance >= bestDistance)
                    continue;

                bestDistance = distance;
                best = tile;
            }

            if ((best ?? bestCrowded) is { } chosen)
                hunt.Sweeps[memberUid] = new NpcHuntSweep(chosen, group.Now);
        }
    }

    /// <summary>
    ///     Fills <see cref="_cohesionSightFields"/>: what each member can see, out to
    ///         <see cref="NpcSquadTacticsSettings.SearchCohesionRange"/>.
    /// </summary>
    private void BuildCohesionSightFields(NpcSquadGroup group)
    {
        while (_cohesionSightFields.Count < group.Members.Count)
        {
            _cohesionSightFields.Add(new NpcSightField());
        }

        for (var i = 0; i < group.Members.Count; i++)
        {
            _npcLineOfSightSystem.BuildSightField(_transformSystem.GetMapCoordinates(group.Members[i]), group.Settings.SearchCohesionRange, _cohesionSightFields[i]);
        }
    }

    /// <summary>
    ///     Whether any member but the one at <paramref name="memberIndex"/> can see <paramref name="coordinates"/>, as
    ///         <see cref="BuildCohesionSightFields"/> last worked out.
    /// </summary>
    private bool InSquadmatesSight(NpcSquadGroup group, int memberIndex, MapCoordinates coordinates)
    {
        for (var i = 0; i < group.Members.Count; i++)
        {
            if (i != memberIndex && _npcLineOfSightSystem.InLineOfSight(_cohesionSightFields[i], coordinates))
                return true;
        }

        return false;
    }

    private bool IsNearOtherSweep(NpcHunt hunt, Entity<MapGridComponent> grid, Vector2 tilePosition)
    {
        foreach (var sweep in hunt.Sweeps.Values)
        {
            if ((_mapSystem.TileCenterToVector(grid, sweep.Tile) - tilePosition).LengthSquared() < SweepSpacing * SweepSpacing)
                return true;
        }

        return false;
    }

    private static bool TryGetAssignedPoint(NpcHunt hunt, EntityUid memberUid, [NotNullWhen(true)] out NpcHuntSearchPoint? point)
    {
        foreach (var candidate in hunt.SearchPoints)
        {
            if (candidate.Cleared || candidate.AssigneeUid != memberUid)
                continue;

            point = candidate;
            return true;
        }

        point = null;
        return false;
    }

    #endregion
}
