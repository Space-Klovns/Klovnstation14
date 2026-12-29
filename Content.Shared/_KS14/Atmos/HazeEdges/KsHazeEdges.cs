namespace Content.Shared._KS14.Atmos.HazeEdges;

/// <summary>
///     What keeps haze on a tile. The sides to the south and west belong to the tiles there.
/// </summary>
[Flags]
public enum KsHazeEdges : byte
{
    None = 0,

    /// <summary>
    ///     Something thin and airtight, such as a directional fan, is between this tile and the one to the north, on either.
    /// </summary>
    North = 1 << 0,

    /// <summary>
    ///     The same, for the one to the east.
    /// </summary>
    East = 1 << 1,

    /// <summary>
    ///     Something airtight fills the tile, such as a wall, a full window or a closed door.
    /// </summary>
    Full = 1 << 2,
}
