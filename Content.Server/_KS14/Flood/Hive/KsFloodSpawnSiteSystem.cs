using Content.Server._KS14.SpawnPicker;
using Content.Server.Station.Components;
using Content.Server.Station.Systems;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared.Station.Components;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Flood.Hive;

/// <summary>
/// Where an outbreak may begin: what the Flood tells <see cref="KsSpawnPickerSystem"/>.
/// </summary>
public sealed partial class KsFloodSpawnSiteSystem : EntitySystem
{
    [Dependency] private KsSpawnPickerSystem _spawnPickerSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private StationSystem _stationSystem = default!;

    public bool TryPick(
        Entity<MapGridComponent> grid,
        KsSpawnPickerSettings settings,
        out KsSpawnPick pick,
        bool lastResort = false)
        => _spawnPickerSystem.TryPick(grid, GetRequest(grid, settings), out pick, lastResort: lastResort);

    public KsSpawnRefusal? Check(Entity<MapGridComponent> grid, Vector2i tile, KsSpawnPickerSettings settings, KsSpawnRules rules)
        => _spawnPickerSystem.Check(grid, tile, GetRequest(grid, settings), rules);

    /// <summary>
    /// The station grid an entity is on, or else the main grid of a station, for something that has strayed off.
    /// </summary>
    public Entity<MapGridComponent>? GetStationGrid(EntityUid uid)
    {
        var gridUid = Transform(uid).GridUid;
        if (!HasComp<StationMemberComponent>(gridUid))
        {
            gridUid = null;
            var query = EntityQueryEnumerator<StationEventEligibleComponent, StationDataComponent>();
            if (query.MoveNext(out var stationUid, out _, out var stationDataComponent))
                gridUid = _stationSystem.GetLargestGrid((stationUid, stationDataComponent));
        }

        return TryComp<MapGridComponent>(gridUid, out var gridComponent) ? (gridUid.Value, gridComponent) : null;
    }

    /// <summary>
    /// Moves a spawner the picker placed, if crew have made its place unfair since. It stays where it is if nowhere
    /// else passes: the scout is only a view, and placing the overseer is checked again.
    /// </summary>
    public void Reconsider(Entity<KsFloodScoutRoleComponent> entity)
    {
        if (!entity.Comp.Relocatable || Transform(entity).GridUid is not { } gridUid ||
            !TryComp<MapGridComponent>(gridUid, out var gridComponent))
            return;

        Entity<MapGridComponent> grid = (gridUid, gridComponent);
        var tile = _mapSystem.TileIndicesFor(gridUid, gridComponent, Transform(entity).Coordinates);
        var rules = KsSpawnPickerSystem.GetRules(entity.Comp.Site, KsSpawnTier.Full);
        if (Check(grid, tile, entity.Comp.Site, rules) != null && TryPick(grid, entity.Comp.Site, out var pick))
            _transformSystem.SetCoordinates(entity, pick.Coordinates);
    }

    private KsSpawnRequest GetRequest(Entity<MapGridComponent> grid, KsSpawnPickerSettings settings)
    {
        var suggestions = new List<Vector2i>();
        var query = EntityQueryEnumerator<KsFloodSpawnSuggestionComponent, TransformComponent>();
        while (query.MoveNext(out _, out _, out var transformComponent))
        {
            if (transformComponent.GridUid == grid.Owner)
                suggestions.Add(_mapSystem.TileIndicesFor(grid.Owner, grid.Comp, transformComponent.Coordinates));
        }

        return new KsSpawnRequest(settings, uid => !HasComp<KsFloodFormComponent>(uid), suggestions);
    }
}
