using System.Diagnostics.CodeAnalysis;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Systems;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Server._KS14.NPC.Utility;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Gibbing;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Components;
using Content.Shared.NPC.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Server._KS14.NPC.Squad;

/// <summary>
///     Groups NPCs with <see cref="NpcSquadMemberComponent"/> into squads with exactly one leader each.
///
///     Unassigned NPCs join the nearest friendly squad in range, in line of sight and within a short walk that has room,
///         or, if they can
///         lead, found their own. Squads that drop below their assimilation threshold merge into a nearby one. When
///         a leader dies, the healthiest remaining member that can lead takes over; a squad with nobody left who can
///         lead breaks up, and one with no members at all is deleted. Leaders hand their
///         <see cref="NpcSquadMemberComponent.SharedBlackboardKeys"/> down to members that have nothing there.
/// </summary>
public sealed partial class NpcSquadSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private DamageableSystem _damageableSystem = default!;
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private Content.Shared._KS14.Planet.KsPlanetWrapSystem _planetWrapSystem = default!;
    [Dependency] private MetaDataSystem _metaDataSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private MobThresholdSystem _mobThresholdSystem = default!;
    [Dependency] private NpcFactionSystem _npcFactionSystem = default!;
    [Dependency] private NpcLineOfSightSystem _npcLineOfSightSystem = default!;
    [Dependency] private NpcSensorSystem _npcSensorSystem = default!;
    [Dependency] private NpcGridSystem _npcGridSystem = default!;
    [Dependency] private NpcSquadCoverSystem _npcSquadCoverSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    [Dependency] private EntityQuery<NpcSquadComponent> _squadQuery = default!;
    [Dependency] private EntityQuery<NpcSquadMemberComponent> _squadMemberQuery = default!;
    [Dependency] private EntityQuery<HTNComponent> _htnQuery = default!;
    [Dependency] private EntityQuery<DamageableComponent> _damageableQuery = default!;
    [Dependency] private EntityQuery<NpcFactionMemberComponent> _factionMemberQuery = default!;
    [Dependency] private EntityQuery<NPCRangedCombatComponent> _rangedCombatQuery = default!;
    [Dependency] private EntityQuery<NPCMeleeCombatComponent> _meleeCombatQuery = default!;

    private static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(1);

    /// <summary>
    ///     How far, in tiles, a reported threat must be from the current one to count as new.
    /// </summary>
    private const float ThreatRefreshDistance = 1f;

    private TimeSpan _nextUpdate;

    private readonly HashSet<Entity<NpcSquadMemberComponent>> _nearbyMembers = new();
    private readonly List<EntityUid> _scratchMembers = new();
    private readonly List<(EntityUid From, EntityUid Into)> _pendingMerges = new();

    /// <summary>
    ///     How far each tile is to walk from the NPC looking for a squad to join. See <see cref="CanWalkTo"/>.
    /// </summary>
    private readonly Dictionary<Vector2i, int> _joinWalkSteps = new();

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (!NpcThrottle.TryConsume(ref _nextUpdate, _gameTiming.CurTime, UpdateInterval))
            return;

        PruneMembers();
        AssignUnsquadded();
        AssimilateSmallSquads();
        ShareLeaderBlackboards();
    }

    #region Public API

    /// <summary>
    ///     Adds everyone else in <paramref name="uid"/>'s squad to <paramref name="squadmates"/>, those that are down
    ///         included.
    /// </summary>
    public void GetSquadmates(EntityUid uid, HashSet<EntityUid> squadmates)
    {
        if (!TryGetSquad(uid, out var squadEntity))
            return;

        foreach (var memberUid in squadEntity.Value.Comp.Members)
        {
            if (memberUid != uid)
                squadmates.Add(memberUid);
        }

        foreach (var downedUid in squadEntity.Value.Comp.Downed)
        {
            if (!TerminatingOrDeleted(downedUid))
                squadmates.Add(downedUid);
        }
    }

    /// <summary>
    ///     What <paramref name="uid"/> works to: its squad's leader's tactics, or its own with no squad. Null for
    ///         something that is no <see cref="NpcSquadMemberComponent"/>.
    /// </summary>
    public Tactics.NpcSquadTacticsSettings? GetTactics(EntityUid uid)
    {
        if (TryGetSquad(uid, out var squadEntity) && TryGetLeader(squadEntity.Value, out var leader))
            return leader.Comp.Tactics;

        return _squadMemberQuery.CompOrNull(uid)?.Tactics;
    }

    /// <summary>
    ///     <paramref name="uid"/>'s squad, or <paramref name="uid"/> itself with no squad: what holds anything shared by a
    ///         whole squad, for an NPC that may be on its own.
    /// </summary>
    public EntityUid GetSquadOrSelf(EntityUid uid)
    {
        return TryGetSquad(uid, out var squadEntity) ? squadEntity.Value.Owner : uid;
    }

    public bool TryGetSquad(EntityUid memberUid, [NotNullWhen(true)] out Entity<NpcSquadComponent>? squadEntity)
    {
        squadEntity = null;

        if (!_squadMemberQuery.TryComp(memberUid, out var squadMemberComponent) ||
            squadMemberComponent.Squad is not { } squadUid ||
            !_squadQuery.TryComp(squadUid, out var squadComponent))
            return false;

        squadEntity = (squadUid, squadComponent);
        return true;
    }

    /// <summary>
    ///     Puts NPCs that belong together in one squad now, wherever they stand, rather than leaving each to find the
    ///         others once it sees them: for those that arrive as a team. The first that can lead leads. Those already
    ///         in a squad, or past its leader's <see cref="NpcSquadMemberComponent.MaxSquadSize"/>, are left as they are,
    ///         as are all of them if none can lead.
    /// </summary>
    public void FormSquad(IReadOnlyList<EntityUid> memberUids)
    {
        EntityUid? squadUid = null;
        foreach (var memberUid in memberUids)
        {
            if (!TryGetUnsquadded(memberUid, out var memberEntity) || !memberEntity.Value.Comp.CanLead)
                continue;

            FoundSquad(memberEntity.Value);
            squadUid = memberEntity.Value.Comp.Squad;
            break;
        }

        if (!_squadQuery.TryComp(squadUid, out var squadComponent))
            return;

        foreach (var memberUid in memberUids)
        {
            if (squadComponent.Members.Count >= GetMaxSize(squadComponent))
                return;

            if (TryGetUnsquadded(memberUid, out var memberEntity))
                AddToSquad(memberEntity.Value, squadUid.Value);
        }
    }

    public bool IsLeader(EntityUid memberUid)
    {
        return TryGetSquad(memberUid, out var squadEntity) && squadEntity.Value.Comp.Leader == memberUid;
    }

    /// <summary>
    ///     <paramref name="callerUid"/> tells its squad something: raises <paramref name="ev"/> on each other member,
    ///         however far away. The same event goes to each in turn, so a handler can leave an answer on it for the
    ///         caller. Whether the caller speaks up, and whether a member listens, is for the caller and the handlers.
    ///         Handlers must not change who is in the squad. Returns whether the caller has a squad.
    /// </summary>
    public bool CallOut<TEvent>(EntityUid callerUid, ref TEvent ev) where TEvent : notnull
    {
        if (!TryGetSquad(callerUid, out var squadEntity))
            return false;

        foreach (var memberUid in GetOtherMembers(squadEntity.Value, callerUid))
        {
            RaiseLocalEvent(memberUid, ref ev);
        }

        return true;
    }

    /// <summary>
    ///     <paramref name="squad"/>'s leader, if it has one that is a <see cref="NpcSquadMemberComponent"/>.
    /// </summary>
    public bool TryGetLeader(Entity<NpcSquadComponent> squad, out Entity<NpcSquadMemberComponent> leader)
    {
        if (squad.Comp.Leader is { } leaderUid && _squadMemberQuery.TryComp(leaderUid, out var leaderSquadMemberComponent))
        {
            leader = (leaderUid, leaderSquadMemberComponent);
            return true;
        }

        leader = default;
        return false;
    }

    /// <summary>
    ///     Every member of <paramref name="squad"/> but <paramref name="self"/>, those that are down not included.
    ///         Does not allocate.
    /// </summary>
    public OtherMembersEnumerable GetOtherMembers(Entity<NpcSquadComponent> squad, EntityUid self)
    {
        return new OtherMembersEnumerable(squad.Comp.Members, self);
    }

    public readonly struct OtherMembersEnumerable(List<EntityUid> members, EntityUid self)
    {
        public Enumerator GetEnumerator()
        {
            return new Enumerator(members.GetEnumerator(), self);
        }

        public struct Enumerator(List<EntityUid>.Enumerator inner, EntityUid self)
        {
            private List<EntityUid>.Enumerator _inner = inner;

            public EntityUid Current => _inner.Current;

            public bool MoveNext()
            {
                while (_inner.MoveNext())
                {
                    if (_inner.Current != self)
                        return true;
                }

                return false;
            }
        }
    }

    /// <summary>
    ///     Records <paramref name="threatCoordinates"/> as the latest known hostile position for
    ///         <paramref name="memberUid"/>'s whole squad, from something the member has only just learned - a
    ///         hostile sighted, a disturbance heard. Always counts as fresh, even at the same spot as before: a
    ///         hostile holding one position is still there.
    /// </summary>
    /// <seealso cref="RepeatThreat"/>
    public void ReportThreat(EntityUid memberUid, EntityCoordinates threatCoordinates)
    {
        if (!TryGetSquad(memberUid, out var squadEntity))
            return;

        squadEntity.Value.Comp.ThreatCoordinates = Snapshot(threatCoordinates);
        squadEntity.Value.Comp.ThreatReportedAt = _gameTiming.CurTime;
    }

    /// <summary>
    ///     Like <see cref="ReportThreat"/>, for a member restating a threat it already knew of rather than one it
    ///         has just learned of. Only a position that has moved counts as new: members restate their last known
    ///         threat on every replan, and refreshing its age each time would keep a threat the squad cannot reach
    ///         fresh forever.
    /// </summary>
    public void RepeatThreat(EntityUid memberUid, EntityCoordinates threatCoordinates)
    {
        if (!TryGetSquad(memberUid, out var squadEntity))
            return;

        if (squadEntity.Value.Comp.ThreatCoordinates is { } existingCoordinates &&
            _planetWrapSystem.TryDistance(existingCoordinates, threatCoordinates, out var distance) &&
            distance < ThreatRefreshDistance)
            return;

        ReportThreat(memberUid, threatCoordinates);
    }

    /// <summary>
    ///     Forgets <paramref name="memberUid"/>'s squad's threat and contact, for when the fight is over.
    /// </summary>
    public void ClearThreat(EntityUid memberUid)
    {
        if (!TryGetSquad(memberUid, out var squadEntity))
            return;

        squadEntity.Value.Comp.ThreatCoordinates = null;
        squadEntity.Value.Comp.LastContactAt = null;
    }

    /// <summary>
    ///     Records that <paramref name="memberUid"/> has a hostile in its sights at
    ///         <paramref name="threatCoordinates"/>: the squad is in contact, and that is its threat.
    /// </summary>
    /// <remarks>
    ///     Members in contact report every second or so, so the threat position only moves once the new one is
    ///         <see cref="ThreatRefreshDistance"/> from it - otherwise a hostile shuffling on the spot would rebuild
    ///         the squad's cover plan with every report. The report itself is always fresh: the hostile is there.
    /// </remarks>
    public void ReportContact(EntityUid memberUid, EntityCoordinates threatCoordinates)
    {
        if (!TryGetSquad(memberUid, out var squadEntity))
            return;

        var squadComponent = squadEntity.Value.Comp;
        var now = _gameTiming.CurTime;

        squadComponent.LastContactAt = now;
        squadComponent.ThreatReportedAt = now;

        var snapshot = Snapshot(threatCoordinates);
        if (squadComponent.ThreatCoordinates is { } existingCoordinates &&
            _planetWrapSystem.TryDistance(existingCoordinates, snapshot, out var distance) &&
            distance < ThreatRefreshDistance)
            return;

        squadComponent.ThreatCoordinates = snapshot;
    }

    /// <summary>
    ///     <paramref name="coordinates"/> relative to the grid or map rather than to whatever they were relative to,
    ///         so a threat position given relative to a hostile stays where it was rather than following them about.
    /// </summary>
    private EntityCoordinates Snapshot(EntityCoordinates coordinates)
    {
        return TerminatingOrDeleted(coordinates.EntityId) ? coordinates : _transformSystem.GetMoverCoordinates(coordinates);
    }

    /// <summary>
    ///     Whether <paramref name="memberUid"/>'s squad is fighting: a member is attacking something right now, or
    ///         one had contact within <paramref name="window"/>. False with no squad.
    /// </summary>
    public bool IsEngaged(EntityUid memberUid, TimeSpan window)
    {
        if (!TryGetSquad(memberUid, out var squadEntity))
            return false;

        var squadComponent = squadEntity.Value.Comp;

        if (squadComponent.LastContactAt is { } lastContactAt && _gameTiming.CurTime - lastContactAt <= window)
            return true;

        foreach (var squadMemberUid in squadComponent.Members)
        {
            if (_rangedCombatQuery.HasComp(squadMemberUid) || _meleeCombatQuery.HasComp(squadMemberUid))
                return true;
        }

        return false;
    }

    #endregion

    #region Events

    [SubscribeLocalEvent]
    private void OnMobStateChanged(Entity<NpcSquadMemberComponent> entity, ref MobStateChangedEvent args)
    {
        if (args.NewMobState == MobState.Alive)
        {
            if (_squadQuery.TryComp(entity.Comp.LastSquad, out var lastSquadComponent))
                lastSquadComponent.Downed.Remove(entity.Owner);

            // Back on its feet: whatever happens to it now is news for the squad it ends up in, not the old one.
            entity.Comp.LastSquad = null;
            return;
        }

        // Told while it is still in the squad, so whoever reacts sees the squad it went down with. One that dies
        //      after going critical has left already: it is reported against the squad it was in, if that is still
        //      about.
        var squadUid = entity.Comp.Squad ?? entity.Comp.LastSquad;
        if (squadUid is { } downedInUid && _squadQuery.TryComp(downedInUid, out var downedInComponent))
        {
            // Not one brought back from the dead, still down: that is no loss.
            if (args.NewMobState > args.OldMobState)
            {
                var ev = new NpcSquadMemberDownedEvent(downedInUid, entity.Owner, args.NewMobState);
                RaiseLocalEvent(ref ev);
            }

            if (args.NewMobState == MobState.Critical)
            {
                // One gibbed or deleted while down never gets up or dies, so nothing else takes it off.
                for (var i = downedInComponent.Downed.Count - 1; i >= 0; i--)
                {
                    if (TerminatingOrDeleted(downedInComponent.Downed[i]))
                        downedInComponent.Downed.RemoveAt(i);
                }

                downedInComponent.Downed.Add(entity.Owner);
            }
            else
                downedInComponent.Downed.Remove(entity.Owner);
        }

        // Succession has to be immediate: a leaderless squad would otherwise hold for up to a whole update.
        entity.Comp.LastSquad = entity.Comp.Squad ?? entity.Comp.LastSquad;
        RemoveFromSquad(entity);
    }

    /// <summary>
    ///     Gibbed: as down as it gets, though no mob state says so. Reported as dying, unless it was dead already.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnMemberGibbed(Entity<NpcSquadMemberComponent> entity, ref BeingGibbedEvent args)
    {
        if (_mobStateSystem.IsDead(entity.Owner))
            return;

        var squadUid = entity.Comp.Squad ?? entity.Comp.LastSquad;
        if (squadUid is not { } downedInUid || !_squadQuery.TryComp(downedInUid, out var downedInComponent))
            return;

        var ev = new NpcSquadMemberDownedEvent(downedInUid, entity.Owner, MobState.Dead);
        RaiseLocalEvent(ref ev);

        downedInComponent.Downed.Remove(entity.Owner);
        entity.Comp.LastSquad = entity.Comp.Squad ?? entity.Comp.LastSquad;
        RemoveFromSquad(entity);
    }

    [SubscribeLocalEvent]
    private void OnMemberShutdown(Entity<NpcSquadMemberComponent> entity, ref ComponentShutdown args)
    {
        RemoveFromSquad(entity);
    }

    [SubscribeLocalEvent]
    private void OnSquadShutdown(Entity<NpcSquadComponent> entity, ref ComponentShutdown args)
    {
        UnlinkAllMembers(entity);

        var ev = new NpcSquadDisbandedEvent(entity.Owner);
        RaiseLocalEvent(ref ev);
    }

    /// <summary>
    ///     Lets go of every member of the squad: each that still points at it goes back to being on its own, and the
    ///         squad is left with no members and no leader.
    /// </summary>
    private void UnlinkAllMembers(Entity<NpcSquadComponent> squadEntity)
    {
        foreach (var memberUid in squadEntity.Comp.Members)
        {
            if (_squadMemberQuery.TryComp(memberUid, out var squadMemberComponent) && squadMemberComponent.Squad == squadEntity.Owner)
                squadMemberComponent.Squad = null;
        }

        squadEntity.Comp.Members.Clear();
        squadEntity.Comp.Leader = null;
    }

    #endregion

    #region Membership

    /// <summary>
    ///     Whether <paramref name="uid"/> should be in a squad at all right now.
    /// </summary>
    private bool IsEligible(EntityUid uid)
    {
        return !TerminatingOrDeleted(uid) &&
            _htnQuery.HasComp(uid) &&
            _mobStateSystem.IsAlive(uid);
    }

    /// <summary>
    ///     <paramref name="uid"/>, if it should be in a squad and is in none.
    /// </summary>
    private bool TryGetUnsquadded(EntityUid uid, [NotNullWhen(true)] out Entity<NpcSquadMemberComponent>? memberEntity)
    {
        memberEntity = null;
        if (!_squadMemberQuery.TryComp(uid, out var squadMemberComponent) || squadMemberComponent.Squad is not null || !IsEligible(uid))
            return false;

        memberEntity = (uid, squadMemberComponent);
        return true;
    }

    /// <summary>
    ///     Catches everything that has no event to react to, such as an NPC losing its HTN component.
    /// </summary>
    private void PruneMembers()
    {
        _scratchMembers.Clear();

        var squadEnumerator = EntityQueryEnumerator<NpcSquadComponent>();
        while (squadEnumerator.MoveNext(out _, out var squadComponent))
        {
            foreach (var memberUid in squadComponent.Members)
            {
                if (!IsEligible(memberUid))
                    _scratchMembers.Add(memberUid);
            }
        }

        foreach (var memberUid in _scratchMembers)
        {
            if (_squadMemberQuery.TryComp(memberUid, out var squadMemberComponent))
                RemoveFromSquad((memberUid, squadMemberComponent));
        }
    }

    private void AssignUnsquadded()
    {
        var memberEnumerator = EntityQueryEnumerator<NpcSquadMemberComponent>();
        while (memberEnumerator.MoveNext(out var memberUid, out var squadMemberComponent))
        {
            if (squadMemberComponent.Squad is not null || !IsEligible(memberUid))
                continue;

            var memberEntity = new Entity<NpcSquadMemberComponent>(memberUid, squadMemberComponent);

            if (TryFindJoinableSquad(memberEntity, extraMembers: 1, excludedSquadUid: null, out var squadUid))
                AddToSquad(memberEntity, squadUid.Value);
            else if (squadMemberComponent.CanLead)
                FoundSquad(memberEntity);
            // Otherwise it stays on its own until a squad it can join comes along.
        }
    }

    private void AssimilateSmallSquads()
    {
        _pendingMerges.Clear();

        var squadEnumerator = EntityQueryEnumerator<NpcSquadComponent>();
        while (squadEnumerator.MoveNext(out var squadUid, out var squadComponent))
        {
            if (!TryGetLeader((squadUid, squadComponent), out var leader) ||
                squadComponent.Members.Count >= leader.Comp.AssimilationThreshold)
                continue;

            if (TryFindMergeTarget((squadUid, squadComponent), out var intoUid))
                _pendingMerges.Add((squadUid, intoUid.Value));
        }

        foreach (var (fromUid, intoUid) in _pendingMerges)
        {
            // An earlier merge this update may have emptied or filled either side.
            if (!_squadQuery.TryComp(fromUid, out var fromSquadComponent) ||
                !_squadQuery.TryComp(intoUid, out var intoSquadComponent) ||
                fromSquadComponent.Members.Count == 0 ||
                intoSquadComponent.Members.Count + fromSquadComponent.Members.Count > GetMaxSize(intoSquadComponent))
                continue;

            _scratchMembers.Clear();
            _scratchMembers.AddRange(fromSquadComponent.Members);

            foreach (var memberUid in _scratchMembers)
            {
                if (!_squadMemberQuery.TryComp(memberUid, out var squadMemberComponent))
                    continue;

                RemoveFromSquad((memberUid, squadMemberComponent));
                AddToSquad((memberUid, squadMemberComponent), intoUid);
            }
        }
    }

    /// <summary>
    ///     The nearest squad any member of <paramref name="squadEntity"/> could join as a whole that it should be
    ///         merged into: one at least as big as it.
    /// </summary>
    private bool TryFindMergeTarget(Entity<NpcSquadComponent> squadEntity, [NotNullWhen(true)] out EntityUid? intoUid)
    {
        intoUid = null;
        var bestDistance = float.MaxValue;

        foreach (var memberUid in squadEntity.Comp.Members)
        {
            if (!_squadMemberQuery.TryComp(memberUid, out var squadMemberComponent))
                continue;

            if (!TryFindJoinableSquad((memberUid, squadMemberComponent), squadEntity.Comp.Members.Count, squadEntity.Owner, out var candidateSquadUid, out var distance) ||
                distance >= bestDistance)
                continue;

            if (!ShouldMergeInto(squadEntity, candidateSquadUid.Value))
                continue;

            intoUid = candidateSquadUid;
            bestDistance = distance;
        }

        return intoUid is not null;
    }

    /// <summary>
    ///     Only ever merge the smaller squad into the larger one, and break ties by uid, so two small squads next to
    ///         each other do not both try to merge into the other.
    /// </summary>
    private bool ShouldMergeInto(Entity<NpcSquadComponent> squadEntity, EntityUid candidateSquadUid)
    {
        var candidateCount = _squadQuery.Comp(candidateSquadUid).Members.Count;
        var count = squadEntity.Comp.Members.Count;

        return !(candidateCount < count || (candidateCount == count && candidateSquadUid.Id > squadEntity.Owner.Id));
    }

    private bool TryFindJoinableSquad(
        Entity<NpcSquadMemberComponent> memberEntity,
        int extraMembers,
        EntityUid? excludedSquadUid,
        [NotNullWhen(true)] out EntityUid? squadUid)
    {
        return TryFindJoinableSquad(memberEntity, extraMembers, excludedSquadUid, out squadUid, out _);
    }

    /// <summary>
    ///     Finds the squad with a member nearest to <paramref name="memberEntity"/> that is in range, in line of
    ///         sight, within a short walk (<see cref="NpcSquadMemberComponent.JoinWalkDistance"/>), friendly, and has
    ///         room for <paramref name="extraMembers"/> more.
    /// </summary>
    private bool TryFindJoinableSquad(
        Entity<NpcSquadMemberComponent> memberEntity,
        int extraMembers,
        EntityUid? excludedSquadUid,
        [NotNullWhen(true)] out EntityUid? squadUid,
        out float distance)
    {
        squadUid = null;
        distance = float.MaxValue;

        var memberCoordinates = _transformSystem.GetMapCoordinates(memberEntity.Owner);
        var walked = false;

        _nearbyMembers.Clear();
        _entityLookupSystem.GetEntitiesInRange(memberCoordinates, memberEntity.Comp.JoinRange, _nearbyMembers);

        foreach (var otherEntity in _nearbyMembers)
        {
            if (!TryGetJoinableSquadOf(memberEntity, otherEntity, extraMembers, excludedSquadUid, out var otherSquadUid))
                continue;

            var otherCoordinates = _transformSystem.GetMapCoordinates(otherEntity.Owner);
            var otherDistance = (otherCoordinates.Position - memberCoordinates.Position).Length();

            if (otherDistance >= distance ||
                !_npcLineOfSightSystem.InLineOfSight(memberCoordinates, otherCoordinates, memberEntity.Comp.JoinRange) ||
                !CanWalkTo(memberEntity, otherEntity.Owner, ref walked))
                continue;

            squadUid = otherSquadUid;
            distance = otherDistance;
        }

        return squadUid is not null;
    }

    /// <summary>
    ///     The squad <paramref name="otherEntity"/> is in, if <paramref name="memberEntity"/> could join it: it is
    ///         someone else's, not <paramref name="excludedSquadUid"/>, has room for <paramref name="extraMembers"/>
    ///         more, and is friendly. Says nothing of whether they can see or reach each other.
    /// </summary>
    private bool TryGetJoinableSquadOf(
        Entity<NpcSquadMemberComponent> memberEntity,
        Entity<NpcSquadMemberComponent> otherEntity,
        int extraMembers,
        EntityUid? excludedSquadUid,
        out EntityUid otherSquadUid)
    {
        otherSquadUid = default;

        if (otherEntity.Owner == memberEntity.Owner ||
            otherEntity.Comp.Squad is not { } squadUid ||
            squadUid == excludedSquadUid ||
            !_squadQuery.TryComp(squadUid, out var otherSquadComponent) ||
            otherSquadComponent.Members.Count + extraMembers > GetMaxSize(otherSquadComponent) ||
            !IsFriendly(memberEntity.Owner, otherEntity.Owner))
            return false;

        otherSquadUid = squadUid;
        return true;
    }

    /// <summary>
    ///     Whether <paramref name="memberEntity"/> can walk to <paramref name="otherUid"/> within its
    ///         <see cref="NpcSquadMemberComponent.JoinWalkDistance"/>. Line of sight is not enough: a window lets it see
    ///         a squad it cannot get to. Floods out from it once a call, the first time this is asked
    ///         (<paramref name="walked"/>), and only for squads already in sight, so most calls flood nothing. Two NPCs
    ///         off any grid, floating in space, have nothing to walk on: sight is all there is.
    /// </summary>
    private bool CanWalkTo(Entity<NpcSquadMemberComponent> memberEntity, EntityUid otherUid, ref bool walked)
    {
        var memberTransformComponent = Transform(memberEntity.Owner);
        var otherTransformComponent = Transform(otherUid);

        if (memberTransformComponent.GridUid is not { } gridUid)
            return otherTransformComponent.GridUid == null;

        if (otherTransformComponent.GridUid != gridUid || !_npcGridSystem.TryGetGrid(gridUid, out var grid))
            return false;

        if (!walked)
        {
            _joinWalkSteps.Clear();
            _npcSquadCoverSystem.FloodTiles(memberEntity.Owner,
                grid,
                _mapSystem.TileIndicesFor(grid, memberTransformComponent.Coordinates),
                memberEntity.Comp.JoinWalkDistance,
                _joinWalkSteps,
                stopAtDoors: false);
            walked = true;
        }

        return _joinWalkSteps.ContainsKey(_mapSystem.TileIndicesFor(grid, otherTransformComponent.Coordinates));
    }

    private bool IsFriendly(EntityUid uid, EntityUid otherUid)
    {
        // NPCs with no faction at all only ever squad up with each other.
        var hasFaction = _factionMemberQuery.TryComp(uid, out var factionMemberComponent);
        var otherHasFaction = _factionMemberQuery.TryComp(otherUid, out var otherFactionMemberComponent);

        if (!hasFaction || !otherHasFaction)
            return hasFaction == otherHasFaction;

        // IsEntityFriendly is one-way; a squad needs both sides to agree.
        return _npcFactionSystem.IsEntityFriendly((uid, factionMemberComponent), (otherUid, otherFactionMemberComponent)) &&
            _npcFactionSystem.IsEntityFriendly((otherUid, otherFactionMemberComponent), (uid, factionMemberComponent));
    }

    /// <summary>
    ///     A squad's size cap is its leader's, so it stays put however members come and go.
    /// </summary>
    private int GetMaxSize(NpcSquadComponent squadComponent)
    {
        if (squadComponent.Leader is { } leaderUid && _squadMemberQuery.TryComp(leaderUid, out var leaderSquadMemberComponent))
            return leaderSquadMemberComponent.MaxSquadSize;

        return 0;
    }

    private void FoundSquad(Entity<NpcSquadMemberComponent> founderEntity)
    {
        var squadUid = Spawn(null, MapCoordinates.Nullspace);
        _metaDataSystem.SetEntityName(squadUid, $"squad ({ToPrettyString(founderEntity.Owner)})");
        AddComp<NpcSquadComponent>(squadUid);

        AddToSquad(founderEntity, squadUid);
    }

    private void AddToSquad(Entity<NpcSquadMemberComponent> memberEntity, EntityUid squadUid)
    {
        var squadComponent = _squadQuery.Comp(squadUid);

        memberEntity.Comp.Squad = squadUid;
        squadComponent.Members.Add(memberEntity.Owner);
        squadComponent.Leader ??= memberEntity.Owner;
        squadComponent.Revision++;
    }

    private void RemoveFromSquad(Entity<NpcSquadMemberComponent> memberEntity)
    {
        if (memberEntity.Comp.Squad is not { } squadUid)
            return;

        memberEntity.Comp.Squad = null;

        if (!_squadQuery.TryComp(squadUid, out var squadComponent))
            return;

        squadComponent.Members.Remove(memberEntity.Owner);
        squadComponent.Revision++;

        if (squadComponent.Members.Count == 0)
        {
            squadComponent.Leader = null;
            QueueDel(squadUid);
            return;
        }

        if (squadComponent.Leader != memberEntity.Owner)
            return;

        if (GetHealthiestLeader(squadComponent.Members) is { } successorUid)
            squadComponent.Leader = successorUid;
        else
            Disband((squadUid, squadComponent));
    }

    /// <summary>
    ///     Breaks up a squad nobody is left to lead. Its members go back to being on their own, and join another
    ///         squad if one comes along.
    /// </summary>
    private void Disband(Entity<NpcSquadComponent> squadEntity)
    {
        UnlinkAllMembers(squadEntity);
        squadEntity.Comp.Revision++;
        QueueDel(squadEntity);
    }

    /// <summary>
    ///     Copies each leader's <see cref="NpcSquadMemberComponent.SharedBlackboardKeys"/> into the blackboard of
    ///         every member that has nothing at that key, and has those members replan so they act on it. A value a
    ///         member was already given, and has since dropped, is not given again: it dropped it for a reason -
    ///         a hold that ends clears its threat - and only a new value from the leader is news. That memory is
    ///         per leader: under a new one, everything it shares is news.
    /// </summary>
    private void ShareLeaderBlackboards()
    {
        var squadEnumerator = EntityQueryEnumerator<NpcSquadComponent>();
        while (squadEnumerator.MoveNext(out var squadUid, out var squadComponent))
        {
            if (!TryGetLeader((squadUid, squadComponent), out var leader) ||
                leader.Comp.SharedBlackboardKeys.Count == 0 ||
                !_htnQuery.TryComp(leader.Owner, out var leaderHtnComponent))
                continue;

            foreach (var memberUid in GetOtherMembers((squadUid, squadComponent), leader.Owner))
            {
                ShareToMember(leader, leaderHtnComponent, memberUid);
            }
        }
    }

    /// <summary>
    ///     Gives <paramref name="memberUid"/> the leader's shared values it has nothing at the key for and has not been
    ///         given already, and has it replan if there were any.
    /// </summary>
    private void ShareToMember(Entity<NpcSquadMemberComponent> leader, HTNComponent leaderHtnComponent, EntityUid memberUid)
    {
        if (!_htnQuery.TryComp(memberUid, out var memberHtnComponent) ||
            !_squadMemberQuery.TryComp(memberUid, out var memberSquadMemberComponent))
            return;

        if (memberSquadMemberComponent.ReceivedSharedFrom != leader.Owner)
        {
            memberSquadMemberComponent.ReceivedSharedValues.Clear();
            memberSquadMemberComponent.ReceivedSharedFrom = leader.Owner;
        }

        var shared = false;

        foreach (var key in leader.Comp.SharedBlackboardKeys)
        {
            // The leader dropping a key ends it; the same value coming back later is news again.
            if (!leaderHtnComponent.Blackboard.TryGetValue<object>(key, out var value, EntityManager))
            {
                memberSquadMemberComponent.ReceivedSharedValues.Remove(key);
                continue;
            }

            if (memberHtnComponent.Blackboard.ContainsKey(key, EntityManager) ||
                (memberSquadMemberComponent.ReceivedSharedValues.TryGetValue(key, out var receivedValue) &&
                    Equals(receivedValue, value)))
                continue;

            memberHtnComponent.Blackboard.SetValue(key, value);
            memberSquadMemberComponent.ReceivedSharedValues[key] = value;
            shared = true;
        }

        if (shared)
            _npcSensorSystem.RequestReplan(memberUid);
    }

    /// <summary>
    ///     The member able to lead with the most health left as a fraction of its critical threshold, so NPCs with
    ///         different thresholds compare fairly. Null if none can lead.
    /// </summary>
    private EntityUid? GetHealthiestLeader(List<EntityUid> memberUids)
    {
        var best = NpcBestOf<EntityUid>.Highest();

        foreach (var memberUid in memberUids)
        {
            if (!_squadMemberQuery.TryComp(memberUid, out var squadMemberComponent) || !squadMemberComponent.CanLead)
                continue;

            best.Offer(memberUid, GetHealthFraction(memberUid));
        }

        return best.Found ? best.Value : null;
    }

    /// <summary>
    ///     How much health <paramref name="uid"/> has left, as a fraction of its critical threshold.
    /// </summary>
    public float GetHealthFraction(EntityUid uid)
    {
        if (!_damageableQuery.TryComp(uid, out var damageableComponent))
            return 1f;

        var totalDamage = _damageableSystem.GetTotalDamage((uid, damageableComponent));

        if (!_mobThresholdSystem.TryGetThresholdForState(uid, MobState.Critical, out var criticalThreshold) ||
            criticalThreshold.Value <= FixedPoint2.Zero)
            return -(float)totalDamage;

        return 1f - (float)(totalDamage / criticalThreshold.Value);
    }

    #endregion
}
