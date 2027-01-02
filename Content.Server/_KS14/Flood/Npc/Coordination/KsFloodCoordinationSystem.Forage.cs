using System.Numerics;
using Content.Server._KS14.Flood.Swarm;
using Content.Server.NPC;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared.Physics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Random;

namespace Content.Server._KS14.Flood.Npc.Coordination;

/// <summary>
/// Sends the forms that are too many for where they are to look for hosts elsewhere. An idle form neither sees nor
/// wanders far enough to leave a nest by itself, so without this the whole hive piles up where it was born.
/// </summary>
public sealed partial class KsFloodCoordinationSystem
{
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private KsFloodSwarmSystem _swarmSystem = default!;
    [Dependency] private KsSharedFloodCarpetSystem _carpetSystem = default!;

    /// <summary>
    /// Blackboard key for where a form goes to forage.
    /// </summary>
    public const string ForagePositionKey = "KsFloodForagePosition";

    // Places tried per search. Only one search is made in a pass, so this bounds the cost whatever the hive's size.
    private const int ForageCandidates = 32;

    // Tiles of distance from other idle forms that a place without carpet is worth.
    private const float BareFloorBonus = 10f;

    private readonly List<(Entity<KsFloodAssignmentComponent> Entity, NPCBlackboard Board)> _foragers = new();
    private readonly List<(Entity<KsFloodAssignmentComponent> Entity, NPCBlackboard Board)> _surplus = new();

    // Where each forager is, or will be once it gets where it is going.
    private readonly List<ForagerSpot> _foragerSpots = new();

    private readonly record struct ForagerSpot(EntityUid GridUid, Vector2 Position, KsFloodFormKind Form, int Members);

    private void AssignForaging()
    {
        _foragerSpots.Clear();
        _surplus.Clear();

        // Same order each pass, so that the same forms stay. The youngest are the ones to leave.
        _foragers.Sort(static (a, b) => a.Entity.Owner.CompareTo(b.Entity.Owner));

        foreach (var (entity, board) in _foragers)
        {
            KeepForaging(entity);
            SetKey(entity, board, ForagePositionKey, entity.Comp.ForagePosition);

            // A guard, or one with an enemy, stays, but leaves no room for others to idle there. All of them count before
            // anybody is judged by them.
            if (entity.Comp.ForagePosition == null && entity.Comp.Corpse == null && IsNeeded(entity) && TryGetSpot(entity, out var spot))
                _foragerSpots.Add(spot);
        }

        foreach (var forager in _foragers)
        {
            var (entity, _) = forager;
            // One with a body to infect is no idler, and leaves by itself.
            if (entity.Comp.ForagePosition != null || entity.Comp.Corpse != null || IsNeeded(entity) || !TryGetSpot(entity, out var spot))
                continue;

            if (CountForagers(spot, entity.Comp.Foraging!.CrowdRadius) + spot.Members > entity.Comp.Foraging.CrowdLimit)
                _surplus.Add(forager);
            else
                _foragerSpots.Add(spot);
        }

        foreach (var (entity, _) in _surplus)
        {
            if (_gameTiming.CurTime < entity.Comp.NextForage)
                continue;

            SendForaging(entity);
            return;
        }
    }

    private static bool IsNeeded(Entity<KsFloodAssignmentComponent> entity)
        => entity.Comp.Nest != null || entity.Comp.Focus != null;

    /// <summary>
    /// Has a form give up on the place it was sent to forage, as there is no way there.
    /// </summary>
    public void AbandonForaging(EntityUid uid, NPCBlackboard board)
    {
        if (TryComp<KsFloodAssignmentComponent>(uid, out var assignmentComponent))
            EndForaging((uid, assignmentComponent));

        SetKey<EntityCoordinates>(uid, board, ForagePositionKey, null);
    }

    private void EndForaging(Entity<KsFloodAssignmentComponent> entity)
    {
        entity.Comp.ForagePosition = null;
        if (entity.Comp.Foraging is { } foraging)
            entity.Comp.NextForage = _gameTiming.CurTime + foraging.Rest;
    }

    // Books the place a form is on its way to, or ends its journey.
    private void KeepForaging(Entity<KsFloodAssignmentComponent> entity)
    {
        if (entity.Comp.ForagePosition is not { } position)
            return;

        if (_gameTiming.CurTime >= entity.Comp.ForageExpiresAt ||
            !TryGetSpot(entity, out var spot) || spot.GridUid != position.EntityId ||
            Vector2.Distance(spot.Position, position.Position) <= entity.Comp.Foraging!.ArrivalRange)
        {
            EndForaging(entity);
            return;
        }

        _foragerSpots.Add(spot with { Position = position.Position });
    }

    private void SendForaging(Entity<KsFloodAssignmentComponent> leader)
    {
        var foraging = leader.Comp.Foraging!;
        if (!TryGetSpot(leader, out var leaderSpot) || FindForagePosition(leaderSpot, foraging) is not { } position)
        {
            // Lets the next one try, from where it is.
            EndForaging(leader);
            return;
        }

        var members = 0;
        foreach (var (entity, board) in _surplus)
        {
            if (_gameTiming.CurTime < entity.Comp.NextForage || !TryGetSpot(entity, out var spot) ||
                entity.Owner != leader.Owner &&
                (spot.Form != leaderSpot.Form || spot.GridUid != leaderSpot.GridUid ||
                 members + spot.Members > foraging.GroupSize ||
                 Vector2.Distance(spot.Position, leaderSpot.Position) > foraging.CrowdRadius))
                continue;

            members += spot.Members;
            entity.Comp.ForagePosition = position;
            entity.Comp.ForageExpiresAt = _gameTiming.CurTime + foraging.Timeout;
            SetKey<EntityCoordinates>(entity, board, ForagePositionKey, position);
        }
    }

    /// <summary>
    /// Picks the open floor furthest from other idle forms out of a few random places, bare floor first. Whether
    /// there is a way to it is only found out by the form's own plan.
    /// </summary>
    private EntityCoordinates? FindForagePosition(ForagerSpot origin, KsFloodForaging foraging)
    {
        if (!_gridQuery.TryComp(origin.GridUid, out var gridComponent))
            return null;

        Entity<MapGridComponent> grid = (origin.GridUid, gridComponent);
        EntityCoordinates? best = null;
        var bestScore = float.NegativeInfinity;
        for (var i = 0; i < ForageCandidates; i++)
        {
            var offset = _random.NextAngle().ToVec() * _random.NextFloat(foraging.MinDistance, foraging.MaxDistance);
            var tile = _mapSystem.TileIndicesFor(grid.Owner, grid.Comp, new EntityCoordinates(grid, origin.Position + offset));
            if (!_tileSystem.IsOpenTile(grid, tile, CollisionGroup.MobMask))
                continue;

            var position = _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, tile);
            var spot = origin with { Position = position.Position, Members = foraging.GroupSize };
            if (CountForagers(spot, foraging.CrowdRadius) + spot.Members > foraging.CrowdLimit)
                continue;

            var score = _carpetSystem.HasCarpet(grid, tile) ? 0f : BareFloorBonus;
            score += GetDistanceToForagers(spot, foraging.MaxDistance);
            if (score <= bestScore)
                continue;

            best = position;
            bestScore = score;
        }

        return best;
    }

    private int CountForagers(ForagerSpot spot, float radius)
    {
        var count = 0;
        foreach (var other in _foragerSpots)
        {
            if (other.Form == spot.Form && other.GridUid == spot.GridUid &&
                Vector2.DistanceSquared(other.Position, spot.Position) <= radius * radius)
                count += other.Members;
        }

        return count;
    }

    private float GetDistanceToForagers(ForagerSpot spot, float maximum)
    {
        foreach (var other in _foragerSpots)
        {
            if (other.GridUid == spot.GridUid)
                maximum = MathF.Min(maximum, Vector2.Distance(other.Position, spot.Position));
        }

        return maximum;
    }

    private bool TryGetSpot(EntityUid uid, out ForagerSpot spot)
    {
        spot = default;
        var transformComponent = Transform(uid);
        if (transformComponent.GridUid is not { } gridUid || !_formQuery.TryComp(uid, out var formComponent))
            return false;

        var position = _transformSystem.WithEntityId(transformComponent.Coordinates, gridUid).Position;
        spot = new ForagerSpot(gridUid, position, formComponent.Form, _swarmSystem.GetMembers(uid));
        return true;
    }
}
