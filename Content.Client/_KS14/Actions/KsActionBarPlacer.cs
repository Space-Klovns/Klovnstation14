using System.Collections.Generic;
using System.Linq;

namespace Content.Client._KS14.Actions;

/// <summary>
///     Works out where on the bar an action goes when it is gained, and what goes with it when it is lost, so that the
///         rest of the bar keeps its order.
/// </summary>
/// <remarks>
///     Empty slots come and go with the action or folder before them, or after them at the start of the bar
///         (<see cref="KsActionBarLayoutMerger"/> keeps them in the file by the same rule).
/// </remarks>
public static class KsActionBarPlacer
{
    /// <summary>
    ///     Where <paramref name="key"/> goes for the slot it has at <paramref name="savedIndex"/> of the saved layout:
    ///         after the nearest thing before it there that is on the bar.
    /// </summary>
    /// <param name="bar">What is on the bar now, one entry per slot.</param>
    public static KsActionBarPlacement FindPlace(
        List<KsActionBarConfigurationEntry> saved,
        int savedIndex,
        KsActionBarKey key,
        List<KsActionBarConfigurationEntry> bar)
    {
        var entry = saved[savedIndex];
        if (entry.Folder is { } savedFolder)
        {
            var members = GetKeys(entry);
            members.Remove(key);
            var folderIndex = bar.FindIndex(other => other.Folder != null && ContainsAny(other, members));
            if (folderIndex >= 0)
                return new KsActionBarPlacement(folderIndex) { Member = FindMemberPlace(savedFolder, key, bar[folderIndex].Folder!) };
        }

        return new KsActionBarPlacement(FindSlot(saved, savedIndex, bar))
        {
            IsNewFolder = entry.Folder != null,
            GapsBefore = saved.Take(savedIndex).All(other => other.IsGap) ? savedIndex : 0,
            GapsAfter = CountGapsAfter(saved, savedIndex),
        };
    }

    /// <summary>
    ///     The slots that go when what is in <paramref name="index"/> does: its own, and the empty ones it brought.
    /// </summary>
    public static (int Start, int Count) GetSlotsLostWith(List<KsActionBarConfigurationEntry> bar, int index)
    {
        var start = bar.Take(index).All(entry => entry.IsGap) ? 0 : index;
        return (start, index - start + 1 + CountGapsAfter(bar, index));
    }

    /// <summary>
    ///     The layout with every folder's actions loose in its place, for a player who has folders off.
    /// </summary>
    public static List<KsActionBarConfigurationEntry> WithoutFolders(List<KsActionBarConfigurationEntry> entries)
    {
        return entries.SelectMany(entry => entry is { IsGap: false, Folder: { } folder }
                ? folder.Select(member => new KsActionBarConfigurationEntry { Action = member })
                : new[] { entry })
            .ToList();
    }

    /// <summary>
    ///     Where the bar has what is in <paramref name="savedIndex"/> of the saved layout, or -1.
    /// </summary>
    /// <param name="keys">Which of the actions there to look for. Those of a folder are looked for in folders first.</param>
    public static int FindCounterpart(
        List<KsActionBarConfigurationEntry> saved,
        int savedIndex,
        HashSet<KsActionBarKey> keys,
        List<KsActionBarConfigurationEntry> bar)
    {
        if (saved[savedIndex].Folder != null)
        {
            var folderIndex = bar.FindIndex(entry => entry.Folder != null && ContainsAny(entry, keys));
            if (folderIndex >= 0)
                return folderIndex;
        }

        var barIndices = Enumerable.Range(0, bar.Count).Where(index => ContainsAny(bar[index], keys)).ToList();
        if (barIndices.Count == 0)
            return -1;

        // An action can be in several slots: the second of them there is the second of them here.
        var earlier = saved.Take(savedIndex).Count(entry => ContainsAny(entry, keys));
        return barIndices[Math.Min(earlier, barIndices.Count - 1)];
    }

    public static int CountGapsAfter(List<KsActionBarConfigurationEntry> entries, int index)
    {
        return entries.Skip(index + 1).TakeWhile(entry => entry.IsGap).Count();
    }

    public static bool ContainsAny(KsActionBarConfigurationEntry entry, HashSet<KsActionBarKey> keys)
    {
        return entry.GetActions().Any(action => keys.Contains(KsActionBarIdentity.ToKey(action)));
    }

    private static HashSet<KsActionBarKey> GetKeys(KsActionBarConfigurationEntry entry)
    {
        return entry.GetActions().Select(KsActionBarIdentity.ToKey).ToHashSet();
    }

    private static int FindSlot(
        List<KsActionBarConfigurationEntry> saved,
        int savedIndex,
        List<KsActionBarConfigurationEntry> bar)
    {
        for (var before = savedIndex - 1; before >= 0; before--)
        {
            var barIndex = FindCounterpart(saved, before, GetKeys(saved[before]), bar);
            if (barIndex >= 0)
                return barIndex + 1 + CountGapsAfter(bar, barIndex);
        }

        return 0;
    }

    private static int FindMemberPlace(
        List<KsSavedActionIdentity> savedFolder,
        KsActionBarKey key,
        List<KsSavedActionIdentity> folder)
    {
        var savedKeys = savedFolder.Select(KsActionBarIdentity.ToKey).ToList();
        for (var before = savedKeys.IndexOf(key) - 1; before >= 0; before--)
        {
            var memberIndex = folder.FindIndex(member => KsActionBarIdentity.ToKey(member) == savedKeys[before]);
            if (memberIndex >= 0)
                return memberIndex + 1;
        }

        return 0;
    }
}

/// <summary>
///     Where an action goes on the bar.
/// </summary>
/// <param name="Slot">The slot to insert it before, or the one of the folder it goes in.</param>
public readonly record struct KsActionBarPlacement(int Slot)
{
    /// <summary>
    ///     Where in the folder at <see cref="Slot"/> it goes, or null if it gets a slot of its own.
    /// </summary>
    public int? Member { get; init; }

    /// <summary>
    ///     Whether its slot holds a folder with it in, rather than just it.
    /// </summary>
    public bool IsNewFolder { get; init; }

    /// <summary>
    ///     How many empty slots go in before its own.
    /// </summary>
    public int GapsBefore { get; init; }

    /// <summary>
    ///     How many empty slots go in after its own.
    /// </summary>
    public int GapsAfter { get; init; }
}
