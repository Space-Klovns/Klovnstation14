using System.Numerics;
using Content.Server.DeviceNetwork.Systems;
using Content.Server.Screens.Components;
using Content.Server.Shuttles.Components;
using Content.Server.Shuttles.Systems;
using Content.Server.Station.Systems;
using Content.Shared._KS14.CCVar;
using Content.Shared.DeviceNetwork;
using Content.Shared.DeviceNetwork.Components;
using Content.Shared.Shuttles.Components;
using Content.Shared.Tiles;
using Robust.Shared.Configuration;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Arrivals;

/// <summary>
///     Arrivals without a terminal. The shuttle idles on an empty holding map. A latejoiner spawns on a seat marker aboard
///         it (<see cref="KsArrivalsBoardingSystem"/>), and the shuttle leaves for the station at once, already in
///         hyperspace by the time they have a screen. It then behaves like the terminal shuttle: docks, waits, and returns
///         (to the holding map this time).
/// </summary>
/// <remarks>
///     <see cref="ArrivalsSystem"/> still decides whether there are arrivals at all, and calls in here where the two
///         kinds differ.
/// </remarks>
public sealed partial class KsOnDemandArrivalsSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private DeviceNetworkSystem _deviceNetworkSystem = default!;
    [Dependency] private MapLoaderSystem _mapLoaderSystem = default!;
    [Dependency] private MetaDataSystem _metaDataSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private ShuttleSystem _shuttleSystem = default!;
    [Dependency] private StationSystem _stationSystem = default!;

    [Dependency] private EntityQuery<FTLComponent> _ftlQuery = default!;
    [Dependency] private EntityQuery<KsArrivalsOnDemandComponent> _onDemandQuery = default!;
    [Dependency] private EntityQuery<PendingClockInComponent> _pendingQuery = default!;

    /// <summary>
    ///     How far apart shuttles of different stations are parked on the holding map.
    /// </summary>
    private const float HoldingSpacing = 200f;

    /// <summary>
    ///     Whether arrivals are to be of this kind.
    /// </summary>
    public bool IsConfigured => _configurationManager.GetCVar(KsCCVars.ArrivalsOnDemand);

    private float DockTime => _configurationManager.GetCVar(KsCCVars.ArrivalsOnDemandDockTime);

    private float BoardingTime => _configurationManager.GetCVar(KsCCVars.ArrivalsOnDemandBoardingTime);

    private float MaxDockTime => _configurationManager.GetCVar(KsCCVars.ArrivalsOnDemandMaxDockTime);

    public override void Initialize()
    {
        base.Initialize();

        UpdatesBefore.Add(typeof(ArrivalsSystem));
    }

    /// <summary>
    ///     Sets up the holding map and a shuttle for every station that wants one.
    /// </summary>
    public void SetUpArrivals()
    {
        EnsureHoldingMap();

        var query = AllEntityQuery<StationArrivalsComponent>();
        while (query.MoveNext(out var stationUid, out var stationArrivalsComponent))
        {
            SetUpShuttle(stationUid, stationArrivalsComponent);
        }
    }

    public void DeleteHoldingMaps()
    {
        var query = AllEntityQuery<KsArrivalsHoldingMapComponent>();
        while (query.MoveNext(out var holdingMapUid, out _))
        {
            QueueDel(holdingMapUid);
        }
    }

    private Entity<KsArrivalsHoldingMapComponent> EnsureHoldingMap()
    {
        var query = AllEntityQuery<KsArrivalsHoldingMapComponent>();
        while (query.MoveNext(out var existingUid, out var existingComponent))
        {
            if (!TerminatingOrDeleted(existingUid))
                return (existingUid, existingComponent);
        }

        var mapUid = _mapSystem.CreateMap();
        _metaDataSystem.SetEntityName(mapUid, Loc.GetString("ks-arrivals-holding-map-name"));

        return (mapUid, EnsureComp<KsArrivalsHoldingMapComponent>(mapUid));
    }

    public void SetUpShuttle(EntityUid stationUid, StationArrivalsComponent stationArrivalsComponent)
    {
        if (!Deleted(stationArrivalsComponent.Shuttle))
            return;

        var holdingMap = EnsureHoldingMap();
        var holdingPosition = new Vector2(holdingMap.Comp.ShuttleCount * HoldingSpacing, 0f);

        if (!_mapLoaderSystem.TryLoadGrid(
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

    /// <summary>
    ///     The on-demand shuttle of a station, if it has one.
    /// </summary>
    public bool TryGetShuttle(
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

    /// <summary>
    ///     Sends an idle shuttle to its station.
    /// </summary>
    public bool TryDepartForStation(
        Entity<ArrivalsShuttleComponent, KsArrivalsOnDemandComponent, ShuttleComponent> shuttle)
    {
        if (_ftlQuery.HasComp(shuttle))
            return false;

        var targetGrid = _stationSystem.GetLargestGrid(shuttle.Comp1.Station);
        if (targetGrid == null)
            return false;

        // No warm-up: the passenger shouldn't see the shuttle sit in the middle of nowhere.
        _shuttleSystem.FTLToDock(shuttle, shuttle.Comp3, targetGrid.Value, startupTime: 0f);
        return true;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<ArrivalsShuttleComponent, KsArrivalsOnDemandComponent, ShuttleComponent, TransformComponent>();
        var curTime = _gameTiming.CurTime;

        while (query.MoveNext(out var shuttleUid, out var arrivalsShuttleComponent, out var onDemandComponent, out var shuttleComponent, out var shuttleTransform))
        {
            if (_ftlQuery.HasComp(shuttleUid))
                continue;

            var shuttle = (shuttleUid, arrivalsShuttleComponent, onDemandComponent, shuttleComponent);

            if (shuttleTransform.MapUid == onDemandComponent.HoldingMap)
            {
                // Someone sat down during the shuttle's brief cooldown after landing.
                if (HasPassengers(shuttleUid))
                    TryDepartForStation(shuttle);

                continue;
            }

            if (arrivalsShuttleComponent.NextTransfer > curTime)
                continue;

            if (TerminatingOrDeleted(onDemandComponent.HoldingMap))
            {
                Log.Error($"The holding map of arrivals shuttle {ToPrettyString(shuttleUid)} is gone.");
                arrivalsShuttleComponent.NextTransfer = curTime + TimeSpan.FromSeconds(DockTime);
                continue;
            }

            // The usual warm-up applies here, so everyone has time to get off.
            _shuttleSystem.FTLToCoordinates(
                shuttleUid,
                shuttleComponent,
                new EntityCoordinates(onDemandComponent.HoldingMap, onDemandComponent.HoldingPosition),
                Angle.Zero);
        }
    }

    private bool HasPassengers(EntityUid shuttleUid)
    {
        var query = EntityQueryEnumerator<PendingClockInComponent, TransformComponent>();
        while (query.MoveNext(out _, out _, out var transform))
        {
            if (transform.GridUid == shuttleUid)
                return true;
        }

        return false;
    }

    /// <summary>
    ///     The latest the shuttle can be kept at the station until, however many people board.
    /// </summary>
    public TimeSpan GetDockDeadline(KsArrivalsOnDemandComponent onDemandComponent)
    {
        return onDemandComponent.DockedAt + TimeSpan.FromSeconds(MathF.Max(MaxDockTime, DockTime));
    }

    /// <summary>
    ///     Keeps a docked shuttle at the station for at least the boarding time more, within its deadline.
    /// </summary>
    public void ExtendDockTime(
        Entity<ArrivalsShuttleComponent, KsArrivalsOnDemandComponent, ShuttleComponent> shuttle)
    {
        var extendedTo = _gameTiming.CurTime + TimeSpan.FromSeconds(BoardingTime);
        var deadline = GetDockDeadline(shuttle.Comp2);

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
                [ShuttleTimerMasks.ShuttleTime] = extendedTo - _gameTiming.CurTime,
                [ShuttleTimerMasks.SourceMap] = Transform(shuttle).MapUid,
                [ShuttleTimerMasks.SourceTime] = extendedTo - _gameTiming.CurTime,
                [ShuttleTimerMasks.Docked] = true
            };
            _deviceNetworkSystem.QueuePacket(shuttle, null, payload, deviceNetworkComponent.TransmitFrequency);
        }
    }

    /// <summary>
    ///     Starts the dock timer when an on-demand shuttle lands at the station.
    /// </summary>
    /// <returns>True if the shuttle is at the station, and its timers should be sent.</returns>
    public bool TryStartDockTimer(
        Entity<ArrivalsShuttleComponent, KsArrivalsOnDemandComponent> shuttle,
        EntityUid arrivedMapUid)
    {
        if (arrivedMapUid == shuttle.Comp2.HoldingMap)
            return false;

        shuttle.Comp2.DockedAt = _gameTiming.CurTime;
        shuttle.Comp1.NextTransfer = shuttle.Comp2.DockedAt + TimeSpan.FromSeconds(DockTime);
        return true;
    }

    public bool IsPassenger(EntityUid mobUid)
    {
        return _pendingQuery.HasComp(mobUid) &&
               Transform(mobUid).GridUid is { } gridUid &&
               _onDemandQuery.HasComp(gridUid);
    }
}
