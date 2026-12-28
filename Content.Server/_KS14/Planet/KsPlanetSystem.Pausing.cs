using Content.Server.Shuttles.Events;
using Content.Shared.Shuttles.Components;
using Content.Shared.Station.Components;

namespace Content.Server._KS14.Planet;

/// <summary>
///     A planet nobody is on is paused, so that whatever was left there (mobs above all, whose AI never sleeps by
///         itself) costs nothing until someone comes back.
/// </summary>
public sealed partial class KsPlanetSystem
{
    [Dependency] private EntityQuery<StationMemberComponent> _stationMemberQuery = default!;

    /// <summary>
    ///     Planets running with nobody on them, and when each is next looked at to pause it.
    /// </summary>
    private readonly Dictionary<EntityUid, TimeSpan> _pauseChecks = new();

    private readonly List<EntityUid> _duePauseChecks = new();

    /// <summary>
    ///     How long an empty planet that couldn't be paused, or has just been woken, runs before it is looked at again.
    /// </summary>
    private static readonly TimeSpan PauseCheckDelay = TimeSpan.FromSeconds(2);

    private void UpdatePauseChecks()
    {
        if (_pauseChecks.Count == 0)
            return;

        _duePauseChecks.Clear();

        foreach (var (planet, due) in _pauseChecks)
        {
            if (due <= _timing.CurTime)
                _duePauseChecks.Add(planet);
        }

        foreach (var planet in _duePauseChecks)
        {
            _pauseChecks.Remove(planet);

            // One somebody is on is looked at once they leave.
            if (!_active.Contains(planet) && _dataQuery.TryComp(planet, out var data))
                TryPauseEmpty((planet, data));
        }
    }

    /// <summary>
    ///     Pauses a planet if nothing needs it: it is past round start, has nothing streamed in or being built, no shuttle
    ///         is flying to or from it, and it holds no station, which must keep running even with only ghosts watching.
    ///         If something does need it for now, it is looked at again later.
    /// </summary>
    private void TryPauseEmpty(Entity<KsPlanetDataComponent> planet)
    {
        var data = planet.Comp;

        if (!(data.PauseWhenEmpty ?? ProtoMan.Index(data.Prototype).PauseWhenEmpty) ||
            !_map.IsInitialized(planet.Owner) ||
            _map.IsPaused(planet.Owner))
        {
            return;
        }

        // A ruin left half built is otherwise only looked at with somebody about.
        if (data.BuildingRuins.Count > 0 && data.Terrain is { } terrain && _gridQuery.TryComp(planet, out var grid))
            FinishRuins((planet, data, grid), terrain);

        if (data.Building.Count > 0 ||
            data.Loaded.Count > 0 ||
            data.BuildingRuins.Count > 0 ||
            HoldsStation(planet) ||
            HasShuttleInFlight(planet))
        {
            _pauseChecks[planet] = _timing.CurTime + PauseCheckDelay;
            return;
        }

        _map.SetPaused(planet.Owner, true);
        data.PausedEmpty = true;
        Log.Debug($"Paused empty planet {ToPrettyString(planet)}");
    }

    /// <summary>
    ///     Unpauses a planet this system paused. One an admin paused is left alone.
    /// </summary>
    private void Unpause(Entity<KsPlanetDataComponent> planet)
    {
        if (!planet.Comp.PausedEmpty)
            return;

        planet.Comp.PausedEmpty = false;
        _map.SetPaused(planet.Owner, false);
        Log.Debug($"Unpaused planet {ToPrettyString(planet)}");
    }

    private bool HoldsStation(EntityUid planet)
    {
        foreach (var grid in _map.GetAllGrids(Transform(planet).MapID))
        {
            if (_stationMemberQuery.HasComp(grid))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Whether a shuttle is on its way to the planet, or still leaving or settling on it: paused, it would never finish.
    /// </summary>
    private bool HasShuttleInFlight(EntityUid planet)
    {
        var query = EntityQueryEnumerator<FTLComponent, TransformComponent>();

        while (query.MoveNext(out _, out var ftlComponent, out var transformComponent))
        {
            if (transformComponent.MapUid == planet || _transform.GetMap(ftlComponent.TargetCoordinates) == planet)
                return true;
        }

        return false;
    }

    /// <summary>
    ///     A shuttle on its way to a paused planet, crewed or not, wakes it to land.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnFTLStarted(ref FTLStartedEvent args)
    {
        if (_transform.GetMap(args.TargetCoordinates) is not { } map || !_dataQuery.TryComp(map, out var data))
            return;

        Unpause((map, data));
        _pauseChecks[map] = _timing.CurTime + PauseCheckDelay;
    }

    /// <summary>
    ///     Landing unpauses the map by itself, whoever paused it. With nobody aboard, nothing else would pause it again.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnFTLCompleted(ref FTLCompletedEvent args)
    {
        if (!_dataQuery.TryComp(args.MapUid, out var data))
            return;

        data.PausedEmpty = false;
        _pauseChecks[args.MapUid] = _timing.CurTime + PauseCheckDelay;
    }
}
