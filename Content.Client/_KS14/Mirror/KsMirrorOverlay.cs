using System.Numerics;
using Content.Client.Clickable;
using Content.Client.Graphics;
using Content.Client.Stealth;
using Content.Client._KS14.Graphics;
using Content.Client._KS14.Perks.Support;
using Content.Shared._KS14.Mirror;
using Content.Shared.Stealth.Components;
using Content.Shared.Wall;
using Robust.Client.ComponentTrees;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Utility;
using Robust.Shared.Enums;
using Robust.Shared.Graphics.RSI;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Utility;

namespace Content.Client._KS14.Mirror;

/// <summary>
///     Draws the reflections of sprites in reflective floors (<see cref="KsMirrorReflectorComponent"/>).
/// </summary>
/// <remarks>
///     <para>
///         Two steps, in different passes of the same viewport render. The first finds what is reflected and draws all of
///         it, unlit, into one shared atlas. The second mirrors the atlas onto the floor in one draw, lit where the
///         reflection falls and masked to the reflectors through a stencil bit.
///     </para>
///     <para>
///         They are apart because of where drawing into another target is harmless. In the entity pass it makes the
///         engine set every bit of the stencil, which other overlays there use, and draws the sprites lit by
///         unrelated parts of the screen. Before lighting neither happens.
///     </para>
///     <para>
///         Known limit: a sprite layer that glows is reflected as if it didn't.
///     </para>
/// </remarks>
public sealed partial class KsMirrorOverlay : Overlay
{
    private readonly ShaderInstance _stencilResetShader;
    private readonly ShaderInstance _stencilMaskShader;
    private readonly ShaderInstance _reflectionShader;

    [Dependency] private IClyde _clyde = default!;
    [Dependency] private IClickMapManager _clickMapManager = default!;
    [Dependency] private EntityManager _entityManager = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private TransformSystem _transformSystem = default!;
    [Dependency] private SpriteSystem _spriteSystem = default!;
    [Dependency] private SpriteTreeSystem _spriteTreeSystem = default!;
    [Dependency] private StealthSystem _stealthSystem = default!;

    [Dependency] private EntityQuery<KsMirrorReflectorComponent> _reflectorQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;
    [Dependency] private EntityQuery<OccluderComponent> _occluderQuery = default!;
    [Dependency] private EntityQuery<StealthComponent> _stealthQuery = default!;
    [Dependency] private EntityQuery<WallMountComponent> _wallMountQuery = default!;

    // BeforeLighting is skipped without lighting. WorldSpaceBelowWorld isn't, and is just as harmless a place to draw
    //     into the atlas as long as there are no lights, so it takes over then.
    public override OverlaySpace Space =>
        OverlaySpace.BeforeLighting | OverlaySpace.WorldSpaceBelowWorld | OverlaySpace.WorldSpaceEntities;

    public const int OverlayZIndex = (int)Shared.DrawDepth.DrawDepth.HighFloorObjects; // right above puddles, under everything else

    /// <summary>
    ///     How far above the view something can stand and still be reflected into it, in metres.
    /// </summary>
    private const float ReflectedMargin = 4f;

    private const int AtlasWidth = 2048;
    private const int AtlasMaxHeight = 4096;
    private const int AtlasHeightStep = 256;

    /// <summary>
    ///     How finely a long reflection is checked for a wall that cuts it off, in metres.
    /// </summary>
    private const float OcclusionStep = 0.5f;

    /// <summary>
    ///     Post-shaders that mark an entity for the player rather than change how it looks.
    /// </summary>
    private static readonly HashSet<string> IgnoredPostShaders =
    [
        ..KsPostShaderIds.BeforeOutlines,
        ContentPostShaderIds.Stealth, // done through the opacity instead: it needs a screen texture
        KsMarkedTargetVisualsSystem.PostShaderId,
    ];

    private readonly Dictionary<(RSI.State State, RsiDirection Direction), Vector2[]> _stateHulls = [];
    private readonly Dictionary<Texture, Vector2[]> _textureHulls = [];

    private IRenderTexture? _atlas;
    private readonly Action _drawAtlas;
    private readonly DrawVertexUV2DColor[] _quad = new DrawVertexUV2DColor[6];
    private DrawVertexUV2DColor[] _vertices = [];

    // What the first step leaves for the second.
    private (long Viewport, MapId Map)? _prepared;
    private readonly List<Reflector> _reflectors = [];
    private readonly List<Reflected> _reflected = [];

    // Scratch.
    private readonly KsMirrorMath.Occupancy _reflectorCells = new();
    private readonly KsMirrorMath.Occupancy _reflectionCells = new();
    private readonly List<Entity<SpriteComponent, TransformComponent>> _candidates = [];
    private readonly Dictionary<EntityUid, TreeDatum> _trees = [];
    private readonly List<SpriteComponent.PostShaderEntry> _postShaders = [];
    private ViewDatum _view;
    private DrawingHandleWorld _worldHandle = default!;
    private IRenderHandle _renderHandle = default!;

    public KsMirrorOverlay(ShaderInstance stencilResetShader, ShaderInstance stencilMaskShader, ShaderInstance reflectionShader)
    {
        _stencilResetShader = stencilResetShader;
        _stencilMaskShader = stencilMaskShader;
        _reflectionShader = reflectionShader;
        _drawAtlas = DrawAtlas;

        ZIndex = OverlayZIndex;
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        var key = (args.Viewport.Id, args.MapId);
        if (args.Space == OverlaySpace.WorldSpaceEntities)
        {
            var ready = _prepared == key && _reflected.Count > 0;
            _prepared = null;
            return ready;
        }

        if (args.Space == OverlaySpace.WorldSpaceBelowWorld && _prepared == key)
            return false; // done before lighting

        _prepared = key;
        _reflected.Clear();

        if (args.Viewport.Eye == null || args.MapId == MapId.Nullspace)
            return false;

        if (_entityManager.Count<KsMirrorReflectorComponent>() == 0)
        {
            _atlas?.Dispose();
            _atlas = null;
            return false;
        }

        Gather(args);
        return _reflected.Count > 0;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        _worldHandle = args.WorldHandle;

        if (args.Space == OverlaySpace.WorldSpaceEntities)
        {
            DrawReflections();
            return;
        }

        _renderHandle = args.RenderHandle;
        _worldHandle.RenderInRenderTarget(_atlas!, _drawAtlas, new Color(0f, 0f, 0f, 0f));
        _worldHandle.SetTransform(Matrix3x2.Identity);
        _worldHandle.UseShader(null);
    }

    #region Gathering

    private void Gather(in OverlayDrawArgs args)
    {
        var eye = args.Viewport.Eye!;
        var renderScale = eye.Scale * args.Viewport.RenderScale;
        var bounds = args.WorldBounds;
        _view = new ViewDatum(
            bounds.Center,
            eye.Rotation,
            eye.Position.Position + eye.Offset,
            renderScale * new Vector2(EyeManager.PixelsPerMeter, -EyeManager.PixelsPerMeter),
            args.Viewport.Size,
            // Sprites can hold more detail than one pixel per pixel of the world shows, once scaled down or zoomed in on.
            Math.Clamp((int)MathF.Round(renderScale.Y), 1, 2) * EyeManager.PixelsPerMeter);

        var viewBox = Box2.CenteredAround(Vector2.Zero, bounds.Box.Size);
        _trees.Clear();

        if (GatherReflectors(args.MapId, viewBox) is not { } reflectorBox)
            return;

        GatherReflected(args.MapId, reflectorBox);
        if (_reflected.Count == 0)
            return;

        Pack();

        // Only the reflectors that something is reflected in have to be drawn into the mask.
        _reflectionCells.Reset(viewBox);
        foreach (var reflected in _reflected)
            _reflectionCells.Mark(reflected.ReflectionBox);

        for (var i = _reflectors.Count - 1; i >= 0; i--)
        {
            if (!_reflectionCells.Overlaps(_reflectors[i].Box))
                _reflectors.RemoveSwap(i);
        }
    }

    /// <returns>What the visible reflectors cover, null if there are none.</returns>
    private Box2? GatherReflectors(MapId mapId, Box2 viewBox)
    {
        _reflectors.Clear();
        _reflectorCells.Reset(viewBox);

        Box2? covered = null;
        var enumerator = _entityManager.AllEntityQueryEnumerator<KsMirrorReflectorComponent, TransformComponent, SpriteComponent>();
        while (enumerator.MoveNext(out var uid, out _, out var transformComponent, out var spriteComponent))
        {
            if (transformComponent.MapID != mapId || !spriteComponent.Visible || spriteComponent.ContainerOccluded)
                continue;

            var (position, rotation) = GetViewPlacement((uid, spriteComponent, transformComponent));
            var box = _spriteSystem.CalculateBounds((uid, spriteComponent), position, rotation, Angle.Zero).CalcBoundingBox();
            if (!box.Intersects(viewBox))
                continue;

            _reflectors.Add(new Reflector(spriteComponent, position, rotation, box));
            _reflectorCells.Mark(box);
            covered = covered?.Union(box) ?? box;
        }

        return covered?.Intersect(viewBox);
    }

    private void GatherReflected(MapId mapId, Box2 reflectorBox)
    {
        // Things reflect down-screen, so what is reflected in here stands above here.
        reflectorBox.Top += ReflectedMargin;
        var worldBox = new Box2Rotated(reflectorBox.Translated(_view.Origin), -_view.Rotation, _view.Origin);

        _candidates.Clear();
        _spriteTreeSystem.QueryAabb(_candidates, mapId, worldBox);

        foreach (var candidate in _candidates)
        {
            var (uid, spriteComponent, _) = candidate;
            if (spriteComponent.DrawDepth < OverlayZIndex || _reflectorQuery.HasComponent(uid))
                continue;

            var (position, rotation) = GetViewPlacement(candidate);
            var box = _spriteSystem.CalculateBounds((uid, spriteComponent), position, rotation, Angle.Zero).CalcBoundingBox();

            // The floor line is never below the sprite's box, so this is as far up as the reflection can reach. Cheap,
            //     and throws out nearly everything when the reflectors in view are few.
            var possible = new Box2(box.Left, box.Bottom - box.Height, box.Right, box.Top);
            if (!_reflectorCells.Overlaps(possible))
                continue;

            var opacity = 1f;
            if (_stealthQuery.TryComp(uid, out var stealthComponent) && stealthComponent.Enabled)
            {
                opacity = Math.Clamp(_stealthSystem.GetVisibility(uid, stealthComponent), 0f, 1f);
                if (opacity <= 0f)
                    continue;
            }

            float floor;
            if (_wallMountQuery.HasComp(uid))
            {
                // It hangs on a wall, whose foot is the floor.
                var wallRotation = rotation - candidate.Comp2.LocalRotation;
                floor = position.Y + KsMirrorMath.GetTileFloor(wallRotation);
            }
            else
            {
                floor = GetFloor(spriteComponent, position, rotation);
                if (float.IsPositiveInfinity(floor))
                    continue; // nothing to see
            }

            var reflection = KsMirrorMath.GetReflection(floor, box.Top, opacity);
            if (reflection.Length > 1f)
                reflection = KsMirrorMath.GetReflection(floor, box.Top, opacity, GetUnoccludedLength(candidate, new Vector2(position.X, floor), reflection.Length));

            if (reflection.Length <= 0f)
                continue;

            var reflectionBox = new Box2(box.Left, reflection.Mirror(reflection.Top), box.Right, floor);
            if (!_reflectorCells.Overlaps(reflectionBox))
                continue;

            _reflected.Add(new Reflected(
                (uid, spriteComponent),
                position,
                rotation,
                box,
                reflection,
                reflectionBox,
                HasLook(spriteComponent)));
        }

        // The order the engine draws sprites in, so that reflections overlap the way the sprites do.
        _reflected.Sort(static (a, b) =>
        {
            var order = a.Entity.Comp.DrawDepth.CompareTo(b.Entity.Comp.DrawDepth);
            if (order == 0)
                order = a.Entity.Comp.RenderOrder.CompareTo(b.Entity.Comp.RenderOrder);
            if (order == 0)
                order = b.Box.Bottom.CompareTo(a.Box.Bottom);

            return order != 0 ? order : a.Entity.Owner.CompareTo(b.Entity.Owner);
        });
    }

    /// <summary>
    ///     Where an entity is drawn: its position from the middle of the view and its rotation, both as seen on screen.
    /// </summary>
    private (Vector2 Position, Angle Rotation) GetViewPlacement(Entity<SpriteComponent, TransformComponent> entity)
    {
        // Through world space, so what the entity is parented to doesn't matter.
        var (worldPosition, worldRotation) = _transformSystem.GetWorldPositionRotation(entity.Comp2);

        if (entity.Comp1.TreeUid is { } treeUid)
            worldPosition += GetTree(treeUid).SnapOffset;

        return (_view.Rotation.RotateVec(worldPosition - _view.Origin), worldRotation + _view.Rotation);
    }

    private TreeDatum GetTree(EntityUid treeUid)
    {
        if (_trees.TryGetValue(treeUid, out var datum))
            return datum;

        // The engine moves a grid's sprites and tiles to whole pixels together, but not what is off-grid.
        if (_gridQuery.TryComp(treeUid, out var gridComponent))
        {
            var snapOffset = KsPixelSnap.GetOffset(
                _transformSystem.GetWorldPosition(treeUid),
                _view.EyePosition,
                _view.Rotation,
                _view.PixelScale,
                _view.PixelSize);

            datum = new TreeDatum(snapOffset, gridComponent, _transformSystem.GetInvWorldMatrix(treeUid));
        }

        _trees[treeUid] = datum;
        return datum;
    }

    /// <summary>
    ///     The lowest height a sprite has any pixel at, over all frames of its animations.
    /// </summary>
    private float GetFloor(SpriteComponent spriteComponent, Vector2 position, Angle rotation)
    {
        var floor = float.PositiveInfinity;
        var layers = spriteComponent.LayerData;
        for (var i = 0; i < layers.Count; i++)
        {
            var layer = layers[i];
            if (!IsDrawn(layer))
                continue;

            var matrix = GetLayerMatrix(spriteComponent, layer, position, rotation, out var direction);
            floor = MathF.Min(floor, KsMirrorMath.GetLowest(GetHull(layer, direction), matrix));
        }

        return floor;
    }

    private Vector2[] GetHull(SpriteComponent.Layer layer, RsiDirection direction)
    {
        Vector2[]? hull;
        if (layer.ActualState is { } state)
        {
            if (!_stateHulls.TryGetValue((state, direction), out hull))
            {
                hull = layer.ActualRsi is { } rsi ? _clickMapManager.BuildOpaqueHull(rsi, state.StateId, direction) : null;
                _stateHulls[(state, direction)] = hull ??= KsMirrorMath.BuildFullHull(state.Size);
            }

            return hull;
        }

        var texture = layer.Texture ?? _spriteSystem.GetFallbackTexture();
        if (!_textureHulls.TryGetValue(texture, out hull))
            _textureHulls[texture] = hull = _clickMapManager.BuildOpaqueHull(texture) ?? KsMirrorMath.BuildFullHull(texture.Size);

        return hull;
    }

    /// <summary>
    ///     How far down-screen of its foot a reflection goes before it reaches a wall. The far side of that wall is
    ///         floor that the reflected thing can't be seen in.
    /// </summary>
    private float GetUnoccludedLength(Entity<SpriteComponent, TransformComponent> entity, Vector2 foot, float length)
    {
        if (entity.Comp2.GridUid is not { } gridUid || GetTree(gridUid) is not { Grid: { } gridComponent } tree)
            return float.PositiveInfinity;

        for (var distance = OcclusionStep; distance < length; distance += OcclusionStep)
        {
            var worldPosition = _view.Origin + (-_view.Rotation).RotateVec(foot - new Vector2(0f, distance));
            var tile = (Vector2.Transform(worldPosition, tree.InvWorldMatrix) / gridComponent.TileSize).Floored();

            var anchored = _mapSystem.GetAnchoredEntitiesEnumerator(gridUid, gridComponent, tile);
            while (anchored.MoveNext(out var anchoredUid))
            {
                if (anchoredUid != entity.Owner && _occluderQuery.TryComp(anchoredUid.Value, out var occluderComponent) && occluderComponent.Enabled)
                    return distance;
            }
        }

        return float.PositiveInfinity;
    }

    /// <summary>
    ///     Whether post-shaders change how a sprite looks, rather than only mark it for the player.
    /// </summary>
    private bool HasLook(SpriteComponent spriteComponent)
    {
        // Not a foreach, which would allocate an enumerator for every sprite.
        var entries = _spriteSystem.GetPostShaders(spriteComponent);
        for (var i = 0; i < entries.Count; i++)
        {
            if (IsLook(entries[i]))
                return true;
        }

        return false;
    }

    private static bool IsLook(SpriteComponent.PostShaderEntry entry)
        => !entry.GetScreenTexture && !IgnoredPostShaders.Contains(entry.Id);

    #endregion

    #region Atlas

    /// <summary>
    ///     Gives everything reflected a place in the atlas, and drops what doesn't fit.
    /// </summary>
    private void Pack()
    {
        var density = _view.Density;
        var packer = new KsMirrorMath.ShelfPacker(AtlasWidth, AtlasMaxHeight);
        var kept = 0;
        for (var i = 0; i < _reflected.Count; i++)
        {
            var reflected = _reflected[i];

            // A clear pixel on every side, so neighbours don't bleed into each other.
            var size = new Vector2i(
                (int)MathF.Ceiling(reflected.Box.Width * density - 0.01f),
                (int)MathF.Ceiling(reflected.Box.Height * density - 0.01f));
            if (!packer.TryPack(size + new Vector2i(2, 2), out var corner))
                continue;

            _reflected[kept++] = reflected with { AtlasPosition = corner + Vector2i.One };
        }

        _reflected.RemoveRange(kept, _reflected.Count - kept);

        var height = (packer.UsedHeight + AtlasHeightStep - 1) / AtlasHeightStep * AtlasHeightStep;
        if (_atlas != null && _atlas.Size.Y >= height)
            return;

        _atlas?.Dispose();
        _atlas = _clyde.CreateRenderTarget(
            new Vector2i(AtlasWidth, Math.Max(height, AtlasHeightStep)),
            new RenderTargetFormatParameters(RenderTargetColorFormat.Rgba8Srgb),
            name: "ks-mirror-atlas");
    }

    private void DrawAtlas()
    {
        // The atlas' coordinates are pixels with Y down, which a sprite with Y up comes out upside down in. That doesn't
        //     matter to how it's read back, and drawing them all in the same coordinates keeps them in one batch.
        var density = (float)_view.Density;
        foreach (var reflected in _reflected)
        {
            if (reflected.PostShaded)
                continue;

            var spriteComponent = reflected.Entity.Comp;
            var localMatrix = spriteComponent.LocalMatrix;
            spriteComponent.LocalMatrix = localMatrix * Matrix3x2.CreateScale(density);
            try
            {
                _spriteSystem.RenderSprite(
                    reflected.Entity,
                    _worldHandle,
                    Angle.Zero,
                    reflected.Rotation,
                    reflected.AtlasPosition + (reflected.Position - reflected.Box.BottomLeft) * density);
            }
            finally
            {
                spriteComponent.LocalMatrix = localMatrix;
            }
        }

        // Each of these goes through a target of its own, so they come last, where they break up no batch.
        _worldHandle.SetTransform(Matrix3x2.Identity);
        foreach (var reflected in _reflected)
        {
            if (!reflected.PostShaded)
                continue;

            _postShaders.Clear();
            foreach (var entry in _spriteSystem.GetPostShaders(reflected.Entity.Comp))
            {
                if (IsLook(entry))
                    _postShaders.Add(entry);
            }

            // This one draws upright.
            var offset = new Vector2(reflected.Position.X - reflected.Box.Left, reflected.Box.Top - reflected.Position.Y);
            _renderHandle.DrawEntity(
                reflected.Entity.Owner,
                reflected.AtlasPosition + offset * density,
                new Vector2(density / EyeManager.PixelsPerMeter),
                reflected.Rotation,
                Angle.Zero,
                overrideDirection: reflected.Entity.Comp.EnableDirectionOverride ? reflected.Entity.Comp.DirectionOverride : null,
                sprite: reflected.Entity.Comp,
                postShaders: _postShaders);
        }
    }

    #endregion

    #region Drawing

    private void DrawReflections()
    {
        var count = _reflected.Count * _quad.Length;
        if (_vertices.Length < count)
            _vertices = new DrawVertexUV2DColor[Math.Max(count, _vertices.Length * 2)];

        for (var i = 0; i < _reflected.Count; i++)
            WriteQuad(_reflected[i], i * _quad.Length);

        var vertices = new ReadOnlySpan<DrawVertexUV2DColor>(_vertices, 0, count);
        var viewMatrix = Matrix3Helpers.CreateTransform(_view.Origin, -_view.Rotation);

        _worldHandle.SetTransform(viewMatrix);
        _worldHandle.UseShader(_stencilResetShader);
        _worldHandle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, _atlas!.Texture, vertices);

        _worldHandle.UseShader(_stencilMaskShader);
        foreach (var reflector in _reflectors)
            DrawMask(reflector, viewMatrix);

        _worldHandle.SetTransform(viewMatrix);
        _worldHandle.UseShader(_reflectionShader);
        _worldHandle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, _atlas.Texture, vertices);

        _worldHandle.UseShader(null);
        _worldHandle.SetTransform(Matrix3x2.Identity);
    }

    private void WriteQuad(in Reflected reflected, int start)
    {
        var box = reflected.Box;
        var reflection = reflected.Reflection;
        var density = (float)_view.Density;
        var atlasSize = (Vector2)_atlas!.Size;

        // Heights on the sprite to rows of the atlas. V runs up the texture.
        float GetV(float height, in Reflected reflected)
        {
            var row = reflected.PostShaded
                ? reflected.AtlasPosition.Y + (box.Top - height) * density
                : reflected.AtlasPosition.Y + (height - box.Bottom) * density;
            return 1f - row / atlasSize.Y;
        }

        var uLeft = reflected.AtlasPosition.X / atlasSize.X;
        var uRight = (reflected.AtlasPosition.X + box.Width * density) / atlasSize.X;
        var vFloor = GetV(reflection.Floor, reflected);
        var vTop = GetV(reflection.Top, reflected);
        var farEnd = reflection.Mirror(reflection.Top);

        var floorColor = GetPremultipliedColor(reflection.FloorAlpha);
        var topColor = GetPremultipliedColor(reflection.TopAlpha);

        var floorLeft = new DrawVertexUV2DColor(new Vector2(box.Left, reflection.Floor), new Vector2(uLeft, vFloor), floorColor);
        var floorRight = new DrawVertexUV2DColor(new Vector2(box.Right, reflection.Floor), new Vector2(uRight, vFloor), floorColor);
        var topLeft = new DrawVertexUV2DColor(new Vector2(box.Left, farEnd), new Vector2(uLeft, vTop), topColor);
        var topRight = new DrawVertexUV2DColor(new Vector2(box.Right, farEnd), new Vector2(uRight, vTop), topColor);

        _vertices[start] = floorLeft;
        _vertices[start + 1] = floorRight;
        _vertices[start + 2] = topRight;
        _vertices[start + 3] = floorLeft;
        _vertices[start + 4] = topRight;
        _vertices[start + 5] = topLeft;
    }

    /// <summary>
    ///     A vertex colour that fades a texture whose colour is already multiplied by its alpha.
    /// </summary>
    private static Color GetPremultipliedColor(float alpha)
    {
        // The vertex shader takes the colour, but not the alpha, from sRGB to linear.
        return Color.ToSrgb(new Color(alpha, alpha, alpha, alpha));
    }

    private void DrawMask(in Reflector reflector, in Matrix3x2 viewMatrix)
    {
        var spriteComponent = reflector.Sprite;
        var layers = spriteComponent.LayerData;
        for (var i = 0; i < layers.Count; i++)
        {
            var layer = layers[i];
            if (!IsDrawn(layer))
                continue;

            var matrix = GetLayerMatrix(spriteComponent, layer, reflector.Position, reflector.Rotation, out var direction);
            var texture = layer.ActualState?.GetFrame(direction, layer.AnimationFrame) ?? layer.Texture ?? _spriteSystem.GetFallbackTexture();

            _worldHandle.SetTransform(Matrix3x2.Multiply(matrix, viewMatrix));
            _worldHandle.DrawTextureRect(texture, Box2.CenteredAround(Vector2.Zero, (Vector2)texture.Size / EyeManager.PixelsPerMeter));
        }
    }

    #endregion

    private static bool IsDrawn(SpriteComponent.Layer layer)
        => layer.Visible && !layer.Blank && layer.CopyToShaderParameters == null && layer.Color.A > 0f;

    /// <summary>
    ///     The matrix that draws a layer in view space, and the direction of its state to draw, as the engine picks them.
    /// </summary>
    private static Matrix3x2 GetLayerMatrix(
        SpriteComponent spriteComponent,
        SpriteComponent.Layer layer,
        Vector2 position,
        Angle rotation,
        out RsiDirection direction)
    {
        var strategy = spriteComponent.GranularLayersRendering ? layer.RenderingStrategy : LayerRenderingStrategy.UseSpriteStrategy;
        var (noRotation, snapCardinals) = strategy switch
        {
            LayerRenderingStrategy.Default => (false, false),
            LayerRenderingStrategy.NoRotation => (true, false),
            LayerRenderingStrategy.SnapToCardinals => (false, true),
            _ => (spriteComponent.NoRotation, spriteComponent.SnapCardinals),
        };

        var spriteMatrix = KsMirrorMath.GetSpriteMatrix(spriteComponent.LocalMatrix, position, rotation, noRotation, snapCardinals);

        var state = layer.ActualState;
        direction = state == null
            ? RsiDirection.South
            : SpriteComponent.Layer.GetDirection(state.RsiDirections, rotation.Reduced().FlipPositive());
        layer.GetLayerDrawMatrix(direction, out var layerMatrix);

        // An override changes what is drawn, but not how it's turned.
        if (state != null && spriteComponent.EnableDirectionOverride)
            direction = spriteComponent.DirectionOverride.Convert(state.RsiDirections);
        direction = direction.OffsetRsiDir(layer.DirOffset);

        return Matrix3x2.Multiply(layerMatrix, spriteMatrix);
    }

    protected override void DisposeBehavior()
    {
        _atlas?.Dispose();
        _atlas = null;
        base.DisposeBehavior();
    }

    /// <param name="Origin">World position of the middle of the view, which view space is measured from.</param>
    /// <param name="Density">Pixels per metre in the atlas.</param>
    private readonly record struct ViewDatum(
        Vector2 Origin,
        Angle Rotation,
        Vector2 EyePosition,
        Vector2 PixelScale,
        Vector2 PixelSize,
        int Density);

    /// <param name="SnapOffset">What the engine moves everything on the grid by to put it on whole pixels.</param>
    /// <param name="Grid">Null if it isn't a grid, but a map.</param>
    private readonly record struct TreeDatum(Vector2 SnapOffset, MapGridComponent? Grid, Matrix3x2 InvWorldMatrix);

    private readonly record struct Reflector(SpriteComponent Sprite, Vector2 Position, Angle Rotation, Box2 Box);

    /// <param name="Box">Bounds of the sprite, in view space.</param>
    /// <param name="ReflectionBox">Bounds of its reflection, in view space.</param>
    /// <param name="PostShaded">Whether it has post-shaders to be drawn with.</param>
    /// <param name="AtlasPosition">Pixel in the atlas that the corner of <paramref name="Box"/> with the lowest coordinates is drawn at.</param>
    private readonly record struct Reflected(
        Entity<SpriteComponent> Entity,
        Vector2 Position,
        Angle Rotation,
        Box2 Box,
        KsMirrorMath.Reflection Reflection,
        Box2 ReflectionBox,
        bool PostShaded,
        Vector2i AtlasPosition = default);
}
