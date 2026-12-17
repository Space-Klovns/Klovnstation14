using Content.Shared._KS14.Procedural;
using Content.Shared.Procedural;

namespace Content.Server.Procedural.DungeonJob;

// Same-folder partial of DungeonJob (CONTRIBUTING §3).
public sealed partial class DungeonJob
{
    /// <summary>
    ///     The walkable pieces of a dungeon's rooms: each room's walkable tiles, split where the room's own walls
    ///         divide them. Most rooms are one piece; a room with no walkable tile still has one, empty.
    /// </summary>
    private sealed class KsRoomPieces
    {
        private readonly Dungeon _dungeon;
        private readonly Dictionary<Vector2i, int> _pieceOfTile = new();
        private readonly List<int> _roomOfPiece = new();
        private readonly int[] _mainPieceOfRoom;

        public int Count => _roomOfPiece.Count;

        public KsRoomPieces(Dungeon dungeon, Func<Vector2i, bool> walkable)
        {
            _dungeon = dungeon;
            _mainPieceOfRoom = new int[dungeon.Rooms.Count];

            var roomTiles = new List<Vector2i>();
            var queue = new Queue<Vector2i>();

            for (var roomIndex = 0; roomIndex < dungeon.Rooms.Count; roomIndex++)
            {
                var room = dungeon.Rooms[roomIndex];
                roomTiles.Clear();
                roomTiles.AddRange(room.Tiles);
                roomTiles.Sort(KsTileOrder.Compare);

                var mainPiece = -1;
                var mainSize = 0;

                foreach (var start in roomTiles)
                {
                    if (_pieceOfTile.ContainsKey(start) || !walkable(start))
                        continue;

                    var piece = _roomOfPiece.Count;
                    _roomOfPiece.Add(roomIndex);
                    _pieceOfTile[start] = piece;
                    queue.Enqueue(start);
                    var size = 0;

                    while (queue.TryDequeue(out var tile))
                    {
                        size++;

                        foreach (var side in KsSides)
                        {
                            var next = tile + side.ToIntVec();

                            if (!room.Tiles.Contains(next) || _pieceOfTile.ContainsKey(next) || !walkable(next))
                                continue;

                            _pieceOfTile[next] = piece;
                            queue.Enqueue(next);
                        }
                    }

                    if (size > mainSize)
                    {
                        mainPiece = piece;
                        mainSize = size;
                    }
                }

                if (mainPiece == -1)
                {
                    mainPiece = _roomOfPiece.Count;
                    _roomOfPiece.Add(roomIndex);
                }

                _mainPieceOfRoom[roomIndex] = mainPiece;
            }
        }

        public int RoomOf(int piece)
        {
            return _roomOfPiece[piece];
        }

        /// <summary>
        ///     The room's largest piece.
        /// </summary>
        public int MainPieceOf(int roomIndex)
        {
            return _mainPieceOfRoom[roomIndex];
        }

        /// <summary>
        ///     The piece a door on a side of a room opens into: the one holding the tile just inside it; -1 if that
        ///         tile is the room's and cannot be walked on; else (a corner door) the room's largest.
        /// </summary>
        public int PieceOfDoor(int roomIndex, Vector2i door)
        {
            var room = _dungeon.Rooms[roomIndex];

            if (KsSideOf(room, door) is not { } side)
                return _mainPieceOfRoom[roomIndex];

            var inside = door - side.ToIntVec();

            if (_pieceOfTile.TryGetValue(inside, out var piece))
                return _roomOfPiece[piece] == roomIndex ? piece : _mainPieceOfRoom[roomIndex];

            return room.Tiles.Contains(inside) ? -1 : _mainPieceOfRoom[roomIndex];
        }
    }
}
