namespace Content.Client._KS14.Fluidmos.Vapor;

/// <summary>
///     How much of the haze shows, from 0 to 1, at the corners of a tile's quarter of a <see cref="KsHazeSplitCell"/>.
/// </summary>
/// <param name="Center">In the middle of the tile.</param>
/// <param name="Next">Halfway to the next tile.</param>
/// <param name="Previous">Halfway to the previous one.</param>
/// <param name="Middle">In the middle of the cell.</param>
public readonly record struct KsHazeQuarterShares(float Center, float Next, float Previous, float Middle)
{
    public static readonly KsHazeQuarterShares All = new(1f, 1f, 1f, 1f);
}
