using System.Numerics;
using Content.Shared.Light.Components;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Content.Client._KS14.OverlayZIndex; // KS14
using Content.Shared._KS14.Planet; // KS14

namespace Content.Client.Light;

public sealed partial class TileEmissionOverlay : Overlay
{
    public override OverlaySpace Space => OverlaySpace.BeforeLighting;

    [Dependency] private IOverlayManager _overlay = default!;

    private SharedMapSystem _mapSystem;
    private readonly IEntityManager _ksEntityManager; // KS14
    private SharedTransformSystem _xformSystem;
    private KsPlanetWrapSystem _ksPlanetWrap; // KS14

    private readonly EntityLookupSystem _lookup;

    private readonly EntityQuery<TransformComponent> _xformQuery;
    private readonly HashSet<Entity<TileEmissionComponent>> _entities = new();

    private List<Entity<MapGridComponent>> _grids = new();

    // KS14 Start
    private readonly List<(Vector2 Shift, Box2 Region)> _ksViews = new();
    private readonly List<(Entity<TileEmissionComponent> Emitter, Entity<MapGridComponent> Grid, Vector2 Shift)> _ksEmitters = new();
    // KS14 End

    public static readonly int ContentZIndex = BeforeLightingZIndex.TileEmission.ToZIndex(); // KS14: RoofOverlay.ContentZIndex + 1 -> BeforeLightingZIndex.TileEmission

    public TileEmissionOverlay(IEntityManager entManager)
    {
        IoCManager.InjectDependencies(this);
        _ksEntityManager = entManager; // KS14

        _lookup = entManager.System<EntityLookupSystem>();
        _mapSystem = entManager.System<SharedMapSystem>();
        _xformSystem = entManager.System<SharedTransformSystem>();
        _ksPlanetWrap = entManager.System<KsPlanetWrapSystem>(); // KS14

        _xformQuery = entManager.GetEntityQuery<TransformComponent>();
        ZIndex = ContentZIndex;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (args.Viewport.Eye == null)
            return;

        // KS14: most maps have no tile emitter at all, so don't look for grids then
        if (_ksEntityManager.Count<TileEmissionComponent>() == 0)
            return;

        var mapId = args.MapId;
        var worldHandle = args.WorldHandle;
        var lightoverlay = _overlay.GetOverlay<BeforeLightTargetOverlay>();
        var bounds = lightoverlay.EnlargedBounds;
        var target = lightoverlay.GetCachedForViewport(args.Viewport).EnlargedLightTarget;
        var viewport = args.Viewport;
        // KS14 Start: gathered by KsGatherEmitters, which also finds those across the edges of a wrapping planet
        // _grids.Clear();
        // _mapSystem.FindGridsIntersecting(mapId, bounds, ref _grids, approx: true);
        //
        // if (_grids.Count == 0)
        //     return;
        KsGatherEmitters(mapId, bounds, _ksEmitters);

        if (_ksEmitters.Count == 0)
            return;
        // KS14 End

        var lightScale = viewport.LightRenderTarget.Size / (Vector2)viewport.Size;
        var scale = viewport.RenderScale / (Vector2.One / lightScale);

        args.WorldHandle.RenderInRenderTarget(target,
        () =>
        {
            var invMatrix = target.GetWorldToLocalMatrix(viewport.Eye, scale);

            // KS14 Start: one list of emitters, each drawn at its shift, in place of a lookup per grid
            // foreach (var grid in _grids)
            // {
            //     var gridInvMatrix = _xformSystem.GetInvWorldMatrix(grid);
            //     var localBounds = gridInvMatrix.TransformBox(bounds);
            //     _entities.Clear();
            //     _lookup.GetLocalEntitiesIntersecting(grid.Owner, localBounds, _entities);
            //
            //     if (_entities.Count == 0)
            //         continue;
            //
            //     var gridMatrix = _xformSystem.GetWorldMatrix(grid.Owner);
            //
            //     foreach (var ent in _entities)
            //     {
            foreach (var (ent, grid, shift) in _ksEmitters)
            {
                var gridMatrix = _xformSystem.GetWorldMatrix(grid.Owner) * Matrix3x2.CreateTranslation(-shift);
                // KS14 End
                var xform = _xformQuery.Comp(ent);

                var tile = _mapSystem.LocalToTile(grid.Owner, grid, xform.Coordinates);
                var matty = Matrix3x2.Multiply(gridMatrix, invMatrix);

                worldHandle.SetTransform(matty);

                // Yes I am fully aware this leads to overlap. If you really want to have alpha then you'll need
                // to turn the squares into polys.
                // Additionally no shadows so if you make it too big it's going to go through a 1x wall.
                var local = _lookup.GetLocalBounds(tile, grid.Comp.TileSize).Enlarged(ent.Comp.Range);
                worldHandle.DrawRect(local, ent.Comp.Color);
            }
        }, null);
    }

    // KS14 Start
    /// <summary>
    ///     The tile emitters whose glow falls in <paramref name="bounds"/>, each with its grid and the shift it is drawn
    ///         at. On a wrapping planet a view reaching past an edge also gets those just across it, shifted to where
    ///         they show past it, so their glow runs on over the seam: in the viewer's pass and in the passes of the
    ///         views past the edges alike.
    /// </summary>
    public void KsGatherEmitters(MapId mapId,
        Box2Rotated bounds,
        List<(Entity<TileEmissionComponent> Emitter, Entity<MapGridComponent> Grid, Vector2 Shift)> emitters)
    {
        emitters.Clear();
        KsGatherIn(mapId, bounds, Vector2.Zero, emitters);

        if (!_ksPlanetWrap.TryGetWrapSize(mapId, out var size))
            return;

        KsPlanetWrap.ViewsAcross(size, bounds.CalcBoundingBox(), _ksViews);

        foreach (var (shift, region) in _ksViews)
        {
            // A tile just outside the region still spills its glow into it.
            KsGatherIn(mapId, new Box2Rotated(region.Translated(shift).Enlarged(1f)), shift, emitters);
        }
    }

    private void KsGatherIn(MapId mapId,
        Box2Rotated bounds,
        Vector2 shift,
        List<(Entity<TileEmissionComponent> Emitter, Entity<MapGridComponent> Grid, Vector2 Shift)> emitters)
    {
        _grids.Clear();
        _mapSystem.FindGridsIntersecting(mapId, bounds, ref _grids, approx: true);

        foreach (var grid in _grids)
        {
            var localBounds = _xformSystem.GetInvWorldMatrix(grid).TransformBox(bounds);
            _entities.Clear();
            _lookup.GetLocalEntitiesIntersecting(grid.Owner, localBounds, _entities);

            foreach (var ent in _entities)
            {
                emitters.Add((ent, grid, shift));
            }
        }
    }
    // KS14 End
}
