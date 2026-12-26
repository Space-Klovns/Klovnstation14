using Robust.Client.UserInterface;
using Robust.Shared.Prototypes;

namespace Content.Client.Guidebook.Controls;

public sealed partial class GuidebookWindow
{
    /// <summary>
    ///     What the page being shown has a card for, and so what a link on it can lead to.
    /// </summary>
    private HashSet<IPrototype> _ksAvailablePrototypeLinks = new();

    /// <summary>
    ///     Enables the links in a part of the page that was built after the page opened.
    /// </summary>
    public void KsEnableLinks(Control added)
    {
        var (_, linkControls) = GetLinkableControlsAndLinks(added);
        foreach (var linkControl in linkControls)
        {
            if (linkControl.LinkedPrototype is { } prototype && _ksAvailablePrototypeLinks.Contains(prototype))
                linkControl.EnablePrototypeLink();
        }
    }
}
