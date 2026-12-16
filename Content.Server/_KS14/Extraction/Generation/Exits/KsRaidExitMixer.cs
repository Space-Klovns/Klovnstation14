using Content.Shared._KS14.Extraction.Themes;
using Content.Shared._KS14.Extraction.Themes.Exits;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Extraction.Generation.Exits;

/// <summary>
///     Which prototype stands on each of a raid's extraction tiles: the theme's <see cref="KsRaidExitMix"/> drawn on a
///         stream of its own, so one seed gives one mix and the layout's draws do not move.
/// </summary>
public static class KsRaidExitMixer
{
    /// <summary>
    ///     One prototype per extraction tile, in tile order: the mix's conditional kinds drawn by weight (with
    ///         replacement), the rest <paramref name="plainPrototype"/>, shuffled. At least
    ///         <see cref="KsRaidExitMix.MinUnconditional"/> plain points, and never fewer than one, whatever the mix
    ///         asks; no mix, no kinds or no weight: all plain.
    /// </summary>
    public static List<EntProtoId> Assign(KsRaidExitMix? mix, int tileCount, EntProtoId plainPrototype, System.Random random)
    {
        var assigned = new List<EntProtoId>(Math.Max(tileCount, 0));
        var conditional = GetConditionalCount(mix, tileCount);
        var totalWeight = 0f;
        if (mix != null)
        {
            foreach (var kind in mix.Kinds)
            {
                totalWeight += Math.Max(kind.Weight, 0f);
            }
        }

        if (totalWeight <= 0f)
            conditional = 0;

        for (var index = 0; index < conditional; index++)
        {
            assigned.Add(PickKind(mix!, totalWeight, random));
        }

        while (assigned.Count < tileCount)
        {
            assigned.Add(plainPrototype);
        }

        // Fisher-Yates, so which tile gets which kind comes from the same stream.
        for (var index = assigned.Count - 1; index > 0; index--)
        {
            var other = random.Next(index + 1);
            (assigned[index], assigned[other]) = (assigned[other], assigned[index]);
        }

        return assigned;
    }

    /// <summary>
    ///     How many of <paramref name="tileCount"/> extraction points the mix may make conditional: its
    ///         <see cref="KsRaidExitMix.Conditional"/>, leaving at least one plain point and its
    ///         <see cref="KsRaidExitMix.MinUnconditional"/>.
    /// </summary>
    public static int GetConditionalCount(KsRaidExitMix? mix, int tileCount)
    {
        if (mix == null)
            return 0;

        var keptPlain = Math.Max(mix.MinUnconditional, 1);
        return Math.Clamp(mix.Conditional, 0, Math.Max(tileCount - keptPlain, 0));
    }

    /// <summary>
    ///     The room of the mix's kind that stands for <paramref name="prototype"/>; null if it has none, or is no kind.
    /// </summary>
    public static KsRaidSpecialRoom? GetRoom(KsRaidExitMix? mix, EntProtoId prototype)
    {
        return mix?.Kinds.Find(kind => kind.Prototype == prototype)?.Room;
    }

    /// <summary>
    ///     <paramref name="assigned"/> with the kinds that have a room first, each group in the order it came: the
    ///         layout puts those exits on their rooms' tiles, ahead of the others.
    /// </summary>
    public static List<EntProtoId> RoomKindsFirst(KsRaidExitMix? mix, List<EntProtoId> assigned)
    {
        var ordered = assigned.FindAll(prototype => GetRoom(mix, prototype) != null);
        ordered.AddRange(assigned.FindAll(prototype => GetRoom(mix, prototype) == null));
        return ordered;
    }

    private static EntProtoId PickKind(KsRaidExitMix mix, float totalWeight, System.Random random)
    {
        var roll = (float) random.NextDouble() * totalWeight;
        foreach (var kind in mix.Kinds)
        {
            var weight = Math.Max(kind.Weight, 0f);
            if (roll < weight)
                return kind.Prototype;

            roll -= weight;
        }

        // Float rounding past the last weight: the last kind that has one.
        return mix.Kinds.FindLast(kind => kind.Weight > 0f)!.Prototype;
    }
}
