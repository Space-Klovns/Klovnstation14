namespace Content.Server._KS14.Audio.Jukebox;

/// <summary>
///     Raised on a jukebox when its own update starts or ends its audio stream, where no message from a player did it:
///         autoplay starting the next track, and a track running out. A player's choices reach it as the
///         <c>Jukebox*Message</c>s, which anything can subscribe to.
/// </summary>
[ByRefEvent]
public readonly record struct KsJukeboxStreamChangedEvent;
