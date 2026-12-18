using Content.Server._KS14.SupplyPod;
using Content.Server.Ghost.Roles.Components;
using Content.Server.Storage.EntitySystems;
using Content.Shared._KS14.Minigames.Modifiers;
using Content.Shared._KS14.SupplyPod;
using Content.Shared.Random;
using Content.Shared.Random.Helpers;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Minigames.Modifiers.Effects;

/// <summary>
///     Hazards that fall on or cover the arena map: monster drop pods, mortar shelling and the minefield. Each sits on
///         the arena map entity, added once at start by <see cref="KsMinigameModifierSystem.ApplyToArena"/>.
/// </summary>
public sealed partial class KsModifierArenaHazardsSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private EntityStorageSystem _entityStorage = default!;
    [Dependency] private SupplyPodSystem _supplyPod = default!;
    [Dependency] private KsModifierArenaTilesSystem _arenaTiles = default!;
    [Dependency] private EntityQuery<SupplyPodComponent> _supplyPodQuery = default!;

    #region Volleys

    // The first volley is one interval after the match starts, not at once. Component events go by the concrete type,
    //      so each volley component subscribes for itself; a handler on the abstract base would never run.
    [SubscribeLocalEvent]
    private void OnMonsterPodsStartup(Entity<KsModifierMonsterPodsComponent> ent, ref ComponentStartup args)
        => ScheduleFirstVolley(ent.Comp);

    [SubscribeLocalEvent]
    private void OnShellingStartup(Entity<KsModifierShellingComponent> ent, ref ComponentStartup args)
        => ScheduleFirstVolley(ent.Comp);

    [SubscribeLocalEvent]
    private void OnMonsterPodsUnpaused(Entity<KsModifierMonsterPodsComponent> ent, ref EntityUnpausedEvent args)
        => ent.Comp.NextVolley += args.PausedTime;

    [SubscribeLocalEvent]
    private void OnShellingUnpaused(Entity<KsModifierShellingComponent> ent, ref EntityUnpausedEvent args)
        => ent.Comp.NextVolley += args.PausedTime;

    private void ScheduleFirstVolley(KsModifierVolleyComponent volley)
        => volley.NextVolley = _gameTiming.CurTime + TimeSpan.FromSeconds(volley.Value);

    public override void Update(float frameTime)
    {
        var now = _gameTiming.CurTime;

        var podsQuery = EntityQueryEnumerator<KsModifierMonsterPodsComponent, TransformComponent>();
        while (podsQuery.MoveNext(out var pods, out var transform))
        {
            var count = TakeVolley(pods, now);
            for (var i = 0; i < count && _arenaTiles.TryPickFreeTile(transform.MapUid, out var coordinates); i++)
                DropMonster(pods, coordinates);
        }

        var shellingQuery = EntityQueryEnumerator<KsModifierShellingComponent, TransformComponent>();
        while (shellingQuery.MoveNext(out var shelling, out var transform))
        {
            var count = TakeVolley(shelling, now);
            for (var i = 0; i < count && _arenaTiles.TryPickFreeTile(transform.MapUid, out var coordinates); i++)
                DropShell(shelling, coordinates);
        }
    }

    /// <summary>How many pods fall now: none until the volley is due, then a random count, and the next one is scheduled.</summary>
    private int TakeVolley(KsModifierVolleyComponent volley, TimeSpan now)
    {
        if (now < volley.NextVolley)
            return 0;

        volley.NextVolley = now + TimeSpan.FromSeconds(volley.Value);
        return _random.Next(volley.MinPerVolley, volley.MaxPerVolley + 1);
    }

    private void DropMonster(KsModifierMonsterPodsComponent pods, EntityCoordinates coordinates)
    {
        var pod = _supplyPod.SpawnPodWithContents(pods.Pod, coordinates, []);
        var mob = Spawn(ProtoMan.Index(pods.Mobs).Pick(_random).Id, coordinates);

        // A mob that is a ghost role would let any ghost on the server walk into the match as a fighter it is not.
        RemComp<GhostTakeoverAvailableComponent>(mob);
        RemComp<GhostRoleComponent>(mob);

        if (!_entityStorage.Insert(mob, pod))
            QueueDel(mob);
    }

    private void DropShell(KsModifierShellingComponent shelling, EntityCoordinates coordinates)
    {
        var shell = _supplyPod.SpawnPodWithContents(shelling.Pod, coordinates, []);
        if (shelling.IncomingSound is not { } incomingSound)
            return;

        // The incoming whistle ends as the shell lands: a clip longer than the fall starts part way in.
        var sound = _audio.ResolveSound(incomingSound);
        var fall = _supplyPodQuery.TryComp(shell, out var supplyPod) ? supplyPod.FallDuration : TimeSpan.Zero;
        var skip = _audio.GetAudioLength(sound) - fall;
        var audioParams = skip > TimeSpan.Zero
            ? incomingSound.Params.WithPlayOffset((float) skip.TotalSeconds)
            : incomingSound.Params;
        _audio.PlayPvs(sound, coordinates, audioParams);
    }

    #endregion

    #region Minefield

    [SubscribeLocalEvent]
    private void OnMinefieldStartup(Entity<KsModifierMinefieldComponent> ent, ref ComponentStartup args)
    {
        var arena = ent.Owner;
        var spawnTiles = _arenaTiles.GetSpawnTiles(arena);
        var candidates = _arenaTiles.GetFreeTiles(arena);
        candidates.RemoveAll(tile => IsNearSpawn(tile, spawnTiles));

        // The slider is the share of the tiles a mine may go on, so the ones next to a spawn are not counted.
        var count = (int) MathF.Round(candidates.Count * ent.Comp.Value / 100f);
        _random.Shuffle(candidates);
        for (var i = 0; i < count && i < candidates.Count; i++)
        {
            Spawn(ent.Comp.Mine, _arenaTiles.CenterOf(candidates[i]));
        }
    }

    /// <summary>Whether the tile is within one tile (Chebyshev) of a spawn point on the same grid.</summary>
    private static bool IsNearSpawn(KsArenaTile tile, HashSet<KsArenaTile> spawnTiles)
    {
        foreach (var spawn in spawnTiles)
        {
            if (spawn.Grid == tile.Grid
                && Math.Abs(tile.Indices.X - spawn.Indices.X) <= 1
                && Math.Abs(tile.Indices.Y - spawn.Indices.Y) <= 1)
                return true;
        }

        return false;
    }

    #endregion
}

/// <summary>
///     The shared shape of a modifier that drops pods on the arena on a timer. Component events are raised by the concrete
///         type, so each subclass is subscribed to on its own, and its pause shift is handled by hand
///         (an <c>AutoGenerateComponentPause</c> here would subscribe the abstract base and never run).
/// </summary>
[Access(typeof(KsModifierArenaHazardsSystem))]
public abstract partial class KsModifierVolleyComponent : Component, IKsMinigameModifierScaled, IKsMinigameModifierHazard
{
    [DataField]
    public float Value = 10f;

    [DataField]
    public int MinPerVolley = 1;

    [DataField]
    public int MaxPerVolley = 1;

    [DataField]
    public EntProtoId Pod = "SupplyPodCargoBase";

    [DataField]
    public TimeSpan NextVolley;

    float IKsMinigameModifierScaled.ModifierValue { get => Value; set => Value = value; }
}

[RegisterComponent, Access(typeof(KsModifierArenaHazardsSystem))]
public sealed partial class KsModifierMonsterPodsComponent : KsModifierVolleyComponent
{
    [DataField]
    public ProtoId<WeightedRandomEntityPrototype> Mobs = "KsModifierMonsterPodMobs";
}

[RegisterComponent, Access(typeof(KsModifierArenaHazardsSystem))]
public sealed partial class KsModifierShellingComponent : KsModifierVolleyComponent
{
    /// <summary>Played where each shell will land, ending as it lands.</summary>
    [DataField]
    public SoundSpecifier? IncomingSound;
}

[RegisterComponent, Access(typeof(KsModifierArenaHazardsSystem))]
public sealed partial class KsModifierMinefieldComponent : Component, IKsMinigameModifierScaled
{
    [DataField]
    public float Value = 9f;

    [DataField]
    public EntProtoId Mine = "KsMinigameLandMine";

    float IKsMinigameModifierScaled.ModifierValue { get => Value; set => Value = value; }
}
