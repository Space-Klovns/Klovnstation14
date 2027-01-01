using Robust.Shared.Audio;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.PredictedSpawning;

/// <summary>
///     The server's copy of a user-mode shot was reflected. Sent to the shot's user alone, whose client shows the reflection
///         only if its own copy has not shown that one: the two are reflected on different ticks, and sometimes by different
///         things (the walls either side of a seam).
/// </summary>
[Serializable, NetSerializable]
public sealed class KsPredictedSpawnReflectedEvent : EntityEventArgs
{
    /// <inheritdoc cref="KsPredictedSpawnImpactEvent.Projectile"/>
    public NetEntity Projectile;

    /// <inheritdoc cref="KsPredictedSpawnImpactEvent.Prototype"/>
    public EntProtoId? Prototype;

    /// <inheritdoc cref="KsPredictedSpawnImpactEvent.Prototype"/>
    public GameTick SpawnTick;

    /// <inheritdoc cref="KsPredictedSpawnComponent.ShotOrdinal"/>
    public int ShotOrdinal;

    /// <summary>
    ///     Which of the shot's reflections this is, counted from one.
    /// </summary>
    public int Reflection;

    public NetEntity Reflector;

    public SoundSpecifier? Sound;
}
