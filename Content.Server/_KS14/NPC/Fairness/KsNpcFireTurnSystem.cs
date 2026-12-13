using Content.Server._KS14.NPC.Lights;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Collections;
using Robust.Shared.Timing;

namespace Content.Server._KS14.NPC.Fairness;

/// <summary>
///     Fire turns: at most <see cref="KsNpcFireTurnSettings.MaxShooters"/> NPCs with <see cref="KsNpcFairnessComponent.FireTurns"/>
///         shoot one target at once. Ranged NPC combat asks <see cref="TryTakeTurn"/> right before each shot, once every other
///         reason to hold fire is out of the way, so a turn is taken by firing and kept by firing again within
///         <see cref="KsNpcFireTurnSettings.HoldTime"/>. The turns live on the target (<see cref="KsNpcFireTurnsComponent"/>).
///     <para>
///         Kinds share a target by one rule: each shooter counts every holder on it, of any kind, against its own limit. A
///             scavenger (1) never joins two NT regulars (2) already firing, while a third of the Redacted (3) would.
///     </para>
///     <para>
///         One refused keeps aiming and fires the moment a turn is free; refused for <see cref="KsNpcFireTurnSettings.MoveAfter"/>
///             it counts as waiting (<see cref="IsAwaitingTurn"/>), which its HTN reads to go to cover or a new spot.
///             NPCs without settings, turrets among them, never take a turn and are never counted.
///     </para>
///     <para>
///         A holder gives its turn up when it stops fighting, goes down or loses its fairness component; the target's
///             component goes with the last holder, stale ones (lapsed, gone) pruned whenever one leaves or tries for a turn.
///     </para>
/// </summary>
public sealed partial class KsNpcFireTurnSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private NpcLightShooterSystem _npcLightShooterSystem = default!;

    [Dependency] private EntityQuery<KsNpcFairnessComponent> _fairnessQuery = default!;
    [Dependency] private EntityQuery<KsNpcFireTurnsComponent> _fireTurnsQuery = default!;

    [SubscribeLocalEvent]
    private void OnKsNpcFairnessDowned(ref KsNpcFairnessDownedEvent args)
    {
        ReleaseTurn(args.DownedUid);
    }

    /// <summary>
    ///     Whether <paramref name="shooterUid"/> may fire at <paramref name="targetUid"/> now, taking or renewing its turn if
    ///         so. Always, for an NPC without fire turn settings, or at a light it shoots out.
    /// </summary>
    public bool TryTakeTurn(EntityUid shooterUid, EntityUid targetUid)
    {
        if (!_fairnessQuery.TryComp(shooterUid, out var fairnessComponent) ||
            fairnessComponent.FireTurns is not { } settings ||
            _npcLightShooterSystem.IsLight(targetUid))
        {
            return true;
        }

        var now = _gameTiming.CurTime;
        Entity<KsNpcFairnessComponent> shooter = (shooterUid, fairnessComponent);

        if (_fireTurnsQuery.TryComp(targetUid, out var fireTurnsComponent))
        {
            PruneHolders((targetUid, fireTurnsComponent), now);

            if (!fireTurnsComponent.Holders.ContainsKey(shooterUid) &&
                fireTurnsComponent.Holders.Count >= Math.Max(1, settings.MaxShooters))
            {
                NoteRefused(shooter, settings, now);
                return false;
            }
        }

        if (fairnessComponent.FireTurnTarget is { } previousUid && previousUid != targetUid)
            Release(shooterUid, previousUid);

        EnsureComp<KsNpcFireTurnsComponent>(targetUid).Holders[shooterUid] = now + settings.HoldTime;
        fairnessComponent.FireTurnTarget = targetUid;
        fairnessComponent.TurnRefusedSince = TimeSpan.Zero;
        fairnessComponent.TurnRefusedAt = TimeSpan.Zero;
        return true;
    }

    /// <summary>
    ///     Gives up whatever turn <paramref name="shooterUid"/> holds: it has stopped fighting, gone down, or is losing its
    ///         <see cref="KsNpcFairnessComponent"/> (<see cref="KsNpcCompanySystem"/> calls this from its shutdown).
    /// </summary>
    public void ReleaseTurn(EntityUid shooterUid)
    {
        if (!_fairnessQuery.TryComp(shooterUid, out var fairnessComponent) || fairnessComponent.FireTurnTarget is not { } targetUid)
            return;

        fairnessComponent.FireTurnTarget = null;
        Release(shooterUid, targetUid);
    }

    /// <summary>
    ///     Whether <paramref name="uid"/> has been ready to fire and refused a turn for
    ///         <see cref="KsNpcFireTurnSettings.MoveAfter"/>, and still is: for the planner, to take it somewhere other than
    ///         where it stands waiting. Pure.
    /// </summary>
    public bool IsAwaitingTurn(EntityUid uid)
    {
        if (!_fairnessQuery.TryComp(uid, out var fairnessComponent) || fairnessComponent.FireTurns is not { } settings)
            return false;

        return _gameTiming.CurTime - fairnessComponent.TurnRefusedAt <= settings.WaitMemory &&
            fairnessComponent.TurnRefusedAt - fairnessComponent.TurnRefusedSince >= settings.MoveAfter;
    }

    private static void NoteRefused(Entity<KsNpcFairnessComponent> shooter, KsNpcFireTurnSettings settings, TimeSpan now)
    {
        if (now - shooter.Comp.TurnRefusedAt > settings.WaitMemory)
            shooter.Comp.TurnRefusedSince = now;

        shooter.Comp.TurnRefusedAt = now;
    }

    /// <summary>
    ///     Drops the holders whose turn ran out, that are down or gone, or that have since taken a turn elsewhere.
    /// </summary>
    private void PruneHolders(Entity<KsNpcFireTurnsComponent> target, TimeSpan now)
    {
        var stale = new ValueList<EntityUid>();
        foreach (var (holderUid, heldUntil) in target.Comp.Holders)
        {
            if (heldUntil < now ||
                TerminatingOrDeleted(holderUid) ||
                _mobStateSystem.IsIncapacitated(holderUid) ||
                !_fairnessQuery.TryComp(holderUid, out var holderFairnessComponent) ||
                holderFairnessComponent.FireTurnTarget != target.Owner)
            {
                stale.Add(holderUid);
            }
        }

        foreach (var holderUid in stale)
        {
            target.Comp.Holders.Remove(holderUid);
        }
    }

    /// <summary>
    ///     Takes <paramref name="shooterUid"/> off <paramref name="targetUid"/>'s holders, with any that have gone stale, and
    ///         the component off the target once nobody holds a turn on it.
    /// </summary>
    private void Release(EntityUid shooterUid, EntityUid targetUid)
    {
        if (!_fireTurnsQuery.TryComp(targetUid, out var fireTurnsComponent) || !fireTurnsComponent.Holders.Remove(shooterUid))
            return;

        PruneHolders((targetUid, fireTurnsComponent), _gameTiming.CurTime);

        if (fireTurnsComponent.Holders.Count == 0 && !TerminatingOrDeleted(targetUid))
            RemComp(targetUid, fireTurnsComponent);
    }
}
