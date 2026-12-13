using Content.Server._KS14.Extraction.Exits;
using Content.Server._KS14.Extraction.Generation.Exits;
using Content.Shared._KS14.Extraction.Deployment;
using Content.Shared._KS14.Extraction.Exits;
using Content.Shared._KS14.Extraction.Themes;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Extraction.Generation;

// The raid's exits: which kind stands on each extraction tile, drawn before the dungeon (the kinds that are rooms are
// asked of it) and put on the tiles the layout picked.
public sealed partial class KsRaidGenerationJob
{
    /// <summary>
    ///     One prototype per extraction tile, the theme's mix drawn on a stream of its own, so one seed gives one mix and
    ///         the layout's draws do not move; those whose kind is a room first. Empty if the rule names no point.
    /// </summary>
    private List<EntProtoId> DrawExits(KsRaidThemePrototype theme, int seed)
    {
        if (_extractionPoint is not { } extractionPoint)
            return new List<EntProtoId>();

        var assigned = KsRaidExitMixer.Assign(theme.Exits, theme.ExtractionCount, extractionPoint, StageRandom(seed, ExitSalt));
        return KsRaidExitMixer.RoomKindsFirst(theme.Exits, assigned);
    }

    /// <summary>
    ///     An extraction point on each extraction tile: the entity of the room on the first
    ///         <see cref="KsRaidMapComponent.RoomExitCount"/> (its map's own), else the exit's prototype; the rule's plain
    ///         one for a room kind whose room was not placed (the last attempt goes on without it).
    /// </summary>
    private void SpawnExtractionPoints(
        KsRaidMapComponent raidMapComponent,
        Entity<MapGridComponent> grid,
        List<EntProtoId> exits,
        KsRaidThemePrototype theme)
    {
        if (_extractionPoint is not { } extractionPoint)
            return;

        var tiles = raidMapComponent.ExtractionTiles;
        for (var index = 0; index < tiles.Count; index++)
        {
            if (index < raidMapComponent.RoomExitCount)
            {
                if (FindRoomExitPoint(grid, tiles[index]) is { } roomPoint)
                    raidMapComponent.ExtractionPoints.Add(roomPoint);
                else
                    _sawmill.Error($"Raid map for theme {_themeId} (seed {_seed}): no extraction point stands on exit room tile {tiles[index]}");

                continue;
            }

            var prototype = KsRaidExitMixer.GetRoom(theme.Exits, exits[index]) == null ? exits[index] : extractionPoint;
            var coordinates = _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, tiles[index]);
            raidMapComponent.ExtractionPoints.Add(_entityManager.SpawnAtPosition(prototype, coordinates));
        }

        SpendRetiredExitRooms(raidMapComponent, grid);
    }

    /// <summary>
    ///     The pods of an exit room that is no exit (<see cref="KsRaidMapComponent.RetiredExitRooms"/>) are spent: an
    ///         empty bay, not a live extraction point the raid did not count.
    /// </summary>
    private void SpendRetiredExitRooms(KsRaidMapComponent raidMapComponent, Entity<MapGridComponent> grid)
    {
        if (raidMapComponent.RetiredExitRooms.Count == 0)
            return;

        var spendSystem = _entityManager.System<KsEscapePodBaySpendSystem>();
        var query = _entityManager.AllEntityQueryEnumerator<KsEscapePodBayComponent, TransformComponent>();
        while (query.MoveNext(out var bayUid, out var bayComponent, out var transformComponent))
        {
            if (transformComponent.ParentUid != grid.Owner)
                continue;

            var tile = _mapSystem.CoordinatesToTile(grid.Owner, grid.Comp, transformComponent.Coordinates);
            if (raidMapComponent.RetiredExitRooms.Exists(roomIndex => raidMapComponent.Rooms[roomIndex].Tiles.Contains(tile)))
                spendSystem.SpendBay((bayUid, bayComponent));
        }
    }

    private EntityUid? FindRoomExitPoint(Entity<MapGridComponent> grid, Vector2i tile)
    {
        // The raid's map is paused until it is initialised, which the plain enumerator skips.
        var query = _entityManager.AllEntityQueryEnumerator<KsExtractionPointComponent, TransformComponent>();
        while (query.MoveNext(out var pointUid, out _, out var transformComponent))
        {
            if (transformComponent.ParentUid == grid.Owner && _mapSystem.CoordinatesToTile(grid.Owner, grid.Comp, transformComponent.Coordinates) == tile)
                return pointUid;
        }

        return null;
    }
}
