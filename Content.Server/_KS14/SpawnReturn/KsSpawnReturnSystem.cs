using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Content.Server._KS14.Extraction.Deployment;
using Content.Server._KS14.Speczones;
using Content.Server.Administration.Logs;
using Content.Server.GameTicking;
using Content.Server.Station.Systems;
using Content.Shared.Buckle;
using Content.Shared.Database;
using Content.Shared.Ghost;
using Content.Shared.Mind;
using Robust.Server.Containers;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Network;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.Server._KS14.SpawnReturn;

/// <summary>
///     Brings an existing body, with everything it wears and carries, back to the stations the way it would have
///         arrived there: a cryosleep pod if the player prefers one, else arrivals, else a late-join point, else an
///         observer point. Nothing is spawned, and no spawn event is raised.
/// </summary>
public sealed partial class KsSpawnReturnSystem : EntitySystem
{
    [Dependency] private IAdminLogManager _adminLogManager = default!;
    [Dependency] private ContainerSystem _containerSystem = default!;
    [Dependency] private GameTicker _gameTicker = default!;
    [Dependency] private KsRaidTravelSystem _raidTravelSystem = default!;
    [Dependency] private SharedBuckleSystem _buckleSystem = default!;
    [Dependency] private SharedMindSystem _mindSystem = default!;
    [Dependency] private SharedPhysicsSystem _physicsSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private SpeczoneSystem _speczoneSystem = default!;
    [Dependency] private StationJobsSystem _stationJobsSystem = default!;
    [Dependency] private StationSystem _stationSystem = default!;

    [Dependency] private EntityQuery<GhostComponent> _ghostQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;

    private delegate bool StationDestination(EntityUid bodyUid, EntityUid stationUid);

    /// <summary>
    ///     Moves a body back to a station.
    /// </summary>
    /// <remarks>
    ///     This reparents the body at once, so never call it from a container, physics, parent-change or map-change
    ///         handler: queue the body, and return it from an update.
    /// </remarks>
    /// <returns>
    ///     False if the body can't be moved, or there is nowhere to put it. In the latter case it stays where it is,
    ///         though it has been freed of whatever held it.
    /// </returns>
    public bool TryReturn(EntityUid bodyUid, out KsSpawnReturnDestination destination)
    {
        destination = default;

        if (TerminatingOrDeleted(bodyUid) ||
            EntityManager.IsQueuedForDeletion(bodyUid) ||
            _ghostQuery.HasComp(bodyUid))
        {
            return false;
        }

        LetGo(bodyUid);

        if (!TryPlace(bodyUid, out var placedAt))
        {
            Log.Warning($"There is nowhere to return {ToPrettyString(bodyUid)} to.");
            return false;
        }

        destination = placedAt.Value;
        _adminLogManager.Add(LogType.Teleport, LogImpact.Medium,
            $"{ToPrettyString(bodyUid):player} was returned to a station, by way of {destination}");
        return true;
    }

    /// <summary>
    ///     Every station is tried for a destination before the next destination is.
    /// </summary>
    private bool TryPlace(EntityUid bodyUid, [NotNullWhen(true)] out KsSpawnReturnDestination? destination)
    {
        (KsSpawnReturnDestination Destination, StationDestination TryPut)[] stationDestinations =
        [
            (KsSpawnReturnDestination.Cryosleep, TryReturnToCryosleep),
            (KsSpawnReturnDestination.Arrivals, TryReturnByArrivals),
            (KsSpawnReturnDestination.LateJoinPoint, TryReturnToLateJoinPoint),
        ];

        var stations = GetStationsInOrder(bodyUid);
        foreach (var (candidate, tryPut) in stationDestinations)
        {
            foreach (var stationUid in stations)
            {
                if (!tryPut(bodyUid, stationUid))
                    continue;

                destination = candidate;
                return true;
            }
        }

        if (TryReturnToObserverPoint(bodyUid))
        {
            destination = KsSpawnReturnDestination.ObserverPoint;
            return true;
        }

        destination = null;
        return false;
    }

    /// <summary>
    ///     Frees the body of containers, seats and pulls, so that it leaves alone.
    /// </summary>
    private void LetGo(EntityUid bodyUid)
    {
        while (_containerSystem.TryGetContainingContainer((bodyUid, null), out var container) &&
               _containerSystem.Remove(bodyUid, container, force: true))
        {
        }

        // Not TryUnbuckle, which can be refused.
        _buckleSystem.Unbuckle(bodyUid, null);

        // A pull that won't end is no reason to leave them behind.
        _raidTravelSystem.TryLetGo(bodyUid);
    }

    /// <summary>
    ///     Stations with a grid: those where the player holds a job first, then the largest first.
    /// </summary>
    private List<EntityUid> GetStationsInOrder(EntityUid bodyUid)
    {
        NetUserId? userId = _mindSystem.TryGetMind(bodyUid, out _, out var mindComponent)
            ? mindComponent.UserId
            : null;

        var stations = new List<(EntityUid StationUid, bool HasJob, float Size)>();
        foreach (var station in _stationSystem.GetStationEntities())
        {
            if (_stationSystem.GetLargestGrid((station.Owner, station.Comp)) is not { } gridUid)
                continue;

            var hasJob = userId != null &&
                         _stationJobsSystem.TryGetPlayerJobs(station, userId.Value, out var jobs) &&
                         jobs.Count > 0;

            stations.Add((station, hasJob, _gridQuery.GetComponent(gridUid).LocalAABB.Size.LengthSquared()));
        }

        return stations
            .OrderByDescending(station => station.HasJob)
            .ThenByDescending(station => station.Size)
            .ThenBy(station => station.StationUid.Id)
            .Select(station => station.StationUid)
            .ToList();
    }

    private void MoveTo(EntityUid bodyUid, EntityCoordinates coordinates)
    {
        _transformSystem.SetCoordinates(bodyUid, coordinates);

        // A sleeping body keeps the contacts of where it was.
        if (_physicsQuery.TryComp(bodyUid, out var physicsComponent))
            _physicsSystem.WakeBody(bodyUid, body: physicsComponent);
    }
}
