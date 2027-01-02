using System.Linq;
using Content.Shared._KS14.CCVar;
using Content.Shared.Guidebook;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client.UserInterface.Systems.Guidebook;

/// <summary>
///     Shows an open guidebook again when what it was built from changes: the client's language, or the prototypes.
/// </summary>
public sealed partial class GuidebookUIController
{
    /// <summary>
    ///     What the window was last opened with, children included.
    /// </summary>
    private (Dictionary<ProtoId<GuideEntryPrototype>, GuideEntry> Entries,
        List<ProtoId<GuideEntryPrototype>>? RootEntries,
        ProtoId<GuideEntryPrototype>? ForceRoot)? _ksShownGuides;

    private bool _ksRefreshQueued;

    public override void Initialize()
    {
        base.Initialize();

        // Both live as long as this controller does. The page is rebuilt on the next frame, once everything else that
        //      follows the change has caught up: the localisation itself, and the chemistry data the cards read.
        _configuration.OnValueChanged(KsCCVars.ClientLocale, _ => _ksRefreshQueued = true);
        _prototypeManager.PrototypesReloaded += _ => _ksRefreshQueued = true;
    }

    public override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);

        if (!_ksRefreshQueued)
            return;

        _ksRefreshQueued = false;
        KsRefreshOpenGuidebook();
    }

    /// <summary>
    ///     Rebuilds the window with the same page open and the same parts of the contents unfolded.
    /// </summary>
    private void KsRefreshOpenGuidebook()
    {
        // A closed one is built anew when it opens.
        if (_guideWindow is not { IsOpen: true } window || _ksShownGuides is not { } shown)
            return;

        var openPage = window.KsOpenPage;
        var expandedPages = window.Tree.Items
            .Where(item => item.Expanded)
            .Select(item => ((GuideEntry)item.Metadata!).Id)
            .ToHashSet();

        var entries = shown.Entries.ToDictionary(pair => pair.Key, pair => KsCurrentEntry(pair.Key, pair.Value));
        window.UpdateGuides(entries, shown.RootEntries, shown.ForceRoot, openPage);

        foreach (var item in window.Tree.Items)
            item.SetExpanded(expandedPages.Contains(((GuideEntry)item.Metadata!).Id));

        // A page reached by a link need not be in the contents.
        if (openPage is { } page && window.Tree.SelectedItem == null)
            window.HandleClick(page);
    }

    /// <summary>
    ///     A reload replaces a prototype's object. An entry that isn't a prototype was handed in, and is kept.
    /// </summary>
    private GuideEntry KsCurrentEntry(ProtoId<GuideEntryPrototype> id, GuideEntry entry)
    {
        return entry is GuideEntryPrototype && _prototypeManager.TryIndex(id, out var current) ? current : entry;
    }
}
