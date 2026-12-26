using System.Numerics;
using Content.Client._KS14.Graphics;
using Content.Shared._KS14.Emissive;
using Robust.Client.GameObjects;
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
    private readonly record struct TreeFrame(EntityUid Uid, Matrix3x2 WorldMatrix, Angle EyeRotation);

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

        GatherTreeUids(view.MapId, view.Bounds);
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

            var tree = new TreeFrame(treeUid, _transformSystem.GetWorldMatrix(treeUid), view.EyeRotation - inverseMatrix.Rotation());
            _inViewEmitters.Clear();

            foreach (var entry in _entities)
            {
                var spriteComponent = _spriteQuery.GetComponent(entry.Uid);
                if (!spriteComponent.Visible)
                    continue;

                if (GatherEmitter((entry.Uid, entry.Component, spriteComponent, entry.Transform), in tree, in view) && view.OccludeBloom)
                {
                    _inViewEmitters.Add(entry);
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

    /// <summary>
    ///     Adds the draws of one emitter's glowing layers.
    /// </summary>
    /// <returns>Whether it has any, and its bloom is in view.</returns>
    private bool GatherEmitter(
        Entity<EmissiveLayersComponent, SpriteComponent, TransformComponent> emitter,
        in TreeFrame tree,
        in GatherView view)
    {
        var (_, emissiveComponent, spriteComponent, _) = emitter;

        // The engine's own sprite and layer matrices, as SpriteSystem.RenderSprite builds them, so the glow sits
        //      exactly on the layer: noRot, cardinal snapping, and the sprite's and layer's offset, rotation and
        //      scale all included. In the tree's frame, so the eye's rotation is made relative to it; the
        //      emitter's own position and rotation too, as it may be parented to something standing on the grid.
        var (localPosition, localRotation) = _transformSystem.GetRelativePositionRotation(emitter.Comp3, tree.Uid);
        var spriteToTreeMatrix = KsSpriteLayerDraw.GetSpriteMatrix(spriteComponent,
            localPosition,
            localRotation,
            tree.EyeRotation,
            out var angle);
        var spriteToWorldMatrix = spriteToTreeMatrix * tree.WorldMatrix;

        // Moves only the light, along the entity's own facing whatever the sprite does, e.g. out from a wall.
        var lightSpriteToWorldMatrix = emissiveComponent.LightOffset == Vector2.Zero
            ? spriteToWorldMatrix
            : spriteToTreeMatrix * Matrix3x2.CreateTranslation(localRotation.RotateVec(emissiveComponent.LightOffset)) * tree.WorldMatrix;

        // Or the light ignores the sprite and layers entirely: at the entity, turned by its rotation alone.
        var lightEntityToWorldMatrix = Matrix3Helpers.CreateTransform(localPosition, localRotation) * tree.WorldMatrix;

        // A halo is blurred in screen space, so it would spread past a wall onto its far side. Bloom only what
        //      the eye can see, like FOV does; an emitter inside the occluder it's mounted on still counts.
        var inView = !view.CullBloom || _examineSystem.InRangeUnOccluded(view.EyeCoordinates,
            new MapCoordinates(Vector2.Transform(localPosition, tree.WorldMatrix), view.MapId),
            0f,
            0,
            static (_, _) => false);

        var lightMatrix = emissiveComponent.LightFollowsEntity ? lightEntityToWorldMatrix : lightSpriteToWorldMatrix;
        return GatherLayers((emitter.Owner, emissiveComponent, spriteComponent), angle, spriteToWorldMatrix, lightMatrix, inView) && inView;
    }

    /// <param name="lightMatrix">
    ///     The light's frame: a layer's, before its own matrix, or with <see cref="EmissiveLayersComponent.LightFollowsEntity"/>
    ///         the entity's, which takes none.
    /// </param>
    /// <returns>Whether any layer glows.</returns>
    private bool GatherLayers(
        Entity<EmissiveLayersComponent, SpriteComponent> emitter,
        Angle angle,
        Matrix3x2 spriteToWorldMatrix,
        Matrix3x2 lightMatrix,
        bool inView)
    {
        var (_, emissiveComponent, spriteComponent) = emitter;
        var shader = GetShader(emissiveComponent.Intensity);

        var drewAny = false;
        foreach (var layerId in emissiveComponent.Layers)
        {
            if (!TryGetEmissiveLayer((emitter.Owner, spriteComponent), layerId, out var layer) || !layer.Visible)
                continue;

            var texture = KsSpriteLayerDraw.GetLayerTexture(_spriteSystem, spriteComponent, layer, angle, out var layerMatrix);

            emissiveComponent.LayerParams.TryGetValue(layerId, out var layerParams);

            // In the layer's own frame, centred on it, as the engine draws it.
            var bloomBox = Box2.CenteredAround(Vector2.Zero, texture.Size / (float)EyeManager.PixelsPerMeter);
            var glowRadius = layerParams?.GlowRadius ?? emissiveComponent.GlowRadius;
            var textureSize = texture.Size / (float)EyeManager.PixelsPerMeter;
            var lightBox = emissiveComponent.LightFollowsEntity
                ? Box2.CenteredAround(emissiveComponent.LightOffset, textureSize).Enlarged(glowRadius)
                : bloomBox.Enlarged(glowRadius);

            var color = GetEmittedColor(spriteComponent, layer, layerParams);

            drewAny = true;
            _draws.Add(new EmissiveDraw(emissiveComponent.LightFollowsEntity ? lightMatrix : layerMatrix * lightMatrix,
                layerMatrix * spriteToWorldMatrix,
                texture,
                lightBox,
                bloomBox,
                color,
                shader,
                inView));
        }

        return drewAny;
    }
}
