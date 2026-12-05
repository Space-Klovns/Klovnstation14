using System.Numerics;
using System.Threading.Tasks;
using Content.Server._KS14.Procedural;
using Content.Shared._KS14.Procedural;
using Content.Shared.Climbing.Components;
using Content.Shared.Doors.Components;
using Content.Shared.Maps;
using Content.Shared.Physics;
using Content.Shared.Procedural;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Robust.Shared.Random;

namespace Content.Server.Procedural.DungeonJob;

// Same-folder partial of DungeonJob (CONTRIBUTING §3).
public sealed partial class DungeonJob
{
    /// <summary>
    ///     A door corridors may start or end at: a room's entrance that is not one end of a link, the walkable piece
    ///         of the room it opens into (<see cref="KsRoomPieces"/>), and the area a corridor from it runs in
    ///         (<see cref="KsCorridorRegions.AreaOfDoor"/>).
    /// </summary>
    private readonly record struct KsCorridorDoor(int Room, int Piece, Vector2i Tile, Direction Side, KsDungeonArea Area);

    /// <summary>
    ///     A pair of corridor doors into different pieces, by index into the door list.
    /// </summary>
    private readonly record struct KsCorridorEdge(int DoorA, int DoorB, float Length);

    /// <summary>
    ///     <see cref="KsCorridorNetworkDunGen"/>
    /// </summary>
    private async Task KsPostGen(KsCorridorNetworkDunGen gen, Dungeon dungeon, HashSet<Vector2i> reservedTiles, Random random)
    {
        var state = KsCreateCorridorNetworkState(gen, dungeon, reservedTiles, random);

        KsJoinLinkedPieces(state);
        KsBuildPassageZone(state);
        KsPruneDeadDoors(state);
        KsAddExtraEntrances(state);
        KsEnsureDoorPerGroup(state);

        KsCollectCorridorDoors(state);
        KsBuildCorridorBounds(state);
        KsBuildCorridorEdges(state);

        if (!await KsBuildSpanningTree(state))
            return;

        if (!await KsJoinMissedDoors(state))
            return;

        if (!await KsAddLoops(state))
            return;

        // 5. As CorridorDunGen from here, the core's corridors with their own width and floor.
        WidenCorridor(dungeon, gen.Width, state.CorridorTiles);
        WidenCorridor(dungeon, state.Regions.CoreWidth, state.CoreCorridorTiles);

        var setTiles = new List<(Vector2i, Tile)>();
        var tileDef = (ContentTileDefinition) _tileDefManager[gen.Tile];
        var coreTileDef = (ContentTileDefinition) _tileDefManager[gen.CoreTile ?? gen.Tile];

        foreach (var tile in state.CorridorTiles)
        {
            if (reservedTiles.Contains(tile))
                continue;

            setTiles.Add((tile, _tile.GetVariantTile(tileDef, random)));
        }

        foreach (var tile in state.CoreCorridorTiles)
        {
            if (reservedTiles.Contains(tile))
                continue;

            setTiles.Add((tile, _tile.GetVariantTile(coreTileDef, random)));
        }

        _maps.SetTiles(_gridUid, _grid, setTiles);
        dungeon.CorridorTiles.UnionWith(state.CorridorTiles);
        dungeon.CorridorTiles.UnionWith(state.CoreCorridorTiles);

        if (dungeon.KsCore is { } core)
        {
            core.CoreCorridorTiles.UnionWith(state.CoreCorridorTiles);

            // A connector is joined when a corridor runs past each of its doors.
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

        if (dungeon.KsSectors is { } sectors)
        {
            // A gate is joined when a corridor runs past each of its doors.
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

        dungeon.Rebuild();
        BuildCorridorExterior(dungeon);
    }

    /// <summary>
    ///     The corridor network's shared state, with the dungeon's rooms indexed and split into walkable pieces.
    /// </summary>
    private KsCorridorNetworkState KsCreateCorridorNetworkState(
        KsCorridorNetworkDunGen gen,
        Dungeon dungeon,
        HashSet<Vector2i> reservedTiles,
        Random random)
    {
        var roomByTile = KsRoomIndexByTile(dungeon);
        var exteriorRoomsByTile = KsExteriorRoomsByTile(dungeon);
        var regions = new KsCorridorRegions(dungeon, gen);

        var physicsQuery = _entManager.GetEntityQuery<PhysicsComponent>();
        var doorQuery = _entManager.GetEntityQuery<DoorComponent>();
        var climbableQuery = _entManager.GetEntityQuery<ClimbableComponent>();
        var pieces = new KsRoomPieces(dungeon, tile => KsTileWalkable(tile, physicsQuery, doorQuery, climbableQuery));

        return new KsCorridorNetworkState(gen, dungeon, reservedTiles, random, roomByTile, exteriorRoomsByTile, regions, pieces);
    }

    /// <summary>
    ///     Phase A. Lists both doors of every link in <see cref="KsCorridorNetworkState.LinkDoors"/> and joins the
    ///         pieces each link joins in <see cref="KsCorridorNetworkState.PieceGroups"/>. No draws.
    /// </summary>
    private static void KsJoinLinkedPieces(KsCorridorNetworkState state)
    {
        foreach (var connection in state.Dungeon.KsConnections)
        {
            if (connection.Kind != KsDungeonConnectionKind.Link)
                continue;

            state.LinkDoors.Add(connection.DoorA);
            state.LinkDoors.Add(connection.DoorB);

            if (state.Pieces.PieceOfDoor(connection.RoomA, connection.DoorA) is var pieceA and >= 0 &&
                state.Pieces.PieceOfDoor(connection.RoomB, connection.DoorB) is var pieceB and >= 0)
            {
                state.PieceGroups.Union(pieceA, pieceB);
            }
        }
    }

    /// <summary>
    ///     Phase A. Fills <see cref="KsCorridorNetworkState.PassageZone"/>: every tile within the widening plus one of
    ///         a link passage, which corridors keep clear of, so neither A* nor widening opens a passage's side walls.
    /// </summary>
    private static void KsBuildPassageZone(KsCorridorNetworkState state)
    {
        var passageClearance = Math.Max(state.Expansion, 0) + 1;

        foreach (var tile in state.Dungeon.CorridorTiles)
        {
            for (var x = -passageClearance; x <= passageClearance; x++)
            {
                for (var y = -passageClearance; y <= passageClearance; y++)
                {
                    state.PassageZone.Add(tile + new Vector2i(x, y));
                }
            }
        }
    }

    /// <summary>
    ///     Whether a mob can stand on a tile, as the raid layout reads it (<c>KsRaidLayoutSystem.ClassifyTiles</c>):
    ///         nothing hard is anchored there that blocks mobs, bar doors and what can be climbed over.
    /// </summary>
    private bool KsTileWalkable(
        Vector2i tile,
        EntityQuery<PhysicsComponent> physicsQuery,
        EntityQuery<DoorComponent> doorQuery,
        EntityQuery<ClimbableComponent> climbableQuery)
    {
        var anchored = _maps.GetAnchoredEntitiesEnumerator(_gridUid, _grid, tile);

        while (anchored.MoveNext(out var anchoredUid))
        {
            if (!physicsQuery.TryComp(anchoredUid, out var physicsComponent) || !physicsComponent.CanCollide || !physicsComponent.Hard)
                continue;

            if ((physicsComponent.CollisionLayer & (int) CollisionGroup.MobMask) != 0 &&
                !doorQuery.HasComp(anchoredUid.Value) &&
                !climbableQuery.HasComp(anchoredUid.Value))
            {
                return false;
            }
        }

        return true;
    }
}
