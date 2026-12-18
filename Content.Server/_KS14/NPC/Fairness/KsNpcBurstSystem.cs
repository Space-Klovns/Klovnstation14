using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._KS14.NPC.Fairness;

/// <summary>
///     Bursts for an NPC with <see cref="KsNpcFairnessComponent.Burst"/>: past <see cref="KsNpcBurstSettings.MinRange"/> it
///         fires a drawn number of rounds, then holds fire for a drawn time (<see cref="IsPausing"/>), and begins again. It
///         keeps aiming through the pause: only the shot waits (<c>NPCCombatSystem.Klovn.Burst.cs</c>). Does nothing, and
///         rolls nothing, for an NPC without settings.
/// </summary>
public sealed partial class KsNpcBurstSystem : EntitySystem
{
    private const double StaleBurstSeconds = 3d;

    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IRobustRandom _random = default!;

    [Dependency] private EntityQuery<KsNpcFairnessComponent> _fairnessQuery = default!;

    /// <summary>
    ///     Whether <paramref name="uid"/> is between bursts at <paramref name="distance"/> from its target. False for an NPC
    ///         without settings, and for a target inside <see cref="KsNpcBurstSettings.MinRange"/>. Pure.
    /// </summary>
    public bool IsPausing(EntityUid uid, float distance)
    {
        return _fairnessQuery.TryComp(uid, out var fairnessComponent) &&
               fairnessComponent.Burst is { MaxRounds: > 0 } settings &&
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
            fairnessComponent.Burst is not { MaxRounds: > 0 } settings)
            return;

        var now = _gameTiming.CurTime;
        // Well past the pause and the gun's own interval (a slow gun may wait a second between rounds) it is a new fight.
        var stale = now - fairnessComponent.BurstLastShotAt > TimeSpan.FromSeconds(Math.Max(settings.MaxPause.TotalSeconds * 3d, StaleBurstSeconds));
        fairnessComponent.BurstLastShotAt = now;
        if (distance < settings.MinRange)
        {
            fairnessComponent.BurstRoundsLeft = 0;
            return;
        }

        // Well after its last round it is in a new fight, not the rest of the old burst.
        if (stale)
            fairnessComponent.BurstRoundsLeft = 0;

        if (fairnessComponent.BurstRoundsLeft <= 0)
            {
            var maxRounds = Math.Max(1, settings.MaxRounds);
            fairnessComponent.BurstRoundsLeft = _random.Next(Math.Min(Math.Max(1, settings.MinRounds), maxRounds), maxRounds + 1);
        }

        fairnessComponent.BurstRoundsLeft--;
        if (fairnessComponent.BurstRoundsLeft > 0)
            return;

        var pause = _random.NextFloat((float) settings.MinPause.TotalSeconds, (float) Math.Max(settings.MinPause.TotalSeconds, settings.MaxPause.TotalSeconds));
        fairnessComponent.BurstPausedUntil = now + TimeSpan.FromSeconds(pause);
    }
}
