using Robust.Shared.Audio;

namespace Content.Shared._KS14.Flood;

/// <summary>
/// The Flood's sounds, all of which vary noticeably in pitch.
/// </summary>
public static class KsFloodSounds
{
    public const float PitchVariation = 0.125f;

    public static SoundSpecifier Collection(string id, float volume = 0f)
        => new SoundCollectionSpecifier(id, GetParams(volume));

    public static SoundSpecifier Path(string path, float volume = 0f)
        => new SoundPathSpecifier(path, GetParams(volume));

    public static SoundSpecifier Path(string path, float volume, float pitch)
        => new SoundPathSpecifier(path, GetParams(volume).WithPitchScale(pitch));

    private static AudioParams GetParams(float volume)
        => AudioParams.Default.WithVariation(PitchVariation).WithVolume(volume);
}
