using System.Numerics;
using Content.Client._KS14.Graphics;
using Content.Shared.Storage.Components;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using DrawDepth = Content.Shared.DrawDepth.DrawDepth;

namespace Content.Client._KS14.Storage.ClosetDoor;

/// <summary>
///     The door's back, from 90 degrees on, and a closing closet's contents: drawn just over the closet and under
///         everything in front of it, as tgstation draws them on the closet itself.
/// </summary>
public sealed partial class KsClosetDoorBackOverlay(
    ShaderPrototype snapShader,
    ShaderPrototype snapUnshadedShader,
    ShaderInstance resetShader,
    ShaderInstance maskShader,
    ShaderInstance clearShader,
    ShaderInstance drawShader,
    KsClosetDoorOcclusionShaders occlusionShaders)
    : KsClosetDoorOverlay((int)DrawDepth.SmallObjects, snapShader, snapUnshadedShader, occlusionShaders)
{
    [Dependency] private EntityLookupSystem _lookupSystem = default!;
    [Dependency] private EntityQuery<EntityStorageComponent> _entityStorageQuery = default!;

    /// <summary>
    ///     Whether a closing closet's doorway and contents are tinted, to see the clip at work. Follows
    ///         <see cref="Content.Shared._KS14.CCVar.KsCCVars.ClosetDoorDebugMask"/>.
    /// </summary>
    public bool DebugMask;

    /// <summary>
    ///     Whether an open door is hidden behind the closets drawn in front of it. Follows
    ///         <see cref="Content.Shared._KS14.CCVar.KsCCVars.ClosetDoorOcclusionMask"/>.
    /// </summary>
    public bool OcclusionMask;

    /// <summary>
    ///     How far above its own bounds a closet's sprite can reach: tgstation's closets stand half a tile taller than
    ///         the tile they're on.
    /// </summary>
    private const float OccluderReach = 0.5f;

    private static readonly Color DebugMaskColor = Color.Magenta.WithAlpha(0.35f);
    private static readonly Color DebugContentsColor = Color.Lime;

    private readonly KsClosetDoorOcclusionShaders _occlusionShaders = occlusionShaders;
    private readonly HashSet<Entity<KsClosetDoorVisualsComponent>> _occluderCandidates = [];
    private readonly List<Occluder> _occluders = [];

    protected override bool DrawsAt(float angle, bool animating, bool closing)
    {
        return closing || angle >= KsClosetDoorSystem.BackFacingAngle;
    }

    protected override void DrawCloset(in DrawContext context, in DrawEntry entry)
    {
        if (entry.Closing)
            DrawContents(context, entry);

        if (entry.Angle < KsClosetDoorSystem.BackFacingAngle)
            return;

        // The door's back is drawn over every closet, but in tgstation it is part of its own closet's sprite, under
        //     the closets in front of it. Its front is over mobs in both, so needs none of this.
        var stateName = entry.StorageVisuals.StateBaseClosed + KsClosetDoorVisualsComponent.BackStateSuffix;
        var occluded = OcclusionMask && MaskOccluders(context, entry, stateName);
        DrawDoor(context, entry, stateName, KsClosetDoorFace.Back, occluded);

        if (occluded)
            ClearOccluders(context);
    }

    /// <summary>
    ///     Draws a closing closet's contents, clipped to its doorway: a port of tgstation's
    ///         <c>/obj/effect/appearance_clone/closet_item</c>, masked by the shut door's alpha. Without it, everything
    ///         inside would vanish the moment the closet started to close, while its doorway was still open.
    /// </summary>
    /// <remarks>
    ///     The contents' layers are drawn here one by one, all through the stencil shader, rather than by
    ///         <c>SpriteSystem.RenderSprite</c>: that switches to each layer's own shader and back to none, so every
    ///         layer after the first that has one would draw unclipped. Layer shaders other than unshaded (such as
    ///         displacement) are dropped for the swing's length instead.
    /// </remarks>
    private void DrawContents(in DrawContext context, in DrawEntry entry)
    {
        if (!_entityStorageQuery.TryComp(entry.Door.Owner, out var entityStorageComponent) ||
            entityStorageComponent.Contents.ContainedEntities.Count == 0 ||
            !TryGetTexture(entry, entry.StorageVisuals.StateDoorClosed, out var maskTexture))
            return;

        var worldHandle = context.WorldHandle;
        var maskMatrix = entry.BaseLayer.LocalMatrix * entry.SpriteMatrix * context.SnappedWorldMatrix;
        var maskQuad = GetQuad(maskTexture);

        MaskDoorway(context, maskTexture, maskMatrix, maskQuad);

        var contentsTint = DebugMask ? DebugContentsColor : Color.White;

        // Where the closet stands, in the snapped frame its own sprite is drawn in.
        var closetPosition = Vector2.Transform(entry.Position, context.SnappedWorldMatrix);

        worldHandle.UseShader(drawShader);
        foreach (var containedUid in entityStorageComponent.Contents.ContainedEntities)
        {
            if (!SpriteQuery.TryComp(containedUid, out var containedSpriteComponent) || !containedSpriteComponent.Visible)
                continue;

            DrawSpriteLayers(worldHandle, containedSpriteComponent, context.EyeRotation, DoorSystem.GetContentWorldRotation(containedUid), closetPosition, contentsTint);
        }

        worldHandle.UseShader(clearShader);
        worldHandle.SetTransform(maskMatrix);
        worldHandle.DrawTextureRect(maskTexture, maskQuad);
        worldHandle.UseShader(null);
    }

    /// <summary>
    ///     Writes a closet's doorway into the second stencil bit, for its contents to be drawn inside of.
    /// </summary>
    private void MaskDoorway(in DrawContext context, Texture maskTexture, in Matrix3x2 maskMatrix, Box2 maskQuad)
    {
        var worldHandle = context.WorldHandle;

        // The mask's bit is cleared across the whole view first: whatever drew before may have left it set anywhere.
        //     The engine sets every stencil bit across the viewport each time it comes back from drawing into another
        //     render target, which the ambient occlusion pass does before entities are drawn, and a set bit lets the
        //     contents through.
        worldHandle.UseShader(resetShader);
        worldHandle.SetTransform(Matrix3x2.Identity);
        worldHandle.DrawRect(context.WorldBounds, Color.White);

        worldHandle.UseShader(maskShader);
        worldHandle.SetTransform(maskMatrix);
        worldHandle.DrawTextureRect(maskTexture, maskQuad);

        // The doorway the contents are clipped to, unshaded (a negative colour) so it shows in the dark too.
        if (DebugMask)
        {
            worldHandle.UseShader(null);
            worldHandle.DrawTextureRect(maskTexture, maskQuad, GetUnshadedColor(DebugMaskColor));
        }
    }

    /// <summary>
    ///     Masks out of a door the closets that the sprite renderer would draw over it, if the door were part of its
    ///         closet's sprite as it is in tgstation: the ones lower on screen, mostly the closet below in a column.
    ///         They go into the third stencil bit, for <see cref="DrawDoor"/> to draw outside of.
    /// </summary>
    /// <returns>Whether any closet covers the door, so it is to be drawn masked and the mask cleared after.</returns>
    /// <remarks>
    ///     Only closets near the door are looked up, and nothing is drawn unless one is in front of it, so a door
    ///         standing on its own costs one small lookup.
    /// </remarks>
    private bool MaskOccluders(in DrawContext context, in DrawEntry entry, string? stateName)
    {
        _occluders.Clear();
        if (!TryGetTexture(entry, stateName, out var doorTexture))
            return false;

        var doorMatrix = entry.BaseLayer.LocalMatrix * KsClosetDoorSystem.GetDoorTransform(entry.Door.Comp, entry.Angle) * entry.SpriteMatrix;
        var doorQuad = GetQuad(doorTexture);

        _occluderCandidates.Clear();
        _lookupSystem.GetLocalEntitiesIntersecting(context.TreeOwner,
            doorMatrix.TransformBox(doorQuad).Enlarged(OccluderReach),
            _occluderCandidates,
            LookupFlags.Approximate | LookupFlags.Static | LookupFlags.Dynamic);

        var transformQuery = EntityManager.TransformQuery;
        var worldHandle = context.WorldHandle;
        foreach (var candidate in _occluderCandidates)
        {
            if (candidate.Owner == entry.Door.Owner ||
                !SpriteQuery.TryComp(candidate.Owner, out var spriteComponent) ||
                !spriteComponent.Visible ||
                spriteComponent.ContainerOccluded)
                continue;

            var transformComponent = transformQuery.GetComponent(candidate.Owner);
            var position = GetTreePosition(transformComponent, context.TreeOwner, context.InvWorldMatrix);
            if (!IsDrawnAfter(entry, (candidate.Owner, spriteComponent), GetScreenHeight(position, context.LocalEyeRotation)))
                continue;

            // The bit is cleared over the door first, as nothing can be assumed about the stencil here.
            if (_occluders.Count == 0)
            {
                worldHandle.UseShader(_occlusionShaders.Reset);
                worldHandle.SetTransform(doorMatrix * context.SnappedWorldMatrix);
                worldHandle.DrawTextureRect(doorTexture, doorQuad);
                worldHandle.UseShader(_occlusionShaders.Mask);
            }

            var occluder = new Occluder(spriteComponent,
                TransformSystem.GetWorldRotation(transformComponent),
                Vector2.Transform(position, context.SnappedWorldMatrix));
            _occluders.Add(occluder);
            DrawSpriteLayers(worldHandle, occluder.Sprite, context.EyeRotation, occluder.WorldRotation, occluder.WorldPosition, Color.White);
        }

        worldHandle.UseShader(null);
        return _occluders.Count > 0;
    }

    /// <summary>
    ///     Whether the sprite renderer draws another closet after an entry's: deeper, or as deep and lower on screen.
    /// </summary>
    private static bool IsDrawnAfter(in DrawEntry entry, Entity<SpriteComponent> otherEntity, float otherScreenHeight)
    {
        if (otherEntity.Comp.DrawDepth != entry.Sprite.DrawDepth)
            return otherEntity.Comp.DrawDepth > entry.Sprite.DrawDepth;

        if (otherScreenHeight != entry.ScreenHeight)
            return otherScreenHeight < entry.ScreenHeight;

        return otherEntity.Owner.Id > entry.Door.Owner.Id;
    }

    /// <summary>
    ///     Takes back out of the stencil what <see cref="MaskOccluders"/> wrote, so the bit is clear for whatever tests
    ///         the whole value later.
    /// </summary>
    private void ClearOccluders(in DrawContext context)
    {
        var worldHandle = context.WorldHandle;
        worldHandle.UseShader(_occlusionShaders.Clear);
        foreach (var occluder in _occluders)
            DrawSpriteLayers(worldHandle, occluder.Sprite, context.EyeRotation, occluder.WorldRotation, occluder.WorldPosition, Color.White);

        worldHandle.UseShader(null);
        _occluders.Clear();
    }

    /// <summary>
    ///     Draws a sprite's layers where the engine's sprite renderer puts them, with whatever shader is in use and no
    ///         layer shaders or post-shaders. Unshaded layers still draw unshaded, through a negative colour, so the shader in use needs the default
    ///         wrapper.
    /// </summary>
    private void DrawSpriteLayers(
        DrawingHandleWorld worldHandle,
        SpriteComponent spriteComponent,
        Angle eyeRotation,
        Angle worldRotation,
        Vector2 worldPosition,
        Color tint)
    {
        var spriteMatrix = KsSpriteLayerDraw.GetSpriteMatrix(spriteComponent, worldPosition, worldRotation, eyeRotation, out var angle);
        foreach (var spriteLayer in spriteComponent.AllLayers)
        {
            if (spriteLayer is not SpriteComponent.Layer layer || !KsSpriteLayerDraw.IsDrawn(layer))
                continue;

            var texture = KsSpriteLayerDraw.GetLayerTexture(SpriteSystem, spriteComponent, layer, angle, out var layerMatrix);
            var color = spriteComponent.Color * layer.Color * tint;
            worldHandle.SetTransform(layerMatrix * spriteMatrix);
            worldHandle.DrawTextureRect(texture, GetQuad(texture), layer.ShaderPrototype == SpriteSystem.UnshadedId ? GetUnshadedColor(color) : color);
        }
    }

    /// <summary>
    ///     A closet the sprite renderer draws in front of a door, masked out of it.
    /// </summary>
    private readonly record struct Occluder(SpriteComponent Sprite, Angle WorldRotation, Vector2 WorldPosition);
}
