using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Minigames.Deathmatch;

/// <summary>
///     Sent to everyone on a deathmatch arena as its match ends: fade the screen to black, fully black at
///         <see cref="StartsAt"/> plus <see cref="Duration"/> (the moment the arena is torn down).
/// </summary>
[Serializable, NetSerializable]
public sealed class KsDeathmatchFadeEvent(TimeSpan startsAt, TimeSpan duration) : EntityEventArgs
{
    /// <summary>Server time the fade starts at.</summary>
    public readonly TimeSpan StartsAt = startsAt;

    public readonly TimeSpan Duration = duration;
}
