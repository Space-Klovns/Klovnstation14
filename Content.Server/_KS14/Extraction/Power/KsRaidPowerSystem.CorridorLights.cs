using System.Linq;
using Content.Server._KS14.Extraction.Generation;
using Content.Shared._KS14.Extraction;
using Content.Shared.EntityTable;
using Content.Shared._KS14.Extraction.Themes;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Extraction.Power;

public sealed partial class KsRaidPowerSystem
{
    [Dependency] private EntityTableSystem _entityTableSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    /// <summary>
    ///     Mounts the zones' <see cref="KsRaidZone.CorridorLights"/> on corridor floor (not lattice) beside a wall (not
    ///         void: <see cref="KsRaidTileSystem.TryGetWallSide"/>), facing away from it,
    ///         no two of a zone closer than its <see cref="KsRaidZone.CorridorLightSpacing"/>. Corridor tiles are the free
    ///         tiles in no room and no door, outside the core's square. Run after <see cref="TryPower"/>: the lights
    ///         are bus loads themselves, so they are fed whatever their zone, and go out with the plant. Returns how many
    ///         lights were placed; none for a theme without power. Their tiles are kept in
    ///         <see cref="KsRaidPowerComponent.CorridorLightTiles"/>.
    /// </summary>
    public int PlaceCorridorLights(
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        KsRaidThemePrototype theme,
        System.Random random)
    {
        if (theme.Power == null || !theme.Zones.Exists(zone => zone.CorridorLights != null))
            return 0;

        var tiles = _raidTileSystem.ClassifyTiles(grid);
        var zoneOfTile = _raidTileSystem.GetZoneOfTiles(raidMap.Comp, grid);

        var roomTiles = new HashSet<Vector2i>();
        foreach (var room in raidMap.Comp.Rooms)
        {
            roomTiles.UnionWith(room.Tiles);
        }

        // A breach's island and edge are no corridor, though no room holds them any more.
        var reserved = _raidReservations.Collect(raidMap, KsRaidReserve.Hazards, KsRaidReserve.Insertions, KsRaidReserve.Extractions);

        // A room that takes no lights keeps them off its door too: a doorway left without a door is corridor floor.
        KsRaidTileSystem.ReserveRoomsWithout(raidMap.Comp, KsRaidRoomPart.Lights, reserved);

        var candidates = new List<(Vector2i Tile, Direction WallSide)>();
        foreach (var tile in tiles.Keys)
        {
            if (roomTiles.Contains(tile)
                || reserved.Contains(tile)
                || raidMap.Comp.CoreBounds is { } coreBounds && coreBounds.ContainsTile(tile)
                || !KsRaidTileSystem.TryGetWallSide(tiles, tile, out var wallSide, wallFlag: KsRaidTileFlags.Wall)
                || !_raidTileSystem.IsFloor(grid, tile))
            {
                continue;
            }

            candidates.Add((tile, wallSide));
        }

        // The dictionary's order is not a stable one: sorted, one seed is one map.
        candidates.Sort((left, right) => left.Tile.X != right.Tile.X ? left.Tile.X.CompareTo(right.Tile.X) : left.Tile.Y.CompareTo(right.Tile.Y));

        // A coarse grid of the lights placed, across zones (a light of one zone keeps its own spacing from another's), so the spacing check looks at the few lights near a tile.
        var lightTiles = EnsureComp<KsRaidPowerComponent>(raidMap.Owner).CorridorLightTiles;
        var lit = new Dictionary<Vector2i, List<Vector2i>>();
        var cellSize = Math.Max(1, theme.Zones.Where(zone => zone.CorridorLights != null).Max(zone => zone.CorridorLightSpacing));
        var placed = 0;
        foreach (var (tile, wallSide) in candidates)
        {
            if (!zoneOfTile.TryGetValue(tile, out var zone)
                || theme.Zones[zone].CorridorLights is not { } tableId)
            {
                continue;
            }

            var spacing = Math.Max(1, theme.Zones[zone].CorridorLightSpacing);
            var cell = new Vector2i((int) MathF.Floor(tile.X / (float) cellSize), (int) MathF.Floor(tile.Y / (float) cellSize));

            var tooClose = false;
            for (var x = -1; x <= 1 && !tooClose; x++)
            {
                for (var y = -1; y <= 1 && !tooClose; y++)
                {
                    if (!lit.TryGetValue(cell + new Vector2i(x, y), out var nearby))
                        continue;

                    foreach (var other in nearby)
                    {
                        if (Math.Max(Math.Abs(other.X - tile.X), Math.Abs(other.Y - tile.Y)) < spacing)
                        {
                            tooClose = true;
                            break;
                        }
                    }
                }
            }

            if (tooClose)
                continue;

            if (!lit.TryGetValue(cell, out var inCell))
            {
                inCell = new List<Vector2i>();
                lit[cell] = inCell;
            }

            inCell.Add(tile);
            lightTiles.Add(tile);

            // A wall mount faces the way its rotation points: away from the wall it hangs on.
            var rotation = KsRaidTileSystem.GetWallMountRotation(wallSide);
            var coordinates = _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, tile);
            foreach (var prototype in _entityTableSystem.GetSpawns(ProtoMan.Index(tableId), random))
            {
                var lightUid = SpawnAtPosition(prototype, coordinates);
                _transformSystem.SetLocalRotation(lightUid, rotation);
                placed++;
            }
        }

        return placed;
    }
}
