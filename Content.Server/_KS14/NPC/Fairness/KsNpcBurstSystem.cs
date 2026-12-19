using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._KS14.NPC.Fairness;

/// <summary>
///     Bursts for an NPC with <see cref="KsNpcFairnessComponent.Burst"/>: past <see cref="KsNpcBurstSettings.MinRange"/> it
///         fires a drawn number of rounds, then holds fire for a drawn time (<see cref="IsPausing"/>), and begins again. It
///         keeps aiming through the pause: only the shot waits (<c>NPCCombatSystem.Ranged.cs</c> asks, and counts each round
///         with <see cref="NoteShot"/>). Does nothing, and rolls nothing, for an NPC without settings.
/// </summary>
public sealed partial class KsNpcBurstSystem : EntitySystem
{
    /// <summary>
    ///     A burst whose last round was longer ago than this, or than three of its longest pauses, is over: the next round
    ///         starts a new one. It covers a slow gun's gap between rounds, and an NPC that has moved on to a new fight.
    /// </summary>
    private static readonly TimeSpan MinimumStaleTime = TimeSpan.FromSeconds(3);

    private const int StalePauseCount = 3;

    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IRobustRandom _random = default!;

    [Dependency] private EntityQuery<KsNpcFairnessComponent> _fairnessQuery = default!;

    /// <summary>
    ///     A range that runs the wrong way round is a mistake in the prototype: reported here, where the NPC is made, rather than
    ///         quietly bent into something else when it shoots.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnFairnessInit(Entity<KsNpcFairnessComponent> entity, ref ComponentInit args)
    {
        if (entity.Comp.Burst is not { } settings)
            return;

        if (settings.MinRounds < 1 || settings.MinRounds > settings.MaxRounds)
            Log.Error($"{ToPrettyString(entity)}: burst rounds {settings.MinRounds}..{settings.MaxRounds} are not a range of at least one round");

        if (settings.MinPause > settings.MaxPause)
            Log.Error($"{ToPrettyString(entity)}: burst pause {settings.MinPause}..{settings.MaxPause} runs backwards");
    }

    /// <summary>
    ///     Whether <paramref name="uid"/> is between bursts at <paramref name="distance"/> from its target. False for an NPC
    ///         without settings, and for a target inside <see cref="KsNpcBurstSettings.MinRange"/>. Pure.
    /// </summary>
    public bool IsPausing(EntityUid uid, float distance)
    {
        return _fairnessQuery.TryComp(uid, out var fairnessComponent) &&
               fairnessComponent.Burst is { } settings &&
               distance >= settings.MinRange &&
               _gameTiming.CurTime < fairnessComponent.BurstPausedUntil;
    }

    /// <summary>
    ///     <paramref name="uid"/> has fired a round at <paramref name="distance"/> from its target: counts it into the burst,
    ///         and starts the pause when the burst is complete. A shot from inside the minimum range ends any burst.
    /// </summary>
    public void NoteShot(EntityUid uid, float distance)
    {
        if (!_fairnessQuery.TryComp(uid, out var fairnessComponent) ||
            fairnessComponent.Burst is not { } settings)
            return;

        var now = _gameTiming.CurTime;
        var staleTime = TimeSpan.FromTicks(Math.Max(MinimumStaleTime.Ticks, settings.MaxPause.Ticks * StalePauseCount));
        var stale = now - fairnessComponent.BurstLastShotAt > staleTime;
        fairnessComponent.BurstLastShotAt = now;

        if (distance < settings.MinRange || stale)
            fairnessComponent.BurstRoundsLeft = 0;

        if (distance < settings.MinRange)
            return;

        if (fairnessComponent.BurstRoundsLeft <= 0)
            fairnessComponent.BurstRoundsLeft = _random.Next(settings.MinRounds, settings.MaxRounds + 1);

        fairnessComponent.BurstRoundsLeft--;
        if (fairnessComponent.BurstRoundsLeft > 0)
            return;

        fairnessComponent.BurstPausedUntil = now + _random.Next(settings.MinPause, settings.MaxPause);
    }
}
