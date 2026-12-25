using System.Collections.Generic;
using System.Linq;

namespace Content.Client._KS14.Actions;

/// <summary>
///     Joins the bar as it is now with the layout saved before it, so that saving while other actions are held (as a
///         ghost, or with a jetpack put away) doesn't forget where the rest go.
/// </summary>
/// <remarks>
///     An action the player holds is wherever the bar now has it, or off the bar if it has it nowhere. One they don't
///         hold is carried over from the previous layout, right after what it used to come after.
/// </remarks>
public static class KsActionBarLayoutMerger
{
    /// <summary>
    ///     How many actions that aren't held a layout remembers. Past it, those held longest ago are forgotten, so a file
    ///         kept over hundreds of rounds stops growing.
    /// </summary>
    public const int MaximumCarriedActions = 256;

    /// <param name="live">The bar as it is now. Left as it is.</param>
    /// <param name="previous">The layout last loaded or saved. Left as it is.</param>
    public static KsActionBarConfiguration Merge(
        KsActionBarConfiguration live,
        KsActionBarConfiguration previous,
        int maximumCarriedActions = MaximumCarriedActions)
    {
        var merged = new KsActionBarConfiguration
        {
            Entries = live.Entries.Select(CopyEntry).ToList(),
            KnownActions = live.KnownActions.ToList(),
        };

        var held = live.KnownActions.Select(KsActionBarIdentity.ToKey).ToHashSet();
        var carried = new HashSet<KsActionBarKey>();

        // The held ones go first and the rest keep their order, so the list runs from held last to held longest ago.
        foreach (var known in previous.KnownActions)
        {
            if (carried.Count >= maximumCarriedActions)
                break;

            var key = KsActionBarIdentity.ToKey(known);
            if (!held.Contains(key) && carried.Add(key))
                merged.KnownActions.Add(known);
        }

        CarryEntries(merged.Entries, previous.Entries, held, carried);

        while (merged.Entries.Count > 0 && merged.Entries[^1].IsGap)
            merged.Entries.RemoveAt(merged.Entries.Count - 1);

        return merged;
    }

    /// <summary>
    ///     Whether the empty slot at <paramref name="index"/> shows on the bar of a player holding
    ///         <paramref name="held"/>. It goes with the action or folder before it, or after it at the start of the bar:
    ///         without that it closes up too, or a ghost's bar would start with a living body's gaps.
    /// </summary>
    public static bool IsGapShown(List<KsActionBarConfigurationEntry> entries, int index, HashSet<KsActionBarKey> held)
    {
        return GetGapOwner(entries, index) is { } owner && ContainsAny(owner, held);
    }

    private static void CarryEntries(
        List<KsActionBarConfigurationEntry> merged,
        List<KsActionBarConfigurationEntry> previous,
        HashSet<KsActionBarKey> held,
        HashSet<KsActionBarKey> carried)
    {
        // Where the last entry looked at ended up: what is carried next goes right after it.
        var lastIndex = -1;

        for (var index = 0; index < previous.Count; index++)
        {
            var entry = previous[index];
            if (entry.IsGap)
            {
                if (IsGapShown(previous, index, held))
                {
                    // It was on the bar, which has it still unless the player filled it.
                    if (lastIndex + 1 < merged.Count && merged[lastIndex + 1].IsGap)
                        lastIndex++;
                }
                else if (GetGapOwner(previous, index) is { } owner && ContainsAny(owner, carried))
                {
                    merged.Insert(++lastIndex, new KsActionBarConfigurationEntry());
                }

                continue;
            }

            var mergedIndex = FindHeldPart(merged, entry, held);
            if (mergedIndex >= 0)
                lastIndex = mergedIndex;

            if (ContainsAny(entry, carried))
                CarryEntry(merged, entry, mergedIndex, ref lastIndex, carried);
        }
    }

    /// <param name="mergedIndex">Where the part of the entry that is held is now, or -1.</param>
    private static void CarryEntry(
        List<KsActionBarConfigurationEntry> merged,
        KsActionBarConfigurationEntry entry,
        int mergedIndex,
        ref int lastIndex,
        HashSet<KsActionBarKey> carried)
    {
        if (entry.Folder == null)
        {
            merged.Insert(++lastIndex, CopyEntry(entry));
            return;
        }

        if (mergedIndex >= 0 && merged[mergedIndex].Folder is { } mergedFolder)
        {
            CarryMembers(mergedFolder, entry.Folder, carried);
            return;
        }

        var members = entry.Folder.Where(member => carried.Contains(KsActionBarIdentity.ToKey(member))).ToList();
        if (mergedIndex < 0)
        {
            merged.Insert(++lastIndex, new KsActionBarConfigurationEntry { Folder = members });
            return;
        }

        // The rest of the folder is loose on the bar, so the player took it apart.
        foreach (var member in members)
        {
            merged.Insert(++lastIndex, new KsActionBarConfigurationEntry { Action = member });
        }
    }

    private static void CarryMembers(
        List<KsSavedActionIdentity> mergedFolder,
        List<KsSavedActionIdentity> previousFolder,
        HashSet<KsActionBarKey> carried)
    {
        var lastIndex = -1;
        foreach (var member in previousFolder)
        {
            var key = KsActionBarIdentity.ToKey(member);
            if (carried.Contains(key))
            {
                mergedFolder.Insert(++lastIndex, member);
                continue;
            }

            var mergedIndex = mergedFolder.FindIndex(other => KsActionBarIdentity.ToKey(other) == key);
            if (mergedIndex >= 0)
                lastIndex = mergedIndex;
        }
    }

    /// <summary>
    ///     Where the bar now has any held action of <paramref name="entry"/>, looking in folders first, or -1.
    /// </summary>
    private static int FindHeldPart(
        List<KsActionBarConfigurationEntry> merged,
        KsActionBarConfigurationEntry entry,
        HashSet<KsActionBarKey> held)
    {
        var heldPart = entry.GetActions().Select(KsActionBarIdentity.ToKey).Where(held.Contains).ToHashSet();
        if (heldPart.Count == 0)
            return -1;

        var folderIndex = entry.Folder == null
            ? -1
            : merged.FindIndex(other => other.Folder != null && ContainsAny(other, heldPart));

        return folderIndex >= 0 ? folderIndex : merged.FindIndex(other => ContainsAny(other, heldPart));
    }

    private static KsActionBarConfigurationEntry? GetGapOwner(List<KsActionBarConfigurationEntry> entries, int index)
    {
        for (var before = index - 1; before >= 0; before--)
        {
            if (!entries[before].IsGap)
                return entries[before];
        }

        for (var after = index + 1; after < entries.Count; after++)
        {
            if (!entries[after].IsGap)
                return entries[after];
        }

        return null;
    }

    private static bool ContainsAny(KsActionBarConfigurationEntry entry, HashSet<KsActionBarKey> keys)
    {
        return entry.GetActions().Any(action => keys.Contains(KsActionBarIdentity.ToKey(action)));
    }

    private static KsActionBarConfigurationEntry CopyEntry(KsActionBarConfigurationEntry entry)
    {
        return new KsActionBarConfigurationEntry { Action = entry.Action, Folder = entry.Folder?.ToList() };
    }
}
