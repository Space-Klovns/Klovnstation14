namespace Content.Server._KS14.Extraction.Population;

/// <summary>
///     What <see cref="KsRaidSightSystem"/> has answered about watchers' sight, by tile and sight range: sight is a ray cast per watcher, and one pass asks about a tile more
///         than once. Good only while the watchers stay the same and where they stood: make or clear one per pass.
/// </summary>
public sealed class KsRaidSightCache
{
    private readonly Dictionary<(Vector2i Tile, float SightRange), bool> _seen = new();

    public bool TryGet(Vector2i tile, float sightRange, out bool seen)
    {
        return _seen.TryGetValue((tile, sightRange), out seen);
    }

    public void Set(Vector2i tile, float sightRange, bool seen)
    {
        _seen[(tile, sightRange)] = seen;
    }

    public void Clear()
    {
        _seen.Clear();
    }
}
