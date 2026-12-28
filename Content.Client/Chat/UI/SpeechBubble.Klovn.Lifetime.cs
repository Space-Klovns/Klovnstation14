namespace Content.Client.Chat.UI;

public abstract partial class SpeechBubble
{
    /// <summary>
    ///     Whether the bubble has been up for as long as it should be, shown or not.
    /// </summary>
    public bool KsTimeIsUp => _deathTime <= _timing.RealTime;
}
