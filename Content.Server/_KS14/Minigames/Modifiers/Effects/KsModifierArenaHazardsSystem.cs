using Content.Server._KS14.SupplyPod;
using Content.Shared._KS14.Minigames.Deathmatch;
using Content.Shared._KS14.Minigames.Modifiers;
using Content.Shared.Random;
using Content.Shared.Random.Helpers;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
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
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SupplyPodSystem _supplyPod = default!;
    [Dependency] private KsModifierArenaTilesSystem _arenaTiles = default!;

    // The first volley is one interval after the match starts, not at once.
    [SubscribeLocalEvent]
    private void OnVolleyStartup(Entity<KsModifierVolleyComponent> ent, ref ComponentStartup args)
        => ent.Comp.NextVolley = _gameTiming.CurTime + TimeSpan.FromSeconds(ent.Comp.Value);

    public override void Update(float frameTime)
    {
        var now = _gameTiming.CurTime;
        TickVolleys<KsModifierMonsterPodsComponent>(now);
        TickVolleys<KsModifierShellingComponent>(now);
    }

    /// <summary>Drops the next volley of pods when it is due; the first is one interval after the match starts.</summary>
    private void TickVolleys<T>(TimeSpan now) where T : KsModifierVolleyComponent
    {
        var query = EntityQueryEnumerator<T, TransformComponent>();
        while (query.MoveNext(out var uid, out var volley, out var transform))
        {
            if (now < volley.NextVolley)
                continue;

            volley.NextVolley = now + TimeSpan.FromSeconds(volley.Value);
            var count = _random.Next(volley.MinPerVolley, volley.MaxPerVolley + 1);
            for (var i = 0; i < count; i++)
            {
                if (!_arenaTiles.TryPickFreeTile(transform.MapUid, out var coordinates))
                    break;

                _supplyPod.SpawnPodWithContents(volley.Pod, coordinates, ContentsFor(volley));
            }
        }
    }

    private IEnumerable<EntProtoId> ContentsFor(KsModifierVolleyComponent volley)
    {
        if (volley is KsModifierMonsterPodsComponent monsters)
            yield return new EntProtoId(ProtoMan.Index(monsters.Mobs).Pick(_random).Id);
    }

    #region Minefield

    [SubscribeLocalEvent]
    private void OnMinefieldStartup(Entity<KsModifierMinefieldComponent> ent, ref ComponentStartup args)
    {
        var arena = ent.Owner;
        var spawnTiles = GetSpawnTiles(arena);
        var freeTiles = _arenaTiles.GetFreeTiles(arena);
        var count = (int) MathF.Round(freeTiles.Count * ent.Comp.Value / 100f);

        for (var i = 0; i < count && freeTiles.Count > 0; i++)
        {
            var tile = _random.Pick(freeTiles);
            freeTiles.Remove(tile);

            if (IsNearSpawn(tile, spawnTiles))
                continue;

            Spawn(ent.Comp.Mine, _map.ToCoordinates(tile));
        }
    }

    private HashSet<Vector2i> GetSpawnTiles(EntityUid arena)
    {
        var tiles = new HashSet<Vector2i>();
        var query = EntityQueryEnumerator<KsDeathmatchSpawnPointComponent, TransformComponent>();
        while (query.MoveNext(out _, out var transform))
        {
            if (transform.MapUid == arena && transform.GridUid is { } grid && TryComp<MapGridComponent>(grid, out var gridComp))
                tiles.Add(_map.LocalToTile(grid, gridComp, transform.Coordinates));
        }

        return tiles;
    }

    /// <summary>Whether the tile is within one tile (Chebyshev) of a spawn point.</summary>
    private static bool IsNearSpawn(TileRef tile, HashSet<Vector2i> spawnTiles)
    {
        foreach (var spawn in spawnTiles)
        {
            if (Math.Abs(tile.GridIndices.X - spawn.X) <= 1 && Math.Abs(tile.GridIndices.Y - spawn.Y) <= 1)
                return true;
        }

        return false;
    }

    #endregion
}

/// <summary>The shared shape of a modifier that drops pods on the arena on a timer.</summary>
[RegisterComponent, AutoGenerateComponentPause]
public abstract partial class KsModifierVolleyComponent : Component, IKsMinigameModifierScaled
{
    [DataField]
    public float Value = 10f;

    [DataField]
    public int MinPerVolley = 1;

    [DataField]
    public int MaxPerVolley = 1;

    [DataField]
    public EntProtoId Pod = "SupplyPodCargoBase";

    [DataField, AutoPausedField]
    public TimeSpan NextVolley;

    float IKsMinigameModifierScaled.ModifierValue { get => Value; set => Value = value; }
}

[RegisterComponent]
public sealed partial class KsModifierMonsterPodsComponent : KsModifierVolleyComponent
{
    [DataField]
    public ProtoId<WeightedRandomEntityPrototype> Mobs = "KsModifierMonsterPodMobs";
}

[RegisterComponent]
public sealed partial class KsModifierShellingComponent : KsModifierVolleyComponent;

[RegisterComponent]
public sealed partial class KsModifierMinefieldComponent : Component, IKsMinigameModifierScaled
{
    [DataField]
    public float Value = 9f;

    [DataField]
    public EntProtoId Mine = "KsMinigameLandMine";

    float IKsMinigameModifierScaled.ModifierValue { get => Value; set => Value = value; }
}
