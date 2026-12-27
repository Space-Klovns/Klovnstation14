using Content.Server._KS14.NPC.Components;
using Content.Server._KS14.NPC.Hands;
using Content.Server._KS14.NPC.Doors;
using Content.Server._KS14.NPC.Home;
using Content.Server._KS14.NPC.Meters;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Recovery;
using Content.Server._KS14.NPC.Squad.Tactics.Orders;
using Content.Server._KS14.NPC.Systems;
using Content.Server._KS14.NPC.Utility;
using Content.Server.NPC.HTN;
using Content.Shared._KS14.NPC;
using Content.Shared.Doors.Components;
using Content.Shared.GameTicking;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC;
using Content.Shared.Storage.Components;
using Content.Shared.Storage.EntitySystems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Server._KS14.NPC.Squad.Tactics;

/// <summary>
///     A squad's leader, thinking for the squad. Turns what its members know into an order for each of them: hunt a
///         hostile the squad has lost - watch for it, go after it, stack up on the room it went into, go in together,
///         check everywhere it could be hiding - and, when nothing is going on, get back together.
/// </summary>
/// <remarks>
///     <para>
///         Only squads with a leader get orders, and only NPCs that can lead found squads, so a squad of followers
///             with nobody to lead it does not exist: each of them hunts on its own instead, as a squad of one, and
///             never stacks up or flanks.
///     </para>
///     <para>
///         This is the Sense half of the HTN contract (see the npc-htn skill): orders are kept on
///             <see cref="NpcOrderComponent"/>, HTN reads them through <c>GetOrderOperator</c> and friends, and a
///             changed order asks for a replan. Combat always comes first - a member that can see a hostile fights
///             it, whatever it was told - and a hostile seen again calls the hunt off.
///     </para>
/// </remarks>
public sealed partial class NpcSquadTacticsSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private Content.Shared.Power.EntitySystems.SharedPowerReceiverSystem _powerReceiverSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private NpcMeterSystem _npcMeterSystem = default!;
    [Dependency] private NpcHuntDebugSystem _npcHuntDebugSystem = default!;
    [Dependency] private NpcLineOfSightSystem _npcLineOfSightSystem = default!;
    [Dependency] private NpcPerceptionSystem _npcPerceptionSystem = default!;
    [Dependency] private NpcRecoverySystem _npcRecoverySystem = default!;
    [Dependency] private NpcGridSystem _npcGridSystem = default!;
    [Dependency] private NpcSquadCoverSystem _npcSquadCoverSystem = default!;
    [Dependency] private NpcSquadOrderSystem _npcSquadOrderSystem = default!;
    [Dependency] private NpcSquadSystem _npcSquadSystem = default!;
    [Dependency] private NpcDoorSystem _npcDoorSystem = default!;
    [Dependency] private NpcHandsSystem _npcHandsSystem = default!;
    [Dependency] private NpcHomeSystem _npcHomeSystem = default!;
    [Dependency] private SharedEntityStorageSystem _entityStorageSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    [Dependency] private EntityQuery<NpcHuntComponent> _huntQuery = default!;
    [Dependency] private EntityQuery<NpcHomeComponent> _homeQuery = default!;
    [Dependency] private EntityQuery<HTNComponent> _htnQuery = default!;
    [Dependency] private EntityQuery<NpcSensorsComponent> _sensorsQuery = default!;
    [Dependency] private EntityQuery<NpcPendingDisturbanceComponent> _pendingDisturbanceQuery = default!;
    [Dependency] private EntityQuery<NpcOrderComponent> _orderQuery = default!;
    [Dependency] private EntityQuery<NpcSquadMemberComponent> _squadMemberQuery = default!;
    [Dependency] private EntityQuery<NpcPerceptionComponent> _perceptionQuery = default!;
    [Dependency] private EntityQuery<EntityStorageComponent> _entityStorageQuery = default!;
    [Dependency] private EntityQuery<DoorComponent> _doorQuery = default!;
    [Dependency] private EntityQuery<AirlockComponent> _airlockQuery = default!;

    private static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(0.5);

    private TimeSpan _nextUpdate;

    /// <summary>
    ///     The group being updated. Handed down to everything that works on it, and never read from here.
    /// </summary>
    private readonly NpcSquadGroup _group = new();

    /// <summary>
    ///     Stops the periodic update, so a test can give orders by hand without them being taken straight back.
    ///         <see cref="UpdateNow()"/> still runs.
    /// </summary>
    internal bool UpdatesPaused;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _gameTiming.CurTime;
        if (UpdatesPaused || !NpcThrottle.TryConsume(ref _nextUpdate, now, UpdateInterval))
            return;

        UpdateNow(now);
    }

    /// <summary>
    ///     A test that paused the system does not leave it paused for whatever runs on the same server next.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnRoundRestartCleanup(RoundRestartCleanupEvent ev)
    {
        UpdatesPaused = false;
    }

    /// <summary>
    ///     Runs one update for every squad and lone NPC right now, whether or not one is due. For tests.
    /// </summary>
    internal void UpdateNow()
    {
        UpdateNow(_gameTiming.CurTime);
    }

    private void UpdateNow(TimeSpan now)
    {
        var squadEnumerator = EntityQueryEnumerator<NpcSquadComponent>();
        while (squadEnumerator.MoveNext(out var squadUid, out var squadComponent))
        {
            _group.Clear();

            foreach (var memberUid in squadComponent.Members)
            {
                // A hunt it started on its own, before it joined: the squad's hunt is the one that counts now.
                if (_huntQuery.HasComp(memberUid))
                    RemComp<NpcHuntComponent>(memberUid);

                // And a plan, which may have it tied to a charge's wire.
                DropPlan(memberUid);

                if (_perceptionQuery.HasComp(memberUid) && _mobStateSystem.IsAlive(memberUid))
                    _group.Members.Add(memberUid);
            }

            if (!_npcSquadSystem.TryGetLeader((squadUid, squadComponent), out var leader) ||
                _group.Members.Count == 0)
            {
                _npcSquadOrderSystem.ClearOrders(squadUid, _group.Members);
                DropPlan(squadUid);
                continue;
            }

            _group.SetOwner(squadUid, leader.Owner, leader.Comp.Tactics, now);
            UpdateGroup(_group);
        }

        var lonerEnumerator = EntityQueryEnumerator<NpcSquadMemberComponent, NpcPerceptionComponent, ActiveNPCComponent>();
        while (lonerEnumerator.MoveNext(out var uid, out var squadMemberComponent, out _, out _))
        {
            if (squadMemberComponent.Squad != null || !_mobStateSystem.IsAlive(uid))
                continue;

            _group.Clear();
            _group.Members.Add(uid);
            _group.SetOwner(uid, leaderUid: null, squadMemberComponent.Tactics, now);
            UpdateGroup(_group);
        }
    }

    /// <summary>
    ///     Works out orders for the members of <paramref name="group"/>.
    /// </summary>
    private void UpdateGroup(NpcSquadGroup group)
    {
        ClearForeignOrders(group);

        // A hostile nobody can get at is the one fight that needs orders, so this comes before the check below.
        if (UpdateSquadPlan(group))
        {
            EndFight(group);
            return;
        }

        if (TryKeepHuntThroughSighting(group))
            return;

        if (TryRunFight(group))
            return;

        // Nobody in sight of it, but a flank is on and the front only ducked a moment ago: the flankers keep going, and the
        //      hunt waits. It goes by when the hostile was lost, so waiting costs it nothing.
        if (_npcSquadFlankSystem.KeepFlankWhileUnseen(group))
            return;

        EndFight(group);

        // Waiting for its meds to work: it will not come, so nothing below may count on it or wait for it. Only after
        //      the check above, because one with a hostile in sight is still in the fight. Kept aside, as a plan keeps them:
        //      a hunt that softens a room goes by them too (the blast, the gas, what they last saw).
        RemoveRecovering(group);

        if (group.Members.Count == 0)
            return;

        if (TryRunHunt(group))
            return;

        UpdateRegroup(group);
    }

    /// <summary>
    ///     Whether a hostile seen from the room the squad is getting into keeps the hunt going, and the hunt was updated.
    /// </summary>
    private bool TryKeepHuntThroughSighting(NpcSquadGroup group)
    {
        // A hostile seen in the room the squad is getting into, and nobody can hit it: the way in is still the way to it.
        //      Its orders come over combat, as a plan's do, or each member would drop them to stare at it. Not while a push
        //      or a flank is on, which have the fight in hand.
        if (IsFightLive(group.IssuerUid) || !AnyoneInCombat(group) || !KeepsHuntThroughSighting(group, out var keptHunt, out var seenUid))
            return false;

        // Seen: better than the guess.
        keptHunt.PredictedCoordinates = _transformSystem.GetMoverCoordinates(seenUid);

        using (_npcSquadOrderSystem.GivePlanOrders())
            UpdateHunt(group, keptHunt);

        return true;
    }

    /// <summary>
    ///     Whether the group is in a fight, which has the update: combat comes first, and the push or flank goes on over it.
    /// </summary>
    private bool TryRunFight(NpcSquadGroup group)
    {
        // A fight on: combat comes first, and a hostile in sight is not lost. What the squad does together in it, it does
        //      over that (see NpcSquadTacticsSystem.Fight.cs).
        // The gather that finds the fight's fighters answers whether anyone is in one, rather than walking the contacts twice.
        //      A group too small to push or flank, with neither going, has no use for the fighters and only asks. One going
        //      is kept up or ended whatever the settings say now: they are the leader's, and a new leader that does neither
        //      would otherwise leave the old one's flankers on their orders for as long as the fight lasts.
        var gathering = (group.Settings.Pushing || group.Settings.Flanking) && group.Members.Count >= group.Settings.FightMinMembers || IsFightLive(group.IssuerUid);
        if (!(gathering ? GatherFight(group) : AnyoneInCombat(group)))
            return false;

        EndHunt(group, keepFightOrders: true);

        if (gathering)
            UpdateFight(group);

        UpdateCloseUp(group);

        return true;
    }

    /// <summary>
    ///     Whether there is a hunt to run, the one it was on or a new one, and it was updated.
    /// </summary>
    private bool TryRunHunt(NpcSquadGroup group)
    {
        _huntQuery.TryComp(group.IssuerUid, out var huntComponent);
        var hunt = huntComponent?.Hunt;

        // Over once one of them knows it is dead - not the moment it dies, out of sight, where none of them could know.
        if (hunt?.TargetUid is { } huntedUid && IsHuntedGone(group, huntedUid))
        {
            EndHunt(group);
            hunt = null;
        }

        if (hunt == null && !TryStartHunt(group, out hunt))
            TryStartDisturbanceHunt(group, out hunt);

        if (hunt == null)
            return false;

        UpdateHunt(group, hunt);

        // What the update just worked out, for anyone watching - and nothing built if nobody is.
        if (GetHunt(group.IssuerUid) == hunt && _npcHuntDebugSystem.IsTracking(group.IssuerUid, group.Members))
            _npcHuntDebugSystem.SendFrame(group.IssuerUid, hunt, group.Members);

        return true;
    }

    /// <summary>
    ///     Clears the orders from somewhere else - the NPC's own, from before it joined this squad, or an old squad's.
    /// </summary>
    private void ClearForeignOrders(NpcSquadGroup group)
    {
        foreach (var memberUid in group.Members)
        {
            if (_orderQuery.TryComp(memberUid, out var orderComponent) &&
                orderComponent.Order is { } order &&
                order.IssuerUid != group.IssuerUid)
                _npcSquadOrderSystem.ClearOrder((memberUid, orderComponent));
        }
    }

    private bool AnyoneInCombat(NpcSquadGroup group)
    {
        foreach (var memberUid in group.Members)
        {
            if (_npcPerceptionSystem.InCombatContact(memberUid))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Takes the members who are waiting for their meds to work out of <see cref="NpcSquadGroup.Members"/> and into
    ///         <see cref="NpcSquadGroup.Recovering"/>, clearing the orders the group gave them. Returns how many.
    /// </summary>
    private int RemoveRecovering(NpcSquadGroup group)
    {
        var removed = 0;

        for (var i = group.Members.Count - 1; i >= 0; i--)
        {
            var memberUid = group.Members[i];
            if (!_npcRecoverySystem.IsRecovering(memberUid))
                continue;

            _npcSquadOrderSystem.ClearOrder(memberUid, group.IssuerUid);
            group.Recovering.Add(memberUid);
            group.Members.RemoveAt(i);
            removed++;
        }

        return removed;
    }

    private bool AnyoneKnowsDead(NpcSquadGroup group, EntityUid targetUid)
    {
        foreach (var memberUid in group.Members)
        {
            if (_npcPerceptionSystem.IsKnownDead(memberUid, targetUid))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     The hunted hostile is gone, or one of the members knows it is dead - not the moment it dies, out of sight, where none
    ///         of them could know. Not <see cref="IsHostileDown"/> (an incapacitated hostile is still hunted) nor
    ///         <see cref="IsHostileOutOfAction"/> (which does not ask what the members know): the three are kept distinct.
    /// </summary>
    private bool IsHuntedGone(NpcSquadGroup group, EntityUid huntedUid)
    {
        return TerminatingOrDeleted(huntedUid) || AnyoneKnowsDead(group, huntedUid);
    }

    /// <summary>
    ///     Who walks for the group where it matters: the leader, or the first member for one on its own.
    /// </summary>
    private EntityUid GetWalker(NpcSquadGroup group, EntityUid? leaderUid)
    {
        return leaderUid ?? group.Members[0];
    }

    /// <summary>
    ///     Tells the tactics that <paramref name="uid"/> has just learned of a disturbance at
    ///         <paramref name="coordinates"/>: something happened there, with nobody seen. Kept for its squad, or for it
    ///         if it is on its own, until the next update decides what to do about it. A cautious squad hunts it (see
    ///         <see cref="NpcSquadTacticsSettings.CautiousHuntThreshold"/>); otherwise nothing changes, and the squad
    ///         goes to it as it always has.
    /// </summary>
    public void NoteDisturbance(EntityUid uid, EntityCoordinates coordinates)
    {
        if (TerminatingOrDeleted(coordinates.EntityId))
            return;

        TryGetIssuer(uid, requireLeader: false, out var issuerUid, out _);
        var disturbanceComponent = EnsureComp<NpcPendingDisturbanceComponent>(issuerUid);

        // Relative to the grid or map, not to whatever made the noise.
        disturbanceComponent.Coordinates = _transformSystem.GetMoverCoordinates(coordinates);
        disturbanceComponent.ReportedAt = _gameTiming.CurTime;
        disturbanceComponent.CheckedReachable = false;
    }

    /// <summary>
    ///     Who issues the orders for <paramref name="memberUid"/>, and the tactics settings they go by: its squad and the
    ///         squad's leader's, or itself and its own if it is on its own. With <paramref name="requireLeader"/> it is
    ///         refused for a squad with no leader, and for one with no squad membership to take settings from; without, it
    ///         always has an issuer, and <paramref name="settings"/> may be null.
    /// </summary>
    private bool TryGetIssuer(EntityUid memberUid, bool requireLeader, out EntityUid issuerUid, out NpcSquadTacticsSettings? settings)
    {
        settings = null;

        if (_npcSquadSystem.TryGetSquad(memberUid, out var squadEntity))
        {
            issuerUid = squadEntity.Value.Owner;

            if (_npcSquadSystem.TryGetLeader(squadEntity.Value, out var leader))
                settings = leader.Comp.Tactics;

            return settings != null || !requireLeader;
        }

        issuerUid = memberUid;

        if (_squadMemberQuery.TryComp(memberUid, out var squadMemberComponent))
            settings = squadMemberComponent.Tactics;

        return settings != null || !requireLeader;
    }

    /// <summary>
    ///     The hunt <paramref name="issuerUid"/> - a squad, or an NPC on its own - is on, if any.
    /// </summary>
    public NpcHunt? GetHunt(EntityUid issuerUid)
    {
        return _huntQuery.TryComp(issuerUid, out var huntComponent) ? huntComponent.Hunt : null;
    }

    /// <summary>
    ///     Sends <paramref name="memberUid"/> to the spot in front of its way in <paramref name="entrance"/> (or inside it with
    ///         <paramref name="useEntry"/>), facing into the room, with an order of <paramref name="kind"/>.
    /// </summary>
    private void OrderAtEntrance(NpcSquadGroup group, EntityUid memberUid, NpcHuntEntrance entrance, NpcOrderKind kind, bool useEntry)
    {
        var coordinates = useEntry ? entrance.EntryCoordinates : entrance.StageCoordinates;
        _npcSquadOrderSystem.SetOrder(memberUid, group.IssuerUid, kind, coordinates, entrance.LocalFacing, NpcSquadOrderSystem.OrderRange, null, group.Now);
    }

    /// <summary>
    ///     <see cref="OrderAtEntrance"/> for a member that has a way in in <paramref name="hunt"/>. Returns false, and orders
    ///         nothing, for one that has not.
    /// </summary>
    private bool TryOrderAtEntrance(NpcSquadGroup group, EntityUid memberUid, NpcHunt hunt, NpcOrderKind kind, bool useEntry)
    {
        if (!hunt.StagedMembers.TryGetValue(memberUid, out var staging))
            return false;

        OrderAtEntrance(group, memberUid, hunt.Entrances[staging.EntranceIndex], kind, useEntry);
        return true;
    }
}
