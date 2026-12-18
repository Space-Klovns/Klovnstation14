using Content.Server.Ghost.Roles.Components;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Content.Shared._KS14.Extraction.Npcs;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared.Mobs.Components;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Extraction.Population;

// The rules every NPC brought onto a raid map follows, at the opening, as an arrival or with the response: where it
// may stand, how its mob is found, which group it counts towards, and how it is readied.
public sealed partial class KsRaidPopulationSystem
{
    [Dependency] private NPCSystem _npcSystem = default!;
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;

    /// <summary>
    ///     Half a tile, less a little: what stands on a tile, from its centre.
    /// </summary>
    private const float OnTileRange = 0.45f;

    private readonly HashSet<Entity<MobStateComponent>> _mobsOnTile = new();

    /// <summary>
    ///     Whether an NPC may be put on <paramref name="tile"/>: walked to from an insertion, farther than the theme's
    ///         <see cref="KsRaidThemePrototype.NpcSafeDistance"/>, and not kept clear (<see cref="GetKeptClearTiles"/>).
    ///         Whether something stands on it is left to the caller.
    /// </summary>
    public static bool IsSpawnTile(
        IReadOnlyDictionary<Vector2i, int> distance,
        KsRaidThemePrototype theme,
        IReadOnlySet<Vector2i> keptClear,
        Vector2i tile)
    {
        return distance.TryGetValue(tile, out var steps)
               && steps > theme.NpcSafeDistance
               && !keptClear.Contains(tile);
    }

    /// <summary>
    ///     Spawns <paramref name="prototype"/> at <paramref name="coordinates"/> and returns the mob it is: the entity
    ///         itself, or, for a spawner, the mob it made where it stood. Null, with a warning, when no mob came of it.
    ///         <paramref name="spawnedUid"/> is what was spawned, the spawner itself included.
    /// </summary>
    public EntityUid? SpawnMember(EntProtoId prototype, EntityCoordinates coordinates, out EntityUid spawnedUid)
    {
        // Every raid NPC takes the raid's damage multiplier; one whose prototype sets its own keeps that.
        var mobUid = SpawnMemberMob(prototype, coordinates, out spawnedUid);
        if (mobUid != null)
            EnsureComp<KsRaidNpcDamageComponent>(mobUid.Value);

        return mobUid;
    }

    private EntityUid? SpawnMemberMob(EntProtoId prototype, EntityCoordinates coordinates, out EntityUid spawnedUid)
    {
        // A mob prototype is its own mob: no need to look at what stood there before.
        if (ProtoMan.Index(prototype).TryComp<MobStateComponent>(out _, Factory))
        {
            spawnedUid = SpawnAtPosition(prototype, coordinates);
            return spawnedUid;
        }

        _mobsOnTile.Clear();
        _entityLookupSystem.GetEntitiesInRange(coordinates, OnTileRange, _mobsOnTile);
        var before = new HashSet<EntityUid>();
        foreach (var mob in _mobsOnTile)
        {
            before.Add(mob.Owner);
        }

        spawnedUid = SpawnAtPosition(prototype, coordinates);
        if (!TerminatingOrDeleted(spawnedUid) && HasComp<MobStateComponent>(spawnedUid))
            return spawnedUid;

        _mobsOnTile.Clear();
        _entityLookupSystem.GetEntitiesInRange(coordinates, OnTileRange, _mobsOnTile);
        foreach (var mob in _mobsOnTile)
        {
            if (!before.Contains(mob.Owner))
                return mob.Owner;
        }

        Log.Warning($"Raid NPC entry {prototype} made no mob at {coordinates}.");
        return null;
    }

    /// <summary>
    ///     Counts <paramref name="mobUid"/> towards <paramref name="group"/> of the raid map, so the group's top-up
    ///         sees it and loses it when it dies.
    /// </summary>
    public void RegisterMember(EntityUid raidMapUid, KsRaidReinforcementGroup group, EntityUid mobUid)
    {
        var memberComponent = EnsureComp<KsRaidGroupMemberComponent>(mobUid);
        memberComponent.RaidMapUid = raidMapUid;
        memberComponent.Group = group.Key;
        group.Members.Add(mobUid);
    }

    /// <summary>
    ///     Readies every NPC on the raid map at the opening (<see cref="PrepareNpc"/>), whoever put it there: the
    ///         population, the dungeon or a spawner.
    /// </summary>
    /// <remarks>
    ///     All-entity queries, filtered by map: the raid map is still paused here, which the plain enumerator skips.
    ///         Not a walk of the grid's children, which would miss a ghost role inside a container.
    /// </remarks>
    private void PrepareNpcs(EntityUid mapUid)
    {
        var npcs = new List<EntityUid>();
        var seen = new HashSet<EntityUid>();
        var ghostRoleQuery = AllEntityQuery<GhostRoleComponent, TransformComponent>();
        while (ghostRoleQuery.MoveNext(out var uid, out _, out var transformComponent))
        {
            if (transformComponent.MapUid == mapUid && seen.Add(uid))
                npcs.Add(uid);
        }

        var htnQuery = AllEntityQuery<HTNComponent, TransformComponent>();
        while (htnQuery.MoveNext(out var uid, out _, out var transformComponent))
        {
            if (transformComponent.MapUid == mapUid && seen.Add(uid))
                npcs.Add(uid);
        }

        foreach (var uid in npcs)
        {
            PrepareNpc(uid);
        }
    }

    /// <summary>
    ///     Ghost roles are never offered on a raid map (what the dungeon and the spawners make is not ours to hold
    ///         back), and every NPC on it is awake, so it acts the moment the raid opens, or at once if it came later.
    /// </summary>
    public void PrepareNpc(EntityUid uid)
    {
        RemComp<GhostRoleComponent>(uid);
        RemComp<GhostTakeoverAvailableComponent>(uid);

        if (TryComp<HTNComponent>(uid, out var htnComponent))
            _npcSystem.WakeNPC(uid, component: htnComponent);
    }
}
