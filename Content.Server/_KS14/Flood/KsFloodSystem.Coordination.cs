using Content.Server._KS14.NPC.Perception;
using Content.Server.NPC;
using Content.Shared.Humanoid;
using Content.Shared._KS14.Flood;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared.NPC.Systems;
using Content.Shared.Physics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Flood;

public sealed partial class KsFloodSystem
{
    [Dependency] private NpcFactionSystem _hiveFactions = default!;
    [Dependency] private NpcLineOfSightSystem _hiveSight = default!;

    internal const string FocusKey = "FloodSharedFocus";
    internal const string CorpseClaimKey = "FloodAssignedCorpse";
    internal const string GuardPositionKey = "FloodGuardPosition";

    private const float CoordinationRadius = 8f;
    private TimeSpan _nextCoordination;
    private readonly List<(EntityUid Uid, NPCBlackboard Board)> _coordinatedFighters = new();
    private readonly List<(EntityUid Uid, NPCBlackboard Board)> _corpseSeekers = new();
    private readonly Dictionary<EntityUid, int> _threatVotes = new();
    private readonly HashSet<EntityUid> _nearbyThreats = new();
    private readonly Dictionary<EntityUid, EntityUid> _corpseClaims = new();
    private readonly HashSet<(EntityUid Grid, Vector2i Tile)> _guardSlots = new();
    private readonly Dictionary<EntityUid, int> _guardCounts = new();

    // One decision pass for the hive, not a separate global scan for every HTN plan.
    // Assignments are server-only working values. Existing NPC steering, attacks and
    // action validation still perform the actual movement and combat.
    internal void CoordinateHive()
    {
        _coordinatedFighters.Clear();
        _corpseSeekers.Clear();
        _threatVotes.Clear();
        _corpseClaims.Clear();
        _guardSlots.Clear();
        _guardCounts.Clear();

        var forms = EntityQueryEnumerator<KsFloodFormComponent>();
        while (forms.MoveNext(out var uid, out var form))
        {
            if (!_npc.TryGetNpc(uid, out var npc))
                continue;

            var board = npc.Blackboard;
            if (board.TryGetValue<EntityUid>(NPCBlackboard.CurrentOrderedTarget, out var ordered, EntityManager) &&
                (TerminatingOrDeleted(ordered) || EntityManager.IsQueuedForDeletion(ordered) || !State.IsAlive(ordered)))
                board.Remove<EntityUid>(NPCBlackboard.CurrentOrderedTarget);

            if (!IsAutonomous(uid) || !State.IsAlive(uid) || EntityManager.IsQueuedForDeletion(uid) ||
                Buckle.IsBuckled(uid) || Containers.IsEntityOrParentInContainer(uid) ||
                board.ContainsKey(NPCBlackboard.CurrentOrderedTarget, EntityManager) ||
                board.ContainsKey(NPCBlackboard.FollowTarget, EntityManager) || IsEvadingGrenade(uid))
            {
                ClearCoordination(uid, board);
                continue;
            }

            if (form.Form == FloodForm.Infector)
            {
                _corpseSeekers.Add((uid, board));
                continue;
            }

            if (form.Form is FloodForm.Combat or FloodForm.Juggernaut or FloodForm.Carrier)
            {
                _coordinatedFighters.Add((uid, board));
                _nearbyThreats.Clear();
                _hiveFactions.GetNearbyHostiles((uid, null, null), CoordinationRadius, _nearbyThreats);
                foreach (var target in _nearbyThreats)
                {
                    if (IsVisibleThreat(uid, target))
                        _threatVotes[target] = _threatVotes.GetValueOrDefault(target) + 1;
                }
            }
        }

        // Stable iteration and tie-breaks prevent different NPCs from constantly
        // exchanging their selected targets or guard posts.
        _corpseSeekers.Sort(static (a, b) => a.Uid.CompareTo(b.Uid));
        foreach (var (uid, board) in _corpseSeekers)
            AssignCorpse(uid, board);

        _coordinatedFighters.Sort(static (a, b) => a.Uid.CompareTo(b.Uid));
        foreach (var (uid, board) in _coordinatedFighters)
        {
            EntityUid? focus = null;
            var votes = 0;
            foreach (var (target, count) in _threatVotes)
            {
                if (count < votes || count == votes && focus is { } previous && target.CompareTo(previous) >= 0 ||
                    !IsVisibleThreat(uid, target))
                    continue;

                focus = target;
                votes = count;
            }

            SetCoordinationKey(uid, board, FocusKey, focus);
            // Carriers are expendable assault units, not sentries.
            var guard = focus == null && Comp<KsFloodFormComponent>(uid).Form != FloodForm.Carrier
                ? FindGuardPosition(uid)
                : null;
            SetCoordinationKey(uid, board, GuardPositionKey, guard);
        }
    }

    private bool IsCoordinationTarget(EntityUid uid, EntityUid target)
        => !TerminatingOrDeleted(target) && !EntityManager.IsQueuedForDeletion(target) &&
           !HasComp<KsFloodFormComponent>(target) && State.IsAlive(target) &&
           !Containers.IsEntityOrParentInContainer(target) &&
           _hiveFactions.IsEntityHostile((uid, null, null), target);

    private bool IsVisibleThreat(EntityUid uid, EntityUid target)
        => IsCoordinationTarget(uid, target) &&
           _hiveSight.InLineOfSight(Transforms.GetMapCoordinates(uid), Transforms.GetMapCoordinates(target), CoordinationRadius);

    private void AssignCorpse(EntityUid uid, NPCBlackboard board)
    {
        EntityUid? best = null;
        var bestScore = float.PositiveInfinity;
        var origin = Transform(uid).Coordinates;
        var position = Transforms.ToMapCoordinates(origin);
        foreach (var target in _lookup.GetEntitiesInRange(origin, CoordinationRadius))
        {
            if (!_infectorSystem.IsAvailableCorpse(target) || _corpseClaims.ContainsKey(target))
                continue;

            var corpse = Transforms.GetMapCoordinates(target);
            if (!_hiveSight.InLineOfSight(position, corpse, CoordinationRadius))
                continue;

            // Humanoid corpses expand the hive with a weapon-capable combat form.
            // Other organic corpses are still valid when no human is nearby.
            var score = (corpse.Position - position.Position).LengthSquared() +
                        (HasComp<HumanoidProfileComponent>(target) ? 0f : 65f);
            if (board.TryGetValue<EntityUid>(CorpseClaimKey, out var previous, EntityManager) && previous == target)
                score -= 4f;
            if (score > bestScore || score == bestScore && best is { } old && target.CompareTo(old) >= 0)
                continue;

            best = target;
            bestScore = score;
        }

        if (best is { } assigned)
            _corpseClaims[assigned] = uid;
        SetCoordinationKey(uid, board, CorpseClaimKey, best);
    }

    internal bool CanSeekCorpseFor(EntityUid infector, EntityUid corpse)
        => _infectorSystem.IsAvailableCorpse(corpse) && (!_corpseClaims.TryGetValue(corpse, out var claimant) || claimant == infector ||
            TerminatingOrDeleted(claimant) || EntityManager.IsQueuedForDeletion(claimant) ||
            !IsAutonomous(claimant) || !State.IsAlive(claimant) || Buckle.IsBuckled(claimant) ||
            !_npc.TryGetNpc(claimant, out var npc) ||
            !npc.Blackboard.TryGetValue<EntityUid>(CorpseClaimKey, out var assigned, EntityManager) || assigned != corpse);

    internal bool CanPursueCorpse(EntityUid infector, EntityUid corpse)
    {
        if (!CanSeekCorpseFor(infector, corpse))
            return false;

        return !_npc.TryGetNpc(infector, out var npc) ||
               !npc.Blackboard.TryGetValue<EntityUid>(CorpseClaimKey, out var assigned, EntityManager) ||
               assigned == corpse || !CanSeekCorpseFor(infector, assigned);
    }

    private EntityCoordinates? FindGuardPosition(EntityUid uid)
    {
        var origin = Transform(uid);
        if (origin.GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var map))
            return null;

        EntityUid? anchor = null;
        var bestAnchor = float.PositiveInfinity;
        foreach (var candidate in _lookup.GetEntitiesInRange(origin.Coordinates, CoordinationRadius))
        {
            if (TerminatingOrDeleted(candidate) || EntityManager.IsQueuedForDeletion(candidate) || Transform(candidate).GridUid != grid ||
                _guardCounts.GetValueOrDefault(candidate) >= 4)
                continue;

            var leader = TryComp<KsFloodFormComponent>(candidate, out var form) &&
                         form.Form == FloodForm.Overseer && State.IsAlive(candidate);
            if (!leader && !HasComp<KsFloodGrowthComponent>(candidate))
                continue;

            var distance = (Transforms.GetMapCoordinates(uid).Position - Transforms.GetMapCoordinates(candidate).Position).LengthSquared();
            var score = distance + (leader ? 0f : 65f);
            if (score < bestAnchor || score == bestAnchor && anchor is { } previous && candidate.CompareTo(previous) < 0)
            {
                anchor = candidate;
                bestAnchor = score;
            }
        }

        if (anchor is not { } guarded)
            return null;

        var center = MapSystem.TileIndicesFor(grid, map, Transform(guarded).Coordinates);
        var here = MapSystem.TileIndicesFor(grid, map, origin.Coordinates);
        Vector2i? best = null;
        var bestDistance = float.PositiveInfinity;
        // Pick distinct positions around (not on top of) the nest or overseer.
        // Keep the radius small enough to actually defend the anchor.
        for (var x = -2; x <= 2; x++)
        for (var y = -2; y <= 2; y++)
        {
            if (Math.Max(Math.Abs(x), Math.Abs(y)) != 2)
                continue;

            var tile = center + new Vector2i(x, y);
            if (_guardSlots.Contains((grid, tile)) ||
                !MapSystem.TryGetTileRef(grid, map, tile, out var floor) || floor.Tile.IsEmpty ||
                _turf.IsSpace(floor) || _turf.IsTileBlocked(floor, CollisionGroup.MobMask))
                continue;

            var coords = MapSystem.GridTileToLocal(grid, map, tile);
            if (!_interaction.InRangeUnobstructed(uid, coords, CoordinationRadius) ||
                !_interaction.InRangeUnobstructed(guarded, coords, 3f))
                continue;

            var offset = tile - here;
            var distance = (float) offset.X * offset.X + (float) offset.Y * offset.Y;
            if (distance >= bestDistance)
                continue;

            best = tile;
            bestDistance = distance;
        }

        if (best is not { } post)
            return null;

        _guardSlots.Add((grid, post));
        _guardCounts[guarded] = _guardCounts.GetValueOrDefault(guarded) + 1;
        return MapSystem.GridTileToLocal(grid, map, post);
    }

    private void ClearCoordination(EntityUid uid, NPCBlackboard board)
    {
        SetCoordinationKey<EntityUid>(uid, board, FocusKey, null);
        SetCoordinationKey<EntityUid>(uid, board, CorpseClaimKey, null);
        SetCoordinationKey<EntityCoordinates>(uid, board, GuardPositionKey, null);
    }

    private void SetCoordinationKey<T>(EntityUid uid, NPCBlackboard board, string key, T? value)
        where T : struct, IEquatable<T>
    {
        if (value is { } next)
        {
            if (board.TryGetValue<T>(key, out var old, EntityManager) && old.Equals(next))
                return;
            _npc.SetBlackboard(uid, key, next);
        }
        else if (!board.Remove<T>(key))
            return;

        _sensors.RequestReplan(uid);
    }
}
