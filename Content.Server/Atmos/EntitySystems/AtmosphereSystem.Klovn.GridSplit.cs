using Content.Server._KS14.Maps;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Robust.Shared.Map.Components;

namespace Content.Server.Atmos.EntitySystems;

public sealed partial class AtmosphereSystem
{
    /// <summary>
    ///     Moves the air of the tiles that split off <paramref name="oldGrid"/> along with them. Active tiles, excited groups and
    ///         wind don't come along: the new grid works out its own.
    /// </summary>
    /// <remarks>
    ///     The tiles left behind have no air, as inside a wall, until the old grid's next update opens them to the map. The split
    ///         has queued them for that already, by removing their floor.
    /// </remarks>
    private void KsMoveSplitAir(Entity<MapGridComponent, GridAtmosphereComponent> oldGrid, Entity<MapGridComponent, GridAtmosphereComponent> newGrid)
    {
        var offset = _mapSystem.KsGetSplitTileOffset(oldGrid, newGrid);
        var enumerator = _mapSystem.GetAllTilesEnumerator(newGrid.Owner, newGrid.Comp1);

        while (enumerator.MoveNext(out var tileRef))
        {
            var indices = tileRef.Value.GridIndices;

            // A tile open to the map has no air of its own to bring.
            if (!oldGrid.Comp2.Tiles.TryGetValue(indices + offset, out var oldTile) || oldTile.MapAtmosphere)
                continue;

            KsMoveTileContents(oldGrid.Comp2, oldTile, newGrid.Comp2, GetOrNewTile(newGrid.Owner, newGrid.Comp2, indices));

            // Atmos only tells devices about air it makes itself.
            NotifyDeviceTileChanged((newGrid.Owner, newGrid.Comp2, newGrid.Comp1), indices);
        }
    }

    /// <summary>
    ///     Moves the air, the heat and the fire of one tile to another. Moved rather than copied, so none of it is there twice.
    /// </summary>
    private void KsMoveTileContents(GridAtmosphereComponent oldAtmosphere, TileAtmosphere oldTile, GridAtmosphereComponent newAtmosphere, TileAtmosphere newTile)
    {
        // An excited group shares its air out over all its tiles, so one without any would swallow a share.
        RemoveActiveTile(oldAtmosphere, oldTile);

        newTile.Air = oldTile.Air;
        newTile.Temperature = oldTile.Temperature;
        oldTile.Air = null;

        if (!oldTile.Hotspot.Valid)
            return;

        newTile.Hotspot = oldTile.Hotspot;
        newAtmosphere.HotspotTiles.Add(newTile);

        oldTile.Hotspot = new Hotspot();
        oldAtmosphere.HotspotTiles.Remove(oldTile);
    }
}
