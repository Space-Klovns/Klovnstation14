using System.Numerics;
using System.Threading;
using Content.Server._KS14.NPC.LineOfFire;
using Content.Server._KS14.NPC.Squad.Tactics.Orders;
using Content.Server._KS14.NPC.Voices;
using Content.Server.NPC.Pathfinding;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared._KS14.NPC;
using Robust.Shared.Map;
using Robust.Shared.Random;

namespace Content.Server._KS14.NPC.Squad.Tactics.Fight;

/// <summary>
///     A squad's flank: sending members round the side of a hostile the squad is all fighting from the front. Looks for
///         ways round (<see cref="NpcFlankRoutingSystem"/>), sends flankers along the best, and ends it.
///         <see cref="NpcSquadTacticsSystem"/> says when to look.
/// </summary>
public sealed partial class NpcSquadFlankSystem : EntitySystem
{
    [Dependency] private IRobustRandom _robustRandom = default!;
    [Dependency] private GunSystem _gunSystem = default!;
    [Dependency] private NpcFlankRoutingSystem _npcFlankRoutingSystem = default!;
    [Dependency] private NpcLineOfFireSystem _npcLineOfFireSystem = default!;
    [Dependency] private NpcSquadOrderSystem _npcSquadOrderSystem = default!;
    [Dependency] private NpcSquadTacticsSystem _npcSquadTacticsSystem = default!;
    [Dependency] private NpcStandSpotSystem _npcStandSpotSystem = default!;
    [Dependency] private NpcVoiceSystem _npcVoiceSystem = default!;
    [Dependency] private PathfindingSystem _pathfindingSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    [Dependency] private EntityQuery<NpcSquadFightComponent> _fightQuery = default!;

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

    /// <summary>
    ///     A waypoint every few tiles of a way round, and how near one a flanker has to be to be sent on to the next.
    /// </summary>
    private const int FlankWaypointStep = 4;

    /// <summary>
    ///     Further than the order's own range (<see cref="NpcSquadOrderSystem.FightOrderRange"/>): tactics update only every half second, so at
    ///         1.5 a flanker usually got to a waypoint and stood there until the next update sent it on. The last waypoint is
    ///         walked all the way to.
    /// </summary>
    private const float FlankWaypointReach = 2.5f;

    [SubscribeLocalEvent]
    private void OnFightShutdown(Entity<NpcSquadFightComponent> entity, ref ComponentShutdown args)
    {
        CancelFlankProbes(entity.Comp);
    }

    /// <summary>
    ///     With nobody in sight of the hostile: keeps a flank on, flankers following their routes, for
    ///         <see cref="NpcSquadTacticsSettings.FlankSightGrace"/> after anyone last had it in sight, as the front ducking back into cover for a
    ///         moment is no reason to call them back. (A push is never on alongside a flank.) True if the flank is still on,
    ///         and nothing else should give orders. Not with a flanker gone (<see cref="IsFlankerGone"/>): there is nobody
    ///         to keep going, and one deleted has no place to measure its way from.
    /// </summary>
    public bool KeepFlankWhileUnseen(NpcSquadGroup group)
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
    public bool IsFlanking(EntityUid issuerUid)
    {
        return _fightQuery.TryComp(issuerUid, out var fightComponent) && fightComponent.FlankTargetUid != null;
    }

    public void UpdateFlank(NpcSquadGroup group, NpcSquadFightComponent fightComponent, EntityUid hostileUid, MapCoordinates hostileCoordinates)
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

        if (_npcSquadTacticsSystem.IsGrenadeAbout(group, fightComponent, hostileCoordinates))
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
                    !_npcStandSpotSystem.IsStandSpot(group.Fight.FighterShotMasks[flankerIndex], hostileCoordinates, point, out var spot))
                    continue;

                var flankerUid = group.Fight.Fighters[flankerIndex];

                // The same for every way round but for the room left round the flanker, so only worked out once.
                baseAvoided ??= _npcFlankRoutingSystem.GetFlankAvoidedBase(group, hostileCoordinates, out gridUid, out inverse, out tileSize);
                fightComponent.FlankProbeCancel ??= new CancellationTokenSource();

                fightComponent.FlankProbes.Add(new NpcFlankProbe
                {
                    FlankerUid = flankerUid,
                    Spot = spot,
                    Turn = turn,
                    Path = _pathfindingSystem.GetPathAvoiding(flankerUid,
                        Transform(flankerUid).Coordinates,
                        spot,
                        NpcSquadOrderSystem.FightOrderRange,
                        NpcFlankRoutingSystem.GetFlankAvoidedTiles(baseAvoided, gridUid, inverse, tileSize, group.Fight.FighterCoordinates[flankerIndex].Position),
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
        _npcFlankRoutingSystem.PickFlankRoutes(group, fightComponent, hostileCoordinates, out var first, out var firstPath, out var second, out var secondPath);

        CancelFlankProbes(fightComponent);

        if (first == null || firstPath == null)
        {
            fightComponent.NextFlankAt = group.Now + group.Settings.FlankCooldown;
            return;
        }

        // The second best was picked against whichever was best at the time, and a better way found since may be the same
        //      flanker's, or round the same side: one flanker cannot walk two ways, so then only the best goes.
        if (second != null && !NpcFlankRoutingSystem.IsOtherSide(first, second))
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
            while (route.Next < route.Waypoints.Count - 1 && _npcStandSpotSystem.GetDistance(route.FlankerUid, route.Waypoints[route.Next]) <= FlankWaypointReach)
            {
                route.Next++;
            }

            _npcSquadOrderSystem.SetOrder(route.FlankerUid,
                group.IssuerUid,
                NpcOrderKind.Flank,
                route.Waypoints[route.Next],
                Angle.Zero,
                NpcSquadOrderSystem.FightOrderRange,
                fightComponent.FlankTargetUid,
                group.Now);
        }
    }

    /// <summary>
    ///     How far a flanker still has to go along its way, in tiles.
    /// </summary>
    private float GetRemaining(NpcFlankRoute route)
    {
        return _npcStandSpotSystem.GetDistance(route.FlankerUid, route.Waypoints[route.Next]) + route.TailLengths[route.Next];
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
            if (route.Next < route.Waypoints.Count - 1 || remaining > NpcSquadOrderSystem.FightOrderRange + 0.5f)
                allThere = false;

            if (checkProgress && remaining > route.StartRemaining - 1f)
                return true;
        }

        return allThere;
    }

    /// <summary>
    ///     Whether a flanker is gone: deleted, dead, out of the squad, or waiting for its meds. Not out of sight of the hostile:
    ///         a flank route is chosen to be, and a flanker dropping out of the fighters the moment it set off was every
    ///         flank's end. Goes by <see cref="NpcSquadFightSnapshot.Members"/>, so only after
    ///         <c>NpcSquadTacticsSystem.GatherFight</c> has run for the group, which it has whenever a flank is on (see
    ///         <c>NpcSquadTacticsSystem.UpdateGroup</c>).
    /// </summary>
    private bool IsFlankerGone(NpcSquadGroup group, EntityUid flankerUid)
    {
        return TerminatingOrDeleted(flankerUid) || !group.Fight.Members.Contains(flankerUid);
    }

    public void EndFlank(NpcSquadGroup group, NpcSquadFightComponent fightComponent)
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
            _npcSquadOrderSystem.ClearFightOrder(flankerUid, group.IssuerUid);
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
}
