using Content.Server._KS14.NPC.Hands;
using Content.Server._KS14.NPC.Squad;
using Content.Shared._KS14.Execution;
using Content.Shared.Execution;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Weapons.Ranged.Components;

namespace Content.Server._KS14.NPC.Execution;

/// <summary>
///     Has an NPC execute someone, through the same do-afters as the verb a player uses. One job from start to finish, as
///         a breach is: the weapon comes out, the execution runs, and the weapon goes back, however it ends.
/// </summary>
public sealed partial class NpcExecutionSystem : EntitySystem
{
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private NpcHandsSystem _npcHandsSystem = default!;
    [Dependency] private NpcSquadSystem _npcSquadSystem = default!;
    [Dependency] private SharedExecutionSystem _sharedExecutionSystem = default!;
    [Dependency] private SharedGunExecutionSystem _sharedGunExecutionSystem = default!;

    [Dependency] private EntityQuery<ExecutionComponent> _executionQuery = default!;
    [Dependency] private EntityQuery<GunComponent> _gunQuery = default!;
    [Dependency] private EntityQuery<KsActiveExecutionComponent> _activeExecutionQuery = default!;
    [Dependency] private EntityQuery<NpcExecutingComponent> _executingQuery = default!;
    [Dependency] private EntityQuery<NpcExecutionRefusedComponent> _refusedQuery = default!;

    /// <summary>
    ///     Whether an execution <paramref name="uid"/> started is still running.
    /// </summary>
    public bool IsExecuting(EntityUid uid)
    {
        return _activeExecutionQuery.HasComp(uid);
    }

    /// <summary>
    ///     Whether an execution of <paramref name="targetUid"/> by <paramref name="uid"/> or its squad was cancelled, so
    ///         that it shoots it instead of trying again. It stays that way until the target gets up or dies.
    /// </summary>
    public bool IsRefused(EntityUid uid, EntityUid targetUid)
    {
        return _refusedQuery.TryComp(targetUid, out var refusedComponent) &&
               refusedComponent.RefusedBy.Includes(_npcSquadSystem, uid);
    }

    /// <summary>
    ///     Whether <paramref name="targetUid"/> is critical and still one for <paramref name="uid"/> to walk up to, rather
    ///         than shoot.
    /// </summary>
    public bool AwaitsExecution(EntityUid uid, EntityUid targetUid)
    {
        return _mobStateSystem.IsCritical(targetUid) && !IsRefused(uid, targetUid);
    }

    /// <summary>
    ///     Has <paramref name="uid"/>'s squad, or <paramref name="uid"/> itself with no squad, give up on executing
    ///         <paramref name="targetUid"/>.
    /// </summary>
    internal void NoteRefused(EntityUid uid, EntityUid targetUid)
    {
        EnsureComp<NpcExecutionRefusedComponent>(targetUid).RefusedBy.Add(_npcSquadSystem, uid);
    }

    /// <summary>
    ///     Called when the execution <paramref name="uid"/> started on <paramref name="targetUid"/> is over and the victim is
    ///         still alive. If the do-after was cancelled - for whatever reason, the victim being moved as much as the
    ///         executioner - the victim is not tried again by it or its squad, but shot. The execution systems say nothing of why a do-after
    ///         ended, but a completed one leaves its victim dead, so one that did not is one that was cancelled. Not counted
    ///         is an execution that never started (the do-after was refused), a task that was dropped before it was over
    ///         (that goes through <see cref="FinishExecution"/>, and the do-after is not this system's to judge any more),
    ///         or an executioner that died.
    /// </summary>
    public void NoteIfCancelled(EntityUid uid, EntityUid targetUid)
    {
        if (TerminatingOrDeleted(targetUid) ||
            !_executingQuery.HasComp(uid) ||
            IsExecuting(uid) ||
            _mobStateSystem.IsDead(uid) ||
            _mobStateSystem.IsDead(targetUid))
            return;

        NoteRefused(uid, targetUid);
    }

    [SubscribeLocalEvent]
    private void OnMobStateChanged(Entity<NpcExecutionRefusedComponent> entity, ref MobStateChangedEvent args)
    {
        // Back on its feet, it starts afresh the next time it goes down. Dead, there is nothing left to refuse.
        if (args.NewMobState is not (MobState.Alive or MobState.Dead))
            return;

        // Cleared as well: the component is only taken off at the end of the tick.
        entity.Comp.RefusedBy.Clear();
        RemCompDeferred<NpcExecutionRefusedComponent>(entity);
    }

    [SubscribeLocalEvent]
    private void OnSquadDisbanded(ref NpcSquadDisbandedEvent args)
    {
        ForgetRefuser(args.SquadUid);
    }

    [SubscribeLocalEvent]
    private void OnExecutionerShutdown(Entity<NpcExecutionerComponent> entity, ref ComponentShutdown args)
    {
        ForgetRefuser(entity.Owner);
    }

    /// <summary>
    ///     Drops a squad or an NPC that is gone from every victim it had given up on.
    /// </summary>
    private void ForgetRefuser(EntityUid refuserUid)
    {
        var refusedEnumerator = AllEntityQuery<NpcExecutionRefusedComponent>();
        while (refusedEnumerator.MoveNext(out var victimUid, out var refusedComponent))
        {
            if (refusedComponent.RefusedBy.Remove(refuserUid) && refusedComponent.RefusedBy.IsEmpty)
                RemCompDeferred(victimUid, refusedComponent);
        }
    }

    /// <summary>
    ///     Takes <paramref name="weaponUid"/> out and starts executing <paramref name="targetUid"/> with it. Follow it with
    ///         <see cref="FinishExecution"/>, however it goes.
    /// </summary>
    public bool TryStartExecution(EntityUid uid, EntityUid targetUid, EntityUid weaponUid)
    {
        if (!_npcHandsSystem.TryTakeOut(uid, weaponUid, out var takenOut))
            return false;

        EnsureComp<NpcExecutingComponent>(uid).TakenOut = takenOut;

        if (_gunQuery.TryComp(weaponUid, out var gunComponent))
            _sharedGunExecutionSystem.TryStartGunExecutionDoafter(weaponUid, targetUid, uid, gunComponent.GunExecutionTime);
        else if (_executionQuery.TryComp(weaponUid, out var executionComponent))
            _sharedExecutionSystem.TryStartExecutionDoAfter(weaponUid, targetUid, uid, executionComponent);

        if (IsExecuting(uid))
            return true;

        FinishExecution(uid);
        return false;
    }

    /// <summary>
    ///     Puts the weapon back and everything as it was. Does nothing for an NPC that is not executing anyone.
    /// </summary>
    public void FinishExecution(EntityUid uid)
    {
        if (!_executingQuery.TryComp(uid, out var executingComponent))
            return;

        _npcHandsSystem.PutBack(uid, executingComponent.TakenOut);
        RemComp<NpcExecutingComponent>(uid);
    }
}
