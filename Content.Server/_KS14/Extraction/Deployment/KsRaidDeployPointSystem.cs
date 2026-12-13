using System.Numerics;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Population;
using Content.Shared.Maps;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Physics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Random;

namespace Content.Server._KS14.Extraction.Deployment;

/// <summary>
///     Where someone sent into a raid lands: one of its insertions or extra deploy points, at random among those no
///         living mob on the raid map (player or NPC) has a clear line to within the theme's
///         <see cref="Content.Shared._KS14.Extraction.Themes.KsRaidThemePrototype.DeploySightRange"/>; at random among
///         all of them when every one is seen.
/// </summary>
/// <remarks>
///     The insertions were kept clear of every hazard and placement by the generation; the extra points were not, so
///         one is skipped once it is cut off, in a hot or breached room, or has something standing on it.
/// </remarks>
public sealed partial class KsRaidDeployPointSystem : EntitySystem
{
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private TurfSystem _turfSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private KsRaidSightSystem _raidSightSystem = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;

    private const KsRaidRoomHazard UnsafeHazards = KsRaidRoomHazard.Hot | KsRaidRoomHazard.Breached;

    private readonly List<(EntityUid Uid, Vector2 Position)> _watchers = new();
    private readonly List<Vector2i> _points = new();
    private readonly List<Vector2i> _unseen = new();

    /// <summary>
    ///     The middle of the deploy point picked for someone sent into the raid now. False if the raid has none.
    /// </summary>
    public bool TryPickDeployTile(Entity<KsRaidMapComponent?> raidMap, out EntityCoordinates coordinates)
    {
        coordinates = default;
        if (!Resolve(raidMap.Owner, ref raidMap.Comp, logMissing: false)
            || !_gridQuery.TryComp(raidMap.Comp.GridUid, out var gridComponent))
            return false;

        var grid = new Entity<MapGridComponent>(raidMap.Comp.GridUid, gridComponent);
        GatherPoints(raidMap.Comp, grid);
        if (_points.Count == 0)
            return false;

        var sightRange = ProtoMan.Index(raidMap.Comp.Theme).DeploySightRange;
        GatherWatchers(raidMap.Owner, grid);

        _unseen.Clear();
        foreach (var point in _points)
        {
            if (!_raidSightSystem.IsSeen(grid, point, _watchers, sightRange))
                _unseen.Add(point);
        }

        var tile = _random.Pick(_unseen.Count > 0 ? _unseen : _points);
        coordinates = _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, tile);
        return true;
    }

    /// <summary>
    ///     Every insertion, and every extra point that is still fit to land on.
    /// </summary>
    private void GatherPoints(KsRaidMapComponent raidMapComponent, Entity<MapGridComponent> grid)
    {
        _points.Clear();
        _points.AddRange(raidMapComponent.InsertionTiles);
        foreach (var tile in raidMapComponent.ExtraInsertionTiles)
        {
            if (IsFitExtraPoint(raidMapComponent, grid, tile))
                _points.Add(tile);
        }
    }

    /// <summary>
    ///     Still walked to from the insertions (a breach cut nothing off), in no hot or breached room, and nothing
    ///         anchored on it that stops a mob.
    /// </summary>
    private bool IsFitExtraPoint(KsRaidMapComponent raidMapComponent, Entity<MapGridComponent> grid, Vector2i tile)
    {
        if (!raidMapComponent.Distance.ContainsKey(tile))
            return false;

        foreach (var room in raidMapComponent.Rooms)
        {
            if ((room.Hazard & UnsafeHazards) != 0 && room.Bounds.Contains(tile) && room.Tiles.Contains(tile))
                return false;
        }

        return !_turfSystem.IsTileBlocked(grid.Owner, tile, CollisionGroup.MobMask, grid: grid.Comp);
    }

    /// <summary>
    ///     Every living mob on the raid map, with its position in the grid's frame.
    /// </summary>
    private void GatherWatchers(EntityUid raidMapUid, Entity<MapGridComponent> grid)
    {
        _watchers.Clear();
        var invGridMatrix = _transformSystem.GetInvWorldMatrix(grid.Owner);
        var query = EntityQueryEnumerator<MobStateComponent, TransformComponent>();
        while (query.MoveNext(out var mobUid, out var mobStateComponent, out var transformComponent))
        {
            if (transformComponent.MapUid != raidMapUid || !_mobStateSystem.IsAlive(mobUid, mobStateComponent))
                continue;

            _watchers.Add((mobUid, Vector2.Transform(_transformSystem.GetWorldPosition(transformComponent), invGridMatrix)));
        }
    }
}
