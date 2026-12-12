namespace Content.Server._KS14.Extraction.Generation;

/// <summary>
///     Draws shared by the raid generation stages. The draw order is part of the seed contract.
/// </summary>
public static class KsRaidRandom
{
    /// <summary>
    ///     Fisher-Yates, from the end: one draw per element but the first.
    /// </summary>
    public static void Shuffle<T>(List<T> list, System.Random random)
    {
        for (var index = list.Count - 1; index > 0; index--)
        {
            var other = random.Next(index + 1);
            (list[index], list[other]) = (list[other], list[index]);
        }
    }

    /// <summary>
    ///     One entry by weight from a roll in [0, 1) the caller drew; the last when rounding leaves the draw past every
    ///         weight. The arithmetic is in <see cref="float"/>, as the population and reinforcement picks were.
    /// </summary>
    /// <param name="totalWeight">The sum of every weight, as the caller summed it.</param>
    public static T PickWeighted<T>(IReadOnlyList<T> entries, Func<T, float> weightOf, float totalWeight, double roll)
    {
        var pick = (float) roll * totalWeight;
        foreach (var entry in entries)
        {
            pick -= weightOf(entry);
            if (pick < 0f)
                return entry;
        }

        return entries[^1];
    }
}
