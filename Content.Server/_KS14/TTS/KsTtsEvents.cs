namespace Content.Server._KS14.TTS;

/// <summary>
///     Raised on a speaker to ask whether text-to-speech may voice the line they are saying. Cancel it when the line
///         already has a sound of its own. Handlers only change the event.
/// </summary>
[ByRefEvent]
public record struct KsCanVoiceSpeechEvent(bool Cancelled = false);
