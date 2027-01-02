using System.Numerics;
using Content.Server._KS14.Arrivals;
using Content.Server.Bed.Cryostorage;
using Content.Server.Shuttles.Systems;
using Content.Server.Spawners.Components;
using Content.Server.Station.Systems;
using Content.Shared.Bed.Cryostorage;
using Content.Shared.Mobs.Systems;
using Content.Shared.Preferences;
using Robust.Server.Player;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Random;

namespace Content.Server._KS14.SpawnReturn;

public sealed partial class KsSpawnReturnSystem
{
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private ArrivalsSystem _arrivalsSystem = default!;
    [Dependency] private CryostorageSystem _cryostorageSystem = default!;
    [Dependency] private KsArrivalsBoardingSystem _arrivalsBoardingSystem = default!;
    [Dependency] private KsLateJoinPointSystem _lateJoinPointSystem = default!;
    [Dependency] private KsOnDemandArrivalsSystem _onDemandArrivalsSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private StationSpawningSystem _stationSpawningSystem = default!;

    private bool TryReturnToCryosleep(EntityUid bodyUid, EntityUid stationUid)
    {
        if (!PrefersCryosleep(bodyUid))
            return false;

        var pods = new List<Entity<CryostorageComponent>>();

        var query = EntityQueryEnumerator<ContainerSpawnPointComponent, CryostorageComponent, TransformComponent>();
        while (query.MoveNext(out var podUid, out var spawnPointComponent, out var cryostorageComponent, out var transformComponent))
        {
            // Pods for a job, or for round start, are not for returners.
            if (spawnPointComponent.Job != null ||
                spawnPointComponent.SpawnType is not (SpawnPointType.Unset or SpawnPointType.LateJoin) ||
                _stationSystem.GetOwningStation(podUid, transformComponent) != stationUid)
            {
                continue;
            }

            pods.Add((podUid, cryostorageComponent));
        }

        _random.Shuffle(pods);
        foreach (var pod in pods)
        {
            if (_cryostorageSystem.KsTryInsertReturning(pod, bodyUid))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Never true without a player attached: someone who is away shouldn't be left in a pod for good.
    /// </summary>
    private bool PrefersCryosleep(EntityUid bodyUid)
    {
        if (!_playerManager.TryGetSessionByEntity(bodyUid, out var session))
            return false;

        var profile = _stationSpawningSystem.KsApplyForcedSpawnPriority(_gameTicker.GetPlayerProfile(session));
        return profile?.SpawnPriority == SpawnPriorityPreference.Cryosleep;
    }

    private bool TryReturnByArrivals(EntityUid bodyUid, EntityUid stationUid)
    {
        if (!_arrivalsSystem.KsTakesArrivals(stationUid))
            return false;

        if (_onDemandArrivalsSystem.TryGetShuttle(stationUid, out _))
            return _arrivalsBoardingSystem.TryBoard(bodyUid, stationUid);

        // Nobody may be at the terminal to help someone who can't help themselves.
        if (_mobStateSystem.IsIncapacitated(bodyUid) ||
            !_arrivalsSystem.KsTryGetTerminalMap(out var terminalMapUid) ||
            !_lateJoinPointSystem.TryPickOnMap(terminalMapUid, out var coordinates))
        {
            return false;
        }

        MoveTo(bodyUid, coordinates);
        _arrivalsSystem.KsHoldForArrival(bodyUid, rollsLateJoinAntag: false);
        return true;
    }

    private bool TryReturnToLateJoinPoint(EntityUid bodyUid, EntityUid stationUid)
    {
        if (!_lateJoinPointSystem.TryPickOnStation(stationUid, out var coordinates))
            return false;

        MoveTo(bodyUid, coordinates);
        return true;
    }

    private bool TryReturnToObserverPoint(EntityUid bodyUid)
    {
        var coordinates = _gameTicker.GetObserverSpawnPoint();

        // With no observer marker it picks any unpaused grid, which can be one in a speczone.
        if ((!_transformSystem.IsValid(coordinates) ||
             _speczoneSystem.CheckEntityIsInSpeczone(coordinates.EntityId, out _)) &&
            !TryPickGridOutsideSpeczones(out coordinates))
        {
            return false;
        }

        MoveTo(bodyUid, coordinates);
        return true;
    }

    /// <summary>
    ///     The origin of a random unpaused grid that isn't in a speczone.
    /// </summary>
    private bool TryPickGridOutsideSpeczones(out EntityCoordinates coordinates)
    {
        var candidates = new List<EntityCoordinates>();

        var query = EntityQueryEnumerator<MapGridComponent>();
        while (query.MoveNext(out var gridUid, out _))
        {
            if (!EntityManager.IsQueuedForDeletion(gridUid) &&
                !_speczoneSystem.CheckEntityIsInSpeczone(gridUid, out _))
            {
                candidates.Add(new EntityCoordinates(gridUid, Vector2.Zero));
            }
        }

        if (candidates.Count == 0)
        {
            coordinates = default;
            return false;
        }

        coordinates = _random.Pick(candidates);
        return true;
    }
}
