using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Numerics;
using Content.Server._KS14.NPC.Perception;
using Content.Server.Atmos.EntitySystems;
using Content.Server.StationEvents.Components;
using Content.Shared.Maps;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Physics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Random;

namespace Content.Server._KS14.SpawnPicker;

/// <summary>
/// Chooses a fair place on a grid for something hostile to start: away from crew and out of their sight, somewhere
/// they can reach, with air. What is asked is relaxed step by step (<see cref="KsSpawnTier"/>) if nothing passes;
/// solid floor is never given up, and being unseen only for a caller that asks for a last resort.
/// </summary>
public sealed partial class KsSpawnPickerSystem : EntitySystem
{
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private AtmosphereSystem _atmosphereSystem = default!;
    [Dependency] private KsSpawnReachableSystem _reachableSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private NpcLineOfSightSystem _lineOfSightSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private TurfSystem _turfSystem = default!;

    // Half the width of the square whose open tiles count as room to grow.
    private const int RoomRadius = 2;

    /// <summary>
    /// The best of the places that pass the strictest rules anything passes.
    /// </summary>
    /// <param name="lastResort">Whether any open floor will do if nothing better passes.</param>
    public bool TryPick(
        Entity<MapGridComponent> grid,
        KsSpawnRequest request,
        out KsSpawnPick pick,
        bool lastResort = false)
    {
        var survey = Survey(grid, request);
        var candidates = GetCandidates(survey);
        foreach (var tier in Enum.GetValues<KsSpawnTier>())
        {
            if (tier == KsSpawnTier.Anywhere)
            {
                if (!lastResort)
                    break;

                // The sample may have missed the only open tiles.
                candidates.UnionWith(survey.Floor);
            }

            var rules = GetRules(request.Settings, tier);
            var passing = new List<(Vector2i Tile, float Score)>();
            foreach (var tile in candidates)
            {
                if (GetRefusal(survey, tile, rules) == null)
                    passing.Add((tile, GetScore(survey, tile, rules)));
            }

            if (!TryChoose(request.Settings, passing, out var chosen))
                continue;

            pick = new KsSpawnPick(_mapSystem.GridTileToLocal(grid.Owner, grid.Comp, chosen.Value), tier);
            return true;
        }

        pick = default;
        return false;
    }

    /// <summary>
    /// Why a tile breaks the given rules, or null if it does not. A tile that is not open floor is reported before
    /// anything else.
    /// </summary>
    public KsSpawnRefusal? Check(Entity<MapGridComponent> grid, Vector2i tile, KsSpawnRequest request, KsSpawnRules rules)
    {
        return IsOpen(grid, tile) ? GetRefusal(Survey(grid, request), tile, rules) : KsSpawnRefusal.Blocked;
    }

    public static KsSpawnRules GetRules(KsSpawnPickerSettings settings, KsSpawnTier tier)
    {
        var anywhere = tier == KsSpawnTier.Anywhere;
        return new KsSpawnRules(
            anywhere ? 0f : tier == KsSpawnTier.Full ? settings.MinCrewDistance : settings.FallbackCrewDistance,
            anywhere ? 0f : settings.SightRange,
            AllowSecure: tier >= KsSpawnTier.Secure,
            AllowBadAir: tier >= KsSpawnTier.AnyAir);
    }

    private KsSpawnSurvey Survey(Entity<MapGridComponent> grid, KsSpawnRequest request)
    {
        var mapUid = Transform(grid).MapUid!.Value;

        // Walks the whole grid, so only once something asks.
        var tiles = new Lazy<KsSpawnTiles>(() =>
        {
            var reachable = _reachableSystem.GetReachable(grid, request.Settings.SecureAccess, out var floor);
            return new KsSpawnTiles(floor, reachable);
        });

        var crew = new List<Vector2>();
        var crewQuery = EntityQueryEnumerator<ActorComponent, MobStateComponent, TransformComponent>();
        while (crewQuery.MoveNext(out var uid, out _, out var mobStateComponent, out var transformComponent))
        {
            if (transformComponent.MapUid == mapUid && !_mobStateSystem.IsDead(uid, mobStateComponent) &&
                request.IsCrew(uid))
                crew.Add(_transformSystem.GetWorldPosition(transformComponent));
        }

        var vents = new List<Vector2i>();
        var ventQuery = EntityQueryEnumerator<VentCritterSpawnLocationComponent, TransformComponent>();
        while (ventQuery.MoveNext(out _, out _, out var transformComponent))
        {
            if (transformComponent.GridUid == grid.Owner && transformComponent.Anchored)
                vents.Add(_mapSystem.TileIndicesFor(grid.Owner, grid.Comp, transformComponent.Coordinates));
        }

        return new KsSpawnSurvey(grid, mapUid, request, tiles, crew, vents);
    }

    private HashSet<Vector2i> GetCandidates(KsSpawnSurvey survey)
    {
        var candidates = new HashSet<Vector2i>(survey.Request.Suggestions);
        candidates.UnionWith(survey.Vents);

        // Sampled apart, so that the few secure tiles of a station still have some to fall back on.
        AddSample(candidates, survey.Reachable.ToList(), survey.Request.Settings.RandomCandidates);
        AddSample(candidates, survey.Floor.Except(survey.Reachable).ToList(), survey.Request.Settings.RandomCandidates);
        return candidates;
    }

    private void AddSample(HashSet<Vector2i> candidates, List<Vector2i> tiles, int count)
    {
        _random.Shuffle(tiles);
        candidates.UnionWith(tiles.Take(count));
    }

    // Cheapest first: looking up what blocks a tile and casting sight rays cost the most.
    private KsSpawnRefusal? GetRefusal(KsSpawnSurvey survey, Vector2i tile, KsSpawnRules rules)
    {
        var position = GetWorldPosition(survey.Grid, tile);
        foreach (var crewPosition in survey.Crew)
        {
            if (Vector2.DistanceSquared(position, crewPosition) < rules.MinCrewDistance * rules.MinCrewDistance)
                return KsSpawnRefusal.Crew;
        }

        if (!rules.AllowSecure && !survey.Reachable.Contains(tile))
            return KsSpawnRefusal.Secure;

        if (!rules.AllowBadAir &&
            !_atmosphereSystem.IsTileMixtureProbablySafe((survey.Grid.Owner, null), (survey.MapUid, null), tile))
            return KsSpawnRefusal.BadAir;

        if (!IsOpen(survey.Grid, tile))
            return KsSpawnRefusal.Blocked;

        return IsSeen(survey, position, rules.SightRange) ? KsSpawnRefusal.Crew : null;
    }

    private bool IsOpen(Entity<MapGridComponent> grid, Vector2i tile)
    {
        return _mapSystem.TryGetTileRef(grid.Owner, grid.Comp, tile, out var tileRef) &&
               !tileRef.Tile.IsEmpty && !_turfSystem.IsSpace(tileRef) &&
               !_turfSystem.IsTileBlocked(tileRef, CollisionGroup.MobMask);
    }

    private bool IsSeen(KsSpawnSurvey survey, Vector2 position, float sightRange)
    {
        var mapId = Transform(survey.Grid).MapID;
        var origin = new MapCoordinates(position, mapId);
        foreach (var crewPosition in survey.Crew)
        {
            if (Vector2.DistanceSquared(position, crewPosition) <= sightRange * sightRange &&
                _lineOfSightSystem.InLineOfSight(origin, new MapCoordinates(crewPosition, mapId), sightRange))
                return true;
        }

        return false;
    }

    private Vector2 GetWorldPosition(Entity<MapGridComponent> grid, Vector2i tile)
    {
        return _transformSystem.ToMapCoordinates(_mapSystem.GridTileToLocal(grid.Owner, grid.Comp, tile)).Position;
    }

    private float GetScore(KsSpawnSurvey survey, Vector2i tile, KsSpawnRules rules)
    {
        var settings = survey.Request.Settings;
        var position = GetWorldPosition(survey.Grid, tile);
        var nearest = float.MaxValue;
        var nearby = 0;
        foreach (var crewPosition in survey.Crew)
        {
            var distance = Vector2.Distance(position, crewPosition);
            nearest = Math.Min(nearest, distance);
            if (distance <= settings.QuietRange)
                nearby++;
        }

        var span = Math.Max(settings.IdealCrewDistance - rules.MinCrewDistance, 1f);
        var score = settings.DistanceWeight * Math.Clamp((nearest - rules.MinCrewDistance) / span, 0f, 1f);
        score += settings.QuietWeight / (1 + nearby);
        score += settings.RoomWeight * GetRoom(survey, tile);
        if (IsNear(survey.Vents, tile, settings.VentRange))
            score += settings.VentWeight;

        if (IsNear(survey.Request.Suggestions, tile, settings.SuggestionRange))
            score += settings.SuggestionWeight;

        return score;
    }

    private static float GetRoom(KsSpawnSurvey survey, Vector2i tile)
    {
        var open = 0;
        for (var x = -RoomRadius; x <= RoomRadius; x++)
        {
            for (var y = -RoomRadius; y <= RoomRadius; y++)
            {
                if (survey.Reachable.Contains(tile + new Vector2i(x, y)))
                    open++;
            }
        }

        const int width = RoomRadius * 2 + 1;
        return open / (float)(width * width);
    }

    private static bool IsNear(IEnumerable<Vector2i> places, Vector2i tile, float range)
    {
        return places.Any(place => (place - tile).LengthSquared <= range * range);
    }

    // A weighted pick among the best few, spread out, so that crew cannot learn the spot on each map.
    private bool TryChoose(
        KsSpawnPickerSettings settings,
        List<(Vector2i Tile, float Score)> passing,
        [NotNullWhen(true)] out Vector2i? chosen)
    {
        var best = new List<(Vector2i Tile, float Score)>();
        foreach (var option in passing.OrderByDescending(option => option.Score))
        {
            if (best.Count >= settings.TopChoices)
                break;

            if (!IsNear(best.Select(other => other.Tile), option.Tile, settings.ChoiceSpacing))
                best.Add(option);
        }

        chosen = null;
        var roll = _random.NextFloat() * best.Sum(option => option.Score);
        foreach (var (tile, score) in best)
        {
            chosen = tile;
            roll -= score;
            if (roll <= 0f)
                break;
        }

        return chosen != null;
    }
}
