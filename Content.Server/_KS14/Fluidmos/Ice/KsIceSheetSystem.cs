using Content.Server._KS14.Atmos.FoamBlanket;
using Content.Server._KS14.TileEffects;
using Content.Server.Fluids.EntitySystems;
using Content.Shared._KS14.Fluidmos;
using Content.Shared._KS14.Fluidmos.Ice;
using Content.Shared._KS14.Temperature;
using Content.Shared._KS14.TileEffects;
using Content.Shared.Atmos;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;
using Content.Shared.Fluids.Components;
using Robust.Server.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Fluidmos.Ice;

/// <summary>
///     Ice sheets: what freezes out of a tile's puddle, one sheet per tile. They exchange heat with the air (and the
///         puddle under them) in the puddle heat pass (<see cref="KsIceSheetHeatSystem"/>), and melt, sublime, freeze
///         and waste away after it (<see cref="KsIceSheetPhaseSystem"/>). This system holds them: their cache, the ice
///         waiting to join them, and their looks.
/// </summary>
/// <remarks>
///     Sheets are cached per grid and tile, as puddles are, so nothing ever looks entities up per tick, and tiles without
///         ice cost nothing. Everything that spawns, spills or deletes is queued and done outside the walks.
/// </remarks>
public sealed partial class KsIceSheetSystem : EntitySystem
{
    [Dependency] private PuddleSystem _puddleSystem = default!;
    [Dependency] private SharedAppearanceSystem _appearanceSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedPhysicsSystem _physicsSystem = default!;
    [Dependency] private SharedSolutionContainerSystem _solutionContainerSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;

    private static readonly EntProtoId IceSheetPrototype = "KsIceSheet";

    /// <summary>
    ///     The puddle a sheet is drawn as, whose overflow volume sets how full a sheet looks.
    /// </summary>
    private static readonly EntProtoId PuddlePrototype = "Puddle";

    /// <summary>
    ///     Volume, in units, below which a sheet is only frost: nobody slips on it.
    /// </summary>
    public const float SlipThresholdUnits = 2f;

    /// <summary>
    ///     Volume, in units, at which a sheet reaches <see cref="MaximumAlpha"/>.
    /// </summary>
    private const float OpaqueUnits = 30f;

    // Ice is clear: even a thick sheet shows the floor through it, tinted by what froze.
    private const float MinimumAlpha = 0.15f;
    private const float MaximumAlpha = 0.55f;

    private readonly Dictionary<EntityUid, Dictionary<Vector2i, Entity<KsIceSheetComponent>>> _gridIceCache = new();

    /// <summary>
    ///     Ice waiting to be added to its tile's sheet, drained in <see cref="Update"/>.
    /// </summary>
    private readonly List<(EntityUid GridUid, Vector2i Tile, Solution Ice)> _pendingIce = new();

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_pendingIce.Count == 0)
            return;

        var count = _pendingIce.Count;
        for (var i = 0; i < count; i++)
        {
            var (gridUid, tile, ice) = _pendingIce[i];
            AddIceNow(gridUid, tile, ice);
        }

        _pendingIce.RemoveRange(0, count);
    }

    /// <summary>
    ///     Queues frozen reagents for the sheet on the tile at <paramref name="coordinates"/>, made if there is none.
    /// </summary>
    public void AddIce(EntityCoordinates coordinates, Solution ice)
    {
        if (ice.Volume <= FixedPoint2.Zero ||
            _transformSystem.GetGrid(coordinates) is not { } gridUid ||
            !_gridQuery.TryComp(gridUid, out var gridComponent))
            return;

        _pendingIce.Add((gridUid, _mapSystem.TileIndicesFor(gridUid, gridComponent, coordinates), ice));
    }

    /// <summary>
    ///     Every cached sheet, by grid and tile.
    /// </summary>
    public Dictionary<EntityUid, Dictionary<Vector2i, Entity<KsIceSheetComponent>>> Sheets => _gridIceCache;

    public bool TryGetIceSheet(EntityUid gridUid, Vector2i indices, out Entity<KsIceSheetComponent> sheet)
    {
        if (_gridIceCache.TryGetValue(gridUid, out var tiles) && tiles.TryGetValue(indices, out sheet))
            return true;

        sheet = default;
        return false;
    }

    /// <summary>
    ///     The sheet on a tile, spawned if it has none.
    /// </summary>
    public Entity<KsIceSheetComponent>? ResolveIceSheet(EntityUid gridUid, Vector2i indices)
    {
        if (TryGetIceSheet(gridUid, indices, out var sheet))
            return sheet;

        if (!_gridQuery.TryComp(gridUid, out var gridComponent))
            return null;

        var sheetUid = Spawn(IceSheetPrototype, _mapSystem.GridTileToLocal(gridUid, gridComponent, indices));
        return TryComp<KsIceSheetComponent>(sheetUid, out var sheetComponent) ? (sheetUid, sheetComponent) : null;
    }

    private void AddIceNow(EntityUid gridUid, Vector2i tile, Solution ice)
    {
        if (ResolveIceSheet(gridUid, tile) is not { } sheet ||
            !_solutionContainerSystem.TryGetSolution(sheet.Owner, KsIceSheetComponent.SolutionName, out var solutionEntity, out _))
            return;

        // Merges the temperature by heat capacity.
        _solutionContainerSystem.TryAddSolution(solutionEntity.Value, ice);
        UpdateSheet(sheet);
    }

    [SubscribeLocalEvent]
    private void OnFrozen(ref KsTileEffectFreezeEvent args)
    {
        if (args.Units <= 0f)
            return;

        var ice = new Solution();
        ice.AddReagent(args.Reagent, FixedPoint2.New(args.Units));
        ice.Temperature = args.Temperature;
        _pendingIce.Add((args.GridUid, args.Tile, ice));
        args.Handled = true;
    }

    [SubscribeLocalEvent]
    private void OnStartup(Entity<KsIceSheetComponent> entity, ref ComponentStartup args)
    {
        CacheSheet(entity);
        UpdateSheet(entity);
    }

    [SubscribeLocalEvent]
    private void OnShutdown(Entity<KsIceSheetComponent> entity, ref ComponentShutdown args)
    {
        UncacheSheet(entity);
    }

    [SubscribeLocalEvent]
    private void OnAnchorChanged(Entity<KsIceSheetComponent> entity, ref AnchorStateChangedEvent args)
    {
        if (args.Anchored)
            CacheSheet(entity);
        else
            UncacheSheet(entity);
    }

    private void CacheSheet(Entity<KsIceSheetComponent> entity)
    {
        var transformComponent = Transform(entity);
        if (!transformComponent.Anchored ||
            transformComponent.GridUid is not { } gridUid ||
            !_gridQuery.TryComp(gridUid, out var gridComponent))
            return;

        var indices = _mapSystem.TileIndicesFor(gridUid, gridComponent, transformComponent.Coordinates);
        // A sheet is only ever cached in one place. Before the grid's tiles are looked up, as this can drop them.
        if (entity.Comp.CachedAt is { } cachedAt && cachedAt != (gridUid, indices))
            UncacheSheet(entity);

        if (!_gridIceCache.TryGetValue(gridUid, out var tiles))
            _gridIceCache[gridUid] = tiles = new Dictionary<Vector2i, Entity<KsIceSheetComponent>>();

        tiles[indices] = entity;
        entity.Comp.CachedAt = (gridUid, indices);
    }

    /// <summary>
    ///     Takes a sheet out of the cache, so nothing else is added to it.
    /// </summary>
    public void UncacheSheet(Entity<KsIceSheetComponent> entity)
    {
        if (entity.Comp.CachedAt is not { } cachedAt)
            return;

        entity.Comp.CachedAt = null;

        // Another sheet may have taken its tile since.
        if (!_gridIceCache.TryGetValue(cachedAt.Grid, out var tiles) ||
            !tiles.TryGetValue(cachedAt.Tile, out var cached) ||
            cached.Owner != entity.Owner)
            return;

        tiles.Remove(cachedAt.Tile);
        if (tiles.Count == 0)
            _gridIceCache.Remove(cachedAt.Grid);
    }

    /// <summary>
    ///     How full a puddle of what the sheet holds would be, as <c>PuddleVisuals.CurrentVolume</c> measures it, so the
    ///         sheet looks like the puddle it froze out of.
    /// </summary>
    private float GetFill(Solution solution)
    {
        if (!ProtoMan.Index(PuddlePrototype).TryComp<PuddleComponent>(out var puddleComponent, Factory))
            return 1f;

        return (float)(solution.Volume / _puddleSystem.KsGetOverflowVolume(puddleComponent, solution));
    }

    /// <summary>
    ///     Tints the sheet by its solution, shapes it as a puddle of as much, and makes it slippery once it is more than
    ///         frost. Only touches physics when the slipperiness actually changes.
    /// </summary>
    public void UpdateSheet(Entity<KsIceSheetComponent> sheet)
    {
        if (!_solutionContainerSystem.TryGetSolution(sheet.Owner, KsIceSheetComponent.SolutionName, out _, out var solution))
            return;

        var volume = (float)solution.Volume;
        var color = solution.GetColor(ProtoMan);
        var alpha = MinimumAlpha + (MaximumAlpha - MinimumAlpha) * MathF.Min(1f, volume / OpaqueUnits);
        _appearanceSystem.SetData(sheet, KsIceSheetVisuals.Color, color.WithAlpha(alpha));
        _appearanceSystem.SetData(sheet, KsIceSheetVisuals.Fill, GetFill(solution));

        var slippery = volume >= SlipThresholdUnits;
        if (TryComp<Robust.Shared.Physics.Components.PhysicsComponent>(sheet, out var physicsComponent) &&
            physicsComponent.CanCollide != slippery)
            _physicsSystem.SetCanCollide(sheet, slippery, body: physicsComponent);
    }
}
