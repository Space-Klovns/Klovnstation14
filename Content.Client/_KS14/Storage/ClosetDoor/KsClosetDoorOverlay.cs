using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Content.Client._KS14.Graphics;
using Content.Client.Storage.Visualizers;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.ComponentTrees;
using Robust.Shared.Enums;
using Robust.Shared.Graphics.RSI;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Storage.ClosetDoor;

/// <summary>
///     Draws closet doors that aren't shut, skewed by <see cref="KsClosetDoorSystem.GetDoorTransform(float, float, float)"/>,
///         with the layers mounted on them (<see cref="KsClosetDoorVisualsComponent.Layers"/>).
///     As in tgstation, a door swung less than 90 degrees shows its front and is drawn over mobs
///         (<see cref="KsClosetDoorFrontOverlay"/>). Past that it shows its back and is drawn just over the closet,
///         under whatever stands in front of it (<see cref="KsClosetDoorBackOverlay"/>). The back pass also draws a
///         closing closet's contents, clipped to its doorway, until the door has covered them.
/// </summary>
/// <remarks>
///     One subclass per pass, since <see cref="IOverlayManager"/> keys overlays by type. Each pass is one draw in
///         the sprite order, so it y-sorts its own doors.
/// </remarks>
public abstract partial class KsClosetDoorOverlay : Overlay
{
    [Dependency] protected EntityManager EntityManager = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] protected SharedTransformSystem TransformSystem = default!;
    [Dependency] protected SpriteSystem SpriteSystem = default!;
    [Dependency] protected KsClosetDoorSystem DoorSystem = default!;

    [Dependency] private EntityQuery<KsClosetDoorTreeComponent> _treeQuery = default!;
    [Dependency] protected EntityQuery<SpriteComponent> SpriteQuery = default!;
    [Dependency] private EntityQuery<EntityStorageVisualsComponent> _storageVisualsQuery = default!;

    public override OverlaySpace Space => OverlaySpace.WorldSpaceEntities;

    /// <summary>
    ///     Whether doors and what's mounted on them are drawn in whole sprite pixels, through
    ///         <c>skew_pixel_snap.swsl</c>. Follows <see cref="Content.Shared._KS14.CCVar.KsCCVars.ClosetDoorPixelSnap"/>.
    /// </summary>
    public bool PixelSnap;

    private List<ComponentTreeEntry<KsClosetDoorVisualsComponent>> _entries = []; // not readonly: the tree query takes it by ref
    private List<Entity<MapGridComponent>> _grids = [];
    private readonly List<DrawEntry> _drawEntries = [];

    /// <summary>
    ///     Instances of the snapping shaders, one per draw: their uniforms differ per draw, and a uniform is read
    ///         when the batch is drawn, not when it is set. Reused from the start every frame.
    /// </summary>
    private readonly KsShaderPool _snapShaders;

    private readonly KsShaderPool _snapUnshadedShaders;

    /// <summary>
    ///     Null for a pass that doesn't hide doors behind other closets.
    /// </summary>
    protected readonly KsClosetDoorOcclusionShaders? OcclusionShaders;

    /// <summary>
    ///     The snapping shader drawn only outside the occlusion mask, for doors partly behind other closets.
    /// </summary>
    private readonly KsShaderPool? _snapOccludedShaders;

    /// <param name="snapShader">The lit snapping shader, <c>KsSkewPixelSnap</c>.</param>
    /// <param name="snapUnshadedShader">The unshaded one, <c>KsSkewPixelSnapUnshaded</c>.</param>
    /// <param name="occlusionShaders">For a pass that hides doors behind the closets in front of them.</param>
    protected KsClosetDoorOverlay(
        int zIndex,
        ShaderPrototype snapShader,
        ShaderPrototype snapUnshadedShader,
        KsClosetDoorOcclusionShaders? occlusionShaders = null)
    {
        ZIndex = zIndex;
        _snapShaders = new KsShaderPool(snapShader);
        _snapUnshadedShaders = new KsShaderPool(snapUnshadedShader);

        OcclusionShaders = occlusionShaders;
        if (occlusionShaders != null)
            _snapOccludedShaders = new KsShaderPool(occlusionShaders.SnapDraw);
    }

    /// <summary>
    ///     Whether this pass draws anything for a door swung to <paramref name="angle"/>.
    /// </summary>
    protected abstract bool DrawsAt(float angle, bool animating, bool closing);

    /// <summary>
    ///     Draws one closet's part of this pass.
    /// </summary>
    protected abstract void DrawCloset(in DrawContext context, in DrawEntry entry);

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);

        _snapShaders.Rewind();
        _snapUnshadedShaders.Rewind();
        _snapOccludedShaders?.Rewind();
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        return args.Viewport.Eye != null &&
            EntityManager.Count<KsClosetDoorVisualsComponent>() > 0;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var bounds = args.WorldBounds;

        _grids.Clear();
        _mapSystem.FindGridsIntersecting(args.MapId, bounds, ref _grids, approx: true);

        var worldHandle = args.WorldHandle;
        var eye = args.Viewport.Eye!;
        var view = new ViewData(
            eye.Position.Position + eye.Offset,
            eye.Rotation,
            eye.Scale * args.Viewport.RenderScale * new Vector2(EyeManager.PixelsPerMeter, -EyeManager.PixelsPerMeter),
            (Vector2)args.Viewport.Size);

        foreach (var grid in _grids)
            DrawTree(worldHandle, bounds, view, grid.Owner, pixelSnap: true);

        // Closets off any grid, drifting in space, are in the map's own tree. The engine doesn't snap those sprites.
        DrawTree(worldHandle, bounds, view, args.MapUid, pixelSnap: false);

        _drawEntries.Clear();

        worldHandle.UseShader(null);
        worldHandle.SetTransform(Matrix3x2.Identity);
    }

    /// <summary>
    ///     Draws this pass for the closets in one grid's or map's tree.
    /// </summary>
    private void DrawTree(DrawingHandleWorld worldHandle, Box2Rotated bounds, in ViewData view, EntityUid treeOwnerUid, bool pixelSnap)
    {
        if (!_treeQuery.TryComp(treeOwnerUid, out var treeComponent))
            return;

        var (_, treeRotation, worldMatrix, invWorldMatrix) = TransformSystem.GetWorldPositionRotationMatrixWithInv(treeOwnerUid);
        var localEyeRotation = view.Rotation + treeRotation;

        GatherEntries(treeComponent, treeOwnerUid, invWorldMatrix, invWorldMatrix.TransformBox(bounds), localEyeRotation);
        if (_drawEntries.Count == 0)
            return;

        // Snapped the same way the engine snaps a grid's sprites, so doors stay fixed to their closets.
        var snappedWorldMatrix = worldMatrix;
        if (pixelSnap)
            snappedWorldMatrix.Translation += KsPixelSnap.GetOffset(worldMatrix.Translation, view.Position, view.Rotation, view.Scale, view.Size);

        var context = new DrawContext(
            worldHandle,
            treeOwnerUid,
            snappedWorldMatrix,
            invWorldMatrix,
            view.Rotation,
            localEyeRotation,
            bounds);
        foreach (var entry in _drawEntries)
            DrawCloset(context, entry);
    }

    /// <summary>
    ///     Finds the closets of one tree that this pass draws, in the order to draw them.
    /// </summary>
    private void GatherEntries(
        KsClosetDoorTreeComponent treeComponent,
        EntityUid treeOwnerUid,
        in Matrix3x2 invWorldMatrix,
        Box2 localBounds,
        Angle localEyeRotation)
    {
        _entries.Clear();
        treeComponent.Tree.QueryAabb(ref _entries,
            static (ref List<ComponentTreeEntry<KsClosetDoorVisualsComponent>> entries, in ComponentTreeEntry<KsClosetDoorVisualsComponent> entry) =>
            {
                entries.Add(entry);
                return true;
            },
            localBounds,
            approx: true);

        _drawEntries.Clear();
        foreach (var treeEntry in _entries)
        {
            if (TryGetDrawEntry((treeEntry.Uid, treeEntry.Component), treeOwnerUid, invWorldMatrix, localEyeRotation, out var drawEntry))
                _drawEntries.Add(drawEntry);
        }

        // Back to front, the way the sprite renderer y-sorts: whatever is lower on screen is drawn later.
        _drawEntries.Sort(static (a, b) =>
        {
            var order = b.ScreenHeight.CompareTo(a.ScreenHeight);
            return order != 0 ? order : a.Door.Owner.Id.CompareTo(b.Door.Owner.Id);
        });
    }

    /// <summary>
    ///     What this pass needs to draw one closet.
    /// </summary>
    /// <returns>Whether this pass draws anything for it.</returns>
    private bool TryGetDrawEntry(
        Entity<KsClosetDoorVisualsComponent> doorEntity,
        EntityUid treeOwnerUid,
        in Matrix3x2 invWorldMatrix,
        Angle localEyeRotation,
        out DrawEntry drawEntry)
    {
        drawEntry = default;

        var angle = DoorSystem.GetDoorAngle(doorEntity);
        var closing = DoorSystem.IsClosing(doorEntity);
        if (!DrawsAt(angle, DoorSystem.IsAnimating(doorEntity.Owner), closing))
            return false;

        if (!SpriteQuery.TryComp(doorEntity.Owner, out var spriteComponent) ||
            !spriteComponent.Visible ||
            !_storageVisualsQuery.TryComp(doorEntity.Owner, out var storageVisualsComponent) ||
            !SpriteSystem.TryGetLayer((doorEntity.Owner, spriteComponent), StorageVisualLayers.Base, out var baseLayer, logMissing: false))
            return false;

        var position = GetTreePosition(EntityManager.TransformQuery.GetComponent(doorEntity.Owner), treeOwnerUid, invWorldMatrix);

        // As a no-rotation sprite is placed: upright on screen, whatever the grid and eye do. Its layers'
        //     own matrices, and the door's swing, go in front of this.
        var spriteMatrix = spriteComponent.LocalMatrix * Matrix3Helpers.CreateTransform(position, -localEyeRotation);

        drawEntry = new DrawEntry(
            doorEntity,
            spriteComponent,
            storageVisualsComponent,
            baseLayer,
            position,
            spriteMatrix,
            angle,
            closing,
            GetScreenHeight(position, localEyeRotation));
        return true;
    }

    /// <summary>
    ///     Where an entity in a grid's (or map's) tree stands, in that grid's frame.
    /// </summary>
    protected Vector2 GetTreePosition(TransformComponent transformComponent, EntityUid treeOwnerUid, in Matrix3x2 invWorldMatrix)
    {
        return transformComponent.ParentUid == treeOwnerUid
            ? transformComponent.LocalPosition
            : Vector2.Transform(TransformSystem.GetWorldPosition(transformComponent), invWorldMatrix);
    }

    /// <summary>
    ///     How high on screen something at <paramref name="position"/> in the grid's frame is, as the sprite renderer
    ///         y-sorts: whatever is lower is drawn later.
    /// </summary>
    protected static float GetScreenHeight(Vector2 position, Angle localEyeRotation)
    {
        return localEyeRotation.RotateVec(position).Y;
    }

    /// <summary>
    ///     Draws one face of a closet's door, swung to the entry's angle: <paramref name="stateName"/> from the
    ///         closet's RSI, then each mounted layer on <paramref name="face"/> that was shown on the shut closet.
    /// </summary>
    /// <param name="occluded">Whether to draw only outside the occlusion mask, for a pass with occlusion shaders.</param>
    protected void DrawDoor(in DrawContext context, in DrawEntry entry, string? stateName, KsClosetDoorFace face, bool occluded = false)
    {
        var swing = KsClosetDoorSystem.GetDoorTransform(entry.Door.Comp, entry.Angle);

        if (TryGetTexture(entry, stateName, out var doorTexture))
        {
            DrawQuad(context,
                entry,
                doorTexture,
                entry.BaseLayer.LocalMatrix * swing,
                entry.Sprite.Color * entry.BaseLayer.Color,
                unshaded: false,
                layerShader: null,
                occluded);
        }

        var spriteEntity = new Entity<SpriteComponent?>(entry.Door.Owner, entry.Sprite);
        foreach (var (layerId, layerFace) in entry.Door.Comp.Layers)
        {
            if ((layerFace != face && layerFace != KsClosetDoorFace.Both) ||
                !entry.Door.Comp.ShutLayerVisibility.GetValueOrDefault(layerId) ||
                !DoorSystem.TryGetMountedLayer(spriteEntity, layerId, out var layer) ||
                layer.Blank)
                continue;

            var texture = layer.ActualState?.GetFrame(RsiDirection.South, layer.AnimationFrame) ?? layer.Texture;
            if (texture == null)
                continue;

            DrawQuad(context,
                entry,
                texture,
                layer.LocalMatrix * swing,
                entry.Sprite.Color * layer.Color,
                unshaded: layer.ShaderPrototype == SpriteSystem.UnshadedId,
                layerShader: layer.Shader,
                occluded);
        }
    }

    /// <summary>
    ///     Draws a texture centred on the origin, placed in the closet's sprite by <paramref name="quadToSprite"/>.
    /// </summary>
    private void DrawQuad(
        in DrawContext context,
        in DrawEntry entry,
        Texture texture,
        Matrix3x2 quadToSprite,
        Color color,
        bool unshaded,
        ShaderInstance? layerShader,
        bool occluded)
    {
        var worldHandle = context.WorldHandle;
        worldHandle.SetTransform(quadToSprite * entry.SpriteMatrix * context.SnappedWorldMatrix);
        var quad = GetQuad(texture);

        // A layer with a shader of its own keeps it, unsnapped and unmasked.
        if (layerShader != null)
        {
            worldHandle.UseShader(layerShader);
            worldHandle.DrawTextureRect(texture, quad, color);
            worldHandle.UseShader(null);
            return;
        }

        // Behind other closets the stencil-testing shaders are lit, so an unshaded layer is drawn with a negative
        //     colour, which tells any shader with the default wrapper to skip the light.
        occluded &= OcclusionShaders != null;
        var occludedColor = unshaded ? GetUnshadedColor(color) : color;

        if (PixelSnap)
        {
            var shader = (occluded ? _snapOccludedShaders! : unshaded ? _snapUnshadedShaders : _snapShaders).Next();
            shader.SetParameter("quadSize", (Vector2)texture.Size);
            shader.SetParameter("transform", new Vector4(quadToSprite.M11, quadToSprite.M12, quadToSprite.M21, quadToSprite.M22));
            shader.SetParameter("translation", quadToSprite.Translation * EyeManager.PixelsPerMeter);

            worldHandle.UseShader(shader);
            worldHandle.DrawTextureRect(texture, quad, occluded ? occludedColor : color);
            worldHandle.UseShader(null);
            return;
        }

        // The engine's own unshaded sprite layers are drawn the same way.
        worldHandle.UseShader(occluded ? OcclusionShaders!.Draw : null);
        worldHandle.DrawTextureRect(texture, quad, occludedColor);
        worldHandle.UseShader(null);
    }

    /// <summary>
    ///     A colour the default shader wrapper draws unshaded, as the engine draws its own unshaded sprite layers.
    /// </summary>
    protected static Color GetUnshadedColor(Color color)
    {
        return new Color(new Vector4(-1f) - color.RGBA);
    }

    protected static Box2 GetQuad(Texture texture)
    {
        var size = texture.Size / (float)EyeManager.PixelsPerMeter;
        return Box2.FromDimensions(size / -2f, size);
    }

    /// <summary>
    ///     A state of the closet's own RSI, on the frame its base layer is showing, so an animated door keeps time
    ///         with the closet it belongs to.
    /// </summary>
    protected static bool TryGetTexture(in DrawEntry entry, string? stateName, [NotNullWhen(true)] out Texture? texture)
    {
        texture = null;
        if (stateName == null ||
            entry.Sprite.BaseRSI is not { } rsi ||
            !rsi.TryGetState(stateName, out var state))
            return false;

        var frame = Math.Min(entry.BaseLayer.AnimationFrame, state.DelayCount - 1);
        texture = state.GetFrame(RsiDirection.South, Math.Max(frame, 0));
        return true;
    }

    protected override void DisposeBehavior()
    {
        _snapShaders.Dispose();
        _snapUnshadedShaders.Dispose();
        _snapOccludedShaders?.Dispose();

        base.DisposeBehavior();
    }

    /// <param name="Scale">World units to viewport pixels, y down, as the engine's pixel snap takes it.</param>
    private readonly record struct ViewData(Vector2 Position, Angle Rotation, Vector2 Scale, Vector2 Size);

    /// <param name="TreeOwner">The grid, or map, whose closets are being drawn.</param>
    /// <param name="InvWorldMatrix">The grid's unsnapped inverse world matrix.</param>
    /// <param name="LocalEyeRotation">The eye's rotation, plus the grid's.</param>
    protected readonly record struct DrawContext(
        DrawingHandleWorld WorldHandle,
        EntityUid TreeOwner,
        Matrix3x2 SnappedWorldMatrix,
        Matrix3x2 InvWorldMatrix,
        Angle EyeRotation,
        Angle LocalEyeRotation,
        Box2Rotated WorldBounds);

    /// <param name="Position">Where the closet stands, in its grid's (or map's) frame.</param>
    /// <param name="SpriteMatrix">Places the closet's sprite, after its layers' own matrices, in the grid's frame.</param>
    protected readonly record struct DrawEntry(
        Entity<KsClosetDoorVisualsComponent> Door,
        SpriteComponent Sprite,
        EntityStorageVisualsComponent StorageVisuals,
        SpriteComponent.Layer BaseLayer,
        Vector2 Position,
        Matrix3x2 SpriteMatrix,
        float Angle,
        bool Closing,
        float ScreenHeight);
}
