using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client.UserInterface.ControlExtensions;

public static partial class ControlExtension
{
    /// <summary>
    ///     Adds every text <see cref="ChildrenContainText"/> would search, for searching it after the controls are gone.
    /// </summary>
    public static void KsCollectText(this Control parent, List<string> texts)
    {
        foreach (var label in parent.GetControlOfType<Label>())
        {
            if (label.Text != null)
                texts.Add(label.Text);
        }

        foreach (var label in parent.GetControlOfType<RichTextLabel>())
        {
            if (label.GetMessage() is { } text)
                texts.Add(text);
        }
    }
}
