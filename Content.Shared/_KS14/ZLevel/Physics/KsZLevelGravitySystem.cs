using System.Numerics;
using Content.Shared.Gravity;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Shared._KS14.ZLevel.Physics;

/// <summary>
///     Whether anything pulls at a spot on a z-level, a hole in its floor included.
/// </summary>
public sealed partial class KsZLevelGravitySystem : EntitySystem
{
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private EntityQuery<GravityComponent> _gravityQuery = default!;

    /// <summary>
    ///     How wide a box <see cref="HasGravityAt"/> looks in when nothing is directly underfoot.
    /// </summary>
    /// <remarks>
    ///     A shaft is a hole, so what is wanted is the station the hole is cut through rather than anything at
    ///         the position itself. One tile is enough to find it and small enough that a station's gravity
    ///         does not reach a shaft floating well clear of it.
    /// </remarks>
    private const float GravitySearchSize = 1f;

    // Not readonly: FindGridsIntersecting takes it by ref so that it can grow or replace the list itself.
    private List<Entity<MapGridComponent>> _gravityGrids = [];

    /// <summary>
    ///     Whether gravity applies where the entity actually is, rather than merely on the z-level it is on:
    ///         the grid under this world position if it has gravity, otherwise the z-level's own map.
    /// </summary>
    /// <remarks>
    ///     Deliberately spatial, and deliberately not
    ///         <see cref="SharedGravitySystem.EntityGridOrMapHaveGravity"/>, which reads the grid the entity is
    ///         parented to. A falling entity is by definition over a hole, so it is usually parented to the map
    ///         rather than to the grid it is falling through - and a shaft inside a station with gravity should
    ///         still pull it down.
    /// </remarks>
    public bool HasGravityAt(Entity<KsZLevelComponent> zLevelEntity, MapId mapId, Vector2 worldPosition)
    {
        if (_mapSystem.TryFindGridAt(mapId, worldPosition, out var gridUid, out _) &&
            _gravityQuery.TryGetComponent(gridUid, out var gridGravityComponent) &&
            gridGravityComponent.Enabled)
            return true;

        if (_gravityQuery.TryGetComponent(zLevelEntity.Owner, out var mapGravityComponent) &&
            mapGravityComponent.Enabled)
            return true;

        // TryFindGridAt wants a tile, and a shaft is a hole - so the station the shaft is cut through is
        //      never the grid "at" a falling entity, and neither is anything else. Without this, a station
        //      whose gravity comes from a generator on its grid rather than from its map has no gravity
        //      anywhere in any of its shafts, and everything dropped down one drifts at whatever speed it
        //      happened to set off with instead of falling.
        // Checked by bounds rather than by tile for exactly that reason, and only once the two cheap
        //      answers above have failed.
        _gravityGrids.Clear();
        _mapSystem.FindGridsIntersecting(
            mapId,
            Box2.CenteredAround(worldPosition, new Vector2(GravitySearchSize, GravitySearchSize)),
            ref _gravityGrids,
            approx: true,
            includeMap: false
        );

        foreach (var gridEntity in _gravityGrids)
        {
            if (_gravityQuery.TryGetComponent(gridEntity.Owner, out var nearbyGravityComponent) &&
                nearbyGravityComponent.Enabled)
                return true;
        }

        return false;
    }
}
