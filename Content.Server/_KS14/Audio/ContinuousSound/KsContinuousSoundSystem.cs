using Content.Shared._KS14.Audio.ContinuousSound;

namespace Content.Server._KS14.Audio.ContinuousSound;

/// <inheritdoc/>
public sealed partial class KsContinuousSoundSystem : KsSharedContinuousSoundSystem
{
    private static readonly TimeSpan PruneInterval = TimeSpan.FromSeconds(1);

    private TimeSpan _nextPrune;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = GameTiming.CurTime;
        if (now < _nextPrune)
            return;

        _nextPrune = now + PruneInterval;
        PruneExpiredStopped(now);
    }

    /// <summary>
    ///     Drops stop records older than <see cref="KsSharedContinuousSoundSystem.StoppedRecordLifetime"/> from every
    ///         emitter, including ones that have been idle since they stopped.
    /// </summary>
    public void PruneExpiredStopped(TimeSpan now)
    {
        var query = AllEntityQuery<KsContinuousSoundComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var component, out _))
        {
            if (PruneStopped(component, now))
                Dirty(uid, component);
        }
    }
}
