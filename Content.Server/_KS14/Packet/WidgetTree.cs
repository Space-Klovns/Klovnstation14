using Content.Shared._KS14.Packets.Widgets;

namespace Content.Server._KS14.Packet;

/// <summary>
/// Walks widget elements made by scripts. Scripts can nest them in any way at any time, an element inside itself
/// included, so every walk stops at a depth and an element count, and only copies are networked.
/// </summary>
public static class WidgetTree
{
    /// <summary>
    /// Copies an element with everything inside it. A script can't change the copy, so it is safe to network.
    /// </summary>
    /// <param name="root">Element to copy.</param>
    /// <param name="maxDepth">How deep elements may be nested in <paramref name="root"/>.</param>
    /// <param name="maxElements">How many elements there may be, <paramref name="root"/> included.</param>
    /// <param name="maxText">How many characters there may be in all elements together.</param>
    /// <returns>Null if the tree is over a limit or has an empty element.</returns>
    public static T? Copy<T>(T root, int maxDepth, int maxElements, int maxText) where T : WidgetElement
    {
        return Copy(root, maxDepth, new WidgetSize(maxElements, maxText), out _);
    }

    /// <inheritdoc cref="Copy{T}(T, int, int, int)"/>
    /// <param name="size">How much of <paramref name="maxSize"/> there is.</param>
    public static T? Copy<T>(T root, int maxDepth, WidgetSize maxSize, out WidgetSize size) where T : WidgetElement
    {
        var (elementsLeft, textLeft) = maxSize;
        var copy = CopyElement(root, maxDepth, ref elementsLeft, ref textLeft) as T;
        size = new WidgetSize(maxSize.Elements - elementsLeft, maxSize.Text - textLeft);
        return copy;
    }

    /// <summary>
    /// Finds an element that isn't a container by its id. Whatever is past the limits isn't looked at.
    /// </summary>
    /// <inheritdoc cref="Copy{T}(T, int, int, int)" path="/param"/>
    public static T? Find<T>(WidgetElement root, string id, int maxDepth, int maxElements) where T : WidgetElement
    {
        return FindElement<T>(root, id, maxDepth, ref maxElements);
    }

    private static WidgetElement? CopyElement(WidgetElement? source, int depthLeft, ref int elementsLeft, ref int textLeft)
    {
        if (source == null || depthLeft < 0 || --elementsLeft < 0)
            return null;

        textLeft -= CountText(source);
        if (textLeft < 0)
            return null;

        WidgetElement[] children = [];
        if (IsContainer(source, out var sourceChildren) && !TryCopyChildren(sourceChildren, depthLeft - 1, ref elementsLeft, ref textLeft, out children))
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

    private static bool TryCopyChildren(WidgetElement[]? source, int depthLeft, ref int elementsLeft, ref int textLeft, out WidgetElement[] copies)
    {
        copies = [];
        if (source == null || source.Length > elementsLeft)
            return false;

        copies = new WidgetElement[source.Length];
        for (var i = 0; i < source.Length; i++)
        {
            if (CopyElement(source[i], depthLeft, ref elementsLeft, ref textLeft) is not { } copy)
                return false;

            copies[i] = copy;
        }

        return true;
    }

    /// <summary>
    /// How much there is to send of an element, without those inside it. Scripts can set anything to null.
    /// </summary>
    private static int CountText(WidgetElement element)
    {
        var text = element switch
        {
            WidgetButton button => (button.Text?.Length ?? 0) + (button.MethodName?.Length ?? 0),
            WidgetLabel label => label.Text?.Length ?? 0,
            _ => 0,
        };

        return text
               + (element.Id?.Length ?? 0)
               + (element.Margin?.Length ?? 0)
               + (element.Size?.Length ?? 0)
               + (element.HorizontalAligment?.Length ?? 0)
               + (element.VerticalAligment?.Length ?? 0);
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
