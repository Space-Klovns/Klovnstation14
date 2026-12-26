using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Content.Server._KS14.NPC.Hands;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Squad;
using Content.Server._KS14.NPC.Systems;
using Content.Server.NPC.Components;
using Content.Server.NPC.Pathfinding;
using Content.Server._KS14.NPC.Components;
using Content.Server._KS14.NPC.Utility;
using Content.Shared.Access;
using Content.Shared.Access.Systems;
using Content.Shared.Charges.Components;
using Content.Shared.Charges.Systems;
using Content.Shared.Damage.Systems;
using Content.Shared.DoAfter;
using Content.Shared.Doors.Components;
using Content.Shared.Emag.Components;
using Content.Shared.Emag.Systems;
using Content.Shared.Inventory;
using Content.Shared.NPC;
using Content.Shared.Prying.Components;
using Content.Shared.Prying.Systems;
using Content.Shared.Storage;
using Content.Shared.Tag;
using Content.Shared.Timing;
using Content.Shared.Tools;
using Content.Shared.Tools.Components;
using Content.Shared.Tools.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._KS14.NPC.Doors;

public sealed partial class NpcDoorSystem
{
    [Dependency] private NpcPerceptionSystem _npcPerceptionSystem = default!;

    /// <summary>
    ///     Whether <paramref name="npcUid"/> is forcing a door right now.
    /// </summary>
    public bool IsBreaching(EntityUid npcUid)
    {
        return _breachingQuery.HasComp(npcUid);
    }

    /// <summary>
    ///     Whether <paramref name="npcUid"/> is forcing a door steering found in its way (<see cref="TryBreachBlockingDoor"/>),
    ///         rather than one it was sent to force. That breach ends with the move (<see cref="StopSteeringBreach"/>),
    ///         so whatever would end the move part way - a new order - should wait for it. Only for
    ///         <see cref="MaxBreachOrderHold"/>: a pry that slow is not worth holding a squad up for.
    /// </summary>
    public bool IsBreachingOnTheWay(EntityUid npcUid)
    {
        return _breachingQuery.TryComp(npcUid, out var breachingComponent) &&
            breachingComponent.FromSteering &&
            _gameTiming.CurTime - breachingComponent.StartedAt < MaxBreachOrderHold;
    }

    /// <summary>
    ///     Whether <paramref name="npcUid"/>'s plan should wait for a breach on the way (<see cref="IsBreachingOnTheWay"/>)
    ///         before it goes on: a move that ends part way through a pry, as when what it was going to moves or its order is
    ///         taken back, throws the pry away, and the next move starts it all over. Not when a fight should cut it short.
    /// </summary>
    public bool HoldsPlan(EntityUid npcUid)
    {
        return IsBreachingOnTheWay(npcUid) && !IsBreachUnderThreat(npcUid);
    }

    /// <summary>
    ///     The longest a breach on the way holds new orders back (<see cref="IsBreachingOnTheWay"/>): longer than a crowbar
    ///         takes on an unpowered airlock.
    /// </summary>
    public static readonly TimeSpan MaxBreachOrderHold = TimeSpan.FromSeconds(8);

    /// <summary>
    ///     Whether <paramref name="npcUid"/> is forcing <paramref name="doorUid"/> right now.
    /// </summary>
    public bool IsBreaching(EntityUid npcUid, EntityUid doorUid)
    {
        return _breachingQuery.TryComp(npcUid, out var breachingComponent) && breachingComponent.DoorUid == doorUid;
    }

    /// <summary>
    ///     Steering's way through a door in its way that will not open for it: if <paramref name="npcUid"/> does that
    ///         (<see cref="NpcDoorUserComponent.BreachWhenBlocked"/>) and carries something that forces the door, it
    ///         does. The pathfinder only sends it through a door it cannot open when that is the way there - any other
    ///         is longer by more than the door costs, or there is none. Returns whether it started.
    /// </summary>
    /// <remarks>
    ///     Only while getting there is what the NPC is doing (see <see cref="IsMovingInForeground"/>). Movement carried
    ///         on in the background - a retreat while it reloads, closing in while it shoots - comes with plan tasks
    ///         using its hands at the same time, and taking a tool out under them ends with the tool on the floor: a
    ///         reload's drop, or the gun branch finding no gun in hand, throws it away.
    /// </remarks>
    public bool TryBreachBlockingDoor(EntityUid npcUid, EntityUid doorUid)
    {
        return CanForceFromSteering(npcUid, doorUid, out var toolUid) &&
            TryStartBreach(npcUid, doorUid, toolUid, DefaultBreachTimeout, fromSteering: true);
    }

    /// <summary>
    ///     Whether steering may force <paramref name="doorUid"/> for <paramref name="npcUid"/> on its own, and with what:
    ///         it does that at all, the move is its task at hand, and it carries something that forces the door.
    /// </summary>
    private bool CanForceFromSteering(EntityUid npcUid, EntityUid doorUid, out EntityUid toolUid)
    {
        toolUid = default;

        return BreachesWhenBlocked(npcUid) &&
            IsMovingInForeground(npcUid) &&
            !IsBreachRetryPending(npcUid, doorUid) &&
            TryGetBreachTool(npcUid, doorUid, out toolUid, out _);
    }

    /// <summary>
    ///     Whether a breach of <paramref name="doorUid"/> by <paramref name="npcUid"/> failed to start lately, or was cut
    ///         short with the door still shut, so it is left alone for now: steering falls through to reporting the door as
    ///         one it cannot get through, and an order to force it waits (see <c>BreachDoorOperator</c>).
    /// </summary>
    public bool IsBreachRetryPending(EntityUid npcUid, EntityUid doorUid)
    {
        return _doorUserQuery.TryComp(npcUid, out var doorUserComponent) &&
            (NpcExpiringMap.IsLive(doorUserComponent.BreachRetryAfter, doorUid, _gameTiming.CurTime) ||
             NpcExpiringMap.IsLive(doorUserComponent.BreachResumeAfter, doorUid, _gameTiming.CurTime));
    }

    /// <summary>
    ///     Whether <paramref name="npcUid"/>'s breach of <paramref name="doorUid"/> was cut short a moment ago
    ///         (<see cref="InterruptBreach"/>), and steering may take it up again shortly: it waits at the door, weapon in
    ///         hand, rather than report as shut for good a door it was half way through.
    /// </summary>
    public bool IsWaitingToResumeBreach(EntityUid npcUid, EntityUid doorUid)
    {
        return BreachesWhenBlocked(npcUid) &&
            IsMovingInForeground(npcUid) &&
            _doorUserQuery.TryComp(npcUid, out var doorUserComponent) &&
            NpcExpiringMap.IsLive(doorUserComponent.BreachResumeAfter, doorUid, _gameTiming.CurTime);
    }

    private bool BreachesWhenBlocked(EntityUid npcUid)
    {
        return _doorUserQuery.TryComp(npcUid, out var doorUserComponent)
            ? doorUserComponent.BreachWhenBlocked
            : NpcDoorUserComponent.DefaultBreachWhenBlocked;
    }

    /// <summary>
    ///     Whether moving is what <paramref name="npcUid"/> is doing right now, rather than something it carries on with
    ///         in the background while later tasks run. See <see cref="NpcBackgroundMoveComponent"/>.
    /// </summary>
    public bool IsMovingInForeground(EntityUid npcUid)
    {
        return !_backgroundMoveQuery.HasComp(npcUid);
    }

    /// <summary>
    ///     Starts <paramref name="npcUid"/> forcing <paramref name="doorUid"/> with <paramref name="toolUid"/>: the
    ///         weapon in hand is unwielded, and the tool taken from wherever it is carried into a free hand and used.
    ///         The breach then runs on its own (see <see cref="Update"/>) and ends when the door opens or the tool fails.
    ///         An access breaker also gets <paramref name="timeout"/>, having no end of its own; prying takes as long as
    ///         the tool takes on that door, and giving up part way wastes it. However it ends, the tool goes back where it came from and
    ///         the weapon comes back out, wielded if it was. Returns whether it started, or was already under way on
    ///         this door.
    /// </summary>
    public bool TryStartBreach(EntityUid npcUid, EntityUid doorUid, EntityUid toolUid, TimeSpan timeout, bool fromSteering)
    {
        if (_breachingQuery.TryComp(npcUid, out var existingComponent))
            return existingComponent.DoorUid == doorUid;

        // Cut short a moment ago: starting again at once would hand its hands straight back to whatever cut it short.
        if (IsBreachRetryPending(npcUid, doorUid))
            return false;

        var method = GetBreachMethod(npcUid, doorUid, toolUid);

        // Checked first rather than found out by trying: steering asks every tick it is stuck, and putting things down
        //      and picking them up again each time would be a racket.
        if (method == NpcBreachMethod.None || !_npcHandsSystem.CanTakeOut(npcUid, toolUid))
            return false;

        var breachingComponent = AddComp<NpcBreachingComponent>(npcUid);
        breachingComponent.DoorUid = doorUid;
        breachingComponent.ToolUid = toolUid;
        breachingComponent.Method = method;
        breachingComponent.FromSteering = fromSteering;
        breachingComponent.StartedAt = _gameTiming.CurTime;
        breachingComponent.GiveUpAt = _gameTiming.CurTime + timeout;

        var tookOut = _npcHandsSystem.TryTakeOut(npcUid, toolUid, out var takenOut);
        breachingComponent.TakenOut = takenOut;

        if (!tookOut || !UseTool((npcUid, breachingComponent)))
        {
            StopBreach(npcUid);

            // Steering asks again next tick, and each try takes the tool out and puts it back. Not for a breach it was sent
            //      to make: the order's own task decides what to do about that.
            if (fromSteering)
            {
                var doorUserComponent = EnsureComp<NpcDoorUserComponent>(npcUid);
                Remember(doorUserComponent.BreachRetryAfter, doorUid, _gameTiming.CurTime, doorUserComponent.BreachRetryDelay);
            }

            return false;
        }

        return true;
    }

    /// <summary>
    ///     Ends <paramref name="npcUid"/>'s breach, if it has one, however far it got: the tool goes back, the weapon
    ///         comes back out.
    /// </summary>
    public void StopBreach(EntityUid npcUid)
    {
        if (!_breachingQuery.TryComp(npcUid, out var breachingComponent))
            return;

        // The pry it started is still on the clock otherwise: the next one on the same door would be refused as a
        //      duplicate, and swapping hands cancels it a tick late anyway. Once the do-after has finished or been
        //      cancelled it is gone from the component, so cancelling it then is an invalid-id error, not a cancel.
        if (breachingComponent.Method == NpcBreachMethod.Pry &&
            _doAfterSystem.IsRunning(breachingComponent.DoAfterId))
            _doAfterSystem.Cancel(breachingComponent.DoAfterId);

        if (breachingComponent.TakenOut is { } takenOut)
            _npcHandsSystem.PutBack(npcUid, takenOut);

        RemComp<NpcBreachingComponent>(npcUid);
    }

    /// <summary>
    ///     Cuts <paramref name="npcUid"/>'s breach short, if it has one (see <see cref="StopBreach"/>). With the door still
    ///         shut, that door is then left alone for <see cref="NpcDoorUserComponent.BreachRestartDelay"/>: whatever cut it
    ///         short - a fight, a new plan - gets its hands for that long, rather than the two taking turns every tick.
    /// </summary>
    public void InterruptBreach(EntityUid npcUid)
    {
        if (!_breachingQuery.TryComp(npcUid, out var breachingComponent))
            return;

        if (_doorQuery.TryComp(breachingComponent.DoorUid, out var doorComponent) &&
            doorComponent.State is not (DoorState.Open or DoorState.Opening))
        {
            var doorUserComponent = EnsureComp<NpcDoorUserComponent>(npcUid);
            Remember(doorUserComponent.BreachResumeAfter, breachingComponent.DoorUid, _gameTiming.CurTime, doorUserComponent.BreachRestartDelay);
        }

        StopBreach(npcUid);
    }

    /// <summary>
    ///     Whether <paramref name="npcUid"/> is forcing a door and a fight should cut that short: someone hurt it within
    ///         <see cref="NpcDoorUserComponent.BreachInterruptDamageWindow"/>, or sees a hostile within
    ///         <see cref="NpcDoorUserComponent.BreachInterruptRange"/>. Otherwise a pry under way holds through the fight:
    ///         one cut short is thrown away, and the squad waits at the door. False when not forcing anything.
    /// </summary>
    public bool IsBreachUnderThreat(EntityUid npcUid)
    {
        if (!_breachingQuery.TryComp(npcUid, out var breachingComponent))
            return false;

        var damageWindow = NpcDoorUserComponent.DefaultBreachInterruptDamageWindow;
        var range = NpcDoorUserComponent.DefaultBreachInterruptRange;
        if (_doorUserQuery.TryComp(npcUid, out var doorUserComponent))
        {
            damageWindow = doorUserComponent.BreachInterruptDamageWindow;
            range = doorUserComponent.BreachInterruptRange;
        }

        if (breachingComponent.LastDamagedAt is { } damagedAt && _gameTiming.CurTime - damagedAt <= damageWindow)
            return true;

        return _npcPerceptionSystem.HasVisibleHostileWithin(npcUid, range);
    }

    [SubscribeLocalEvent]
    // A by-value event: there is no Entity<T> form of handler for one.
    private void OnBreachingDamaged(EntityUid uid, NpcBreachingComponent component, DamageChangedEvent args)
    {
        // Bleeding, thin air or cold hurt with nobody behind them: there is no fight in it to put the tool away for, and one
        //      that never lets up would keep it at the door for good.
        if (args.Origin == null)
            return;

        if (!args.DamageIncreased || args.DamageDelta is not { } delta || delta.GetTotal() <= 0)
            return;

        component.LastDamagedAt = _gameTiming.CurTime;
    }

    /// <summary>
    ///     Steering has stopped for <paramref name="npcUid"/>: a breach it started on the way ends with it, at once. Left
    ///         to <see cref="Update"/>, whatever the NPC does next - a plan that replaced the one it was walking for -
    ///         would start with the tool still in its hand, and could drop it.
    /// </summary>
    public void StopSteeringBreach(EntityUid npcUid)
    {
        if (_breachingQuery.TryComp(npcUid, out var breachingComponent) && breachingComponent.FromSteering)
            InterruptBreach(npcUid);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _gameTiming.CurTime;

        // Gathered and stopped after, rather than removed deferred: an order or steering may start another breach on
        //      the same NPC this tick, and a deferred removal would take the new one with it.
        _endedBreaches.Clear();
        var breachingEnumerator = EntityQueryEnumerator<NpcBreachingComponent>();
        while (breachingEnumerator.MoveNext(out var npcUid, out var breachingComponent))
        {
            if (!IsBreachUnderway((npcUid, breachingComponent), now))
                _endedBreaches.Add(npcUid);
        }

        foreach (var npcUid in _endedBreaches)
        {
            // Ended with the door still shut, by a hit or a shove say: that waits too, or each one swaps its hands and back.
            InterruptBreach(npcUid);
        }
    }

    private bool IsBreachUnderway(Entity<NpcBreachingComponent> breaching, TimeSpan now)
    {
        var breachingComponent = breaching.Comp;

        // Open: done. Gone: nothing to do.
        if (!_doorQuery.TryComp(breachingComponent.DoorUid, out var doorComponent) ||
            doorComponent.State is DoorState.Open or DoorState.Opening)
            return false;

        // Steering has moved on: so does it.
        if (breachingComponent.FromSteering && !_steeringQuery.HasComp(breaching))
            return false;

        // Prying is a do-after: once it has ended with the door still shut, it failed. An access breaker sets the door
        //      going straight away.
        return breachingComponent.Method == NpcBreachMethod.Pry
            ? _doAfterSystem.GetStatus(breachingComponent.DoAfterId) == DoAfterStatus.Running
            : doorComponent.State == DoorState.Emagging && now <= breachingComponent.GiveUpAt;
    }

    private bool UseTool(Entity<NpcBreachingComponent> breaching)
    {
        var toolUid = breaching.Comp.ToolUid;
        var doorUid = breaching.Comp.DoorUid;

        if (breaching.Comp.Method == NpcBreachMethod.AccessBreaker)
            return _emagSystem.TryEmagEffect(toolUid, breaching, doorUid);

        SwitchToPrying(breaching, toolUid);
        var started = _pryingSystem.TryPry(doorUid, breaching, out var doAfterId, toolUid);
        breaching.Comp.DoAfterId = doAfterId;

        // TryPry says true for an attempt it dealt with, a refused one or one that could not start a do-after: only a
        //      do-after on the clock is a pry under way.
        return started && doAfterId != null;
    }

    /// <summary>
    ///     A multi-tool - jaws of life, say - is put in its prying mode first.
    /// </summary>
    private void SwitchToPrying(EntityUid npcUid, EntityUid toolUid)
    {
        if (!TryGetPryingEntry(toolUid, out var multipleToolComponent, out var index))
            return;

        if (multipleToolComponent.CurrentEntry != (uint) index)
        {
            multipleToolComponent.CurrentEntry = (uint) index;
            _toolSystem.SetMultipleTool(toolUid, multipleToolComponent, playSound: true, user: npcUid);
        }
    }
}
