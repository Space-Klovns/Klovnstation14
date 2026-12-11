using System.Linq;
using Content.Server._KS14.Extraction.Generation;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Themes.Hazards;
using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Extraction.Hazards;

public sealed partial class KsRaidBreachSystem
{
    /// <summary>
    ///     The least rows an island reaches back from the band, so it is a strip rather than a nook.
    /// </summary>
    private const int MinIslandRows = 2;

    /// <summary>
    ///     The most rows an island reaches back from the band.
    /// </summary>
    private const int MaxIslandRows = 6;

    /// <summary>
    ///     The least tiles of an island, so the loot has somewhere to lie.
    /// </summary>
    private const int MinIslandTiles = 6;

    /// <summary>
    ///     The least a band spans along its rows.
    /// </summary>
    private const int MinBandLength = 3;

    /// <summary>
    ///     A band across one room: some of the room's floor under a run of rows (a straight band of
    ///         <see cref="KsRaidZoneBreaches.Width"/> rows, or a fissure's rows column by column), and the pocket that
    ///         taking it out leaves with no door (none for a cut). A band "along x" is made of rows of constant y.
    /// </summary>
    private sealed class BandCandidate
    {
        public bool RowsAlongX;

        /// <summary>
        ///     The rows the band covers, by column: a tile of a column with no span is beside the band, not to a side.
        /// </summary>
        public Dictionary<int, (int Low, int High)> Spans = new();

        public KsRaidBreachKind Kind;
        public List<Vector2i> Band = new();
        public List<Vector2i> Island = new();
    }

    /// <summary>
    ///     What the candidates of one room are judged against: its floor, its doors with the tile inside each, and
    ///         those inside tiles alone.
    /// </summary>
    private sealed record RoomOutline(HashSet<Vector2i> RoomTiles, List<Vector2i> DoorTiles, HashSet<Vector2i> Entrances);

    private static int RowOf(bool rowsAlongX, Vector2i tile)
    {
        return rowsAlongX ? tile.Y : tile.X;
    }

    private static int ColumnOf(bool rowsAlongX, Vector2i tile)
    {
        return rowsAlongX ? tile.X : tile.Y;
    }

    private static Vector2i TileAt(bool rowsAlongX, int column, int row)
    {
        return rowsAlongX ? new Vector2i(column, row) : new Vector2i(row, column);
    }

    /// <summary>
    ///     Which side of the band a tile is on: -1 before its rows, 1 after them, 0 in them or beside the band's ends.
    /// </summary>
    private static int SideOf(BandCandidate candidate, Vector2i tile)
    {
        if (!candidate.Spans.TryGetValue(ColumnOf(candidate.RowsAlongX, tile), out var span))
            return 0;

        var row = RowOf(candidate.RowsAlongX, tile);
        return row < span.Low ? -1 : row > span.High ? 1 : 0;
    }

    /// <summary>
    ///     Every band across the room that the theme's rules allow, judged on the room's own floor before the layout is
    ///         flood filled: for each axis, straight bands at every row, or <see cref="KsRaidZoneBreaches.ShapesPerAxis"/>
    ///         fissures drawn from <paramref name="random"/>. A band is the room's floor under it: all of it, and each
    ///         connected piece of it when an inner wall or pillar parts them. Rows need not be one run, nor the room a
    ///         rectangle. The band keeps clear of every door, and taking it out leaves either every piece of the room
    ///         with a door (a cut, which splits the room or only holes it), or one doorless pocket besides (an island, a
    ///         strip of <see cref="MinIslandRows"/> to <see cref="MaxIslandRows"/> rows and at most half the room).
    /// </summary>
    private static List<BandCandidate> GetCandidates(
        KsRaidMapComponent raidMap,
        KsRaidRoom room,
        List<(Vector2i Door, Vector2i IntoRoom)> doors,
        KsRaidZoneBreaches settings,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> mountedWalls,
        System.Random random)
    {
        var candidates = new List<BandCandidate>();
        if (room.Tiles.Count == 0 || doors.Count == 0)
            return candidates;

        var outline = new RoomOutline(new HashSet<Vector2i>(room.Tiles), new List<Vector2i>(), new HashSet<Vector2i>());
        foreach (var (door, intoRoom) in doors)
        {
            outline.DoorTiles.Add(door);
            outline.DoorTiles.Add(door + intoRoom);
            outline.Entrances.Add(door + intoRoom);
        }

        foreach (var rowsAlongX in new[] { true, false })
        {
            switch (settings.Shape)
            {
                case KsRaidBreachShape.Band:
                    AddBandCandidates(candidates, room, outline, settings, rowsAlongX);
                    break;
                case KsRaidBreachShape.Fissure:
                    AddFissureCandidates(candidates, raidMap, room, outline, settings, tiles, mountedWalls, rowsAlongX, random);
                    break;
            }
        }

        return candidates;
    }

    /// <summary>
    ///     Straight bands of <see cref="KsRaidZoneBreaches.Width"/> rows, one for each row they may start at.
    /// </summary>
    private static void AddBandCandidates(
        List<BandCandidate> candidates,
        KsRaidRoom room,
        RoomOutline outline,
        KsRaidZoneBreaches settings,
        bool rowsAlongX)
    {
        var width = Math.Max(1, settings.Width);
        var rowMin = room.Tiles.Min(tile => RowOf(rowsAlongX, tile));
        var rowMax = room.Tiles.Max(tile => RowOf(rowsAlongX, tile));

        // Every column a tile beside the room can be in, so a tile is on one side or the other by its row alone.
        var columnMin = room.Tiles.Min(tile => ColumnOf(rowsAlongX, tile)) - 1;
        var columnMax = room.Tiles.Max(tile => ColumnOf(rowsAlongX, tile)) + 1;

        for (var start = rowMin; start + width - 1 <= rowMax; start++)
        {
            var bandStart = start;
            var slice = room.Tiles.FindAll(tile => RowOf(rowsAlongX, tile) >= bandStart && RowOf(rowsAlongX, tile) < bandStart + width);
            if (slice.Count == 0)
                continue;

            var spans = new Dictionary<int, (int Low, int High)>();
            for (var column = columnMin; column <= columnMax; column++)
            {
                spans[column] = (start, start + width - 1);
            }

            AddClassified(candidates, outline, rowsAlongX, spans, slice);
        }
    }

    /// <summary>
    ///     Fissures across the room's rectangle (<see cref="KsFissureShaper"/>), each the room's floor under it and the
    ///         wall it bites at its ends.
    /// </summary>
    private static void AddFissureCandidates(
        List<BandCandidate> candidates,
        KsRaidMapComponent raidMap,
        KsRaidRoom room,
        RoomOutline outline,
        KsRaidZoneBreaches settings,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> mountedWalls,
        bool rowsAlongX,
        System.Random random)
    {
        var rowMin = room.Tiles.Min(tile => RowOf(rowsAlongX, tile));
        var rowMax = room.Tiles.Max(tile => RowOf(rowsAlongX, tile));
        var columnMin = room.Tiles.Min(tile => ColumnOf(rowsAlongX, tile));
        var columnMax = room.Tiles.Max(tile => ColumnOf(rowsAlongX, tile));

        for (var shape = 0; shape < settings.ShapesPerAxis; shape++)
        {
            var fissure = KsFissureShaper.Shape(columnMin, columnMax, rowMin, rowMax, settings, random);
            var spans = new Dictionary<int, (int Low, int High)>();
            var band = new List<Vector2i>();
            foreach (var span in fissure)
            {
                spans[span.Column] = (span.Low, span.High);
                for (var row = span.Low; row <= span.High; row++)
                {
                    var tile = TileAt(rowsAlongX, span.Column, row);
                    if (outline.RoomTiles.Contains(tile))
                        band.Add(tile);
                }
            }

            if (band.Count == 0)
                continue;

            if (settings.WallBites)
                band.AddRange(GetWallBites(raidMap, outline.RoomTiles, tiles, mountedWalls, rowsAlongX, fissure));

            AddClassified(candidates, outline, rowsAlongX, spans, band);
        }
    }

    /// <summary>
    ///     Classifies a band, and each connected piece of it when it falls apart, as a candidate of its own.
    /// </summary>
    private static void AddClassified(
        List<BandCandidate> candidates,
        RoomOutline outline,
        bool rowsAlongX,
        Dictionary<int, (int Low, int High)> spans,
        List<Vector2i> band)
    {
        band.Sort(KsTileOrder.Compare);
        var bands = new List<List<Vector2i>> { band };
        var pieces = GetPieces(band, new HashSet<Vector2i>(band));
        if (pieces.Count > 1)
            bands.AddRange(pieces);

        foreach (var each in bands)
        {
            if (TryClassify(outline, rowsAlongX, spans, each) is { } candidate)
                candidates.Add(candidate);
        }
    }

    /// <summary>
    ///     What taking <paramref name="band"/> out of the room would make of it, judged on the room's own floor: a cut,
    ///         an island, or nothing allowed.
    /// </summary>
    private static BandCandidate? TryClassify(
        RoomOutline outline,
        bool rowsAlongX,
        Dictionary<int, (int Low, int High)> spans,
        List<Vector2i> band)
    {
        var columnMin = band.Min(tile => ColumnOf(rowsAlongX, tile));
        var columnMax = band.Max(tile => ColumnOf(rowsAlongX, tile));
        if (columnMax - columnMin + 1 < MinBandLength)
            return null;

        // Nowhere near a door: neither the door nor the tile inside it touches the band, corners included.
        foreach (var doorTile in outline.DoorTiles)
        {
            foreach (var tile in band)
            {
                if (Math.Abs(tile.X - doorTile.X) <= 1 && Math.Abs(tile.Y - doorTile.Y) <= 1)
                    return null;
            }
        }

        var bandTiles = new HashSet<Vector2i>(band);
        var rest = new List<Vector2i>();
        foreach (var tile in outline.RoomTiles)
        {
            if (!bandTiles.Contains(tile))
                rest.Add(tile);
        }

        rest.Sort(KsTileOrder.Compare);
        List<Vector2i>? pocket = null;
        var withDoor = 0;
        foreach (var piece in GetPieces(rest, new HashSet<Vector2i>(rest)))
        {
            if (piece.Exists(outline.Entrances.Contains))
            {
                withDoor++;
                continue;
            }

            // Two pockets: one of them would be stranded with no loot and no way in.
            if (pocket != null)
                return null;

            pocket = piece;
        }

        if (withDoor == 0)
            return null;

        var candidate = new BandCandidate
        {
            RowsAlongX = rowsAlongX,
            Spans = spans,
            Kind = pocket == null ? KsRaidBreachKind.Cut : KsRaidBreachKind.Island,
            Band = band,
        };

        if (pocket == null)
            return candidate;

        // How far back from the band the pocket reaches, in rows of its own column.
        var depth = 0;
        foreach (var tile in pocket)
        {
            if (!spans.TryGetValue(ColumnOf(rowsAlongX, tile), out var span))
                continue;

            var row = RowOf(rowsAlongX, tile);
            depth = Math.Max(depth, row < span.Low ? span.Low - row : row - span.High);
        }

        if (depth < MinIslandRows || depth > MaxIslandRows || pocket.Count < MinIslandTiles || pocket.Count * 2 > outline.RoomTiles.Count)
            return null;

        candidate.Island = pocket;
        return candidate;
    }

    /// <summary>
    ///     The four-way connected pieces of <paramref name="tiles"/>, each in the order of <paramref name="ordered"/>,
    ///         which is the order they are found in.
    /// </summary>
    private static List<List<Vector2i>> GetPieces(List<Vector2i> ordered, HashSet<Vector2i> tiles)
    {
        var pieces = new List<List<Vector2i>>();
        var seen = new HashSet<Vector2i>();
        var queue = new Queue<Vector2i>();
        foreach (var first in ordered)
        {
            if (!seen.Add(first))
                continue;

            var piece = new List<Vector2i>();
            queue.Enqueue(first);
            while (queue.TryDequeue(out var tile))
            {
                piece.Add(tile);
                foreach (var offset in KsRaidTileSystem.Neighbours)
                {
                    var next = tile + offset;
                    if (tiles.Contains(next) && seen.Add(next))
                        queue.Enqueue(next);
                }
            }

            piece.Sort(KsTileOrder.Compare);
            pieces.Add(piece);
        }

        return pieces;
    }
}
