using Content.Shared._KS14.Arrivals;
using Content.Shared.Buckle.Components;
using Content.Shared.Mobs.Components;
using Robust.Shared.Map;
using Robust.Shared.Random;

namespace Content.Server._KS14.Arrivals;

/// <summary>
///     Picks where aboard an arrivals shuttle someone spawns.
/// </summary>
public sealed partial class KsArrivalsSeatSystem : EntitySystem
{
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;

    /// <summary>
    ///     Within this many tiles of a seat marker counts as the marker being taken.
    /// </summary>
    private const float SeatTakenRange = 0.4f;

    private bool _warnedMissingSeatMarkers;

    /// <summary>
    ///     Finds a free spot aboard: a seat marker nobody stands on, then any marker, then (for shuttles without
    ///         markers) a seat.
    /// </summary>
    /// <param name="seatUid">The empty seat at the spot, if there is one.</param>
    public bool TryPickSeat(EntityUid shuttleUid, out EntityCoordinates coordinates, out EntityUid? seatUid)
    {
        coordinates = default;
        seatUid = null;

        var candidates = GetSeatMarkers(shuttleUid);
        if (candidates.Count == 0)
        {
            if (!_warnedMissingSeatMarkers)
            {
                Log.Warning($"Arrivals shuttle {ToPrettyString(shuttleUid)} has no {nameof(KsArrivalsSeatMarkerComponent)}; falling back to its seats.");
                _warnedMissingSeatMarkers = true;
            }

            candidates = GetSeats(shuttleUid);
        }

        if (candidates.Count == 0)
            return false;

        var free = new List<EntityCoordinates>();
        foreach (var candidate in candidates)
        {
            if (_entityLookupSystem.GetEntitiesInRange<MobStateComponent>(candidate, SeatTakenRange).Count == 0)
                free.Add(candidate);
        }

        // Everywhere is taken: stand with someone rather than turn a player away.
        coordinates = _random.Pick(free.Count > 0 ? free : candidates);
        seatUid = GetEmptySeat(coordinates);
        return true;
    }

    private List<EntityCoordinates> GetSeatMarkers(EntityUid shuttleUid)
    {
        var markers = new List<EntityCoordinates>();
        var query = EntityQueryEnumerator<KsArrivalsSeatMarkerComponent, TransformComponent>();
        while (query.MoveNext(out _, out var transformComponent))
        {
            if (transformComponent.GridUid == shuttleUid)
                markers.Add(transformComponent.Coordinates);
        }

        return markers;
    }

    private List<EntityCoordinates> GetSeats(EntityUid shuttleUid)
    {
        var seats = new List<EntityCoordinates>();
        var query = EntityQueryEnumerator<StrapComponent, TransformComponent>();
        while (query.MoveNext(out _, out var transformComponent))
        {
            if (transformComponent.GridUid == shuttleUid && transformComponent.Anchored)
                seats.Add(transformComponent.Coordinates);
        }

        return seats;
    }

    private EntityUid? GetEmptySeat(EntityCoordinates coordinates)
    {
        foreach (var strap in _entityLookupSystem.GetEntitiesInRange<StrapComponent>(coordinates, SeatTakenRange))
        {
            if (strap.Comp.BuckledEntities.Count == 0)
                return strap.Owner;
        }

        return null;
    }
}
