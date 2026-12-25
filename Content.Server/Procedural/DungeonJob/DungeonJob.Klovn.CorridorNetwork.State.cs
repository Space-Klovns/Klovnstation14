using Content.Server._KS14.Procedural;
using Content.Shared._KS14.Procedural;
using Content.Shared.Procedural;

namespace Content.Server.Procedural.DungeonJob;

// Same-folder partial of DungeonJob (CONTRIBUTING §3).
public sealed partial class DungeonJob
{
    /// <summary>
    ///     What the phases of the corridor network layer (<see cref="KsCorridorNetworkDunGen"/>) share, from the
    ///         dungeon's rooms as they come in to the corridors built so far. Data only: the phases are methods of
    ///         <see cref="DungeonJob"/>, as the slower ones suspend the job. Every collection is filled in the same order
    ///         as before it was shared, as the order the network is built in, and the random draws of the floor, follow
    ///         it.
    /// </summary>
    private sealed class KsCorridorNetworkState
    {
        public readonly KsCorridorNetworkDunGen Gen;
        public readonly Dungeon Dungeon;
        public readonly HashSet<Vector2i> ReservedTiles;
        public readonly Random Random;

        public readonly Dictionary<Vector2i, int> RoomByTile;
        public readonly Dictionary<Vector2i, List<int>> ExteriorRoomsByTile;

        /// <summary>
        ///     Scratch list for <see cref="KsRoomDoors"/>: refilled before every try at a new door.
        /// </summary>
        public readonly List<Vector2i> RoomDoors = new();

        public readonly KsCorridorRegions Regions;

        /// <summary>
        ///     The tree joins the walkable pieces of rooms, not rooms: a room prefab its own walls cut in two is two
        ///         places, and a corridor to one half does not reach the other (SnowyLab17x5c and others).
        /// </summary>
        public readonly KsRoomPieces Pieces;

        /// <summary>
        ///     Pieces joined so far; links count.
        /// </summary>
        public readonly KsUnionFind PieceGroups;

        /// <summary>
        ///     Both doors of every link: never a corridor door.
        /// </summary>
        public readonly HashSet<Vector2i> LinkDoors = new();

        /// <summary>
        ///     The link each tile of a passage belongs to: the straight run strictly between its two doors.
        /// </summary>
        public readonly Dictionary<Vector2i, KsDungeonConnection> LinkOfPassage = new();

        /// <summary>
        ///     How far a corridor's floor is widened past its path: <c>ceil(Width - 2)</c>.
        /// </summary>
        public readonly int Expansion;

        /// <summary>
        ///     The tiles around link passages corridors keep clear of, so neither A* nor widening opens a passage's
        ///         side walls.
        /// </summary>
        public readonly HashSet<Vector2i> PassageZone = new();

        /// <summary>
        ///     Every door of the dungeon, for spacing new ones and for walking.
        /// </summary>
        public readonly HashSet<Vector2i> Doors;

        /// <summary>
        ///     The doors corridors may start or end at, in the order they were collected; edges index into it.
        /// </summary>
        public readonly List<KsCorridorDoor> CorridorDoors = new();

        public readonly HashSet<Vector2i> CorridorDoorTiles = new();

        /// <summary>
        ///     What corridors may not cross: rooms, their walls and the passage zone.
        /// </summary>
        public HashSet<Vector2i> ExcludedTiles = new();

        /// <summary>
        ///     Where corridors would rather not go: along room walls, as CorridorDunGen.
        /// </summary>
        public readonly HashSet<Vector2i> DeterredTiles = new();

        /// <summary>
        ///     The paths of corridors outside the core; built, widened and floored apart from the core's.
        /// </summary>
        public readonly HashSet<Vector2i> CorridorTiles = new();

        /// <summary>
        ///     The paths of corridors inside the core.
        /// </summary>
        public readonly HashSet<Vector2i> CoreCorridorTiles = new();

        /// <summary>
        ///     Both of the above, for walking.
        /// </summary>
        public readonly HashSet<Vector2i> AllCorridorTiles = new();

        /// <summary>
        ///     The last path found.
        /// </summary>
        public readonly List<Vector2i> Path = new();

        /// <summary>
        ///     Every pair of corridor doors into different pieces of one area, shortest first, ties broken by position.
        /// </summary>
        public readonly List<KsCorridorEdge> Edges = new();

        /// <summary>
        ///     The pieces the tree must join, by piece index: a room's largest, and any a corridor door opens into.
        /// </summary>
        public readonly bool[] CountedPieces;

        /// <summary>
        ///     How many groups of counted pieces are left to join.
        /// </summary>
        public int Groups;

        /// <summary>
        ///     How many corridors the tree built; sets the loop budget.
        /// </summary>
        public int TreeEdges;

        /// <summary>
        ///     Every edge built, as (DoorA, DoorB): tree, spur or loop.
        /// </summary>
        public readonly HashSet<(int, int)> BuiltEdges = new();

        /// <summary>
        ///     The corridor doors, by index, some built edge ends at.
        /// </summary>
        public readonly HashSet<int> ReachedDoors = new();

        /// <summary>
        ///     The floor of every corridor built so far as it will be widened, for telling which doors a corridor
        ///         passes by.
        /// </summary>
        public HashSet<Vector2i> WidenedCorridorTiles = new();

        /// <summary>
        ///     The corridor doors no corridor reached, taken off their rooms.
        /// </summary>
        public readonly List<KsCorridorDoor> RemovedDoors = new();

        public IReadOnlyList<DungeonRoom> Rooms => Dungeon.Rooms;

        public KsCorridorNetworkState(
            KsCorridorNetworkDunGen gen,
            Dungeon dungeon,
            HashSet<Vector2i> reservedTiles,
            Random random,
            Dictionary<Vector2i, int> roomByTile,
            Dictionary<Vector2i, List<int>> exteriorRoomsByTile,
            KsCorridorRegions regions,
            KsRoomPieces pieces)
        {
            Gen = gen;
            Dungeon = dungeon;
            ReservedTiles = reservedTiles;
            Random = random;
            RoomByTile = roomByTile;
            ExteriorRoomsByTile = exteriorRoomsByTile;
            Regions = regions;
            Pieces = pieces;
            PieceGroups = new KsUnionFind(pieces.Count);
            CountedPieces = new bool[pieces.Count];
            Expansion = (int) Math.Ceiling(regions.OuterWidth - 2);
            Doors = new HashSet<Vector2i>(dungeon.Entrances);
        }

        /// <summary>
        ///     The piece a corridor door joins. Only a fork-made door (a connector's or gate's, checked open when it
        ///         was made) can still open onto something impassable here; it is taken as the room's largest piece.
        /// </summary>
        public int CorridorPieceOf(int roomIndex, Vector2i entrance)
        {
            var piece = Pieces.PieceOfDoor(roomIndex, entrance);
            return piece >= 0 ? piece : Pieces.MainPieceOf(roomIndex);
        }
    }
}
