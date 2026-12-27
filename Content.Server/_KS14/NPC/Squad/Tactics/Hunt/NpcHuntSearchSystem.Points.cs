using System.Numerics;
using Content.Shared._KS14.NPC;
using Content.Shared.Disposal.Components;
using Content.Shared.Storage.Components;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.NPC.Squad.Tactics.Hunt;

/// <summary>
///     What there is to check one at a time: the lockers and disposal units the hostile could be in, and where it was.
/// </summary>
public sealed partial class NpcHuntSearchSystem
{
    /// <summary>
    ///     Two search spots closer together than this, in tiles, are one spot.
    /// </summary>
    private const float SearchPointSpacing = 1.5f;

    private static readonly Vector2i[] CardinalOffsets =
    [
        new(1, 0), new(-1, 0), new(0, 1), new(0, -1),
    ];

    private readonly HashSet<Entity<EntityStorageComponent>> _nearbyStorages = new();
    private readonly HashSet<Entity<DisposalUnitComponent>> _nearbyDisposals = new();
    private readonly List<(EntityUid StorageUid, NpcSearchPointKind Kind, float DistanceSquared)> _lockers = new();

    /// <summary>
    ///     The spots worth checking one at a time, most likely first: lockers anyone believes it is in, then every other
    ///         closed locker it could have got into, then where it should be by now and where it was last seen. The rest
    ///         of the room is swept.
    /// </summary>
    public void BuildSearchPoints(NpcSquadGroup group, EntityUid walkerUid, NpcHunt hunt, Entity<MapGridComponent>? grid)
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
    ///     Whether a disposal unit is one to empty, by what anyone could see of it: with power, its light shows whether
    ///         something is in it; with none, it shows nothing.
    /// </summary>
    private bool IsDisposalWorthSearching(Entity<DisposalUnitComponent> disposal, NpcSquadTacticsSettings settings)
    {
        if (!_powerReceiverSystem.IsPowered(disposal.Owner))
            return settings.SearchUnpoweredDisposals;

        return settings.SearchOccupiedDisposals && disposal.Comp.Container.ContainedEntities.Count > 0;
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
}
