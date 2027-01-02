using Content.Server.Shuttles.Components;
using Content.Server.Shuttles.Systems;
using Content.Server.Station.Systems;
using Content.Shared.Buckle;
using Content.Shared.Shuttles.Components;
using Content.Shared.Shuttles.Systems;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Arrivals;

/// <summary>
///     Puts latejoiners and returners aboard their station's on-demand arrivals shuttle, while it can still take them.
/// </summary>
public sealed partial class KsArrivalsBoardingSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private ArrivalsSystem _arrivalsSystem = default!;
    [Dependency] private KsArrivalsSeatSystem _seatSystem = default!;
    [Dependency] private KsOnDemandArrivalsSystem _onDemandArrivalsSystem = default!;
    [Dependency] private SharedBuckleSystem _buckleSystem = default!;
    [Dependency] private SharedPhysicsSystem _physicsSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private StationSpawningSystem _stationSpawningSystem = default!;
    [Dependency] private StationSystem _stationSystem = default!;

    [Dependency] private EntityQuery<FTLComponent> _ftlQuery = default!;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;

    /// <summary>
    ///     A docked shuttle that can't be kept at the station for longer than this takes no more passengers. They would
    ///         be thrown off it again.
    /// </summary>
    public static readonly TimeSpan BoardingCutoff = TimeSpan.FromSeconds(6);

    private enum BoardingState : byte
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

    /// <summary>
    ///     A place aboard a shuttle that can still take someone.
    /// </summary>
    private readonly record struct BoardingSpot(
        Entity<ArrivalsShuttleComponent, KsArrivalsOnDemandComponent, ShuttleComponent> Shuttle,
        BoardingState State,
        EntityCoordinates Coordinates,
        EntityUid? SeatUid);

    /// <summary>
    ///     Puts a latejoiner on the on-demand arrivals shuttle of their station, and sends the shuttle off if it was
    ///         idle.
    /// </summary>
    /// <returns>False if they can't be put aboard, and should be spawned the ordinary way.</returns>
    public bool TrySpawnAboard(PlayerSpawningEvent ev)
    {
        if (!TryFindSpot(ev.Station, out var spot))
            return false;

        var mobUid = _stationSpawningSystem.SpawnPlayerMob(
            spot.Coordinates,
            ev.Job,
            ev.HumanoidCharacterProfile,
            ev.Station);
        ev.SpawnResult = mobUid;

        SeatAndSendOff(mobUid, spot, rollsLateJoinAntag: true);
        return true;
    }

    /// <summary>
    ///     As <see cref="TrySpawnAboard"/>, but for a body that already exists, which gets no late-join antag roll.
    /// </summary>
    public bool TryBoard(EntityUid bodyUid, EntityUid stationUid)
    {
        if (!TryFindSpot(stationUid, out var spot))
            return false;

        _transformSystem.SetCoordinates(bodyUid, spot.Coordinates);

        // A sleeping body keeps the contacts of where it was.
        if (_physicsQuery.TryComp(bodyUid, out var physicsComponent))
            _physicsSystem.WakeBody(bodyUid, body: physicsComponent);

        SeatAndSendOff(bodyUid, spot, rollsLateJoinAntag: false);
        return true;
    }

    private bool TryFindSpot(EntityUid? stationUid, out BoardingSpot spot)
    {
        spot = default;

        if (!_onDemandArrivalsSystem.TryGetShuttle(stationUid, out var shuttle))
            return false;

        var boardingState = GetBoardingState(shuttle);
        if (boardingState == BoardingState.Closed)
            return false;

        // Don't strand them aboard a shuttle that has nowhere to go.
        if (boardingState == BoardingState.Idle && _stationSystem.GetLargestGrid(shuttle.Comp1.Station) == null)
            return false;

        if (!_seatSystem.TryPickSeat(shuttle.Owner, out var coordinates, out var seatUid))
            return false;

        spot = new BoardingSpot(shuttle, boardingState, coordinates, seatUid);
        return true;
    }

    private void SeatAndSendOff(EntityUid mobUid, BoardingSpot spot, bool rollsLateJoinAntag)
    {
        // Before departing: a shuttle still cooling down is relaunched for whoever holds a coupon aboard.
        _arrivalsSystem.KsHoldForArrival(mobUid, rollsLateJoinAntag);

        // Seated people stay on their feet when the shuttle jumps.
        if (spot.SeatUid is { } seatUid)
            _buckleSystem.TryBuckle(mobUid, mobUid, seatUid, popup: false);

        if (spot.State == BoardingState.Idle)
            _onDemandArrivalsSystem.TryDepartForStation(spot.Shuttle);
        else if (spot.State == BoardingState.Docked)
            _onDemandArrivalsSystem.ExtendDockTime(spot.Shuttle);
    }

    private BoardingState GetBoardingState(
        Entity<ArrivalsShuttleComponent, KsArrivalsOnDemandComponent, ShuttleComponent> shuttle)
    {
        var holdingMapUid = shuttle.Comp2.HoldingMap;
        var isOnHoldingMap = Transform(shuttle).MapUid == holdingMapUid;

        if (!_ftlQuery.TryComp(shuttle, out var ftlComponent))
        {
            if (isOnHoldingMap)
                return BoardingState.Idle;

            return GetDockedBoardingState(shuttle);
        }

        // The shuttle is bound for the holding map: it is either on its way, or has just got there.
        if (_transformSystem.GetMap(ftlComponent.TargetCoordinates) == holdingMapUid)
        {
            return isOnHoldingMap && ftlComponent.State == FTLState.Cooldown
                ? BoardingState.Idle
                : BoardingState.Closed;
        }

        // Bound for the station. Once it has arrived the FTL component lingers for its (short) cooldown.
        if (ftlComponent.State == FTLState.Cooldown)
            return GetDockedBoardingState(shuttle);

        return BoardingState.Open;
    }

    private BoardingState GetDockedBoardingState(
        Entity<ArrivalsShuttleComponent, KsArrivalsOnDemandComponent, ShuttleComponent> shuttle)
    {
        return _onDemandArrivalsSystem.GetDockDeadline(shuttle.Comp2) - _gameTiming.CurTime > BoardingCutoff
            ? BoardingState.Docked
            : BoardingState.Closed;
    }
}
