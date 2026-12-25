namespace Content.Shared.Chat;

public sealed partial class EntitySpokeEvent
{
    /// <summary>
    ///     How the chat line was sent, so that what else voices it can leave out who the chat did.
    /// </summary>
    public ChatTransmitRange KsRange { get; init; } = ChatTransmitRange.Normal;
}
