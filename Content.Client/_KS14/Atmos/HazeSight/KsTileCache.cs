namespace Content.Client._KS14.Atmos.HazeSight;

/// <summary>
///     Remembers something about the tiles around one place, and is cleared at no cost. Of two tiles far apart that share a slot, it
///         forgets the first.
/// </summary>
public sealed class KsTileCache<T> where T : struct
{
    /// <summary>
    ///     A power of two, wider than a screen.
    /// </summary>
    private const int Width = 64;

    private readonly (int Age, Vector2i Tile, T Value)[] _slots = new (int, Vector2i, T)[Width * Width];
    private int _age = 1;

    public void Clear()
    {
        _age++;
    }

    public bool TryGet(Vector2i tile, out T value)
    {
        ref var slot = ref _slots[Index(tile)];
        value = slot.Value;
        return slot.Age == _age && slot.Tile == tile;
    }

    public void Set(Vector2i tile, T value)
    {
        _slots[Index(tile)] = (_age, tile, value);
    }

    private static int Index(Vector2i tile)
    {
        return (tile.Y & Width - 1) * Width + (tile.X & Width - 1);
    }
}
