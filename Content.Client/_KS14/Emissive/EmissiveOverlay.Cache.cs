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
///     The per-emitter cache (<see cref="KsEmissiveCacheComponent"/>): most emitters are machines and lights that stay put
///         and look the same from one frame to the next.
/// </summary>
/// <remarks>
///     An emitter that moves, turns or is seen by an eye at another angle is worked out again at once. Its sprite changing
///         (a machine switched off, an animated layer) shows in the light it casts after <see cref="CacheLifetime"/> at
///         most; the bloom's emission map reads the sprite itself, so isn't late.
/// </remarks>
public sealed partial class EmissiveOverlay
{
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromSeconds(0.05);

    /// <summary>
    ///     Spreads the emitters' expiry over half the lifetime, so those first seen together don't all expire together.
    /// </summary>
    private static TimeSpan GetExpiry(EntityUid uid, TimeSpan now)
    {
        return now + CacheLifetime * (0.5 + (uid.Id & 7) / 14.0);
    }

    /// <summary>
    ///     Changes when an occluder on any of the grids being drawn moves, appears, goes, or is switched on or off (a
    ///         door), or a grid moves, so a cached sight check is asked again at once.
    /// </summary>
    /// <param name="offGridUid">The map, when it isn't a grid itself: occluders off any grid are in its tree.</param>
    internal int GetOccluderStamp(List<Entity<MapGridComponent>> grids, EntityUid? offGridUid = null)
    {
        // An occluder that is switched off leaves its grid's tree. The engine tells content about neither.
        var stamp = new HashCode();
        stamp.Add(_ambientOcclusionCasterSystem.OccluderVersion);
        foreach (var grid in grids)
        {
            stamp.Add(grid.Owner);
            stamp.Add(_transformSystem.GetWorldMatrix(grid.Owner));
            if (_occluderTreeQuery.TryComp(grid.Owner, out var treeComponent))
                stamp.Add(treeComponent.Tree.Count);
        }

        if (offGridUid != null && _occluderTreeQuery.TryComp(offGridUid, out var offGridTreeComponent))
            stamp.Add(offGridTreeComponent.Tree.Count);

        return stamp.ToHashCode();
    }

    /// <summary>
    ///     How much of an emitter's glowing layers the eye of the current <see cref="KsEmissiveSightSystem"/> pass sees past
    ///         the walls.
    /// </summary>
    /// <param name="sightVersion">What <see cref="KsEmissiveSightSystem.Begin"/> returned.</param>
    internal KsEmissiveVisibility UpdateSight(KsEmissiveCacheComponent cacheComponent, Matrix3x2 gridWorldMatrix, uint sightVersion)
    {
        if (cacheComponent.SightVersion == sightVersion)
            return cacheComponent.Visibility;

        cacheComponent.SightVersion = sightVersion;
        cacheComponent.Visibility = _sightSystem.GetVisibility(cacheComponent.GlowBounds, gridWorldMatrix);
        return cacheComponent.Visibility;
    }

    /// <param name="localEyeRotation">The eye's rotation relative to the tree's grid or map, whose frame the cache is in.</param>
    internal void UpdateLayers(in ComponentTreeEntry<EmissiveLayersComponent> entry,
        SpriteComponent spriteComponent,
        KsEmissiveCacheComponent cacheComponent,
        Angle localEyeRotation,
        TimeSpan now)
    {
        var transformComponent = entry.Transform;
        // Relative to the tree, not the parent: an emitter may be on something that stands on the grid.
        var (localPosition, localRotation) = _transformSystem.GetRelativePositionRotation(transformComponent,
            entry.Component.TreeUid ?? transformComponent.ParentUid);

        var moved = cacheComponent.LocalPosition != localPosition
            || cacheComponent.LocalRotation != localRotation
            || cacheComponent.ParentUid != transformComponent.ParentUid;
        if (moved)
            cacheComponent.SightVersion = 0;
        else if (now < cacheComponent.LayersExpireAt && cacheComponent.EyeRotation == localEyeRotation)
            return;

        cacheComponent.LayersExpireAt = GetExpiry(entry.Uid, now);
        cacheComponent.LocalPosition = localPosition;
        cacheComponent.LocalRotation = localRotation;
        cacheComponent.ParentUid = transformComponent.ParentUid;
        cacheComponent.EyeRotation = localEyeRotation;
        cacheComponent.Layers.Clear();

        var emissiveComponent = entry.Component;
        var shader = GetShader(emissiveComponent.Intensity);

        // The engine's own sprite and layer matrices, as SpriteSystem.RenderSprite builds them, so the glow sits exactly on
        //      the layer: noRot, cardinal snapping, and the sprite's and layer's offset, rotation and scale all included.
        //      In the grid's frame, so the eye's rotation is made relative to the grid.
        var spriteToGridMatrix = KsSpriteLayerDraw.GetSpriteMatrix(spriteComponent, localPosition, localRotation, localEyeRotation, out var angle);

        // Moves only the light, along the entity's own facing whatever the sprite does, e.g. out from a wall.
        var lightSpriteToGridMatrix = emissiveComponent.LightOffset == Vector2.Zero
            ? spriteToGridMatrix
            : spriteToGridMatrix * Matrix3x2.CreateTranslation(localRotation.RotateVec(emissiveComponent.LightOffset));

        Box2? glowBounds = null;
        foreach (var layerId in emissiveComponent.Layers)
        {
            if (!TryGetEmissiveLayer((entry.Uid, spriteComponent), layerId, out var layer) || !layer.Visible)
                continue;

            var texture = KsSpriteLayerDraw.GetLayerTexture(_spriteSystem, spriteComponent, layer, angle, out var layerMatrix);
            emissiveComponent.LayerParams.TryGetValue(layerId, out var layerParams);

            // In the layer's own frame, centred on it, as the engine draws it.
            var textureSize = texture.Size / (float)EyeManager.PixelsPerMeter;
            var bloomBox = Box2.CenteredAround(Vector2.Zero, textureSize);
            var glowRadius = layerParams?.GlowRadius ?? emissiveComponent.GlowRadius;

            // Or the light ignores the sprite and layers entirely: at the entity, turned by its rotation alone.
            var lightToGridMatrix = emissiveComponent.LightFollowsEntity
                ? Matrix3Helpers.CreateTransform(localPosition, localRotation)
                : layerMatrix * lightSpriteToGridMatrix;
            var lightBox = emissiveComponent.LightFollowsEntity
                ? Box2.CenteredAround(emissiveComponent.LightOffset, textureSize)
                : bloomBox;

            var layerToGridMatrix = layerMatrix * spriteToGridMatrix;
            var layerBounds = layerToGridMatrix.TransformBox(bloomBox);
            glowBounds = glowBounds?.Union(layerBounds) ?? layerBounds;

            cacheComponent.Layers.Add(new KsCachedEmissiveLayer(lightToGridMatrix,
                layerToGridMatrix,
                texture,
                lightBox.Enlarged(glowRadius),
                bloomBox,
                GetEmittedColor(spriteComponent, layer, layerParams),
                shader));
        }

        if (glowBounds is not { } newBounds || newBounds == cacheComponent.GlowBounds)
            return;

        cacheComponent.GlowBounds = newBounds;
        cacheComponent.SightVersion = 0;
    }
}
