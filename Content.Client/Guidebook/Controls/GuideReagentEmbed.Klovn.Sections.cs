using Content.Client._KS14.Guidebook.Controls;
using Content.Client.UserInterface.ControlExtensions;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client.Guidebook.Controls;

/// <summary>
///     Keeps a page of hundreds of cards affordable: a section's reactions are built when it's opened, and a section with
///         nothing to show isn't kept at all. The Chemicals page otherwise makes more controls than the engine styles in a
///         frame.
/// </summary>
public sealed partial class GuideReagentEmbed
{
    private readonly Dictionary<Control, KsDeferredContent> _ksDeferredContents = new();

    /// <summary>
    ///     Text of the sections that weren't kept. A search has always matched their headings.
    /// </summary>
    private readonly List<string> _ksDroppedText = new();

    private void KsDefer(Control container, Func<Control> builder)
    {
        if (!_ksDeferredContents.TryGetValue(container, out var content))
        {
            content = new KsDeferredContent((CollapsibleBody)container.Parent!, container);
            content.OnBuilt += KsEnableLinks;
            _ksDeferredContents.Add(container, content);
        }

        content.Add(builder);
    }

    private void KsEnableLinks(Control container)
    {
        if (this.TryGetParentHandler<GuidebookWindow>(out var window))
            window.KsEnableLinks(container);
    }

    private void KsDropHiddenSections()
    {
        Control[] sections = [RecipesContainer, KsFluidReactionsContainer, SourcesContainer, EffectsContainer, PlantMetabolismsContainer];
        foreach (var section in sections)
        {
            if (section.Visible)
                continue;

            section.KsCollectText(_ksDroppedText);
            section.DisposeAllChildren();
        }
    }

    private bool KsUnbuiltTextContains(string query)
    {
        foreach (var text in _ksDroppedText)
        {
            if (text.Contains(query, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        foreach (var content in _ksDeferredContents.Values)
        {
            if (content.ContainsText(query))
                return true;
        }

        return false;
    }
}
