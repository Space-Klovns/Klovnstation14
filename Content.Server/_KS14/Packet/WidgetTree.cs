using Content.Shared._KS14.Packets.Widgets;

namespace Content.Server._KS14.Packet;

/// <summary>
/// Walks widget elements made by scripts. Scripts can nest them in any way at any time, an element inside itself
/// included, so every walk stops at a depth and an element count. Networking such a tree, or recursing into it
/// freely, would overflow the stack and end the server process.
/// </summary>
public static class WidgetTree
{
    /// <summary>
    /// Copies an element with everything inside it. A script can't change the copy, so it is safe to network.
    /// </summary>
    /// <param name="root">Element to copy.</param>
    /// <param name="maxDepth">How deep elements may be nested in <paramref name="root"/>.</param>
    /// <param name="maxElements">How many elements there may be, <paramref name="root"/> included.</param>
    /// <returns>Null if the tree is over a limit or has an empty element.</returns>
    public static T? Copy<T>(T root, int maxDepth, int maxElements) where T : WidgetElement
    {
        return CopyElement(root, maxDepth, ref maxElements) as T;
    }

    /// <summary>
    /// Finds an element that isn't a container by its id. Whatever is past the limits isn't looked at.
    /// </summary>
    /// <inheritdoc cref="Copy{T}" path="/param"/>
    public static T? Find<T>(WidgetElement root, string id, int maxDepth, int maxElements) where T : WidgetElement
    {
        return FindElement<T>(root, id, maxDepth, ref maxElements);
    }

    private static WidgetElement? CopyElement(WidgetElement? source, int depthLeft, ref int elementsLeft)
    {
        if (source == null || depthLeft < 0 || --elementsLeft < 0)
            return null;

        WidgetElement[] children = [];
        if (IsContainer(source, out var sourceChildren) && !TryCopyChildren(sourceChildren, depthLeft - 1, ref elementsLeft, out children))
            return null;

        WidgetElement? copy = source switch
        {
            Widget => new Widget(source.Id) { Elements = children },
            WidgetContainer => new WidgetContainer(source.Id, children),
            WidgetButton button => new WidgetButton(source.Id, button.Text, button.MethodName),
            WidgetLabel label => new WidgetLabel(source.Id, label.Text),
            WidgetTextEdit textEdit => new WidgetTextEdit(source.Id, textEdit.ReadOnly),
            _ => null,
        };

        if (copy == null)
            return null;

        copy.Margin = source.Margin;
        copy.Size = source.Size;
        copy.HorizontalAligment = source.HorizontalAligment;
        copy.VerticalAligment = source.VerticalAligment;
        return copy;
    }

    private static bool TryCopyChildren(WidgetElement[]? source, int depthLeft, ref int elementsLeft, out WidgetElement[] copies)
    {
        copies = [];
        if (source == null || source.Length > elementsLeft)
            return false;

        copies = new WidgetElement[source.Length];
        for (var i = 0; i < source.Length; i++)
        {
            if (CopyElement(source[i], depthLeft, ref elementsLeft) is not { } copy)
                return false;

            copies[i] = copy;
        }

        return true;
    }

    private static T? FindElement<T>(WidgetElement? element, string id, int depthLeft, ref int elementsLeft) where T : WidgetElement
    {
        if (element == null || depthLeft < 0 || --elementsLeft < 0)
            return null;

        if (!IsContainer(element, out var children))
            return element.Id == id ? element as T : null;

        foreach (var child in children ?? [])
        {
            if (elementsLeft <= 0)
                break;

            if (FindElement<T>(child, id, depthLeft - 1, ref elementsLeft) is { } found)
                return found;
        }

        return null;
    }

    private static bool IsContainer(WidgetElement element, out WidgetElement[]? children)
    {
        children = element switch
        {
            Widget widget => widget.Elements,
            WidgetContainer container => container.Elements,
            _ => null,
        };

        return element is Widget or WidgetContainer;
    }
}
