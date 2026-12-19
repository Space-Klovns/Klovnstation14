using System.Numerics;
using Content.Server._KS14.Arrivals;
using Content.Server.Screens.Components;
using Content.Server.Shuttles.Components;
using Content.Server.Station.Systems;
using Content.Shared._KS14.Arrivals;
using Content.Shared._KS14.CCVar;
using Content.Shared.Buckle;
using Content.Shared.Buckle.Components;
using Content.Shared.Damage.Components;
using Content.Shared.DeviceNetwork;
using Content.Shared.DeviceNetwork.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Shuttles.Components;
using Content.Shared.Shuttles.Systems;
using Content.Shared.Tiles;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Random;

namespace Content.Server.Shuttles.Systems;

// Arrivals without a terminal. The shuttle idles on an empty holding map. A latejoiner spawns on a seat marker aboard
//      it, and the shuttle leaves for the station at once, already in hyperspace by the time they have a screen. It
//      then behaves like the terminal shuttle: docks, waits, and returns (to the holding map this time).
public sealed partial class ArrivalsSystem
{
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private SharedBuckleSystem _buckleSystem = default!;

    [Dependency] private EntityQuery<KsArrivalsOnDemandComponent> _onDemandQuery = default!;
    [Dependency] private EntityQuery<FTLComponent> _ftlQuery = default!;

    /// <summary>
    ///     How far apart shuttles of different stations are parked on the holding map.
    /// </summary>
    private const float KsHoldingSpacing = 200f;

    /// <summary>
    ///     A docked shuttle that can't be kept at the station for longer than this takes no more passengers. They would
    ///         be thrown off it again.
    /// </summary>
    public static readonly TimeSpan KsBoardingCutoff = TimeSpan.FromSeconds(6);

    /// <summary>
    ///     Within this many tiles of a seat marker counts as the marker being taken.
    /// </summary>
    private const float KsSeatTakenRange = 0.4f;

    private bool _warnedMissingSeatMarkers;

    private enum KsBoardingState : byte
    {
        /// <summary>
        ///     Heading for, or leaving, the holding map. Nobody can be put aboard.
        /// </summary>
        Closed,

        /// <summary>
        ///     Waiting on the holding map. Whoever is put aboard sets it off.
        /// </summary>
        Idle,

        /// <summary>
        ///     On its way to the station.
        /// </summary>
        Open,

        /// <summary>
        ///     Docked at the station, and can still be kept there long enough to get off.
        /// </summary>
        Docked,
    }

    private bool KsOnDemandConfigured => _cfgManager.GetCVar(KsCCVars.ArrivalsOnDemand);

    /// <summary>
    ///     Sets up the holding map and a shuttle for every station that wants one.
    /// </summary>
    private void KsSetupOnDemandArrivals()
    {
        KsEnsureHoldingMap();

        var query = AllEntityQuery<StationArrivalsComponent>();
        while (query.MoveNext(out var stationUid, out var stationArrivalsComponent))
        {
            KsSetupOnDemandShuttle(stationUid, stationArrivalsComponent);
        }
    }

    private void KsDeleteOnDemandArrivals()
    {
        var query = AllEntityQuery<KsArrivalsHoldingMapComponent>();
        while (query.MoveNext(out var holdingMapUid, out _))
        {
            QueueDel(holdingMapUid);
        }
    }

    private Entity<KsArrivalsHoldingMapComponent> KsEnsureHoldingMap()
    {
        var query = AllEntityQuery<KsArrivalsHoldingMapComponent>();
        while (query.MoveNext(out var existingUid, out var existingComponent))
        {
            if (!TerminatingOrDeleted(existingUid))
                return (existingUid, existingComponent);
        }

        var mapUid = _mapSystem.CreateMap();
        _metaData.SetEntityName(mapUid, Loc.GetString("ks-arrivals-holding-map-name"));

        return (mapUid, EnsureComp<KsArrivalsHoldingMapComponent>(mapUid));
    }

    private void KsSetupOnDemandShuttle(EntityUid stationUid, StationArrivalsComponent stationArrivalsComponent)
    {
        if (!Deleted(stationArrivalsComponent.Shuttle))
            return;

        var holdingMap = KsEnsureHoldingMap();
        var holdingPosition = new Vector2(holdingMap.Comp.ShuttleCount * KsHoldingSpacing, 0f);

        if (!_loader.TryLoadGrid(
                Comp<MapComponent>(holdingMap).MapId,
                stationArrivalsComponent.ShuttlePath,
                out var shuttleGrid,
                offset: holdingPosition))
        {
            Log.Error($"Unable to load the arrivals shuttle {stationArrivalsComponent.ShuttlePath} for {ToPrettyString(stationUid)}.");
            return;
        }

        holdingMap.Comp.ShuttleCount++;

        var shuttleUid = shuttleGrid.Value.Owner;
        stationArrivalsComponent.Shuttle = shuttleUid;

        var arrivalsShuttleComponent = EnsureComp<ArrivalsShuttleComponent>(shuttleUid);
        arrivalsShuttleComponent.Station = stationUid;
        arrivalsShuttleComponent.FirstRun = false;

        var onDemandComponent = EnsureComp<KsArrivalsOnDemandComponent>(shuttleUid);
        onDemandComponent.HoldingMap = holdingMap;
        onDemandComponent.HoldingPosition = holdingPosition;

        // Back on the holding map, the shuttle should be ready to go again as soon as someone sits down.
        Comp<ShuttleComponent>(shuttleUid).FTLCooldownOverride = TimeSpan.FromSeconds(1);

        EnsureComp<ProtectedGridComponent>(stationUid);
    }

    private bool KsTryGetOnDemandShuttle(
        EntityUid? stationUid,
        out Entity<ArrivalsShuttleComponent, KsArrivalsOnDemandComponent, ShuttleComponent> shuttle)
    {
        shuttle = default;

        if (!TryComp<StationArrivalsComponent>(stationUid, out var stationArrivalsComponent))
            return false;

        var shuttleUid = stationArrivalsComponent.Shuttle;
        if (TerminatingOrDeleted(shuttleUid) ||
            !TryComp<ArrivalsShuttleComponent>(shuttleUid, out var arrivalsShuttleComponent) ||
            !TryComp<KsArrivalsOnDemandComponent>(shuttleUid, out var onDemandComponent) ||
            !TryComp<ShuttleComponent>(shuttleUid, out var shuttleComponent))
        {
            return false;
        }

        shuttle = (shuttleUid, arrivalsShuttleComponent, onDemandComponent, shuttleComponent);
        return true;
    }

    private KsBoardingState KsGetBoardingState(
        Entity<ArrivalsShuttleComponent, KsArrivalsOnDemandComponent, ShuttleComponent> shuttle)
    {
        var holdingMapUid = shuttle.Comp2.HoldingMap;
        var isOnHoldingMap = Transform(shuttle).MapUid == holdingMapUid;

        if (!_ftlQuery.TryComp(shuttle, out var ftlComponent))
        {
            if (isOnHoldingMap)
                return KsBoardingState.Idle;

            return KsGetDockedBoardingState(shuttle);
        }

        // The shuttle is bound for the holding map: it is either on its way, or has just got there.
        if (_transform.GetMap(ftlComponent.TargetCoordinates) == holdingMapUid)
        {
            return isOnHoldingMap && ftlComponent.State == FTLState.Cooldown
                ? KsBoardingState.Idle
                : KsBoardingState.Closed;
        }

        // Bound for the station. Once it has arrived the FTL component lingers for its (short) cooldown.
        if (ftlComponent.State == FTLState.Cooldown)
            return KsGetDockedBoardingState(shuttle);

        return KsBoardingState.Open;
    }

    private KsBoardingState KsGetDockedBoardingState(
        Entity<ArrivalsShuttleComponent, KsArrivalsOnDemandComponent, ShuttleComponent> shuttle)
    {
        return KsGetDockDeadline(shuttle.Comp2) - _timing.CurTime > KsBoardingCutoff
            ? KsBoardingState.Docked
            : KsBoardingState.Closed;
    }

    /// <summary>
    ///     The latest the shuttle can be kept at the station until, however many people board.
    /// </summary>
    private TimeSpan KsGetDockDeadline(KsArrivalsOnDemandComponent onDemandComponent)
    {
        return onDemandComponent.DockedAt + TimeSpan.FromSeconds(MathF.Max(KsMaxDockTime, KsDockTime));
    }

    /// <summary>
    ///     Keeps a docked shuttle at the station for at least the boarding time more, within its deadline.
    /// </summary>
    private void KsExtendDockTime(
        Entity<ArrivalsShuttleComponent, KsArrivalsOnDemandComponent, ShuttleComponent> shuttle)
    {
        var extendedTo = _timing.CurTime + TimeSpan.FromSeconds(KsBoardingTime);
        var deadline = KsGetDockDeadline(shuttle.Comp2);

        if (extendedTo > deadline)
            extendedTo = deadline;

        if (extendedTo <= shuttle.Comp1.NextTransfer)
            return;

        shuttle.Comp1.NextTransfer = extendedTo;

        // The departure timers aboard were set when it landed.
        if (TryComp<DeviceNetworkComponent>(shuttle, out var deviceNetworkComponent))
        {
            var payload = new NetworkPayload
            {
                [ShuttleTimerMasks.ShuttleMap] = shuttle.Owner,
                [ShuttleTimerMasks.ShuttleTime] = extendedTo - _timing.CurTime,
                [ShuttleTimerMasks.SourceMap] = Transform(shuttle).MapUid,
                [ShuttleTimerMasks.SourceTime] = extendedTo - _timing.CurTime,
                [ShuttleTimerMasks.Docked] = true
            };
            _deviceNetworkSystem.QueuePacket(shuttle, null, payload, deviceNetworkComponent.TransmitFrequency);
        }
    }

    /// <summary>
    ///     Puts a latejoiner on the on-demand arrivals shuttle of their station, and sends the shuttle off if it was
    ///         idle.
    /// </summary>
    /// <returns>False if they can't be put aboard, and should be spawned the ordinary way.</returns>
    private bool KsTrySpawnOnDemand(PlayerSpawningEvent ev)
    {
        if (!KsTryGetOnDemandShuttle(ev.Station, out var shuttle))
            return false;

        var boardingState = KsGetBoardingState(shuttle);
        if (boardingState == KsBoardingState.Closed)
            return false;

        // Don't strand them aboard a shuttle that has nowhere to go.
        if (boardingState == KsBoardingState.Idle && _station.GetLargestGrid(shuttle.Comp1.Station) == null)
            return false;

        if (!KsTryPickSeat(shuttle.Owner, out var spawnCoordinates, out var seatUid))
            return false;

        var mobUid = _stationSpawning.SpawnPlayerMob(
            spawnCoordinates,
            ev.Job,
            ev.HumanoidCharacterProfile,
            ev.Station);
        ev.SpawnResult = mobUid;

        EnsureComp<PendingClockInComponent>(mobUid);
        EnsureComp<AutoOrientComponent>(mobUid);

        if (ArrivalsGodmode)
            EnsureComp<GodmodeComponent>(mobUid);

        // Seated people stay on their feet when the shuttle jumps.
        if (seatUid != null)
            _buckleSystem.TryBuckle(mobUid, mobUid, seatUid.Value, popup: false);

        if (boardingState == KsBoardingState.Idle)
            KsDepartForStation(shuttle);
        else if (boardingState == KsBoardingState.Docked)
            KsExtendDockTime(shuttle);

        return true;
    }

    /// <summary>
    ///     Finds a free spot aboard: a seat marker nobody stands on, then any marker, then (for shuttles without
    ///         markers) a seat.
    /// </summary>
    private bool KsTryPickSeat(EntityUid shuttleUid, out EntityCoordinates coordinates, out EntityUid? seatUid)
    {
        coordinates = default;
        seatUid = null;

        var candidates = new List<EntityCoordinates>();

        var markerQuery = EntityQueryEnumerator<KsArrivalsSeatMarkerComponent, TransformComponent>();
        while (markerQuery.MoveNext(out _, out _, out var markerTransform))
        {
            if (markerTransform.GridUid == shuttleUid)
                candidates.Add(markerTransform.Coordinates);
        }

        if (candidates.Count == 0)
        {
            if (!_warnedMissingSeatMarkers)
            {
                Log.Warning($"Arrivals shuttle {ToPrettyString(shuttleUid)} has no {nameof(KsArrivalsSeatMarkerComponent)}; falling back to its seats.");
                _warnedMissingSeatMarkers = true;
            }

            var strapQuery = EntityQueryEnumerator<StrapComponent, TransformComponent>();
            while (strapQuery.MoveNext(out _, out _, out var strapTransform))
            {
                if (strapTransform.GridUid == shuttleUid && strapTransform.Anchored)
                    candidates.Add(strapTransform.Coordinates);
            }
        }

        if (candidates.Count == 0)
            return false;

        var free = new List<EntityCoordinates>();
        foreach (var candidate in candidates)
        {
            if (_entityLookupSystem.GetEntitiesInRange<MobStateComponent>(candidate, KsSeatTakenRange).Count == 0)
                free.Add(candidate);
        }

        // Everywhere is taken: stand with someone rather than turn a player away.
        coordinates = _random.Pick(free.Count > 0 ? free : candidates);

        foreach (var strap in _entityLookupSystem.GetEntitiesInRange<StrapComponent>(coordinates, KsSeatTakenRange))
        {
            if (strap.Comp.BuckledEntities.Count == 0)
            {
                seatUid = strap.Owner;
                break;
            }
        }

        return true;
    }

    private bool KsDepartForStation(
        Entity<ArrivalsShuttleComponent, KsArrivalsOnDemandComponent, ShuttleComponent> shuttle)
    {
        if (_ftlQuery.HasComp(shuttle))
            return false;

        var targetGrid = _station.GetLargestGrid(shuttle.Comp1.Station);
        if (targetGrid == null)
            return false;

        // No warm-up: the passenger shouldn't see the shuttle sit in the middle of nowhere.
        _shuttles.FTLToDock(shuttle, shuttle.Comp3, targetGrid.Value, startupTime: 0f);
        return true;
    }

    private void KsUpdateOnDemand()
    {
        var query = EntityQueryEnumerator<ArrivalsShuttleComponent, KsArrivalsOnDemandComponent, ShuttleComponent, TransformComponent>();
        var curTime = _timing.CurTime;

        while (query.MoveNext(out var shuttleUid, out var arrivalsShuttleComponent, out var onDemandComponent, out var shuttleComponent, out var shuttleTransform))
        {
            if (_ftlQuery.HasComp(shuttleUid))
                continue;

            var shuttle = (shuttleUid, arrivalsShuttleComponent, onDemandComponent, shuttleComponent);

            if (shuttleTransform.MapUid == onDemandComponent.HoldingMap)
            {
                // Someone sat down during the shuttle's brief cooldown after landing.
                if (KsHasPassengers(shuttleUid))
                    KsDepartForStation(shuttle);

                continue;
            }

            if (arrivalsShuttleComponent.NextTransfer > curTime)
                continue;

            if (TerminatingOrDeleted(onDemandComponent.HoldingMap))
            {
                Log.Error($"The holding map of arrivals shuttle {ToPrettyString(shuttleUid)} is gone.");
                arrivalsShuttleComponent.NextTransfer = curTime + TimeSpan.FromSeconds(KsDockTime);
                continue;
            }

            // The usual warm-up applies here, so everyone has time to get off.
            _shuttles.FTLToCoordinates(
                shuttleUid,
                shuttleComponent,
                new EntityCoordinates(onDemandComponent.HoldingMap, onDemandComponent.HoldingPosition),
                Angle.Zero);
        }
    }

    private bool KsHasPassengers(EntityUid shuttleUid)
    {
        var query = EntityQueryEnumerator<PendingClockInComponent, TransformComponent>();
        while (query.MoveNext(out _, out _, out var transform))
        {
            if (transform.GridUid == shuttleUid)
                return true;
        }

        return false;
    }

    private float KsDockTime => _cfgManager.GetCVar(KsCCVars.ArrivalsOnDemandDockTime);

    private float KsBoardingTime => _cfgManager.GetCVar(KsCCVars.ArrivalsOnDemandBoardingTime);

    private float KsMaxDockTime => _cfgManager.GetCVar(KsCCVars.ArrivalsOnDemandMaxDockTime);

    /// <summary>
    ///     Starts the dock timer when an on-demand shuttle lands at the station.
    /// </summary>
    /// <returns>True if the shuttle is at the station, and its timers should be sent.</returns>
    private bool KsOnDemandDocked(
        Entity<ArrivalsShuttleComponent, KsArrivalsOnDemandComponent> shuttle,
        EntityUid arrivedMapUid)
    {
        if (arrivedMapUid == shuttle.Comp2.HoldingMap)
            return false;

        shuttle.Comp2.DockedAt = _timing.CurTime;
        shuttle.Comp1.NextTransfer = shuttle.Comp2.DockedAt + TimeSpan.FromSeconds(KsDockTime);
        return true;
    }

    private bool KsIsOnDemandPassenger(EntityUid mobUid)
    {
        return _pendingQuery.HasComp(mobUid) &&
               Transform(mobUid).GridUid is { } gridUid &&
               _onDemandQuery.HasComp(gridUid);
    }
}
