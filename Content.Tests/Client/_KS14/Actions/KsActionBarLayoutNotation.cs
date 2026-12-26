#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Client._KS14.Actions;

namespace Content.Tests.Client._KS14.Actions;

/// <summary>
///     Layouts written as slots split by spaces: <c>A</c> an action, <c>[A,B]</c> a folder, <c>_</c> an empty slot.
/// </summary>
public static class KsActionBarLayoutNotation
{
    /// <param name="known">What the layout knows, if not just what it places.</param>
    public static KsActionBarConfiguration Layout(string slots, string? known = null)
    {
        var configuration = new KsActionBarConfiguration();
        foreach (var slot in slots.Split(' '))
        {
            var entry = new KsActionBarConfigurationEntry();
            if (slot.StartsWith('['))
                entry.Folder = slot.Trim('[', ']').Split(',').Select(Identity).ToList();
            else if (slot != "_")
                entry.Action = Identity(slot);

            configuration.Entries.Add(entry);
        }

        configuration.KnownActions = known == null
            ? configuration.Entries.SelectMany(entry => entry.GetActions()).ToList()
            : known.Split(' ').Select(Identity).ToList();
        return configuration;
    }

    public static string Describe(List<KsActionBarConfigurationEntry> entries)
    {
        return string.Join(' ', entries.Select(entry =>
        {
            if (entry.IsGap)
                return "_";

            return entry.Action?.ActionPrototype ??
                   $"[{string.Join(',', entry.Folder!.Select(member => member.ActionPrototype))}]";
        }));
    }

    public static KsSavedActionIdentity Identity(string action)
    {
        return new KsSavedActionIdentity { ActionPrototype = action };
    }
}
