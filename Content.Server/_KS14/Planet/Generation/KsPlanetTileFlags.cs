namespace Content.Server._KS14.Planet.Generation;

[Flags]
internal enum KsPlanetTileFlags : byte
{
    None = 0,

    /// <summary>
    ///     Can't be walked through, or shouldn't be: rock, lava. Connectivity cuts paths through it.
    /// </summary>
    Blocking = 1 << 0,

    /// <summary>
    ///     Flora and mobs keep their distance from it.
    /// </summary>
    Barrier = 1 << 1,

    /// <summary>
    ///     Kept clear for a grid, a ruin or a gate.
    /// </summary>
    Reserved = 1 << 2,

    /// <summary>
    ///     Holds a liquid entity (a river's core). A path cut through it leaves the tile that was under it.
    /// </summary>
    Liquid = 1 << 3,

    /// <summary>
    ///     A marker already went here.
    /// </summary>
    Occupied = 1 << 4,

    Visited = 1 << 5,

    /// <summary>
    ///     Past the edge of a planet that doesn't wrap: nothing at all.
    /// </summary>
    Outside = 1 << 6,
}
