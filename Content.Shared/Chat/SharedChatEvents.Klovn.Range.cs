namespace Content.Shared.Chat;

public sealed partial class EntitySpokeEvent
{
    /// <summary>
    ///     How a whisper was sent, so that what voices it can leave out who the chat did. Always normal for speech and
    ///         radio, which are voiced to everyone near whatever the chat shows.
    /// </summary>
    public ChatTransmitRange KsRange { get; init; } = ChatTransmitRange.Normal;
}
