using Content.Server.Shuttles.Events;
using Content.Shared.Station.Components;

namespace Content.Server._KS14.Planet;

/// <summary>
///     A planet nobody is on is paused, so that whatever was left there (mobs above all, whose AI never sleeps by
///         itself) costs nothing until someone comes back.
/// </summary>
public sealed partial class KsPlanetSystem
{
    [Dependency] private EntityQuery<StationMemberComponent> _stationMemberQuery = default!;

    private void InitializePausing()
    {
        SubscribeLocalEvent<FTLStartedEvent>(OnFTLStarted);
    }

    /// <summary>
    ///     Pauses a planet if nothing needs it: it is past round start, has nothing streamed in or being built, and holds
    ///         no station, which must keep running even with only ghosts watching.
    /// </summary>
    private void TryPauseEmpty(Entity<KsPlanetDataComponent> planet)
    {
        var data = planet.Comp;

        if (data.PausedEmpty ||
            !_proto.Index(data.Prototype).PauseWhenEmpty ||
            !_map.IsInitialized(planet.Owner) ||
            _map.IsPaused(planet.Owner) ||
            data.Generator != null ||
            data.Job != null ||
            data.Loaded.Count > 0 ||
            data.BuildingRuins.Count > 0 ||
            HoldsStation(planet))
        {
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
    ///     A shuttle on its way to a paused planet, crewed or not, wakes it to land.
    /// </summary>
    private void OnFTLStarted(ref FTLStartedEvent args)
    {
        if (_transform.GetMap(args.TargetCoordinates) is { } map && _dataQuery.TryComp(map, out var data))
            Unpause((map, data));
    }
}
