using System.Linq;
using Content.Shared._KS14.Packets.BUI;
using Robust.Shared.Serialization;

namespace Content.Server._KS14.Packet;

/// <summary>
/// The widgets and elements that an executor's scripts showed or changed since they were last sent to clients, each only as
/// it was the last time.
/// </summary>
public sealed class WidgetMessages
{
    private readonly List<(string Id, WidgetSize Size, BoundUserInterfaceMessage Message)> _messages = new();

    public int Count => _messages.Count;

    /// <summary>
    /// The caller bounds how many widgets there are.
    /// </summary>
    public void Add(string id, WidgetSendMessage message)
    {
        Replace(id, default, message);
    }

    /// <param name="maxSize">Of all updates together.</param>
    /// <returns>False if there are too many already.</returns>
    public bool TryAdd(string id, WidgetSize size, WidgetUpdateElementMessage message, WidgetSize maxSize)
    {
        var others = _messages.Where(other => other.Message is WidgetUpdateElementMessage && other.Id != id).ToArray();
        if (others.Sum(other => other.Size.Elements) + size.Elements > maxSize.Elements
            || others.Sum(other => other.Size.Text) + size.Text > maxSize.Text)
            return false;

        Replace(id, size, message);
        return true;
    }

    private void Replace(string id, WidgetSize size, BoundUserInterfaceMessage message)
    {
        _messages.RemoveAll(other => other.Id == id && other.Message.GetType() == message.GetType());
        _messages.Add((id, size, message));
    }

    /// <returns>In the order they were added.</returns>
    public BoundUserInterfaceMessage[] TakeAll()
    {
        if (_messages.Count == 0)
            return [];

        var messages = _messages.Select(other => other.Message).ToArray();
        _messages.Clear();
        return messages;
    }
}

/// <param name="Elements">Those inside others included.</param>
/// <param name="Text">Characters in all of them.</param>
public readonly record struct WidgetSize(int Elements, int Text);
