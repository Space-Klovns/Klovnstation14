using Robust.Client.UserInterface.Controls;
using Robust.Shared.Utility;

namespace Content.Client._KS14.Tgui.TextSelection;

public static class KsOutputPanelExtensions
{
    /// <summary>
    ///     <see cref="OutputPanel.SetMessage(Index, FormattedMessage, Type[], Color?)"/> for a panel whose text can be selected.
    ///         The panel has no way to tell that a message was replaced, so this tells the selection.
    /// </summary>
    public static void KsReplaceMessage(this OutputPanel panel, int index, FormattedMessage message, Type[]? tagsAllowed)
    {
        panel.SetMessage(index, message, tagsAllowed);
        panel.UserInterfaceManager.GetUIController<KsTguiTextSelectionUIController>().OnMessageReplaced(panel, index);
    }
}
