namespace Content.Shared._KS14.Atmos.HazeEdges;

/// <summary>
///     What is on a tile that keeps haze from going on.
/// </summary>
[Flags]
public enum KsHazeEdges : byte
{
    None = 0,

    /// <summary>
    ///     Something thin and airtight, such as a directional fan, is on the tile's north side. The tile to the north may have
    ///         one facing this way too, which is up to that tile.
    /// </summary>
    North = 1 << 0,

    East = 1 << 1,

    South = 1 << 2,

    West = 1 << 3,

    /// <summary>
    ///     Something airtight fills the tile, such as a wall, a full window or a closed door. Its sides aren't set then.
    /// </summary>
    Full = 1 << 4,
}
