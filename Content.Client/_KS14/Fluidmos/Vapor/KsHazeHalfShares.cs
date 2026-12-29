namespace Content.Client._KS14.Fluidmos.Vapor;

/// <summary>
///     How much of the haze shows, from 0 to 1, at the corners of half a tile's quarter of a <see cref="KsHazeSplitCell"/>.
/// </summary>
/// <param name="Center">In the middle of the tile.</param>
/// <param name="Side">Halfway to the tile beside this half.</param>
/// <param name="Middle">In the middle of the cell.</param>
public readonly record struct KsHazeHalfShares(float Center, float Side, float Middle)
{
    public static readonly KsHazeHalfShares All = new(1f, 1f, 1f);
}
