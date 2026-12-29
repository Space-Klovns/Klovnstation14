using System.Runtime.InteropServices;
using Content.Server._KS14.NPC.Dangers;
using Content.Server.NPC.Pathfinding;
using Content.Shared.NPC;
using Content.Shared.NPC.Prototypes;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.NPC.Pathfinding;

/// <summary>
///     What a tile poses, and what it and the tiles touching it pose between them.
/// </summary>
public struct TileDanger
{
    public NpcTileDangerKind Posed;
    public NpcTileDangerKind Near;
}

/// <summary>
///     The sorts of danger on a grid: every one there is, and those with a source that exempts nobody.
/// </summary>
public struct GridDangers
{
    public NpcTileDangerKind Present;
    public NpcTileDangerKind Unexempt;
}

/// <summary>
///     Dangers by tile and by grid, from one sort of source. <see cref="PathfindingSystem"/> has two, of what is
///         impassable and of what it sweeps for, which never hold the same sort of danger, so that what one holds of a
///         sort is all there is of it.
/// </summary>
public sealed class TileDangerLayer
{
    /// <summary>
    ///     Each tile of a chunk, by <see cref="PathPoly.TileIndex"/>. Only chunks with a danger in or next to them.
    ///         Tiles near one are worked out here rather than looked up on the way, as a search reads this far more often.
    /// </summary>
    public readonly Dictionary<PathChunkKey, TileDanger[]> Tiles = new();

    /// <summary>
    ///     Cleared arrays from <see cref="Tiles"/>, so that a fire burning on does not allocate.
    /// </summary>
    public readonly Stack<TileDanger[]> SpareTiles = new();

    /// <summary>
    ///     Each grid with a danger on it.
    /// </summary>
    public readonly Dictionary<EntityUid, GridDangers> Grids = new();

    /// <summary>
    ///     For a sort of danger on a grid whose every source there exempts some factions, the factions they all exempt.
    /// </summary>
    public readonly Dictionary<(EntityUid Grid, NpcTileDangerKind Kind), HashSet<ProtoId<NpcFactionPrototype>>> Exemptions = new();

    /// <summary>
    ///     Cleared sets from <see cref="Exemptions"/>.
    /// </summary>
    public readonly Stack<HashSet<ProtoId<NpcFactionPrototype>>> SpareExemptions = new();

    /// <summary>
    ///     What it held, and where, at the last rebuild: a sum of hashes, so the order things are found in does not count.
    /// </summary>
    public int Hash;

    public void Clear()
    {
        foreach (var tiles in Tiles.Values)
        {
            Array.Clear(tiles);
            SpareTiles.Push(tiles);
        }

        Tiles.Clear();
        Grids.Clear();

        foreach (var factions in Exemptions.Values)
        {
            factions.Clear();
            SpareExemptions.Push(factions);
        }

        Exemptions.Clear();
    }

    public void Add(EntityUid gridUid, Vector2i tile, NpcTileDangerKind dangers, HashSet<ProtoId<NpcFactionPrototype>>? exemptFactions)
    {
        AddGrid(gridUid, dangers, exemptFactions);

        var origin = PathChunkKey.GetOrigin(tile);
        var tiles = GetChunk(gridUid, origin);

        tiles[GetTileIndex(tile)].Posed |= dangers;

        for (var x = -1; x <= 1; x++)
        {
            for (var y = -1; y <= 1; y++)
            {
                var near = tile + new Vector2i(x, y);
                var nearOrigin = PathChunkKey.GetOrigin(near);

                // Nearly always the one chunk, and fires come in their hundreds.
                if (nearOrigin != origin)
                {
                    origin = nearOrigin;
                    tiles = GetChunk(gridUid, origin);
                }

                tiles[GetTileIndex(near)].Near |= dangers;
            }
        }
    }

    private void AddGrid(EntityUid gridUid, NpcTileDangerKind dangers, HashSet<ProtoId<NpcFactionPrototype>>? exemptFactions)
    {
        ref var gridDangers = ref CollectionsMarshal.GetValueRefOrAddDefault(Grids, gridUid, out _);
        gridDangers.Present |= dangers;

        if (exemptFactions == null || exemptFactions.Count == 0)
        {
            gridDangers.Unexempt |= dangers;
            return;
        }

        for (var bit = 1; bit <= byte.MaxValue; bit <<= 1)
        {
            var kind = (NpcTileDangerKind) bit;
            if ((dangers & kind) == 0x0)
                continue;

            if (Exemptions.TryGetValue((gridUid, kind), out var factions))
            {
                factions.IntersectWith(exemptFactions);
                continue;
            }

            factions = SpareExemptions.TryPop(out var spareFactions) ? spareFactions : new HashSet<ProtoId<NpcFactionPrototype>>();
            factions.UnionWith(exemptFactions);
            Exemptions[(gridUid, kind)] = factions;
        }
    }

    private TileDanger[] GetChunk(EntityUid gridUid, Vector2i origin)
    {
        var key = new PathChunkKey(gridUid, origin);

        if (!Tiles.TryGetValue(key, out var tiles))
        {
            tiles = SpareTiles.TryPop(out var spareTiles) ? spareTiles : new TileDanger[SharedPathfindingSystem.ChunkSize * SharedPathfindingSystem.ChunkSize];
            Tiles[key] = tiles;
        }

        return tiles;
    }

    /// <summary>
    ///     Where <paramref name="tile"/> is in its chunk's array of <see cref="Tiles"/>.
    /// </summary>
    public static int GetTileIndex(Vector2i tile)
    {
        const int size = SharedPathfindingSystem.ChunkSize;
        return MathHelper.Mod(tile.X, size) * size + MathHelper.Mod(tile.Y, size);
    }
}
