namespace Content.Shared._KS14.Procedural;

/// <summary>
///     The shared rule of "cable follows the middle of a wide corridor": a tile costs a little extra to lay cable on
///         the nearer it is to a wall, up to <see cref="WallDistance"/> steps away from it. The dungeon's AutoCabling pass
///         and the raid's cable router both read this one number; each weighs the extra in its own unit
///         (<c>DungeonJob.KsCentringCostPerStep</c> against its step of 1, <c>KsRaidCableRouter</c>'s whole units against its
///         step of 8), so the cheapest paths agree on where the middle is.
/// </summary>
public static class KsCorridorCentring
{
    /// <summary>
    ///     The wall distance (a wall tile is 0) from which a tile counts as clear of the walls and costs nothing extra.
    /// </summary>
    public const int WallDistance = 3;
}
