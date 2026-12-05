using Content.Shared.Maps;
using Content.Shared.Procedural;
using Robust.Shared.Map;

namespace Content.Server.Procedural.DungeonJob;

// Same-folder partial of DungeonJob (CONTRIBUTING §3).
public sealed partial class DungeonJob
{
    /// <summary>
    ///     Phase K. As CorridorDunGen from here, the core's corridors with their own width and floor: widens
    ///         <see cref="KsCorridorNetworkState.CorridorTiles"/> and <see cref="KsCorridorNetworkState.CoreCorridorTiles"/>
    ///         in place, lays their floor bar reserved tiles, and adds them to the dungeon's corridor tiles (and the
    ///         core's). The second and last place this layer draws: one floor variant per tile, outside corridors
    ///         first, each set in its own order.
    /// </summary>
    private void KsLayCorridorFloor(KsCorridorNetworkState state)
    {
        var gen = state.Gen;
        var dungeon = state.Dungeon;

        WidenCorridor(dungeon, state.Regions.OuterWidth, state.CorridorTiles);
        WidenCorridor(dungeon, state.Regions.CoreWidth, state.CoreCorridorTiles);

        var setTiles = new List<(Vector2i, Tile)>();
        KsAddFloorTiles(state, state.CorridorTiles, (ContentTileDefinition) _tileDefManager[gen.TileOf(KsDungeonRegion.Outer)], setTiles);
        KsAddFloorTiles(state, state.CoreCorridorTiles, (ContentTileDefinition) _tileDefManager[gen.TileOf(KsDungeonRegion.Core)], setTiles);

        _maps.SetTiles(_gridUid, _grid, setTiles);
        dungeon.CorridorTiles.UnionWith(state.CorridorTiles);
        dungeon.CorridorTiles.UnionWith(state.CoreCorridorTiles);
        dungeon.KsCore?.CoreCorridorTiles.UnionWith(state.CoreCorridorTiles);
    }

    /// <summary>
    ///     Phase K. Draws a variant of one floor for every tile of a set that is not reserved, in the set's order.
    /// </summary>
    private void KsAddFloorTiles(
        KsCorridorNetworkState state,
        HashSet<Vector2i> tiles,
        ContentTileDefinition tileDef,
        List<(Vector2i, Tile)> setTiles)
    {
        foreach (var tile in tiles)
        {
            if (state.ReservedTiles.Contains(tile))
                continue;

            setTiles.Add((tile, _tile.GetVariantTile(tileDef, state.Random)));
        }
    }

    /// <summary>
    ///     Phase L. A core's connector is joined when a corridor runs past each of its doors: its outer door's on
    ///         the outside corridors, its inner door's on the core's. Needs the widened corridors of phase K.
    /// </summary>
    private static void KsMarkJoinedConnectors(KsCorridorNetworkState state)
    {
        if (state.Dungeon.KsCore is not { } core)
            return;

        for (var i = 0; i < core.Connectors.Count; i++)
        {
            var connector = core.Connectors[i];
            var connectorRoom = state.Rooms[connector.Room];
            var innerSide = KsSideOf(connectorRoom, connector.InnerDoor);

            connector.Joined = state.CorridorTiles.Contains(connector.OuterDoor + connector.Outward.ToIntVec()) &&
                               innerSide is { } side &&
                               state.CoreCorridorTiles.Contains(connector.InnerDoor + side.ToIntVec());
            core.Connectors[i] = connector;
        }
    }

    /// <summary>
    ///     Phase L. A sector gate is joined when a corridor runs past each of its doors. Needs the widened corridors
    ///         of phase K.
    /// </summary>
    private static void KsMarkJoinedGates(KsCorridorNetworkState state)
    {
        if (state.Dungeon.KsSectors is not { } sectors)
            return;

        for (var i = 0; i < sectors.Gates.Count; i++)
        {
            var gate = sectors.Gates[i];
            var gateRoom = state.Rooms[gate.Room];
            gate.Joined = KsSideOf(gateRoom, gate.DoorA) is { } sideA &&
                          KsSideOf(gateRoom, gate.DoorB) is { } sideB &&
                          state.CorridorTiles.Contains(gate.DoorA + sideA.ToIntVec()) &&
                          state.CorridorTiles.Contains(gate.DoorB + sideB.ToIntVec());
            sectors.Gates[i] = gate;
        }
    }
}
