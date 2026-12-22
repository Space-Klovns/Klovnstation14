using Content.Server._KS14.Flood.Hive;
using Content.Server.Fluids.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Maps;
using Content.Shared.Physics;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._KS14.Flood.Infection;

/// <summary>
/// Releases infectors and spores from whatever bursts.
/// </summary>
public sealed partial class KsFloodReleaseSystem : EntitySystem
{
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private KsFloodHiveSystem _hiveSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedInteractionSystem _interactionSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SmokeSystem _smokeSystem = default!;
    [Dependency] private TurfSystem _turfSystem = default!;
    [Dependency] private EntityQuery<KsFloodSporeReleaseComponent> _sporeReleaseQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;

    /// <summary>
    /// What <see cref="ReleaseInfectors"/> releases.
    /// </summary>
    public static readonly EntProtoId InfectorPrototype = "KsFloodInfector";

    /// <summary>
    /// Spawns infectors, as many as the hive's population cap still allows.
    /// </summary>
    /// <param name="sourceUid">The entity they come out of.</param>
    /// <param name="count">How many to release at most.</param>
    /// <param name="scatterRadius">How many tiles they scatter over, along each axis. 0 keeps them together.</param>
    /// <returns>How many were released.</returns>
    public int ReleaseInfectors(EntityUid sourceUid, int count, int scatterRadius = 0)
    {
        var total = Math.Min(count, _hiveSystem.GetRemainingCapacity(infectors: true));
        if (total <= 0)
            return 0;

        var positions = GetScatterPositions(sourceUid, scatterRadius);
        for (var i = 0; i < total; i++)
            SpawnAtPosition(InfectorPrototype, positions[i % positions.Count]);

        return total;
    }

    /// <summary>
    /// Lets out an entity's cloud of spores. Does nothing if it has none.
    /// </summary>
    public void ReleaseSpores(Entity<KsFloodSporeReleaseComponent?> entity)
    {
        if (!_sporeReleaseQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false))
            return;

        var coordinates = Transform(entity).Coordinates;
        _audioSystem.PlayPvs(entity.Comp.Sound, coordinates);
        _smokeSystem.StartSmoke(
            SpawnAtPosition(entity.Comp.CloudPrototype, coordinates),
            entity.Comp.Solution.Clone(),
            (float)entity.Comp.Duration.TotalSeconds,
            entity.Comp.SpreadAmount);
    }

    /// <summary>
    /// The entity's own position and every free tile around it that it can reach, in random order.
    /// </summary>
    private List<EntityCoordinates> GetScatterPositions(EntityUid sourceUid, int radius)
    {
        var transformComponent = Transform(sourceUid);
        var positions = new List<EntityCoordinates> { transformComponent.Coordinates };
        if (radius <= 0 || transformComponent.GridUid is not { } gridUid ||
            !_gridQuery.TryComp(gridUid, out var gridComponent))
            return positions;

        var origin = _mapSystem.TileIndicesFor(gridUid, gridComponent, transformComponent.Coordinates);
        for (var x = -radius; x <= radius; x++)
        for (var y = -radius; y <= radius; y++)
        {
            var tile = origin + new Vector2i(x, y);
            if (tile == origin || !_mapSystem.TryGetTileRef(gridUid, gridComponent, tile, out var tileRef) ||
                tileRef.Tile.IsEmpty || _turfSystem.IsSpace(tileRef) ||
                _turfSystem.IsTileBlocked(tileRef, CollisionGroup.SmallMobMask))
                continue;

            var center = _mapSystem.GridTileToLocal(gridUid, gridComponent, tile);
            if (_interactionSystem.InRangeUnobstructed(sourceUid, center, radius + 1f, CollisionGroup.SmallMobMask))
                positions.Add(center);
        }

        _random.Shuffle(positions);
        return positions;
    }
}
