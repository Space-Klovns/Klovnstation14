using Robust.Client.Audio;
using Robust.Shared.Audio.Sources;

namespace Content.Client._KS14.Voice;

/// <summary>
///     One short stretch of a talker's audio, on a source of its own.
/// </summary>
internal sealed class KsVoiceChunk(IAudioSource source, AudioStream stream, float lengthSeconds, float seekSeconds) : IDisposable
{
    public readonly IAudioSource Source = source;
    public readonly float LengthSeconds = lengthSeconds;
    public readonly float SeekSeconds = seekSeconds;
    public bool Started;

    public void Dispose()
    {
        Source.StopPlaying();
        Source.Dispose();
        stream.Dispose();
    }
}
