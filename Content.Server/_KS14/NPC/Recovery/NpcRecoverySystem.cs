using Content.Server._KS14.NPC.Squad;
using Content.Server._KS14.NPC.Systems;
using Content.Server._KS14.NPC.Utility;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Timing;

namespace Content.Server._KS14.NPC.Recovery;

/// <summary>
///     Decides how long an NPC with <see cref="NpcRecoveryComponent"/> waits for its meds to work. It starts when the NPC
///         uses them, and ends once it has its health back, after long enough, or if it goes down. It ends for good: an
///         NPC that has recovered and takes one more scratch goes on fighting, rather than running back into hiding.
///         HTN does the waiting.
///     <para>
///         An NPC can also be held this way for a set time with no meds at all (<see cref="StartHold"/>): a raid NPC breaking
///             off hurt (<c>KsNpcSurviveSystem</c>). Only the time, or going down, ends that.
///     </para>
/// </summary>
public sealed partial class NpcRecoverySystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private NpcSensorSystem _npcSensorSystem = default!;
    [Dependency] private NpcSquadSystem _npcSquadSystem = default!;

    [Dependency] private EntityQuery<NpcRecoveringComponent> _recoveringQuery = default!;
    [Dependency] private EntityQuery<NpcRecoveryComponent> _recoveryQuery = default!;

    private static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(0.5);

    private TimeSpan _nextUpdate;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _gameTiming.CurTime;
        if (!NpcThrottle.TryConsume(ref _nextUpdate, now, UpdateInterval))
            return;

        UpdateNow(now);
    }

    /// <summary>
    ///     Whether <paramref name="uid"/> is waiting for its meds to work.
    /// </summary>
    public bool IsRecovering(EntityUid uid)
    {
        return _recoveringQuery.HasComp(uid);
    }

    /// <summary>
    ///     Starts <paramref name="entity"/> waiting for its meds to work, or restarts the wait if it already is. Does
    ///         nothing for an NPC without <see cref="NpcRecoveryComponent"/>.
    /// </summary>
    public void StartRecovery(Entity<NpcRecoveryComponent?> entity)
    {
        if (!_recoveryQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false))
            return;

        var recoveringComponent = EnsureComp<NpcRecoveringComponent>(entity.Owner);
        recoveringComponent.EndTime = _gameTiming.CurTime + entity.Comp.MaxDuration;
        recoveringComponent.UntilHealed = true;
    }

    /// <summary>
    ///     Holds <paramref name="uid"/> as if waiting for meds, for <paramref name="duration"/> whatever its health, or until it
    ///         goes down. Replaces any wait it is already in. Needs no <see cref="NpcRecoveryComponent"/>.
    /// </summary>
    public void StartHold(EntityUid uid, TimeSpan duration)
    {
        var recoveringComponent = EnsureComp<NpcRecoveringComponent>(uid);
        recoveringComponent.EndTime = _gameTiming.CurTime + duration;
        recoveringComponent.UntilHealed = false;
    }

    /// <summary>
    ///     Runs one update right now, whether one is due or not. For tests.
    /// </summary>
    internal void UpdateNow()
    {
        UpdateNow(_gameTiming.CurTime);
    }

    private void UpdateNow(TimeSpan now)
    {
        var enumerator = EntityQueryEnumerator<NpcRecoveringComponent>();
        while (enumerator.MoveNext(out var uid, out var recoveringComponent))
        {
            if (now < recoveringComponent.EndTime && _mobStateSystem.IsAlive(uid) && !IsHealed((uid, recoveringComponent)))
                continue;

            RemCompDeferred<NpcRecoveringComponent>(uid);
            _npcSensorSystem.RequestReplan(uid);
        }
    }

    private bool IsHealed(Entity<NpcRecoveringComponent> entity)
    {
        return entity.Comp.UntilHealed &&
            _recoveryQuery.TryComp(entity.Owner, out var recoveryComponent) &&
            _npcSquadSystem.GetHealthFraction(entity.Owner) >= recoveryComponent.RecoveredFraction;
    }
}
