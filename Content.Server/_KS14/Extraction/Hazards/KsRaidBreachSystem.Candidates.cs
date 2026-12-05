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
    ///     A band across one room: some of the room's floor in <see cref="KsRaidZoneBreaches.Width"/> rows, and the
    ///         pocket that taking it out leaves with no door (none for a cut). A band "along x" is made of rows of
    ///         constant y.
    /// </summary>
    private sealed class BandCandidate
    {
        public bool RowsAlongX;
        public int Start;
        public KsRaidBreachKind Kind;
        public List<Vector2i> Band = new();
        public List<Vector2i> Island = new();
    }

    private static int RowOf(bool rowsAlongX, Vector2i tile)
    {
        return rowsAlongX ? tile.Y : tile.X;
    }

    private static int ColumnOf(bool rowsAlongX, Vector2i tile)
    {
        return rowsAlongX ? tile.X : tile.Y;
    }

    /// <summary>
    ///     Every band across the room that the theme's rules allow, judged on the room's own floor before the layout is
    ///         flood filled. For each axis and each run of <see cref="KsRaidZoneBreaches.Width"/> rows, the band is the
    ///         room's floor in those rows: all of it, and each connected piece of it when an inner wall or pillar parts
    ///         them. Rows need not be one run, nor the room a rectangle. The band keeps clear of every door, and taking
    ///         it out leaves either every piece of the room with a door (a cut, which splits the room or only holes it),
    ///         or one doorless pocket besides (an island, a strip of <see cref="MinIslandRows"/> to
    ///         <see cref="MaxIslandRows"/> rows and at most half the room).
    /// </summary>
    private static List<BandCandidate> GetCandidates(
        KsRaidRoom room,
        List<(Vector2i Door, Vector2i IntoRoom)> doors,
        KsRaidZoneBreaches settings)
    {
        var candidates = new List<BandCandidate>();
        if (room.Tiles.Count == 0 || doors.Count == 0)
            return candidates;

        var width = Math.Max(1, settings.Width);
        var roomTiles = new HashSet<Vector2i>(room.Tiles);
        var doorTiles = new List<Vector2i>();
        var entrances = new HashSet<Vector2i>();
        foreach (var (door, intoRoom) in doors)
        {
            doorTiles.Add(door);
            doorTiles.Add(door + intoRoom);
            entrances.Add(door + intoRoom);
        }

        foreach (var rowsAlongX in new[] { true, false })
        {
            var rowMin = room.Tiles.Min(tile => RowOf(rowsAlongX, tile));
            var rowMax = room.Tiles.Max(tile => RowOf(rowsAlongX, tile));

            for (var start = rowMin; start + width - 1 <= rowMax; start++)
            {
                var bandStart = start;
                var slice = room.Tiles.FindAll(tile => RowOf(rowsAlongX, tile) >= bandStart && RowOf(rowsAlongX, tile) < bandStart + width);
                if (slice.Count == 0)
                    continue;

                slice.Sort(KsTileOrder.Compare);
                var bands = new List<List<Vector2i>> { slice };
                var pieces = GetPieces(slice, new HashSet<Vector2i>(slice));
                if (pieces.Count > 1)
                    bands.AddRange(pieces);

                foreach (var band in bands)
                {
                    if (TryClassify(roomTiles, doorTiles, entrances, rowsAlongX, start, width, band) is { } candidate)
                        candidates.Add(candidate);
                }
            }
        }

        return candidates;
    }

    /// <summary>
    ///     What taking <paramref name="band"/> out of the room would make of it, judged on the room's own floor: a cut,
    ///         an island, or nothing allowed.
    /// </summary>
    private static BandCandidate? TryClassify(
        HashSet<Vector2i> roomTiles,
        List<Vector2i> doorTiles,
        HashSet<Vector2i> entrances,
        bool rowsAlongX,
        int start,
        int width,
        List<Vector2i> band)
    {
        var columnMin = band.Min(tile => ColumnOf(rowsAlongX, tile));
        var columnMax = band.Max(tile => ColumnOf(rowsAlongX, tile));
        if (columnMax - columnMin + 1 < MinBandLength)
            return null;

        // Nowhere near a door: neither the door nor the tile inside it touches the band, corners included.
        foreach (var doorTile in doorTiles)
        {
            foreach (var tile in band)
            {
                if (Math.Abs(tile.X - doorTile.X) <= 1 && Math.Abs(tile.Y - doorTile.Y) <= 1)
                    return null;
            }
        }

        var bandTiles = new HashSet<Vector2i>(band);
        var rest = new List<Vector2i>();
        foreach (var tile in roomTiles)
        {
            if (!bandTiles.Contains(tile))
                rest.Add(tile);
        }

        rest.Sort(KsTileOrder.Compare);
        List<Vector2i>? pocket = null;
        var withDoor = 0;
        foreach (var piece in GetPieces(rest, new HashSet<Vector2i>(rest)))
        {
            if (piece.Exists(entrances.Contains))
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
            Start = start,
            Kind = pocket == null ? KsRaidBreachKind.Cut : KsRaidBreachKind.Island,
            Band = band,
        };

        if (pocket == null)
            return candidate;

        // How far back from the band the pocket reaches, in rows.
        var depth = 0;
        foreach (var tile in pocket)
        {
            var row = RowOf(rowsAlongX, tile);
            depth = Math.Max(depth, row < start ? start - row : row - (start + width - 1));
        }

        if (depth < MinIslandRows || depth > MaxIslandRows || pocket.Count < MinIslandTiles || pocket.Count * 2 > roomTiles.Count)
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
