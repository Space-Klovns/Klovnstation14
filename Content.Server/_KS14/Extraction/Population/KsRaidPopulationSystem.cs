using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Hazards;
using Content.Server._KS14.Extraction.Security;
using Content.Server.Ghost.Roles.Components;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Content.Shared._KS14.Extraction;
using Content.Shared.EntityTable;
using Content.Shared.Maps;
using Content.Shared.Mobs.Components;
using Content.Shared.Physics;
using Content.Shared._KS14.Extraction.Themes;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Extraction.Population;

/// <summary>
///     What one spawn of <see cref="KsRaidPopulationSystem.Populate"/> was for.
/// </summary>
public enum KsRaidSpawnKind : byte
{
    /// <summary>
    ///     An NPC entry: a spawner entity counts as one, whatever it makes.
    /// </summary>
    Npc,

    /// <summary>
    ///     Loot.
    /// </summary>
    Item,

    /// <summary>
    ///     A light from the zone's light table.
    /// </summary>
    Light,
}

/// <summary>
///     One entity <see cref="KsRaidPopulationSystem.Populate"/> spawned.
/// </summary>
public readonly record struct KsRaidSpawn(EntityUid Uid, KsRaidSpawnKind Kind);

/// <summary>
///     Fills a freshly laid-out raid map: each reachable room gets NPCs by its zone's budget, and loot and lights by its
///         zone's tables. Nothing is put near an insertion, nothing on a security fixture or its field, nothing on a tile that is blocked or cannot be walked to, and
///         the theme caps the NPCs of a whole raid.
/// </summary>
/// <remarks>
///     Runs after the layout and before the raid opens, while the map is still paused. Every random choice comes from
///         the <see cref="System.Random"/> passed in and every list is sorted or shuffled from it, so one seed gives
///         one population.
/// </remarks>
public sealed partial class KsRaidPopulationSystem : EntitySystem
{
    [Dependency] private EntityTableSystem _entityTableSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private TurfSystem _turfSystem = default!;
    [Dependency] private NPCSystem _npcSystem = default!;
    [Dependency] private KsRaidReservations _raidReservations = default!;

    /// <summary>
    ///     The tiles no NPC is ever put on, at the opening or arriving later: the insertions and extractions, security
    ///         fixtures and the fields between generators, and what the hazards keep clear (turrets, tripwire beams, hot
    ///         rooms, breach edges and islands). A new set each call.
    /// </summary>
    public HashSet<Vector2i> GetKeptClearTiles(Entity<KsRaidMapComponent> raidMap)
    {
        return _raidReservations.Collect(
            raidMap,
            KsRaidReserve.Insertions,
            KsRaidReserve.Extractions,
            KsRaidReserve.Security,
            KsRaidReserve.Hazards);
    }

    /// <summary>
    ///     Populates every room of the raid map, then strips ghost roles from everything on it and wakes every NPC.
    /// </summary>
    /// <remarks>
    ///     Lazy: each spawn is made as the result is enumerated, and handed back as it is made, so the caller can
    ///         spread a large raid over several ticks (<see cref="KsRaidGenerationJob"/>). Enumerate it to the end:
    ///         the NPCs are readied only after the last room.
    /// </remarks>
    public IEnumerable<KsRaidSpawn> Populate(
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        KsRaidThemePrototype theme,
        System.Random random)
    {
        var run = new KsRaidPopulationRun(
            raidMap.Owner,
            grid,
            theme,
            raidMap.Comp.Distance,
            GetKeptClearTiles(raidMap),
            random);

        var rooms = GetRoomsToFill(raidMap.Comp, random);
        CountCappedPlaces(run, rooms);

        foreach (var room in rooms)
        {
            var npcCap = Math.Max(0, theme.MaxNpcs - run.Npcs - DeferredCount(run.Groups));
            foreach (var spawn in PopulateRoom(run, room, npcCap))
            {
                if (spawn.Kind == KsRaidSpawnKind.Npc)
                    run.Npcs++;

                yield return spawn;
            }

            foreach (var entity in CappedEntitiesPlaceableIn(room, theme))
            {
                run.RoomsLeftFor[entity]--;
            }
        }

        // The NPCs that arrive later, and the ones standing now that count towards them.
        if (run.Groups.Count > 0)
        {
            var reinforcementState = EnsureComp<KsRaidReinforcementStateComponent>(raidMap.Owner);
            reinforcementState.RuleUid = raidMap.Comp.RuleUid;
            reinforcementState.Groups = run.Groups;
        }

        PrepareNpcs(raidMap.Owner);
    }

    /// <summary>
    ///     The rooms to fill, in the order the layout gave them, then shuffled: a reached cap leaves random rooms empty.
    ///         Gate rooms are passed through, never held, and hot rooms are soaked in radiation: nobody and nothing is
    ///         put in them.
    /// </summary>
    private static List<KsRaidRoom> GetRoomsToFill(KsRaidMapComponent raidMapComponent, System.Random random)
    {
        var rooms = new List<KsRaidRoom>(raidMapComponent.Rooms);
        rooms.RemoveAll(room => room.Role == KsRaidRoomRole.Gate || (room.Hazard & KsRaidRoomHazard.Hot) != 0);
        KsRaidRandom.Shuffle(rooms, random);
        return rooms;
    }

    /// <summary>
    ///     What is capped to a few per raid, a squad above all, keeps its places under the NPC cap until it is placed,
    ///         so the plentiful kinds cannot crowd it out; rooms stay in random order, so no zone fills before another.
    ///         Fills <see cref="KsRaidPopulationRun.CapOfEntity"/>, and <see cref="KsRaidPopulationRun.RoomsLeftFor"/>
    ///         from <paramref name="rooms"/>: an entity that no room can take is never placed, so keeps no places.
    /// </summary>
    private static void CountCappedPlaces(KsRaidPopulationRun run, List<KsRaidRoom> rooms)
    {
        foreach (var zone in run.Theme.Zones)
        {
            foreach (var entry in zone.Npcs)
            {
                if (entry.MaxPerRaid is { } maxPerRaid)
                    run.CapOfEntity[entry.Entity] = Math.Max(maxPerRaid, run.CapOfEntity.GetValueOrDefault(entry.Entity));
            }
        }

        foreach (var room in rooms)
        {
            foreach (var entity in CappedEntitiesPlaceableIn(room, run.Theme))
            {
                run.RoomsLeftFor[entity] = run.RoomsLeftFor.GetValueOrDefault(entity) + 1;
            }
        }
    }

    /// <summary>
    ///     The entities capped per raid that an entry of the room's zone could place in it: within the room's budget and
    ///         its cap, with weight and a count.
    /// </summary>
    private static HashSet<EntProtoId> CappedEntitiesPlaceableIn(KsRaidRoom room, KsRaidThemePrototype theme)
    {
        var entities = new HashSet<EntProtoId>();
        if (room.Zone < 0 || room.Zone >= theme.Zones.Count)
            return entities;

        var zone = theme.Zones[room.Zone];
        foreach (var entry in zone.Npcs)
        {
            if (entry.MaxPerRaid is { } maxPerRaid
                && entry.Cost <= zone.NpcBudgetPerRoom
                && entry.Weight > 0f
                && entry.Count > 0
                && entry.Count <= maxPerRaid)
            {
                entities.Add(entry.Entity);
            }
        }

        return entities;
    }

    /// <summary>
    ///     Fills one room, with at most <paramref name="npcCap"/> NPCs. What <see cref="KsRaidPopulationRun.CapOfEntity"/>
    ///         still allows of the capped entities is kept out of the cap for the rest, while
    ///         <see cref="KsRaidPopulationRun.RoomsLeftFor"/> says a room yet to fill could take them.
    ///         Lazy, as <see cref="Populate"/> is.
    /// </summary>
    private IEnumerable<KsRaidSpawn> PopulateRoom(KsRaidPopulationRun run, KsRaidRoom room, int npcCap)
    {
        var grid = run.Grid;
        var theme = run.Theme;
        var distance = run.Distance;
        var reserved = run.Reserved;
        var placed = run.Placed;
        var capOfEntity = run.CapOfEntity;
        var roomsLeftFor = run.RoomsLeftFor;
        var random = run.Random;
        var raidMapUid = run.RaidMapUid;
        var groups = run.Groups;

        if (room.Zone < 0 || room.Zone >= theme.Zones.Count)
            yield break;

        var zone = theme.Zones[room.Zone];

        // A zone that is topped up over the raid: its rooms are grouped by sector, and only part of the plan stands now.
        KsRaidReinforcementGroup? group = null;
        if (zone.Reinforcement != null)
        {
            var groupKey = KsRaidReinforcementGroup.KeyOf(room);
            if (!groups.TryGetValue(groupKey, out group))
            {
                group = new KsRaidReinforcementGroup { Key = groupKey, Zone = room.Zone };
                groups[groupKey] = group;
            }

            group.Rooms.Add(room);
        }

        // Tiles outside the safe radius, in random order; blocked ones are weeded out as they come up.
        var candidates = new List<Vector2i>();
        foreach (var tile in room.Tiles)
        {
            if (distance.TryGetValue(tile, out var steps) && steps > theme.NpcSafeDistance && !reserved.Contains(tile))
                candidates.Add(tile);
        }

        KsRaidRandom.Shuffle(candidates, random);

        var npcs = 0;
        var budget = zone.NpcBudgetPerRoom;
        var affordable = new List<KsRaidNpcEntry>();
        while (npcs < npcCap)
        {
            // The places the capped entities may still take are not for the uncapped ones, if a room yet to fill, this
            // one included, could take them.
            var stillCapped = 0;
            foreach (var (entity, cap) in capOfEntity)
            {
                if (roomsLeftFor.GetValueOrDefault(entity) > 0)
                    stillCapped += Math.Max(0, cap - placed.GetValueOrDefault(entity));
            }

            var uncappedCap = npcCap - stillCapped;

            affordable.Clear();
            var totalWeight = 0f;
            foreach (var entry in zone.Npcs)
            {
                if (entry.Cost <= budget
                    && entry.Weight > 0f
                    && entry.Count > 0
                    && (entry.MaxPerRaid is { } maxPerRaid
                        ? placed.GetValueOrDefault(entry.Entity) + entry.Count <= maxPerRaid
                        : npcs < uncappedCap))
                {
                    affordable.Add(entry);
                    totalWeight += entry.Weight;
                }
            }

            if (affordable.Count == 0)
                break;

            var pick = (float) random.NextDouble() * totalWeight;
            var chosen = affordable[^1];
            foreach (var entry in affordable)
            {
                pick -= entry.Weight;
                if (pick < 0f)
                {
                    chosen = entry;
                    break;
                }
            }

            var spaceLeft = chosen.MaxPerRaid == null ? uncappedCap - npcs : npcCap - npcs;
            if (!TryTakeTiles(grid, candidates, reserved, Math.Min(chosen.Count, spaceLeft), out var tiles))
                break;

            // Planned either way; a reinforced zone stands only part of its plan now (entries capped per raid always
            // stand, and are never topped up).
            var kept = group != null && chosen.MaxPerRaid == null;
            var standsNow = !kept || random.NextDouble() < zone.Reinforcement!.OpeningFraction;
            foreach (var tile in tiles)
            {
                npcs++;
                placed[chosen.Entity] = placed.GetValueOrDefault(chosen.Entity) + 1;
                if (kept)
                    group!.Target++;

                if (!standsNow)
                    continue;

                var npcUid = SpawnAtPosition(chosen.Entity, _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, tile));
                if (kept)
                {
                    if (HasComp<MobStateComponent>(npcUid))
                    {
                        var memberComponent = EnsureComp<KsRaidGroupMemberComponent>(npcUid);
                        memberComponent.RaidMapUid = raidMapUid;
                        memberComponent.Group = group!.Key;
                        group.Members.Add(npcUid);
                    }
                    else
                    {
                        // A spawner deletes itself: nothing to count.
                        Log.Warning($"Reinforced zone entry {chosen.Entity} is not a mob, so it is not topped up.");
                        group!.Target--;
                    }
                }

                yield return new KsRaidSpawn(npcUid, KsRaidSpawnKind.Npc);
            }

            budget -= chosen.Cost;
        }

        // Loot, then lights: lights light what is there, and take no tile from the NPCs or the loot. A room out of
        // free tiles stops there, the tables after it included.
        foreach (var (prototype, kind) in RollRoomTables(zone, random))
        {
            if (!TryTakeTiles(grid, candidates, reserved, 1, out var tiles))
                yield break;

            var spawnUid = SpawnAtPosition(prototype, _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, tiles[0]));
            yield return new KsRaidSpawn(spawnUid, kind);
        }
    }

    /// <summary>
    ///     What a room's tables give, table by table and roll by roll. Lazy: each roll is drawn only once everything
    ///         the roll before gave has been placed, and none after the caller stops.
    /// </summary>
    private IEnumerable<(EntProtoId Prototype, KsRaidSpawnKind Kind)> RollRoomTables(KsRaidZone zone, System.Random random)
    {
        var tables = new (ProtoId<EntityTablePrototype>? Table, int Rolls, KsRaidSpawnKind Kind)[]
        {
            (zone.Loot, zone.LootRollsPerRoom, KsRaidSpawnKind.Item),
            (zone.Lights, zone.LightRollsPerRoom, KsRaidSpawnKind.Light),
        };

        foreach (var (table, rolls, kind) in tables)
        {
            if (table is not { } tableId)
                continue;

            for (var roll = 0; roll < rolls; roll++)
            {
                foreach (var prototype in _entityTableSystem.GetSpawns(ProtoMan.Index(tableId), random))
                {
                    yield return (prototype, kind);
                }
            }
        }
    }

    /// <summary>
    ///     Takes <paramref name="count"/> unblocked tiles off the front of <paramref name="candidates"/>, the first
    ///         at random and the rest the nearest to it, and marks them used. False, taking nothing, when there
    ///         are not that many.
    /// </summary>
    private bool TryTakeTiles(
        Entity<MapGridComponent> grid,
        List<Vector2i> candidates,
        HashSet<Vector2i> reserved,
        int count,
        out List<Vector2i> tiles)
    {
        tiles = new List<Vector2i>();

        // Free tiles are found lazily: checking a tile costs a physics query, and most rooms need only a few.
        var free = new List<Vector2i>();
        while (free.Count < count && candidates.Count > 0)
        {
            var tile = candidates[^1];
            candidates.RemoveAt(candidates.Count - 1);

            if (!_turfSystem.IsTileBlocked(grid.Owner, tile, CollisionGroup.MobMask, grid: grid.Comp))
                free.Add(tile);
        }

        if (free.Count < count)
        {
            // Not enough room left: give back what was found, so a smaller entry may still fit.
            candidates.AddRange(free);
            return false;
        }

        // The first tile found is the anchor; a group stands around it.
        var anchor = free[0];
        free.Sort((first, second) => Distance(anchor, first).CompareTo(Distance(anchor, second)));
        for (var i = 0; i < count; i++)
        {
            tiles.Add(free[i]);
            reserved.Add(free[i]);
        }

        // Found but not used: still free.
        for (var i = count; i < free.Count; i++)
        {
            candidates.Add(free[i]);
        }

        return true;
    }

    private static int Distance(Vector2i first, Vector2i second)
    {
        return Math.Abs(first.X - second.X) + Math.Abs(first.Y - second.Y);
    }

    /// <summary>
    ///     Ghost roles are never offered on a raid map (what the dungeon and the spawners make is not ours to hold
    ///         back), and every NPC on it is awake, so they act the moment the raid opens.
    /// </summary>
    private void PrepareNpcs(EntityUid mapUid)
    {
        var ghostRoles = new List<EntityUid>();
        var ghostRoleQuery = AllEntityQuery<GhostRoleComponent, TransformComponent>();
        while (ghostRoleQuery.MoveNext(out var uid, out _, out var transformComponent))
        {
            if (transformComponent.MapUid == mapUid)
                ghostRoles.Add(uid);
        }

        foreach (var uid in ghostRoles)
        {
            RemComp<GhostRoleComponent>(uid);
            RemComp<GhostTakeoverAvailableComponent>(uid);
        }

        var npcs = new List<Entity<HTNComponent>>();
        var npcQuery = AllEntityQuery<HTNComponent, TransformComponent>();
        while (npcQuery.MoveNext(out var uid, out var htnComponent, out var transformComponent))
        {
            if (transformComponent.MapUid == mapUid)
                npcs.Add((uid, htnComponent));
        }

        foreach (var (uid, htnComponent) in npcs)
        {
            _npcSystem.WakeNPC(uid, component: htnComponent);
        }
    }

    /// <summary>
    ///     Readies one NPC brought onto a raid map after it opened, as <see cref="PrepareNpcs"/> readies those there at
    ///         the start: no ghost role on offer, and awake.
    /// </summary>
    public void PrepareNpc(EntityUid uid)
    {
        RemComp<GhostRoleComponent>(uid);
        RemComp<GhostTakeoverAvailableComponent>(uid);

        if (TryComp<HTNComponent>(uid, out var htnComponent))
            _npcSystem.WakeNPC(uid, component: htnComponent);
    }

    /// <summary>
    ///     NPCs planned but not standing yet: they count towards the cap as if they stood.
    /// </summary>
    private static int DeferredCount(Dictionary<int, KsRaidReinforcementGroup> groups)
    {
        var deferred = 0;
        foreach (var group in groups.Values)
        {
            deferred += group.Target - group.Members.Count;
        }

        return deferred;
    }
}
