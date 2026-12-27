using System.Diagnostics.CodeAnalysis;
using Content.Server._KS14.NPC.LineOfFire;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Squad.Tactics.Charges;
using Content.Server._KS14.NPC.Squad.Tactics.Orders;
using Content.Server._KS14.NPC.Squad.Tactics.Plan;
using Content.Server._KS14.NPC.Suppression;
using Content.Server._KS14.NPC.Utility;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared._KS14.NPC;
using Content.Shared.Storage.Components;
using Content.Shared.Storage.EntitySystems;
using Robust.Shared.Map;

namespace Content.Server._KS14.NPC.Squad.Tactics.Hunt;

/// <summary>
///     Searching where a lost hostile went. Two kinds of looking: going to the lockers it could be in, and where it was,
///         one at a time; and sweeping the room, until every tile of its floor has been seen from close enough. The
///         sweep is what finds someone tucked round the corner of an L-shaped room, out of sight of the door.
/// </summary>
/// <remarks>
///     Here is who checks which spot, and when one is done. What there is to check is in <c>NpcHuntSearchSystem.Points.cs</c>,
///         and the sweep in <c>NpcHuntSearchSystem.Sweeps.cs</c>.
/// </remarks>
public sealed partial class NpcHuntSearchSystem : EntitySystem
{
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private SharedEntityStorageSystem _entityStorageSystem = default!;
    [Dependency] private GunSystem _gunSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private NpcChargeSiteSystem _npcChargeSiteSystem = default!;
    [Dependency] private NpcGridSystem _npcGridSystem = default!;
    [Dependency] private NpcHuntEntranceSystem _npcHuntEntranceSystem = default!;
    [Dependency] private NpcLineOfFireSystem _npcLineOfFireSystem = default!;
    [Dependency] private NpcLineOfSightSystem _npcLineOfSightSystem = default!;
    [Dependency] private NpcPerceptionSystem _npcPerceptionSystem = default!;
    [Dependency] private NpcSquadKitSystem _npcSquadKitSystem = default!;
    [Dependency] private NpcSquadOrderSystem _npcSquadOrderSystem = default!;
    [Dependency] private NpcSquadSystem _npcSquadSystem = default!;
    [Dependency] private NpcSuppressiveFireSystem _npcSuppressiveFireSystem = default!;
    [Dependency] private Content.Shared.Power.EntitySystems.SharedPowerReceiverSystem _powerReceiverSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    [Dependency] private EntityQuery<EntityStorageComponent> _entityStorageQuery = default!;
    [Dependency] private EntityQuery<NpcHuntComponent> _huntQuery = default!;

    /// <summary>
    ///     How close to a locker a member is sent: near enough to open it, without trying to stand where it is.
    /// </summary>
    private const float LockerOrderRange = 1.2f;

    /// <summary>
    ///     How much further than <see cref="NpcSquadOrderSystem.OrderRange"/> from a spot that has to be got to (a disturbance's,
    ///         <see cref="IsDisturbanceSpot"/>) still counts as there: a member sent to it stops at the edge of the order's range.
    /// </summary>
    private const float SearchReachSlack = 0.5f;

    private readonly List<EntityUid> _freeMembers = new();

    /// <summary>
    ///     Members check the lockers and spots, each the nearest one nobody else is on, and those left over sweep the
    ///         room, each heading for the nearest unseen tile away from where the others are heading. Anything any
    ///         member has seen from close enough counts as checked, so most of a room is searched just by walking into
    ///         it. Nothing left to check means the hostile is not here. Returns whether the search is over.
    /// </summary>
    public bool UpdateSearch(NpcSquadGroup group, NpcHunt hunt)
    {
        var pointsLeft = RefreshSearchPoints(group, hunt);

        UpdateSweeps(group, hunt);

        if (!pointsLeft && GetCoverage(hunt) >= group.Settings.SearchCoverage)
            return true;

        AssignSearchPoints(group, hunt);
        AssignSweeps(group, hunt);

        foreach (var memberUid in group.Members)
        {
            OrderSearcher(group, memberUid, hunt);

            // A charge going on a locker (NpcHuntSearchSystem.Lockers.cs): the search is on hold, and the blast gives the orders.
            if (hunt.Phase == NpcHuntPhase.Blast)
                return false;
        }

        return false;
    }

    /// <summary>
    ///     Marks the search points that are done - checked, or given up on - and lets go of the ones whose member is gone or
    ///         has run out of time on them. Returns whether any point is left to check.
    /// </summary>
    private bool RefreshSearchPoints(NpcSquadGroup group, NpcHunt hunt)
    {
        var pointsLeft = false;

        foreach (var point in hunt.SearchPoints)
        {
            if (point.Cleared)
                continue;

            if (point.AssigneeUid is { } assigneeUid && (!group.Members.Contains(assigneeUid) || group.Now - point.AssignedAt >= group.Settings.SearchPointTimeout))
            {
                // Gone, or could not get there: either way, nobody is checking it any more. A member that ran out of
                //      time on it is not sent back.
                point.AssigneeUid = null;
                point.Cleared = group.Members.Contains(assigneeUid);
            }

            if (!point.Cleared)
                point.Cleared = IsSearched(group, point, mustReach: IsDisturbanceSpot(hunt, point));

            if (point.Cleared)
            {
                point.AssigneeUid = null;
                continue;
            }

            pointsLeft = true;
        }

        return pointsLeft;
    }

    /// <summary>
    ///     Hands each spot nobody is checking, most likely first, to the nearest member not checking anything.
    /// </summary>
    private void AssignSearchPoints(NpcSquadGroup group, NpcHunt hunt)
    {
        _freeMembers.Clear();

        foreach (var memberUid in group.Members)
        {
            if (!TryGetAssignedPoint(hunt, memberUid, out _))
                _freeMembers.Add(memberUid);
        }

        foreach (var point in hunt.SearchPoints)
        {
            if (_freeMembers.Count == 0)
                return;

            if (point.Cleared || point.AssigneeUid != null)
                continue;

            var pointMapCoordinates = _transformSystem.ToMapCoordinates(point.Coordinates);
            var bestIndex = -1;
            var bestDistanceSquared = float.MaxValue;

            for (var i = 0; i < _freeMembers.Count; i++)
            {
                var distanceSquared = (_transformSystem.GetMapCoordinates(_freeMembers[i]).Position - pointMapCoordinates.Position).LengthSquared();
                if (distanceSquared >= bestDistanceSquared)
                    continue;

                bestDistanceSquared = distanceSquared;
                bestIndex = i;
            }

            point.AssigneeUid = _freeMembers[bestIndex];
            point.AssignedAt = group.Now;
            hunt.Sweeps.Remove(_freeMembers[bestIndex]);
            _freeMembers.RemoveAt(bestIndex);
        }
    }

    private static bool TryGetAssignedPoint(NpcHunt hunt, EntityUid memberUid, [NotNullWhen(true)] out NpcHuntSearchPoint? point)
    {
        foreach (var candidate in hunt.SearchPoints)
        {
            if (candidate.Cleared || candidate.AssigneeUid != memberUid)
                continue;

            point = candidate;
            return true;
        }

        point = null;
        return false;
    }

    /// <summary>
    ///     Tells one member what to search: the spot it was given, else the tile it is sweeping towards, else - with nothing
    ///         left for it - to help look or to keep an eye on the room.
    /// </summary>
    private void OrderSearcher(NpcSquadGroup group, EntityUid memberUid, NpcHunt hunt)
    {
        if (TryGetAssignedPoint(hunt, memberUid, out var point))
        {
            // A locker it is believed to be in that nobody can open is shot open instead: see NpcHuntSearchSystem.Lockers.cs.
            if (TryOrderLockerBreak(group, memberUid, hunt, point))
                return;

            _npcSquadOrderSystem.SetOrder(memberUid,
                group.IssuerUid,
                NpcOrderKind.Search,
                point.Coordinates,
                Angle.Zero,
                point.StorageUid == null ? NpcSquadOrderSystem.OrderRange : LockerOrderRange,
                point.StorageUid,
                group.Now);
            return;
        }

        if (hunt.Sweeps.TryGetValue(memberUid, out var sweep) && hunt.GridUid is { } gridUid)
        {
            _npcSquadOrderSystem.SetOrder(memberUid, group.IssuerUid, NpcOrderKind.Search, _npcGridSystem.GetTileCenter(gridUid, sweep.Tile), Angle.Zero, NpcSquadOrderSystem.OrderRange, null, group.Now);
            return;
        }

        // Nothing left for it, and nowhere it could keep an eye on things from: still back where it heard the noise,
        //      with the search begun at once - out in the open, with no room to stack up on. It comes up to help look.
        //      Watching from back there watched nothing, and left one member to search alone with the rest stood about.
        if (!CanWatchSearch(hunt, memberUid, group.Settings))
        {
            _npcSquadOrderSystem.SetOrder(memberUid, group.IssuerUid, NpcOrderKind.Search, hunt.PredictedCoordinates, Angle.Zero, group.Settings.HoldAreaRange, null, group.Now);
            return;
        }

        // Nothing left for it: keep an eye on the room while the others finish.
        _npcSquadOrderSystem.OrderWatchToward(memberUid,
            group.IssuerUid,
            _transformSystem.ToMapCoordinates(hunt.PredictedCoordinates),
            _transformSystem.GetWorldRotation(memberUid),
            group.Now);
    }

    /// <summary>
    ///     Whether <paramref name="memberUid"/>, with nothing to search, is somewhere to watch the search from: in the room,
    ///         or near enough the place it is about to see it, as a member that has seen a spot from there has searched it.
    ///         A member a plan kept back has orders of its own, and watches wherever it is.
    /// </summary>
    private bool CanWatchSearch(NpcHunt hunt, EntityUid memberUid, NpcSquadTacticsSettings settings)
    {
        if (memberUid == hunt.HeldBackUid || _npcHuntEntranceSystem.IsInRoom(hunt, memberUid))
            return true;

        var memberMapCoordinates = _transformSystem.GetMapCoordinates(memberUid);
        var predictedMapCoordinates = _transformSystem.ToMapCoordinates(hunt.PredictedCoordinates);

        return SeesClearly(memberMapCoordinates, predictedMapCoordinates, settings);
    }

    /// <summary>
    ///     Whether something at <paramref name="from"/> has a good look at <paramref name="to"/>: within
    ///         <see cref="NpcSquadTacticsSettings.ClearRange"/>, and in sight.
    /// </summary>
    private bool SeesClearly(MapCoordinates from, MapCoordinates to, NpcSquadTacticsSettings settings)
    {
        return from.MapId == to.MapId &&
            (to.Position - from.Position).LengthSquared() <= settings.ClearRange * settings.ClearRange &&
            _npcLineOfSightSystem.InLineOfSight(from, to, settings.ClearRange);
    }

    /// <summary>
    ///     Whether <paramref name="point"/> is the spot of a disturbance: where something was heard, or where the squad was sent
    ///         (a Field Commander's orders come as disturbances), with no hostile to be seen there. Seeing it from the doorway says
    ///         nothing about what is there, and a squad that only looked at it ended its hunt at the door, or at a hole it had just
    ///         blown, and was held there.
    /// </summary>
    private static bool IsDisturbanceSpot(NpcHunt hunt, NpcHuntSearchPoint point)
    {
        return hunt.TargetUid == null && point.Kind is NpcSearchPointKind.Predicted or NpcSearchPointKind.LastKnown;
    }

    /// <summary>
    ///     Whether any member has had a good look at <paramref name="point"/>, or with <paramref name="mustReach"/>, has got to it.
    /// </summary>
    private bool IsSearched(NpcSquadGroup group, NpcHuntSearchPoint point, bool mustReach = false)
    {
        // No seeing into one: searched once a member has emptied it, or it is gone.
        if (point.Kind == NpcSearchPointKind.Disposal)
            return point.Emptied || point.StorageUid is not { } disposalUid || TerminatingOrDeleted(disposalUid);

        if (point.StorageUid is { } storageUid)
        {
            if (TerminatingOrDeleted(storageUid) || !_entityStorageQuery.TryComp(storageUid, out var storageComponent))
                return true;

            // Somebody shut it, or it is open and somebody saw inside.
            if (!storageComponent.Open)
                return false;
        }
        else if (TerminatingOrDeleted(point.Coordinates.EntityId))
        {
            return true;
        }

        var pointMapCoordinates = _transformSystem.ToMapCoordinates(point.Coordinates);

        foreach (var memberUid in group.Members)
        {
            var memberMapCoordinates = _transformSystem.GetMapCoordinates(memberUid);

            if (mustReach
                    ? memberMapCoordinates.MapId == pointMapCoordinates.MapId &&
                      (pointMapCoordinates.Position - memberMapCoordinates.Position).Length() <= NpcSquadOrderSystem.OrderRange + SearchReachSlack
                    : SeesClearly(memberMapCoordinates, pointMapCoordinates, group.Settings))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     <paramref name="memberUid"/> has emptied the disposal unit <paramref name="disposalUid"/>: searched, for its
    ///         squad's hunt.
    /// </summary>
    public void NoteEmptied(EntityUid memberUid, EntityUid disposalUid)
    {
        if (!_huntQuery.TryComp(_npcSquadSystem.GetSquadOrSelf(memberUid), out var huntComponent) ||
            huntComponent.Hunt is not { } hunt)
            return;

        foreach (var point in hunt.SearchPoints)
        {
            if (point.StorageUid == disposalUid)
                point.Emptied = true;
        }
    }
}
