using System.Linq;

namespace Content.Shared._KS14.Extraction.ExfilHud;

/// <summary>
///     The only way a player's exfil intel is written (<see cref="KsRaidExfilIntelComponent"/>): the server's system
///         works out the rows, this networks them when they changed.
/// </summary>
public abstract partial class KsSharedRaidExfilIntelSystem : EntitySystem
{
    /// <summary>
    ///     Networks the rows, if they differ from what the player already has.
    /// </summary>
    protected void SetEntries(Entity<KsRaidExfilIntelComponent> intel, List<KsRaidExfilEntry> entries)
    {
        if (intel.Comp.Entries.SequenceEqual(entries))
            return;

        intel.Comp.Entries = new List<KsRaidExfilEntry>(entries);
        Dirty(intel);
    }
}
