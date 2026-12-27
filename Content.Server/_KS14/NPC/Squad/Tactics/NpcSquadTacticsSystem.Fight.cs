using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Threading;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Squad.Tactics.Orders;
using Content.Server._KS14.NPC.Voices;
using Content.Server.NPC.Pathfinding;
using Content.Shared._KS14.NPC;
using Content.Shared.Explosion.Components;
using Content.Shared.Physics;
using Content.Shared.Trigger.Components;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Random;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.NPC.Squad.Tactics;

/// <summary>
///     What a squad does together in a fight, beyond each member fighting its own: going forward on a hostile when it has a
///         moment (<see cref="NpcOrderKind.Push"/>), and sending members round the side of one it is all fighting from the
///         front (<see cref="NpcOrderKind.Flank"/>). Both are orders over combat, carried out firing; the rest fight on.
///     <para>
///         The moment to push is one anyone fighting could see or hear: the hostile has gone quiet after shooting
///             (<see cref="NpcGunfireSystem"/>), or one of the squad's own grenades has just gone off on it.
///     </para>
/// </summary>
public sealed partial class NpcSquadTacticsSystem
{
    [Dependency] private NpcGunfireSystem _npcGunfireSystem = default!;
    [Dependency] private NpcVoiceSystem _npcVoiceSystem = default!;

    [Dependency] private SharedContainerSystem _containerSystem = default!;

    [Dependency] private EntityQuery<NpcSquadFightComponent> _fightQuery = default!;

    /// <summary>
    ///     How close to its spot a pusher or flanker has to be for that to count as there.
    /// </summary>
    private const float FightOrderRange = 1f;

    private static readonly Angle[] StandSpotTurns =
        [Angle.Zero, Angle.FromDegrees(15), Angle.FromDegrees(-15), Angle.FromDegrees(30), Angle.FromDegrees(-30)];
    /// <summary>
    ///     Where round the hostile a flanker may go, from the squad: its sides, and on round behind it, which is
    ///         where a way through maintenance or round a block usually comes out.
    /// </summary>
    private static readonly Angle[] FlankTurns =
    [
        Angle.FromDegrees(90), Angle.FromDegrees(-90), Angle.FromDegrees(120), Angle.FromDegrees(-120), Angle.FromDegrees(150),
        Angle.FromDegrees(-150), Angle.FromDegrees(180),
    ];

    /// <summary>
    ///     The most ways round looked for at once.
    /// </summary>
    private const int MaxFlankProbes = 6;

    private const float FlankFrontWidth = 1.2f;

    /// <summary>
    ///     How near the flanker its own front is left open, for it to set off from at all.
    /// </summary>
    private const float FlankStartClearance = 1.6f;

    private const int FlankFinalStretch = 3;

    private const float FlankSightRange = 20f;

    /// <summary>
    ///     A waypoint every few tiles of a way round, and how near one a flanker has to be to be sent on to the next.
    /// </summary>
    private const int FlankWaypointStep = 4;

    /// <summary>
    ///     Further than the order's own range (<see cref="FightOrderRange"/>): tactics update only every half second, so at
    ///         1.5 a flanker usually got to a waypoint and stood there until the next update sent it on. The last waypoint is
    ///         walked all the way to.
    /// </summary>
    private const float FlankWaypointReach = 2.5f;

    private readonly List<EntityUid> _fightContacts = new();
    /// <summary>
    ///     Within one <see cref="StartPush"/>: each pusher's index in <see cref="NpcSquadFightSnapshot.Fighters"/>, and which way from the hostile
    ///         it goes in from, relative to the way the pushers are from it on the whole.
    /// </summary>
    private readonly List<(int Index, Angle Bearing)> _pushBearings = new();
    private readonly List<Vector2> _orderSpotPositions = new();
    private readonly List<MapCoordinates> _routePoints = new();

    /// <summary>
    ///     One of <paramref name="memberUid"/>'s grenades has gone off at <paramref name="coordinates"/>: its squad may push on
    ///         a hostile caught by it.
    /// </summary>
    public void NoteBlast(EntityUid memberUid, EntityCoordinates coordinates)
    {
        if (!TryGetIssuer(memberUid, requireLeader: true, out var issuerUid, out var settings))
            return;

        // Only a push goes by a blast.
        if (settings is not { Pushing: true })
            return;

        var fightComponent = EnsureComp<NpcSquadFightComponent>(issuerUid);
        fightComponent.LastBlastAt = _gameTiming.CurTime;
        fightComponent.LastBlastCoordinates = coordinates;
    }

    /// <summary>
    ///     Whether a push or a flank is on, or ways round are being looked for: what has to be kept up or ended even by a squad
    ///         too small to start another.
    /// </summary>
    private bool IsFightLive(EntityUid issuerUid)
    {
        return _fightQuery.TryComp(issuerUid, out var fightComponent) && IsFightLive(fightComponent);
    }

    /// <summary>
    ///     With nobody in sight of the hostile: keeps a flank on, flankers following their routes, for
    ///         <see cref="NpcSquadTacticsSettings.FlankSightGrace"/> after anyone last had it in sight, as the front ducking back into cover for a
    ///         moment is no reason to call them back. (A push is never on alongside a flank.) True if the flank is still on,
    ///         and nothing else should give orders. Not with a flanker gone (<see cref="IsFlankerGone"/>): there is nobody
    ///         to keep going, and one deleted has no place to measure its way from.
    /// </summary>
    private bool KeepFlankWhileUnseen(NpcSquadGroup group)
    {
        if (!_fightQuery.TryComp(group.IssuerUid, out var fightComponent) ||
            fightComponent.FlankTargetUid == null ||
            group.Now - fightComponent.LastFoughtAt >= group.Settings.FlankSightGrace)
            return false;

        foreach (var route in fightComponent.FlankRoutes)
        {
            if (IsFlankerGone(group, route.FlankerUid))
                return false;
        }

        using (_npcSquadOrderSystem.GivePlanOrders())
        {
            FollowFlankRoutes(group, fightComponent);
        }

        return true;
    }

    /// <summary>
    ///     Whether a flank is on: flankers on their way round.
    /// </summary>
    private bool IsFlanking(EntityUid issuerUid)
    {
        return _fightQuery.TryComp(issuerUid, out var fightComponent) && fightComponent.FlankTargetUid != null;
    }

    private static bool IsFightLive(NpcSquadFightComponent fightComponent)
    {
        return fightComponent.PushTargetUid != null || fightComponent.FlankTargetUid != null || fightComponent.FlankProbes.Count > 0;
    }

    /// <summary>
    ///     Starts, keeps up or ends a push and a flank on the hostile most of the squad is fighting, which
    ///         <see cref="GatherFight"/> has just found.
    /// </summary>
    private void UpdateFight(NpcSquadGroup group)
    {
        var fightComponent = EnsureComp<NpcSquadFightComponent>(group.IssuerUid);

        // Only those waiting for their meds have it in sight: nobody to fight it.
        if (!group.Fight.HasFighters)
        {
            EndPush(group, fightComponent);
            EndFlank(group, fightComponent);
            return;
        }

        fightComponent.LastFoughtAt = group.Now;

        var hostileUid = group.Fight.HostileUid;
        var hostileCoordinates = _transformSystem.GetMapCoordinates(hostileUid);

        // A live grenade about: nobody goes anywhere it is, and anyone on the way already stops. Getting away from it is
        //      each member's own (grenade.yml), and then nothing would send it back into the blast. With nothing going, it
        //      is only looked for where one would start.
        if (IsFightLive(fightComponent) && IsGrenadeAbout(group, fightComponent, hostileCoordinates))
        {
            EndPush(group, fightComponent);
            EndFlank(group, fightComponent);
            return;
        }

        using (_npcSquadOrderSystem.GivePlanOrders())
        {
            UpdatePush(group, fightComponent, hostileUid, hostileCoordinates);
            UpdateFlank(group, fightComponent, hostileUid, hostileCoordinates);
        }
    }

    /// <summary>
    ///     Ends a push and a flank, if either is on, for a fight that is over. Only the orders they gave go: one a plan has
    ///         given since stays.
    /// </summary>
    private void EndFight(NpcSquadGroup group)
    {
        if (!_fightQuery.TryComp(group.IssuerUid, out var fightComponent))
            return;

        EndPush(group, fightComponent);
        EndFlank(group, fightComponent);
    }

    /// <summary>
    ///     Looks at what the group is fighting: whether anyone in it (those waiting for their meds to work too) can see a
    ///         hostile it has reacted to, which is what is returned; and the hostile most of them can, with those members
    ///         (<see cref="NpcSquadFightSnapshot.Fighters"/>), those waiting for their meds left out, all kept in
    ///         <see cref="NpcSquadGroup.Fight"/>.
    /// </summary>
    private bool GatherFight(NpcSquadGroup group)
    {
        var fight = group.Fight;
        var inCombat = false;
        var best = 0;
        foreach (var memberUid in group.Members)
        {
            if (_npcRecoverySystem.IsRecovering(memberUid))
            {
                inCombat = inCombat || _npcPerceptionSystem.InCombatContact(memberUid);
                continue;
            }

            fight.Members.Add(memberUid);
            _fightContacts.Clear();
            _npcPerceptionSystem.GetCombatContacts(memberUid, _fightContacts);
            inCombat = inCombat || _fightContacts.Count > 0;

            foreach (var contactUid in _fightContacts)
            {
                var count = fight.Counts.GetValueOrDefault(contactUid) + 1;
                fight.Counts[contactUid] = count;

                if (count <= best)
                    continue;

                best = count;
                fight.HostileUid = contactUid;
            }
        }

        if (best == 0 || TerminatingOrDeleted(fight.HostileUid))
            return inCombat;

        foreach (var memberUid in fight.Members)
        {
            if (!_npcPerceptionSystem.IsVisible(memberUid, fight.HostileUid))
                continue;

            fight.Fighters.Add(memberUid);
            fight.FighterCoordinates.Add(_transformSystem.GetMapCoordinates(memberUid));
        }

        fight.HasFighters = fight.Fighters.Count > 0;
        return inCombat;
    }

    /// <summary>
    ///     Whether a live grenade - anyone's, the squad's own included - is near enough to a fighter, or to where a pusher or
    ///         flanker is going, to be walked into.
    /// </summary>
    private bool IsGrenadeAbout(NpcSquadGroup group, NpcSquadFightComponent fightComponent, MapCoordinates hostileCoordinates)
    {
        var settings = group.Settings;
        var orderSpotsKnown = false;

        var enumerator = EntityQueryEnumerator<ActiveTimerTriggerComponent, ExplosiveComponent, TransformComponent>();
        while (enumerator.MoveNext(out var grenadeUid, out _, out _, out var transformComponent))
        {
            if (transformComponent.MapID != hostileCoordinates.MapId || _containerSystem.IsEntityInContainer(grenadeUid))
                continue;

            var grenadePosition = _transformSystem.GetWorldPosition(transformComponent);
            if ((grenadePosition - hostileCoordinates.Position).Length() > settings.GrenadeSearchRange)
                continue;

            for (var i = 0; i < group.Fight.FighterCoordinates.Count; i++)
            {
                if ((group.Fight.FighterCoordinates[i].Position - grenadePosition).Length() <= settings.GrenadeKeepOff)
                    return true;
            }

            if (!orderSpotsKnown)
            {
                orderSpotsKnown = true;
                _orderSpotPositions.Clear();
                AddOrderSpotPositions(fightComponent.Pushers);
                AddOrderSpotPositions(fightComponent.Flankers);
            }

            foreach (var spot in _orderSpotPositions)
            {
                if ((spot - grenadePosition).Length() <= settings.GrenadeKeepOff)
                    return true;
            }
        }

        return false;
    }

    private void AddOrderSpotPositions(List<EntityUid> memberUids)
    {
        foreach (var memberUid in memberUids)
        {
            if (_orderQuery.TryComp(memberUid, out var orderComponent) &&
                orderComponent.Order is { } order &&
                order.Coordinates.IsValid(EntityManager))
                _orderSpotPositions.Add(_transformSystem.ToMapCoordinates(order.Coordinates).Position);
        }
    }

    [SubscribeLocalEvent]
    private void OnFightShutdown(Entity<NpcSquadFightComponent> entity, ref ComponentShutdown args)
    {
        CancelFlankProbes(entity.Comp);
    }

    #region Push

    private void UpdatePush(NpcSquadGroup group, NpcSquadFightComponent fightComponent, EntityUid hostileUid, MapCoordinates hostileCoordinates)
    {
        if (fightComponent.PushTargetUid is { } pushedUid)
        {
            // Over once they are all there, or it has gone on long enough; or the moment it shoots again, as it has reloaded.
            //      Not on a blast: one that fires back half dazed is what the push is for.
            if (pushedUid != hostileUid ||
                group.Now - fightComponent.PushStartedAt >= group.Settings.PushTime ||
                !fightComponent.PushOnBlast && _npcGunfireSystem.TryGetLastShot(pushedUid, out var lastShotAt) && lastShotAt >= fightComponent.PushStartedAt ||
                HaveAllArrived(fightComponent.Pushers))
                EndPush(group, fightComponent);

            return;
        }

        if (!group.Settings.Pushing || fightComponent.FlankTargetUid != null)
            return;

        // A squad grenade going off by it is a moment worth the push whatever the cooldown says (the grenades have their own),
        //      and wants nobody hanging back to keep firing: one member in sight of it is enough, as the rest are going in on
        //      the blast already (NpcGrenadePusher, grenade_throw.yml). A reload is two at least, and one stays.
        var blast = IsBlastWindow(group, fightComponent, hostileCoordinates);

        if (!blast && (group.Now < fightComponent.NextPushAt || group.Fight.Fighters.Count < group.Settings.PushMinFighters || !IsReloadWindow(group, hostileUid)) ||
            group.Fight.GetNearestFighterDistance(hostileCoordinates) > group.Settings.PushMaxRange ||
            IsGrenadeAbout(group, fightComponent, hostileCoordinates))
            return;

        // A reload is only worth rushing if somebody could shoot it meanwhile: seen through glass, the push would end at
        //      the glass. No cooldown, so the moment one gets a shot it is looked at again. A blast goes in on the grenade.
        if (!blast && !group.Fight.AnyFighterHasShot(_gunSystem, _npcLineOfFireSystem, hostileUid, hostileCoordinates))
            return;

        StartPush(group, fightComponent, hostileUid, hostileCoordinates, blast);
    }

    /// <summary>
    ///     Whether <paramref name="hostileUid"/> was shooting a moment ago and has gone quiet: reloading, or out.
    /// </summary>
    private bool IsReloadWindow(NpcSquadGroup group, EntityUid hostileUid)
    {
        if (!_npcGunfireSystem.TryGetLastShot(hostileUid, out var lastShotAt))
            return false;

        var quiet = group.Now - lastShotAt;
        return quiet >= group.Settings.PushSilence && quiet <= group.Settings.PushShotMemory;
    }

    /// <summary>
    ///     Whether one of the squad's grenades has just gone off by the hostile.
    /// </summary>
    private bool IsBlastWindow(NpcSquadGroup group, NpcSquadFightComponent fightComponent, MapCoordinates hostileCoordinates)
    {
        if (group.Now - fightComponent.LastBlastAt > group.Settings.PushBlastWindow || !fightComponent.LastBlastCoordinates.IsValid(EntityManager))
            return false;

        var blastCoordinates = _transformSystem.ToMapCoordinates(fightComponent.LastBlastCoordinates);
        return blastCoordinates.MapId == hostileCoordinates.MapId &&
            (blastCoordinates.Position - hostileCoordinates.Position).Length() <= group.Settings.PushBlastRange;
    }

    /// <summary>
    ///     Every fighter but the one furthest back goes in close, each from its own side; that one keeps firing.
    /// </summary>
    private void StartPush(NpcSquadGroup group,
        NpcSquadFightComponent fightComponent,
        EntityUid hostileUid,
        MapCoordinates hostileCoordinates,
        bool onBlast)
    {
        group.Fight.EnsureFighterTraits(_gunSystem, _npcLineOfFireSystem);
        var anchorIndex = onBlast ? -1 : group.Fight.GetFurthestFighterIndex(hostileCoordinates);

        var pusherBearing = GetPusherBearing(group.Fight, hostileCoordinates, anchorIndex);
        SpreadPushBearings(group, hostileCoordinates, anchorIndex, pusherBearing);

        fightComponent.Pushers.Clear();
        foreach (var (pusherIndex, bearing) in _pushBearings)
        {
            var pusherUid = group.Fight.Fighters[pusherIndex];
            if (!TryFindStandSpot(group.Fight.FighterShotMasks[pusherIndex], hostileCoordinates, pusherBearing + bearing, group.Settings.PushStandoff, StandSpotTurns, out var spot))
                continue;

            _npcSquadOrderSystem.SetOrder(pusherUid, group.IssuerUid, NpcOrderKind.Push, spot, Angle.Zero, FightOrderRange, hostileUid, group.Now);
            fightComponent.Pushers.Add(pusherUid);
        }

        if (fightComponent.Pushers.Count == 0)
        {
            fightComponent.NextPushAt = group.Now + group.Settings.PushCooldown;
            return;
        }

        fightComponent.PushTargetUid = hostileUid;
        fightComponent.PushStartedAt = group.Now;
        fightComponent.PushOnBlast = onBlast;

        // One push to a blast: one that is over quickly, everyone there, does not start another on the same one.
        if (onBlast)
            fightComponent.LastBlastAt = TimeSpan.Zero;

        var speakerUid = group.LeaderUid is { } leader && group.Fight.Fighters.Contains(leader) ? leader : fightComponent.Pushers[0];
        _npcVoiceSystem.TrySpeakCallout(speakerUid, NpcCallout.Push, group.Settings.PushCalloutCooldown);
    }

    /// <summary>
    ///     The way the pushers are from the hostile on the whole, which the bearings they go in by are kept relative to.
    /// </summary>
    private Angle GetPusherBearing(NpcSquadFightSnapshot fight, MapCoordinates hostileCoordinates, int anchorIndex)
    {
        // Bearings are kept relative to the way the pushers are from the hostile on the whole, and put in order by that: so
        //      the place where angles wrap round is behind the hostile from them, where nobody is. In order by the plain
        //      angle, two either side of due west (179 and -179 degrees) were a turn apart, and went to the same tile.
        var pusherSum = Vector2.Zero;
        for (var i = 0; i < fight.Fighters.Count; i++)
        {
            if (i == anchorIndex || !fight.FighterArmed[i])
                continue;

            var offset = fight.FighterCoordinates[i].Position - hostileCoordinates.Position;
            if (offset.LengthSquared() > 0.0001f)
                pusherSum += Vector2.Normalize(offset);
        }

        return pusherSum.LengthSquared() > 0.0001f ? pusherSum.ToAngle() : Angle.Zero;
    }

    /// <summary>
    ///     Fills <see cref="_pushBearings"/> with each pusher's bearing from the hostile, relative to
    ///         <paramref name="pusherBearing"/>, in order, and spread so that no two are closer than <see cref="NpcSquadTacticsSettings.PushSpread"/>.
    /// </summary>
    private void SpreadPushBearings(NpcSquadGroup group, MapCoordinates hostileCoordinates, int anchorIndex, Angle pusherBearing)
    {
        _pushBearings.Clear();
        for (var i = 0; i < group.Fight.Fighters.Count; i++)
        {
            if (i == anchorIndex || !group.Fight.FighterArmed[i])
                continue;

            var offset = group.Fight.FighterCoordinates[i].Position - hostileCoordinates.Position;
            _pushBearings.Add((i, Angle.ShortestDistance(pusherBearing, offset.ToAngle())));
        }

        // Spread round it: no two closer than PushSpread, seen from the hostile.
        _pushBearings.Sort(static (a, b) => a.Bearing.Theta.CompareTo(b.Bearing.Theta));
        for (var i = 1; i < _pushBearings.Count; i++)
        {
            if (_pushBearings[i].Bearing.Theta - _pushBearings[i - 1].Bearing.Theta < group.Settings.PushSpread.Theta)
                _pushBearings[i] = (_pushBearings[i].Index, _pushBearings[i - 1].Bearing + group.Settings.PushSpread);
        }
    }

    private void EndPush(NpcSquadGroup group, NpcSquadFightComponent fightComponent)
    {
        if (fightComponent.PushTargetUid == null)
            return;

        foreach (var pusherUid in fightComponent.Pushers)
        {
            ClearFightOrder(pusherUid, group.IssuerUid);
        }

        fightComponent.Pushers.Clear();
        fightComponent.PushTargetUid = null;
        fightComponent.NextPushAt = group.Now + group.Settings.PushCooldown;
    }

    #endregion

    #region Flank

    private void UpdateFlank(NpcSquadGroup group, NpcSquadFightComponent fightComponent, EntityUid hostileUid, MapCoordinates hostileCoordinates)
    {
        if (fightComponent.FlankTargetUid is { } flankedUid)
        {
            // Another hostile now the one most of the squad is on is no end to it while someone is still fighting this one.
            if (flankedUid != hostileUid && !group.Fight.Counts.ContainsKey(flankedUid) ||
                group.Now - fightComponent.FlankStartedAt >= group.Settings.FlankTimeout ||
                IsFlankDone(group, fightComponent))
            {
                EndFlank(group, fightComponent);
                return;
            }

            FollowFlankRoutes(group, fightComponent);
            return;
        }

        if (fightComponent.FlankProbes.Count > 0)
        {
            UpdateFlankProbes(group, fightComponent, hostileUid, hostileCoordinates);
            return;
        }

        if (!group.Settings.Flanking ||
            group.Now < fightComponent.NextFlankAt ||
            group.Now < fightComponent.NextFlankCheckAt ||
            fightComponent.PushTargetUid != null ||
            group.Fight.Fighters.Count < group.Settings.FlankMinFighters)
            return;

        if (!IsSquadOnOneSide(group, hostileCoordinates, out var squadBearing))
        {
            // A squad spread round it does not close up in a moment.
            fightComponent.NextFlankCheckAt = group.Now + group.Settings.FlankRecheckDelay;
            return;
        }

        if (IsGrenadeAbout(group, fightComponent, hostileCoordinates))
            return;

        // Not every time: the roll stands until the cooldown is up.
        if (!_robustRandom.Prob(Math.Clamp(group.Settings.FlankChance, 0f, 1f)))
        {
            fightComponent.NextFlankAt = group.Now + group.Settings.FlankCooldown;
            return;
        }

        StartFlankProbes(group, fightComponent, hostileUid, hostileCoordinates, squadBearing);
    }

    /// <summary>
    ///     Whether every fighter is within <see cref="NpcSquadTacticsSettings.FlankArc"/> of the others, seen from the hostile,
    ///         and which way from it they are on the whole.
    /// </summary>
    private bool IsSquadOnOneSide(NpcSquadGroup group, MapCoordinates hostileCoordinates, out Angle squadBearing)
    {
        var sum = Vector2.Zero;
        foreach (var fighterCoordinates in group.Fight.FighterCoordinates)
        {
            var offset = fighterCoordinates.Position - hostileCoordinates.Position;
            if (offset.LengthSquared() > 0.0001f)
                sum += Vector2.Normalize(offset);
        }

        squadBearing = sum.ToAngle();

        if (sum.LengthSquared() < 0.0001f)
            return false;

        var halfArc = group.Settings.FlankArc.Theta / 2;
        foreach (var fighterCoordinates in group.Fight.FighterCoordinates)
        {
            var bearing = (fighterCoordinates.Position - hostileCoordinates.Position).ToAngle();

            if (Math.Abs(Angle.ShortestDistance(squadBearing, bearing).Theta) > halfArc)
                return false;
        }

        return true;
    }

    /// <summary>
    ///     Looks for ways round to spots by the hostile's side and behind it, each from the armed fighter nearest it, keeping
    ///         off the hostile itself and the squad's own front: through maintenance, round a block, whatever goes round
    ///         rather than through. <see cref="UpdateFlankProbes"/> picks from what they find.
    /// </summary>
    private void StartFlankProbes(NpcSquadGroup group,
        NpcSquadFightComponent fightComponent,
        EntityUid hostileUid,
        MapCoordinates hostileCoordinates,
        Angle squadBearing)
    {
        CancelFlankProbes(fightComponent);
        group.Fight.EnsureFighterTraits(_gunSystem, _npcLineOfFireSystem);

        HashSet<(EntityUid Grid, Vector2i Tile)>? baseAvoided = null;
        var gridUid = EntityUid.Invalid;
        var inverse = Matrix3x2.Identity;
        var tileSize = 1f;

        foreach (var turn in FlankTurns)
        {
            if (fightComponent.FlankProbes.Count >= MaxFlankProbes)
                break;

            foreach (var range in (ReadOnlySpan<float>) [group.Settings.FlankRange, group.Settings.FlankRange + 2f, group.Settings.FlankRange - 1.5f])
            {
                var direction = (squadBearing + turn).ToVec();
                var point = new MapCoordinates(hostileCoordinates.Position + direction * range, hostileCoordinates.MapId);

                if (group.Fight.GetNearestArmedFighterIndex(point.Position) is not { } flankerIndex ||
                    group.Fight.IsInSquadLineOfFire(flankerIndex, hostileCoordinates, point.Position) ||
                    !IsStandSpot(group.Fight.FighterShotMasks[flankerIndex], hostileCoordinates, point, out var spot))
                    continue;

                var flankerUid = group.Fight.Fighters[flankerIndex];

                // The same for every way round but for the room left round the flanker, so only worked out once.
                baseAvoided ??= GetFlankAvoidedBase(group, hostileCoordinates, out gridUid, out inverse, out tileSize);
                fightComponent.FlankProbeCancel ??= new CancellationTokenSource();

                fightComponent.FlankProbes.Add(new NpcFlankProbe
                {
                    FlankerUid = flankerUid,
                    Spot = spot,
                    Turn = turn,
                    Path = _pathfindingSystem.GetPathAvoiding(flankerUid,
                        Transform(flankerUid).Coordinates,
                        spot,
                        FightOrderRange,
                        GetFlankAvoidedTiles(baseAvoided, gridUid, inverse, tileSize, group.Fight.FighterCoordinates[flankerIndex].Position),
                        fightComponent.FlankProbeCancel.Token,
                        _pathfindingSystem.GetFlags(flankerUid)),
                });

                break;
            }
        }

        if (fightComponent.FlankProbes.Count == 0)
        {
            fightComponent.NextFlankAt = group.Now + group.Settings.FlankCooldown;
            return;
        }

        fightComponent.FlankProbeTargetUid = hostileUid;
        fightComponent.FlankProbeStartedAt = group.Now;
    }


    /// <summary>
    ///     Stops the searches for ways round that are still going, and forgets them. The one place that cancels and disposes
    ///         <see cref="NpcSquadFightComponent.FlankProbeCancel"/>: <see cref="EndFlank"/> (so for a fight that is over, no
    ///         hostile, or a grenade about), <see cref="UpdateFlankProbes"/> (a timeout, a different hostile, and once the
    ///         answers are in and used), <see cref="StartFlankProbes"/> (before it makes new ones) and the component shutting
    ///         down.
    /// </summary>
    private static void CancelFlankProbes(NpcSquadFightComponent fightComponent)
    {
        fightComponent.FlankProbes.Clear();

        if (fightComponent.FlankProbeCancel is not { } source)
            return;

        fightComponent.FlankProbeCancel = null;
        source.Cancel();
        source.Dispose();
    }

    /// <summary>
    ///     The tiles a way round keeps off, as walls, whichever fighter goes: those by the hostile, and the squad's own front,
    ///         between each fighter and the hostile. Worked out in the hostile's grid's own space, with the grid's inverse
    ///         matrix taken once, from the fighter positions of this update (<see cref="NpcSquadFightSnapshot.FighterCoordinates"/>).
    ///     <para>
    ///         Built once by <see cref="StartFlankProbes"/> and never handed to a path job itself: the job adds this set to the
    ///             walls it searches round (<c>GetPathAvoiding</c>) on a worker thread, long after this update. Each probe gets a
    ///             copy of its own from <see cref="GetFlankAvoidedTiles"/>, so one probe's hole round its flanker, and the job
    ///             reading it, never touch another's or this one.
    ///     </para>
    /// </summary>
    private HashSet<(EntityUid Grid, Vector2i Tile)> GetFlankAvoidedBase(NpcSquadGroup group,
        MapCoordinates hostileCoordinates,
        out EntityUid gridUid,
        out Matrix3x2 inverse,
        out float tileSize)
    {
        var settings = group.Settings;
        var avoided = new HashSet<(EntityUid Grid, Vector2i Tile)>();
        inverse = Matrix3x2.Identity;
        tileSize = 1f;

        if (!_mapSystem.TryFindGridAt(hostileCoordinates, out gridUid, out var gridComponent))
            return avoided;

        tileSize = gridComponent.TileSize;
        inverse = _transformSystem.GetInvWorldMatrix(gridUid);

        var reach = settings.FlankHostileKeepOff;
        foreach (var fighterCoordinates in group.Fight.FighterCoordinates)
        {
            reach = MathF.Max(reach, (fighterCoordinates.Position - hostileCoordinates.Position).Length() + 1f);
        }

        var hostileTile = _mapSystem.TileIndicesFor(gridUid, gridComponent, hostileCoordinates);
        var tileReach = (int) MathF.Ceiling(reach);
        var hostileLocal = Vector2.Transform(hostileCoordinates.Position, inverse);

        // Round the hostile.
        var discReach = (int) MathF.Ceiling(settings.FlankHostileKeepOff / tileSize) + 1;
        for (var x = -discReach; x <= discReach; x++)
        {
            for (var y = -discReach; y <= discReach; y++)
            {
                var tile = hostileTile + new Vector2i(x, y);
                if ((GetTileCenter(tile, tileSize) - hostileLocal).Length() <= settings.FlankHostileKeepOff && IsInFlankSquare(tile, hostileTile, tileReach))
                    avoided.Add((gridUid, tile));
            }
        }

        // Along each fighter's line to it.
        foreach (var fighterCoordinates in group.Fight.FighterCoordinates)
        {
            var from = Vector2.Transform(fighterCoordinates.Position, inverse);
            var segment = hostileLocal - from;
            var segmentLengthSquared = MathF.Max(segment.LengthSquared(), 0.0001f);

            var margin = FlankFrontWidth + tileSize;
            var minTile = new Vector2i((int) MathF.Floor((MathF.Min(from.X, hostileLocal.X) - margin) / tileSize),
                (int) MathF.Floor((MathF.Min(from.Y, hostileLocal.Y) - margin) / tileSize));
            var maxTile = new Vector2i((int) MathF.Floor((MathF.Max(from.X, hostileLocal.X) + margin) / tileSize),
                (int) MathF.Floor((MathF.Max(from.Y, hostileLocal.Y) + margin) / tileSize));

            for (var x = Math.Max(minTile.X, hostileTile.X - tileReach); x <= Math.Min(maxTile.X, hostileTile.X + tileReach); x++)
            {
                for (var y = Math.Max(minTile.Y, hostileTile.Y - tileReach); y <= Math.Min(maxTile.Y, hostileTile.Y + tileReach); y++)
                {
                    var tile = new Vector2i(x, y);
                    var position = GetTileCenter(tile, tileSize);
                    var along = Math.Clamp(Vector2.Dot(position - from, segment) / segmentLengthSquared, 0f, 1f);

                    if ((from + segment * along - position).Length() <= FlankFrontWidth)
                        avoided.Add((gridUid, tile));
                }
            }
        }

        return avoided;
    }

    /// <summary>
    ///     <paramref name="baseAvoided"/> for one flanker: not the tiles by the flanker itself, which starts in the squad's
    ///         front. A copy that is the probe's own, as its path job reads (and adds to its walls from) it on a worker thread
    ///         after this update; <paramref name="baseAvoided"/> is not touched, and the next update's is a new one.
    /// </summary>
    private static HashSet<(EntityUid Grid, Vector2i Tile)> GetFlankAvoidedTiles(HashSet<(EntityUid Grid, Vector2i Tile)> baseAvoided,
        EntityUid gridUid,
        Matrix3x2 inverse,
        float tileSize,
        Vector2 flankerPosition)
    {
        var avoided = new HashSet<(EntityUid Grid, Vector2i Tile)>(baseAvoided);

        if (baseAvoided.Count == 0)
            return avoided;

        var flankerLocal = Vector2.Transform(flankerPosition, inverse);
        var flankerTile = new Vector2i((int) MathF.Floor(flankerLocal.X / tileSize), (int) MathF.Floor(flankerLocal.Y / tileSize));
        var reach = (int) MathF.Ceiling(FlankStartClearance / tileSize) + 1;

        for (var x = -reach; x <= reach; x++)
        {
            for (var y = -reach; y <= reach; y++)
            {
                var tile = flankerTile + new Vector2i(x, y);
                if ((GetTileCenter(tile, tileSize) - flankerLocal).Length() <= FlankStartClearance)
                    avoided.Remove((gridUid, tile));
            }
        }

        return avoided;
    }

    private static Vector2 GetTileCenter(Vector2i tile, float tileSize)
    {
        return new Vector2(tile.X + 0.5f, tile.Y + 0.5f) * tileSize;
    }

    private static bool IsInFlankSquare(Vector2i tile, Vector2i hostileTile, int tileReach)
    {
        return Math.Abs(tile.X - hostileTile.X) <= tileReach && Math.Abs(tile.Y - hostileTile.Y) <= tileReach;
    }

    /// <summary>
    ///     Once every way round has been found or not: the shortest that stays out of the hostile's sight goes, one flanker,
    ///         two from five fighting up, round different sides where it can.
    /// </summary>
    private void UpdateFlankProbes(NpcSquadGroup group, NpcSquadFightComponent fightComponent, EntityUid hostileUid, MapCoordinates hostileCoordinates)
    {
        if (fightComponent.FlankProbeTargetUid != hostileUid || group.Now - fightComponent.FlankProbeStartedAt >= group.Settings.FlankProbeTimeout)
        {
            CancelFlankProbes(fightComponent);
            fightComponent.NextFlankAt = group.Now + group.Settings.FlankCooldown;
            return;
        }

        foreach (var probe in fightComponent.FlankProbes)
        {
            if (!probe.Path.IsCompleted)
                return;
        }

        var wanted = group.Fight.Fighters.Count >= group.Settings.FlankSecondRouteMinFighters ? 2 : 1;
        PickFlankRoutes(group, fightComponent, hostileCoordinates, out var first, out var firstPath, out var second, out var secondPath);

        CancelFlankProbes(fightComponent);

        if (first == null || firstPath == null)
        {
            fightComponent.NextFlankAt = group.Now + group.Settings.FlankCooldown;
            return;
        }

        // The second best was picked against whichever was best at the time, and a better way found since may be the same
        //      flanker's, or round the same side: one flanker cannot walk two ways, so then only the best goes.
        if (second != null && !IsOtherSide(first, second))
            second = null;

        fightComponent.Flankers.Clear();
        fightComponent.FlankRoutes.Clear();
        AddFlankRoute(fightComponent, first, firstPath);

        if (wanted > 1 && second != null && secondPath != null)
            AddFlankRoute(fightComponent, second, secondPath);

        fightComponent.FlankTargetUid = hostileUid;
        fightComponent.FlankStartedAt = group.Now;

        using (_npcSquadOrderSystem.GivePlanOrders())
        {
            FollowFlankRoutes(group, fightComponent);
        }

        SpeakFlankCallout(group, fightComponent);
    }

    /// <summary>
    ///     The best way round found and, if it is another flanker's and round the other side, the second best, each with its path.
    ///         Null where none was found.
    /// </summary>
    private void PickFlankRoutes(NpcSquadGroup group,
        NpcSquadFightComponent fightComponent,
        MapCoordinates hostileCoordinates,
        out NpcFlankProbe? first,
        out List<PathPoly>? firstPath,
        out NpcFlankProbe? second,
        out List<PathPoly>? secondPath)
    {
        first = null;
        second = null;
        firstPath = null;
        secondPath = null;
        var firstScore = float.MaxValue;
        var secondScore = float.MaxValue;

        foreach (var probe in fightComponent.FlankProbes)
        {
            // Nothing dearer than the second best is of any use.
            if (!TryScoreFlankRoute(group, probe, hostileCoordinates, secondScore, out var path, out var score))
                continue;

            if (score < firstScore)
            {
                if (first != null && IsOtherSide(first, probe))
                    (second, secondPath, secondScore) = (first, firstPath, firstScore);

                (first, firstPath, firstScore) = (probe, path, score);
            }
            else if (score < secondScore && first != null && IsOtherSide(first, probe))
            {
                (second, secondPath, secondScore) = (probe, path, score);
            }
        }
    }

    /// <summary>
    ///     Has one of the fighters call out the flank: one keeping the hostile pinned if any, not one going.
    /// </summary>
    private void SpeakFlankCallout(NpcSquadGroup group, NpcSquadFightComponent fightComponent)
    {
        var speakerUid = group.LeaderUid is { } leader && group.Fight.Fighters.Contains(leader) && !fightComponent.Flankers.Contains(leader)
            ? leader
            : GetFirstNonFlanker(group.Fight, fightComponent) ?? fightComponent.Flankers[0];
        _npcVoiceSystem.TrySpeakCallout(speakerUid, NpcCallout.Flank, group.Settings.FlankCalloutCooldown);
    }

    /// <summary>
    ///     Whether <paramref name="other"/> is a different flanker going round the other side from <paramref name="probe"/>.
    /// </summary>
    private static bool IsOtherSide(NpcFlankProbe probe, NpcFlankProbe other)
    {
        return probe.FlankerUid != other.FlankerUid && Math.Sign(probe.Turn.Theta) != Math.Sign(other.Turn.Theta);
    }

    /// <summary>
    ///     Whether a way found round is a flank at all, and what it costs: its length, and dearer the more of it the hostile
    ///         can see. Not one that is too long, or goes through a door the flanker cannot open; one past the hostile, or
    ///         through the squad's front, was never found (<see cref="GetFlankAvoidedBase"/>). Nor one whose length alone
    ///         is <paramref name="cutoff"/> or more, which no sight could make cheaper than what is already found.
    /// </summary>
    private bool TryScoreFlankRoute(NpcSquadGroup group,
        NpcFlankProbe probe,
        MapCoordinates hostileCoordinates,
        float cutoff,
        [NotNullWhen(true)] out List<PathPoly>? path,
        out float score)
    {
        path = null;
        score = float.MaxValue;
        var settings = group.Settings;

        var flankerIndex = group.Fight.Fighters.IndexOf(probe.FlankerUid);
        if (!probe.Path.IsCompletedSuccessfully || TerminatingOrDeleted(probe.FlankerUid) || flankerIndex < 0)
            return false;

#pragma warning disable RA0004 // checked above: it has finished, so this cannot wait on anything
        var result = probe.Path.Result;
#pragma warning restore RA0004

        if (result.Result != PathResult.Path || result.Path.Count == 0 || _npcDoorSystem.RunsThroughShutDoor(probe.FlankerUid, result.Path))
            return false;

        // How long it is first: most are turned away by that alone, before a single sight check.
        var length = 0f;
        var previous = group.Fight.FighterCoordinates[flankerIndex].Position;
        _routePoints.Clear();

        foreach (var poly in result.Path)
        {
            var point = _transformSystem.ToMapCoordinates(poly.Coordinates);
            length += (point.Position - previous).Length();
            previous = point.Position;
            _routePoints.Add(point);
        }

        if (length > settings.FlankMaxWalk || length >= cutoff)
            return false;

        var seen = 0;
        var looked = 0;

        // The last stretch has to be in sight of it, to shoot from: only the way there counts.
        var lookedUpTo = result.Path.Count - FlankFinalStretch;

        for (var i = 0; i < lookedUpTo; i++)
        {
            looked++;
            if (_npcLineOfSightSystem.InLineOfSight(hostileCoordinates, _routePoints[i], FlankSightRange))
                seen++;
        }

        var exposure = looked == 0 ? 0f : (float) seen / looked;
        path = result.Path;
        score = length * (1f + settings.FlankExposureCost * exposure);
        return true;
    }

    /// <summary>
    ///     The turns of <paramref name="path"/>, every few tiles, as waypoints to send the flanker along one by one: walking
    ///         straight to the end, it would take the short way, past the hostile.
    /// </summary>
    private void AddFlankRoute(NpcSquadFightComponent fightComponent, NpcFlankProbe probe, List<PathPoly> path)
    {
        var route = new NpcFlankRoute { FlankerUid = probe.FlankerUid };

        for (var i = FlankWaypointStep - 1; i < path.Count - 1; i += FlankWaypointStep)
        {
            route.Waypoints.Add(path[i].Coordinates);
        }

        route.Waypoints.Add(probe.Spot);

        // How far each has to go on from there, so that how far is left is one distance and a lookup.
        for (var i = 0; i < route.Waypoints.Count; i++)
        {
            route.TailLengths.Add(0f);
        }

        for (var i = route.Waypoints.Count - 2; i >= 0; i--)
        {
            route.TailLengths[i] = route.TailLengths[i + 1] +
                (route.Waypoints[i].TryDistance(EntityManager, _transformSystem, route.Waypoints[i + 1], out var leg) ? leg : 0f);
        }

        route.StartRemaining = GetRemaining(route);

        fightComponent.Flankers.Add(probe.FlankerUid);
        fightComponent.FlankRoutes.Add(route);
    }

    /// <summary>
    ///     Moves each flanker on to its next waypoint once it is near enough the one it was going to, and keeps its order
    ///         at the one it is going to now.
    /// </summary>
    private void FollowFlankRoutes(NpcSquadGroup group, NpcSquadFightComponent fightComponent)
    {
        foreach (var route in fightComponent.FlankRoutes)
        {
            while (route.Next < route.Waypoints.Count - 1 && GetDistance(route.FlankerUid, route.Waypoints[route.Next]) <= FlankWaypointReach)
            {
                route.Next++;
            }

            _npcSquadOrderSystem.SetOrder(route.FlankerUid,
                group.IssuerUid,
                NpcOrderKind.Flank,
                route.Waypoints[route.Next],
                Angle.Zero,
                FightOrderRange,
                fightComponent.FlankTargetUid,
                group.Now);
        }
    }

    /// <summary>
    ///     How far a flanker still has to go along its way, in tiles.
    /// </summary>
    private float GetRemaining(NpcFlankRoute route)
    {
        return GetDistance(route.FlankerUid, route.Waypoints[route.Next]) + route.TailLengths[route.Next];
    }

    /// <summary>
    ///     Whether the flank has done what it will: every flanker at the end of its way; or one that has got no nearer, given
    ///         time, cannot get round that way.
    /// </summary>
    private bool IsFlankDone(NpcSquadGroup group, NpcSquadFightComponent fightComponent)
    {
        var allThere = true;
        var checkProgress = group.Now - fightComponent.FlankStartedAt >= group.Settings.FlankProgressTime;

        foreach (var route in fightComponent.FlankRoutes)
        {
            if (IsFlankerGone(group, route.FlankerUid))
                return true;

            var remaining = GetRemaining(route);
            if (route.Next < route.Waypoints.Count - 1 || remaining > FightOrderRange + 0.5f)
                allThere = false;

            if (checkProgress && remaining > route.StartRemaining - 1f)
                return true;
        }

        return allThere;
    }

    /// <summary>
    ///     Whether a flanker is gone: deleted, dead, out of the squad, or waiting for its meds. Not out of sight of the hostile:
    ///         a flank route is chosen to be, and a flanker dropping out of the fighters the moment it set off was every
    ///         flank's end. Goes by <see cref="NpcSquadFightSnapshot.Members"/>, so only after <see cref="GatherFight"/> has run for the group,
    ///         which it has whenever a flank is on (see <c>UpdateGroup</c>).
    /// </summary>
    private bool IsFlankerGone(NpcSquadGroup group, EntityUid flankerUid)
    {
        return TerminatingOrDeleted(flankerUid) || !group.Fight.Members.Contains(flankerUid);
    }

    private void EndFlank(NpcSquadGroup group, NpcSquadFightComponent fightComponent)
    {
        // Ways round still being looked for go too, flank or not yet.
        var lookingForWays = fightComponent.FlankProbes.Count > 0;
        CancelFlankProbes(fightComponent);

        if (fightComponent.FlankTargetUid == null)
        {
            if (lookingForWays)
                fightComponent.NextFlankAt = group.Now + group.Settings.FlankCooldown;

            return;
        }

        foreach (var flankerUid in fightComponent.Flankers)
        {
            ClearFightOrder(flankerUid, group.IssuerUid);
        }

        fightComponent.Flankers.Clear();
        fightComponent.FlankRoutes.Clear();
        fightComponent.FlankTargetUid = null;
        fightComponent.NextFlankAt = group.Now + group.Settings.FlankCooldown;
    }

    private EntityUid? GetFirstNonFlanker(NpcSquadFightSnapshot fight, NpcSquadFightComponent fightComponent)
    {
        foreach (var fighterUid in fight.Fighters)
        {
            if (!fightComponent.Flankers.Contains(fighterUid))
                return fighterUid;
        }

        return null;
    }

    #endregion

    /// <summary>
    ///     Somewhere to stand <paramref name="distance"/> tiles from the hostile, about <paramref name="bearing"/> round it,
    ///         with a shot at it for a gun that stops at <paramref name="shotMask"/>: turned a little, or further out, if that
    ///         is a wall.
    /// </summary>
    private bool TryFindStandSpot(CollisionGroup shotMask,
        MapCoordinates hostileCoordinates,
        Angle bearing,
        float distance,
        Angle[] turns,
        out EntityCoordinates spot)
    {
        spot = default;

        for (var further = 0; further < 3; further++)
        {
            foreach (var turn in turns)
            {
                var direction = (bearing + turn).ToVec();
                var point = new MapCoordinates(hostileCoordinates.Position + direction * (distance + further), hostileCoordinates.MapId);

                if (IsStandSpot(shotMask, hostileCoordinates, point, out spot))
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Whether <paramref name="point"/> is floor, with a clear shot from there at the hostile for a gun that stops at
    ///         <paramref name="shotMask"/>, and where that is on its grid. The shot is looked at from the hostile's end: a ray
    ///         from inside a wall does not see the wall it starts in, so a spot in one would pass.
    /// </summary>
    private bool IsStandSpot(CollisionGroup shotMask, MapCoordinates hostileCoordinates, MapCoordinates point, out EntityCoordinates spot)
    {
        spot = default;

        if (!_mapSystem.TryFindGridAt(point, out var gridUid, out var gridComponent))
            return false;

        var tile = _mapSystem.TileIndicesFor(gridUid, gridComponent, point);
        if (!_mapSystem.TryGetTileRef(gridUid, gridComponent, tile, out var tileRef) || tileRef.Tile.IsEmpty ||
            !_npcLineOfFireSystem.IsClear(hostileCoordinates, point, shotMask))
            return false;

        spot = _mapSystem.GridTileToLocal(gridUid, gridComponent, tile);
        return true;
    }

    private bool HaveAllArrived(List<EntityUid> memberUids)
    {
        foreach (var memberUid in memberUids)
        {
            if (!_orderQuery.TryComp(memberUid, out var orderComponent) || orderComponent.Order is not { } order)
                continue;

            if (GetDistance(memberUid, order.Coordinates) > FightOrderRange + 0.5f)
                return false;
        }

        return true;
    }

    private float GetDistance(EntityUid uid, EntityCoordinates coordinates)
    {
        return Transform(uid).Coordinates.TryDistance(EntityManager, _transformSystem, coordinates, out var distance)
            ? distance
            : float.MaxValue;
    }

    /// <summary>
    ///     Clears <paramref name="memberUid"/>'s push or flank order from <paramref name="issuerUid"/>, and nothing else: an order
    ///         a plan has given it since stays.
    /// </summary>
    private void ClearFightOrder(EntityUid memberUid, EntityUid issuerUid)
    {
        if (_orderQuery.TryComp(memberUid, out var orderComponent) &&
            orderComponent.Order is { Kind: NpcOrderKind.Push or NpcOrderKind.Flank } order &&
            order.IssuerUid == issuerUid)
            _npcSquadOrderSystem.ClearOrder((memberUid, orderComponent));
    }

    private static bool IsFightOrder(NpcOrderComponent orderComponent)
    {
        return orderComponent.Order is { Kind: NpcOrderKind.Push or NpcOrderKind.Flank };
    }
}
