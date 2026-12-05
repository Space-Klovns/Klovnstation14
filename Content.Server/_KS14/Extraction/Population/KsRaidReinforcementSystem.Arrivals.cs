using System.Numerics;
using Content.Server._KS14.Extraction.Generation;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Physics;
using Robust.Shared.Map.Components;
using Robust.Shared.Random;

namespace Content.Server._KS14.Extraction.Population;

// One group's arrivals: what they are drawn from, where they land, and the checks a tile must pass.
public sealed partial class KsRaidReinforcementSystem
{
    /// <summary>
    ///     Brings up to <see cref="KsRaidZoneReinforcement.GroupSize"/> NPCs from <paramref name="source"/>, never past
    ///         the group's plan or the theme's cap, onto unseen tiles clear of the contractors, round one anchor. The
    ///         anchor is looked for in the group's rooms farthest from its live members first, so newcomers spread
    ///         out rather than clump. False if none was brought.
    /// </summary>
    private bool TryArrive(
        Entity<KsRaidReinforcementStateComponent, KsRaidMapComponent> raid,
        Entity<MapGridComponent> grid,
        KsRaidThemePrototype theme,
        KsRaidReinforcementGroup group,
        KsRaidNpcSource source)
    {
        var reinforcement = source.Reinforcement!;
        var wanted = Math.Min(Math.Min(group.Target - group.Members.Count, reinforcement.GroupSize), theme.MaxNpcs - CountNpcs(raid));
        if (wanted <= 0)
            return false;

        // Entries a group of arrivals is drawn from: those not limited per raid.
        var entries = new List<KsRaidNpcEntry>();
        var totalWeight = 0f;
        foreach (var entry in source.Npcs)
        {
            if (entry.MaxPerRaid == null && entry.Weight > 0f)
            {
                entries.Add(entry);
                totalWeight += entry.Weight;
            }
        }

        if (entries.Count == 0)
            return false;

        var candidates = GetScatteredCandidates(raid, theme, group);
        if (FindAnchor(grid, candidates, reinforcement) is not { } anchor)
            return false;

        // The rest of the group takes the passing tiles nearest the anchor.
        candidates.Sort((first, second) => Distance(anchor, first).CompareTo(Distance(anchor, second)));

        var arrived = 0;
        _usedTiles.Clear();
        var tried = 0;
        foreach (var tile in candidates)
        {
            if (arrived >= wanted || tried >= reinforcement.TilesTried)
                break;

            if (IsBlocked(grid, tile) || _usedTiles.Contains(tile))
                continue;

            tried++;
            if (!IsAcceptable(grid, tile, reinforcement))
                continue;

            _usedTiles.Add(tile);
            if (SpawnArrival(raid, grid, group, PickEntry(entries, totalWeight), tile))
                arrived++;
        }

        return arrived > 0;
    }

    /// <summary>
    ///     The group's tiles an arrival may stand on (outside the safe radius, not kept clear), room by room: rooms
    ///         whose centre is farthest from the nearest live member first, ties in random order, and each room's
    ///         tiles shuffled.
    /// </summary>
    private List<Vector2i> GetScatteredCandidates(
        Entity<KsRaidReinforcementStateComponent, KsRaidMapComponent> raid,
        KsRaidThemePrototype theme,
        KsRaidReinforcementGroup group)
    {
        // The same tiles the opening population keeps clear.
        var keptClear = _raidPopulationSystem.GetKeptClearTiles((raid.Owner, raid.Comp2));
        var memberPositions = GetMemberPositions(raid.Comp2.GridUid, group);

        var rooms = new List<KsRaidRoom>(group.Rooms);
        _random.Shuffle(rooms);

        var scoredRooms = new List<(float Score, int Order, List<Vector2i> Tiles)>();
        foreach (var room in rooms)
        {
            var tiles = new List<Vector2i>();
            foreach (var tile in room.Tiles)
            {
                if (raid.Comp2.Distance.TryGetValue(tile, out var steps)
                    && steps > theme.NpcSafeDistance
                    && !keptClear.Contains(tile))
                    tiles.Add(tile);
            }

            if (tiles.Count == 0)
                continue;

            _random.Shuffle(tiles);
            scoredRooms.Add((GetDistanceToNearest(room.Bounds.Center, memberPositions), scoredRooms.Count, tiles));
        }

        scoredRooms.Sort((first, second) =>
        {
            var byScore = second.Score.CompareTo(first.Score);
            return byScore != 0 ? byScore : first.Order.CompareTo(second.Order);
        });

        var candidates = new List<Vector2i>();
        foreach (var (_, _, tiles) in scoredRooms)
        {
            candidates.AddRange(tiles);
        }

        return candidates;
    }

    /// <summary>
    ///     Where the group's live members stand, in the grid's frame.
    /// </summary>
    private List<Vector2> GetMemberPositions(EntityUid gridUid, KsRaidReinforcementGroup group)
    {
        var positions = new List<Vector2>();
        var inverseMatrix = _transformSystem.GetInvWorldMatrix(gridUid);
        foreach (var memberUid in group.Members)
        {
            if (!TerminatingOrDeleted(memberUid))
                positions.Add(Vector2.Transform(_transformSystem.GetWorldPosition(memberUid), inverseMatrix));
        }

        return positions;
    }

    /// <summary>
    ///     Distance from <paramref name="point"/> to the nearest of <paramref name="positions"/>; the largest there is
    ///         when there are none, so every room is as far as any.
    /// </summary>
    private static float GetDistanceToNearest(Vector2 point, List<Vector2> positions)
    {
        var nearest = float.MaxValue;
        foreach (var position in positions)
        {
            nearest = MathF.Min(nearest, Vector2.Distance(point, position));
        }

        return nearest;
    }

    /// <summary>
    ///     The first of <paramref name="candidates"/>, in their order, that is free and passes the contractor checks,
    ///         within <see cref="KsRaidZoneReinforcement.TilesTried"/> tries.
    /// </summary>
    private Vector2i? FindAnchor(
        Entity<MapGridComponent> grid,
        List<Vector2i> candidates,
        KsRaidZoneReinforcement reinforcement)
    {
        var tried = 0;
        foreach (var tile in candidates)
        {
            if (tried >= reinforcement.TilesTried)
                break;

            if (IsBlocked(grid, tile))
                continue;

            tried++;
            if (IsAcceptable(grid, tile, reinforcement))
                return tile;
        }

        return null;
    }

    /// <summary>
    ///     Spawns one arrival and counts it in <paramref name="group"/>. False if what spawned is not a mob, which is
    ///         not counted.
    /// </summary>
    private bool SpawnArrival(
        Entity<KsRaidReinforcementStateComponent, KsRaidMapComponent> raid,
        Entity<MapGridComponent> grid,
        KsRaidReinforcementGroup group,
        KsRaidNpcEntry entry,
        Vector2i tile)
    {
        var npcUid = SpawnAtPosition(entry.Entity, _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, tile));
        _raidPopulationSystem.PrepareNpc(npcUid);

        if (!HasComp<MobStateComponent>(npcUid))
        {
            Log.Warning($"Reinforcement entry {entry.Entity} made {ToPrettyString(npcUid)}, which is not a mob: it is not counted.");
            return false;
        }

        var memberComponent = EnsureComp<KsRaidGroupMemberComponent>(npcUid);
        memberComponent.RaidMapUid = raid.Owner;
        memberComponent.Group = group.Key;
        group.Members.Add(npcUid);
        return true;
    }

    private KsRaidNpcEntry PickEntry(List<KsRaidNpcEntry> entries, float totalWeight)
    {
        var pick = _random.NextFloat() * totalWeight;
        foreach (var entry in entries)
        {
            pick -= entry.Weight;
            if (pick < 0f)
                return entry;
        }

        return entries[^1];
    }

    private bool IsBlocked(Entity<MapGridComponent> grid, Vector2i tile)
    {
        return _turfSystem.IsTileBlocked(grid.Owner, tile, CollisionGroup.MobMask, grid: grid.Comp);
    }

    /// <summary>
    ///     Clear of every contractor and out of their sight. Cached for one pass of arrivals: sight is a ray cast.
    /// </summary>
    private bool IsAcceptable(Entity<MapGridComponent> grid, Vector2i tile, KsRaidZoneReinforcement reinforcement)
    {
        if (!_tileAcceptable.TryGetValue(tile, out var acceptable))
        {
            acceptable = _raidSightSystem.IsClear(grid, tile, _watchers, reinforcement.Clearance)
                         && !_raidSightSystem.IsSeen(grid, tile, _watchers, reinforcement.SightRange);
            _tileAcceptable[tile] = acceptable;
        }

        return acceptable;
    }

    /// <summary>
    ///     The living mobs on the raid map that are not contractors, whoever put them there.
    /// </summary>
    private int CountNpcs(Entity<KsRaidReinforcementStateComponent, KsRaidMapComponent> raid)
    {
        var count = 0;
        var query = EntityQueryEnumerator<MobStateComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var mobStateComponent, out var transformComponent))
        {
            if (transformComponent.MapUid == raid.Owner
                && mobStateComponent.CurrentState != MobState.Dead
                && !raid.Comp1.Contractors.Contains(uid))
                count++;
        }

        return count;
    }

    private static int Distance(Vector2i first, Vector2i second)
    {
        return Math.Abs(first.X - second.X) + Math.Abs(first.Y - second.Y);
    }
}
