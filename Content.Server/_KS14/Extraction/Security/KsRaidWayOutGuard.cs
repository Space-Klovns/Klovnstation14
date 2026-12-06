using Content.Server._KS14.Extraction.Generation;

namespace Content.Server._KS14.Extraction.Security;

/// <summary>
///     Keeps every insertion of a raid map that has a fixture-free walk to an extraction point having one, while
///         security fixtures are placed: a fixture that must stand where it stands is <see cref="Block"/>ed; one that
///         may be left out is placed only if <see cref="KeepsAWayOut"/> says its tiles take no insertion's last such
///         walk.
/// </summary>
/// <remarks>
///     A walk is over the layout's reachable tiles (<see cref="KsRaidMapComponent.Distance"/>), doors included, from
///         tile to tile by the four sides. An insertion with no such walk already (a hand-built map, a map with no
///         extraction, an extraction only behind the core's connector fixtures) holds nothing back.
/// </remarks>
public sealed class KsRaidWayOutGuard
{
    private readonly KsRaidMapComponent _raidMapComponent;
    private readonly HashSet<Vector2i> _blockedTiles;
    /// <summary>
    ///     How many insertions can walk out round <see cref="_blockedTiles"/>; null until asked for again.
    /// </summary>
    private int? _insertionsOut;

    /// <param name="blockedTiles">Tiles already standing in the way; the guard keeps its own copy.</param>
    public KsRaidWayOutGuard(KsRaidMapComponent raidMapComponent, IEnumerable<Vector2i> blockedTiles)
    {
        _raidMapComponent = raidMapComponent;
        _blockedTiles = new HashSet<Vector2i>(blockedTiles);
    }

    /// <summary>
    ///     Whether every insertion that can walk out now still can with <paramref name="tiles"/> in the way as well.
    /// </summary>
    public bool KeepsAWayOut(List<Vector2i> tiles)
    {
        _insertionsOut ??= CountInsertionsOut(extraTiles: null);
        return CountInsertionsOut(tiles) >= _insertionsOut;
    }

    /// <summary>
    ///     Counts <paramref name="tiles"/> as in the way from now on, whatever that costs.
    /// </summary>
    public void Block(List<Vector2i> tiles)
    {
        _blockedTiles.UnionWith(tiles);
        _insertionsOut = null;
    }

    /// <summary>
    ///     How many insertion tiles a walk from the extraction tiles reaches, with <paramref name="extraTiles"/> blocked
    ///         as well.
    /// </summary>
    private int CountInsertionsOut(List<Vector2i>? extraTiles)
    {
        var reached = new HashSet<Vector2i>();
        var queue = new Queue<Vector2i>();
        foreach (var extraction in _raidMapComponent.ExtractionTiles)
        {
            if (IsWalkable(extraction, extraTiles) && reached.Add(extraction))
                queue.Enqueue(extraction);
        }

        while (queue.TryDequeue(out var tile))
        {
            foreach (var offset in KsRaidTileSystem.Neighbours)
            {
                var next = tile + offset;
                if (IsWalkable(next, extraTiles) && reached.Add(next))
                    queue.Enqueue(next);
            }
        }

        var count = 0;
        foreach (var insertion in _raidMapComponent.InsertionTiles)
        {
            if (reached.Contains(insertion))
                count++;
        }

        return count;
    }

    private bool IsWalkable(Vector2i tile, List<Vector2i>? extraTiles)
    {
        return _raidMapComponent.Distance.ContainsKey(tile)
               && !_blockedTiles.Contains(tile)
               && (extraTiles == null || !extraTiles.Contains(tile));
    }
}
