using Robust.Shared.Utility;

namespace Content.Shared._KS14.AdminMusic;

public sealed class KsAdminMusicEntry(ResPath soundPath, float volume, TimeSpan startTime) : IEquatable<KsAdminMusicEntry>
{
    public ResPath SoundPath = soundPath;

    /// <summary>
    ///     Linear gain from 0 to 1, not decibels.
    /// </summary>
    public float Volume = volume;

    /// <summary>
    ///     Server-time that this audio started/starts playing
    ///         at.
    /// </summary>
    public TimeSpan StartTime = startTime;

    public bool Equals(KsAdminMusicEntry? other)
    {
        if (other is not { })
            return false;

        if (other.SoundPath != SoundPath ||
            other.Volume != Volume ||
            other.StartTime != StartTime)
            return false;

        return true;
    }

    public override bool Equals(object? obj)
        => obj is KsAdminMusicEntry entry && Equals(entry);

    public override int GetHashCode()
        => HashCode.Combine(SoundPath, Volume, StartTime);
}
