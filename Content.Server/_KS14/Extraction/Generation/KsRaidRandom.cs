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
}
