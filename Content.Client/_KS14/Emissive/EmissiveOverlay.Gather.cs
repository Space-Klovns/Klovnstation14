using System.Numerics;
using Content.Shared._KS14.Emissive;
using Robust.Client.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;

namespace Content.Client._KS14.Emissive;

/// <summary>
///     Works out what glows in a view, once per pass, into the lists the drawing half replays.
/// </summary>
public sealed partial class EmissiveOverlay
{
    private readonly record struct EmissiveDraw(
        Matrix3x2 LightToWorldMatrix,
        Matrix3x2 LayerToWorldMatrix,
        Texture Texture,
        Box2 LightBox,
        Box2 BloomBox,
        Color Color,
        ShaderInstance Shader,
        bool InView);

    /// <summary>
    ///     What is being gathered for.
    /// </summary>
    /// <param name="CullBloom">Bloom only what the eye can see.</param>
    /// <param name="OccludeBloom">Gather what is drawn over the emitters too.</param>
    private readonly record struct GatherView(
        MapId MapId,
        Box2Rotated Bounds,
        Angle EyeRotation,
        MapCoordinates EyeCoordinates,
        bool CullBloom,
        bool OccludeBloom);

    /// <param name="EyeRotation">The eye's rotation in the tree's frame.</param>
    /// <param name="SightVersion">What <see cref="KsEmissiveSightSystem.Begin"/> returned, or 0 with no bloom to cull.</param>
    private readonly record struct TreeFrame(Matrix3x2 WorldMatrix, Angle EyeRotation, uint SightVersion, TimeSpan Now);

    /// <summary>
    ///     Finds the entities whose trees hold the emissives in view: the grids, and the map itself for what is off any
    ///         grid. On a planet the map is one of the grids already.
    /// </summary>
    /// <returns>A list reused by the next call.</returns>
    public IReadOnlyList<EntityUid> GatherTreeUids(MapId mapId, Box2Rotated bounds)
    {
        _treeUids.Clear();
        _grids.Clear();
        _mapSystem.FindGridsIntersecting(mapId, bounds, ref _grids, approx: true);
        foreach (var grid in _grids)
            _treeUids.Add(grid.Owner);

        if (_mapSystem.TryGetMap(mapId, out var mapUid) && !_gridQuery.HasComp(mapUid))
            _treeUids.Add(mapUid.Value);

        return _treeUids;
    }

    /// <summary>
    ///     The query and every layer's maths run once, into a list of draws, which is then replayed: into the light
    ///         target enlarged by the glow radius, which lights the floor around it, and, for KsEmissiveBloomOverlay,
    ///         into the bloom target at the sprite's own size. The enlarged quads can't be the bloom: added over the
    ///         lit world, they'd wash it out.
    /// </summary>
    private void GatherDraws(in GatherView view)
    {
        _draws.Clear();
        _inViewEmitterUids.Clear();
        _emissionSprites.Clear();
        _maskBloom = false;

        GatherTreeUids(view.MapId, view.Bounds);
        var now = _timing.RealTime;
        var sightVersion = view.CullBloom ? BeginSight(view, now) : 0u;

        foreach (var treeUid in _treeUids)
        {
            // The tree of emissives, rather than every entity in view filtered for the component.
            if (!_emissiveTreeQuery.TryComp(treeUid, out var treeComponent))
                continue;

            var inverseMatrix = _transformSystem.GetInvWorldMatrix(treeUid);

            _entities.Clear();
            treeComponent.Tree.QueryAabb(ref _entities,
                static (ref List<ComponentTreeEntry<EmissiveLayersComponent>> entities, in ComponentTreeEntry<EmissiveLayersComponent> entry) =>
                {
                    entities.Add(entry);
                    return true;
                },
                inverseMatrix.TransformBox(view.Bounds),
                approx: true);

            if (_entities.Count == 0)
                continue;

            var tree = new TreeFrame(_transformSystem.GetWorldMatrix(treeUid),
                view.EyeRotation - inverseMatrix.Rotation(),
                sightVersion,
                now);
            _inViewEmitters.Clear();

            foreach (var entry in _entities)
            {
                if (GatherEmitter(entry, in tree, in view, out var glowBounds) && view.OccludeBloom)
                {
                    _inViewEmitters.Add(new KsInViewEmitter(entry, glowBounds));
                    _inViewEmitterUids.Add(entry.Uid);
                }
            }

            if (_inViewEmitters.Count > 0)
            {
                using var _ = _prof.Group("Emissive occluders");
                _occlusionSystem.GatherEmissionSprites(_emissionSprites, treeUid, _inViewEmitters, view.EyeRotation);
            }
        }
    }

    private uint BeginSight(in GatherView view, TimeSpan now)
    {
        EntityUid? offGridUid = _mapSystem.TryGetMap(view.MapId, out var mapUid) && !_gridQuery.HasComp(mapUid)
            ? mapUid
            : null;

        return _sightSystem.Begin(view.EyeCoordinates, view.Bounds.CalcBoundingBox(), GetOccluderStamp(_grids, offGridUid), now);
    }

    /// <summary>
    ///     Adds the draws of one emitter's glowing layers.
    /// </summary>
    /// <param name="glowBounds">What those layers cover, in the tree's frame.</param>
    /// <returns>Whether it has any, and its bloom is in view.</returns>
    private bool GatherEmitter(
        in ComponentTreeEntry<EmissiveLayersComponent> entry,
        in TreeFrame tree,
        in GatherView view,
        out Box2 glowBounds)
    {
        glowBounds = default;
        var spriteComponent = _spriteQuery.GetComponent(entry.Uid);
        if (!spriteComponent.Visible || !_cacheQuery.TryComp(entry.Uid, out var cacheComponent))
            return false;

        UpdateLayers(entry, spriteComponent, cacheComponent, tree.EyeRotation, tree.Now);
        if (cacheComponent.Layers.Count == 0) // nothing lit up: no ray either
            return false;

        glowBounds = cacheComponent.GlowBounds;

        // A halo is blurred in screen space, so it would spread past a wall onto its near side. Bloom only what the eye
        //      can see: an emitter that is wholly hidden is left out here, and the hidden part of one that isn't is
        //      masked before the blur.
        var inView = true;
        if (view.CullBloom)
        {
            var visibility = UpdateSight(cacheComponent, tree.WorldMatrix, tree.SightVersion);
            inView = visibility != KsEmissiveVisibility.Hidden;
            _maskBloom |= visibility == KsEmissiveVisibility.Partial;
        }

        foreach (var layer in cacheComponent.Layers)
        {
            _draws.Add(new EmissiveDraw(layer.LightToGridMatrix * tree.WorldMatrix,
                view.OccludeBloom ? default : layer.LayerToGridMatrix * tree.WorldMatrix, // the emission map has its own
                layer.Texture,
                layer.LightBox,
                layer.BloomBox,
                layer.Color,
                layer.Shader,
                inView));
        }

        return inView;
    }
}
