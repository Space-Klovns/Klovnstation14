using System.Numerics;
using Content.Client.Clickable;
using Content.Client.Graphics;
using Content.Client.IconSmoothing;
using Content.Client.Stealth;
using Content.Client._KS14.Graphics;
using Content.Client._KS14.Perks.Support;
using Content.Shared._KS14.Mirror;
using Content.Shared.Stealth.Components;
using Content.Shared.Throwing;
using Content.Shared.Wall;
using Robust.Client.ComponentTrees;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Utility;
using Robust.Shared.Enums;
using Robust.Shared.Graphics;
using Robust.Shared.Graphics.RSI;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;
using Robust.Shared.Utility;

namespace Content.Client._KS14.Mirror;

/// <summary>
///     Draws the reflections of sprites in reflective floors (<see cref="KsMirrorReflectorComponent"/>).
/// </summary>
/// <remarks>
///     <para>
///         Two steps, in different passes of the same viewport render. The first finds what is reflected and draws all of
///         it, unlit, into one shared atlas. The second mirrors the atlas onto the floor, lit where the reflection falls
///         and masked to the reflectors through the stencil, which also tells how strong the reflector at a pixel is.
///     </para>
///     <para>
///         They are apart because of where drawing into another target is harmless. In the entity pass it makes the
///         engine set every bit of the stencil, which other overlays there use, and draws the sprites lit by
///         unrelated parts of the screen. Before lighting neither happens.
///     </para>
///     <para>
///         What fills its tile and turns with the grid, like walls, isn't mirrored about its lowest point, but about those
///         of its edges that face down-screen and that nothing alike stands against. So a wall at a slant has one
///         unbroken reflection along its foot, not one of each of its tiles over the next.
///     </para>
///     <para>
///         A wall between a thing and the floor hides the thing's reflection there. Whether the player sees the thing
///         itself doesn't matter: a mirror shows what is around a corner.
///     </para>
///     <para>
///         What is in the air (thrown, or with <see cref="BodyStatus.InAir"/>) is reflected as if it levitated
///         <see cref="AirborneHeight"/> above the floor, so there is a gap between it and its reflection.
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

    /// <summary>
    ///     The shaders for each strength of reflector, made once something has it.
    /// </summary>
    private readonly LevelShaders?[] _levelShaders = new LevelShaders?[Levels + 1];

    [Dependency] private IClyde _clyde = default!;
    [Dependency] private IClickMapManager _clickMapManager = default!;
    [Dependency] private EntityManager _entityManager = default!;
    [Dependency] private OccluderSystem _occluderSystem = default!;
    [Dependency] private TransformSystem _transformSystem = default!;
    [Dependency] private SpriteSystem _spriteSystem = default!;
    [Dependency] private SpriteTreeSystem _spriteTreeSystem = default!;
    [Dependency] private StealthSystem _stealthSystem = default!;

    [Dependency] private EntityQuery<KsMirrorReflectorComponent> _reflectorQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;
    [Dependency] private EntityQuery<IconSmoothComponent> _iconSmoothQuery = default!;
    [Dependency] private EntityQuery<OccluderComponent> _occluderQuery = default!;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;
    [Dependency] private EntityQuery<StealthComponent> _stealthQuery = default!;
    [Dependency] private EntityQuery<ThrownItemComponent> _thrownQuery = default!;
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

    /// <summary>
    ///     How far above the floor what is in the air is taken to be, in metres.
    /// </summary>
    internal const float AirborneHeight = 12f / EyeManager.PixelsPerMeter;

    private const int AtlasWidth = 2048;
    private const int AtlasMaxHeight = 4096;
    private const int AtlasHeightStep = 256;

    /// <summary>
    ///     How many strengths of reflector are told apart. They have to fit in five bits of the stencil.
    /// </summary>
    private const int Levels = 20;

    internal const int LevelShift = 3;

    /// <summary>
    ///     How opaque a pixel of a sprite has to be to hide the reflections of what is further away.
    /// </summary>
    private const float OpaqueAlpha = 0.8f;

    /// <summary>
    ///     How finely the order of things by their distance up-screen is told apart, in metres. Within it, they are in the
    ///         order they are drawn in, so what is worn, sat on or mounted stays with what it's on.
    /// </summary>
    private const float DepthStep = 0.25f;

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

    // All of the reflections, the furthest first, and the ones that hide what is behind them, the nearest first.
    private DrawVertexUV2DColor[] _vertices = [];
    private DrawVertexUV2DColor[] _opaqueVertices = [];
    private int _vertexCount;
    private int _opaqueVertexCount;

    // What the first step leaves for the second.
    private (long Viewport, MapId Map)? _prepared;
    private readonly List<Reflector> _reflectors = [];
    private readonly List<Reflected> _reflected = [];
    private readonly List<Corner> _corners = [];

    // Scratch.
    private readonly KsMirrorMath.Occupancy _reflectorCells = new();
    private readonly KsMirrorMath.Occupancy _reflectionCells = new();
    private readonly List<Entity<SpriteComponent, TransformComponent>> _candidates = [];
    private readonly Dictionary<EntityUid, TreeDatum> _trees = [];
    private readonly HashSet<(EntityUid Grid, Vector2i Tile)> _filledTiles = [];
    private readonly List<Entity<OccluderComponent, TransformComponent>> _occluders = [];
    private readonly KsMirrorMath.WallShadows _wallShadows = new();
    private readonly KsMirrorMath.Clipper _clipper = new();
    private readonly KsMirrorMath.LowerEdge[] _edges = new KsMirrorMath.LowerEdge[2];
    private readonly Vector2[] _shape = new Vector2[4];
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

        Gather(args.MapId, args.WorldBounds, args.Viewport.Eye, args.Viewport.RenderScale, args.Viewport.Size);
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

    /// <param name="bounds">What is in view.</param>
    /// <param name="viewportScale">The viewport's render scale.</param>
    /// <param name="viewportSize">In pixels.</param>
    internal void Gather(MapId mapId, Box2Rotated bounds, IEye eye, Vector2 viewportScale, Vector2i viewportSize)
    {
        _reflected.Clear();
        _corners.Clear();

        var renderScale = eye.Scale * viewportScale;
        _view = new ViewDatum(
            bounds.Center,
            eye.Rotation,
            eye.Position.Position + eye.Offset,
            renderScale * new Vector2(EyeManager.PixelsPerMeter, -EyeManager.PixelsPerMeter),
            viewportSize,
            // Sprites can hold more detail than one pixel per pixel of the world shows, once scaled down or zoomed in on.
            Math.Clamp((int)MathF.Round(renderScale.Y), 1, 2) * EyeManager.PixelsPerMeter);

        var viewBox = Box2.CenteredAround(Vector2.Zero, bounds.Box.Size);
        _trees.Clear();

        if (GatherReflectors(mapId, viewBox) is not { } reflectorBox)
            return;

        GatherReflected(mapId, reflectorBox);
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

        // Together by strength, for the fewest changes of shader, and where two overlap the stronger one shows.
        _reflectors.Sort(static (a, b) => a.Level.CompareTo(b.Level));
    }

    /// <returns>What the visible reflectors cover, null if there are none.</returns>
    private Box2? GatherReflectors(MapId mapId, Box2 viewBox)
    {
        _reflectors.Clear();
        _reflectorCells.Reset(viewBox);

        // Reflectors can be many, and most of them out of sight, so throw those out by position before anything else.
        var nearView = viewBox.Enlarged(ReflectedMargin);
        Box2? covered = null;
        var enumerator = _entityManager.AllEntityQueryEnumerator<KsMirrorReflectorComponent, TransformComponent, SpriteComponent>();
        while (enumerator.MoveNext(out var uid, out var reflectorComponent, out var transformComponent, out var spriteComponent))
        {
            if (transformComponent.MapID != mapId || !spriteComponent.Visible || spriteComponent.ContainerOccluded)
                continue;

            var level = (int)MathF.Round(Math.Clamp(reflectorComponent.Reflectivity, 0f, 1f) * Levels);
            if (level == 0)
                continue;

            var (position, rotation) = GetViewPlacement((uid, spriteComponent, transformComponent));
            if (!nearView.Contains(position))
                continue;

            var box = _spriteSystem.CalculateBounds((uid, spriteComponent), position, rotation, Angle.Zero).CalcBoundingBox();
            if (!box.Intersects(viewBox))
                continue;

            _reflectors.Add(new Reflector(spriteComponent, position, rotation, box, level));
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
        GatherWalls(mapId, reflectorBox, worldBox);

        _filledTiles.Clear();
        foreach (var candidate in _candidates)
        {
            if (candidate.Comp1.DrawDepth >= OverlayZIndex && FillsTile(candidate))
                _filledTiles.Add((candidate.Comp2.ParentUid, GetTile(candidate.Comp2)));
        }

        foreach (var candidate in _candidates)
        {
            var (uid, spriteComponent, _) = candidate;
            if (spriteComponent.DrawDepth < OverlayZIndex || _reflectorQuery.HasComponent(uid))
                continue;

            var (position, rotation) = GetViewPlacement(candidate);
            var bounds = _spriteSystem.CalculateBounds((uid, spriteComponent), position, rotation, Angle.Zero);
            var box = bounds.CalcBoundingBox();
            var isWallMount = _wallMountQuery.HasComp(uid) && IsOnGrid(candidate.Comp2);

            // The floor line is never below the sprite's box, or, for what hangs on a wall, below the wall's, so this is as
            //     far down as the reflection can reach. Cheap, and throws out nearly everything when the reflectors in
            //     view are few.
            var possible = new Box2(box.Left, box.Bottom - box.Height - (isWallMount ? 2f : 2f * AirborneHeight), box.Right, box.Top);
            if (!_reflectorCells.Overlaps(possible))
                continue;

            var opacity = 1f;
            if (_stealthQuery.TryComp(uid, out var stealthComponent) && stealthComponent.Enabled)
            {
                opacity = Math.Clamp(_stealthSystem.GetVisibility(uid, stealthComponent), 0f, 1f);
                if (opacity <= 0f)
                    continue;
            }

            var cornerStart = _corners.Count;
            var hasLook = HasLook(spriteComponent);
            float floor;

            // Drawn square into the atlas if it can be, so that its edges stay whole however it's turned.
            var turnsFreely = !hasLook && spriteComponent is
            {
                NoRotation: false, SnapCardinals: false, GranularLayersRendering: false, EnableDirectionOverride: false,
            } && spriteComponent.Offset == Vector2.Zero && spriteComponent.Rotation == Angle.Zero;

            var frame = Angle.Zero;
            var atlasBox = box.Translated(-position);
            if (isWallMount || FillsTile(candidate))
            {
                if (turnsFreely)
                {
                    frame = rotation;
                    atlasBox = bounds.Box.Translated(-position);
                }

                floor = AddTileReflections(candidate, position, rotation, bounds, frame, atlasBox, opacity, isWallMount);
            }
            else
            {
                floor = GetFloor(spriteComponent, position, rotation);
                if (float.IsPositiveInfinity(floor))
                    continue; // nothing to see

                // The floor under what is in the air is further down than its lowest pixel.
                var lift = IsAirborne(uid) ? AirborneHeight : 0f;
                var height = box.Top - floor;
                floor -= lift;
                var reflection = KsMirrorMath.GetReflection(new Vector2(position.X, floor), height, opacity) with { Lift = lift };

                // It stands at its position: its lowest pixel can be drawn over a wall that is in front of it.
                SetShape(new Box2Rotated(box));
                AddReflection(reflection, position, 0f, position, frame, atlasBox);
            }

            if (_corners.Count == cornerStart)
                continue;

            var reflectionBox = GetImageBox(cornerStart);
            if (!_reflectorCells.Overlaps(reflectionBox))
            {
                _corners.RemoveRange(cornerStart, _corners.Count - cornerStart);
                continue;
            }

            _reflected.Add(new Reflected(
                (uid, spriteComponent),
                position,
                rotation,
                frame,
                box,
                atlasBox,
                reflectionBox,
                (int)MathF.Round(floor / DepthStep),
                hasLook,
                opacity >= 1f,
                cornerStart,
                _corners.Count - cornerStart));
        }

        // What a reflective floor shows at a point is the nearest thing above it. At the same distance, the order the
        //     engine draws sprites in, so that reflections overlap the way the sprites do.
        _reflected.Sort(static (a, b) =>
        {
            var order = b.Depth.CompareTo(a.Depth);
            if (order == 0)
                order = a.Entity.Comp.DrawDepth.CompareTo(b.Entity.Comp.DrawDepth);
            if (order == 0)
                order = a.Entity.Comp.RenderOrder.CompareTo(b.Entity.Comp.RenderOrder);
            if (order == 0)
                order = b.Box.Bottom.CompareTo(a.Box.Bottom);

            return order != 0 ? order : a.Entity.Owner.CompareTo(b.Entity.Owner);
        });
    }

    private void GatherWalls(MapId mapId, Box2 viewBox, Box2Rotated worldBox)
    {
        _wallShadows.Reset(viewBox);
        _occluders.Clear();
        _occluderSystem.QueryAabb(_occluders, mapId, worldBox);
        foreach (var (_, occluderComponent, transformComponent) in _occluders)
        {
            var polygon = occluderComponent.Polygon;
            if (polygon.Length < 3)
                continue;

            var (position, rotation) = GetViewPlacement(occluderComponent.TreeUid, transformComponent);
            _wallShadows.Add(polygon, Matrix3Helpers.CreateTransform(position, rotation));
        }
    }

    private bool IsAirborne(EntityUid uid)
        => _thrownQuery.HasComp(uid) ||
           _physicsQuery.TryComp(uid, out var physicsComponent) && physicsComponent.BodyStatus == BodyStatus.InAir;

    private static bool IsOnGrid(TransformComponent transformComponent)
        => transformComponent.GridUid is { } gridUid && transformComponent.ParentUid == gridUid;

    /// <summary>
    ///     Whether an entity is a tile of something that can go on over the tiles next to it, like a wall or a table.
    /// </summary>
    private bool FillsTile(Entity<SpriteComponent, TransformComponent> entity)
    {
        return entity.Comp2.Anchored &&
               !entity.Comp1.NoRotation &&
               IsOnGrid(entity.Comp2) &&
               (_occluderQuery.HasComp(entity.Owner) || _iconSmoothQuery.TryComp(entity.Owner, out var iconSmoothComponent) && iconSmoothComponent.Enabled);
    }

    private Vector2i GetTile(TransformComponent transformComponent)
        => (transformComponent.LocalPosition / GetTree(transformComponent.ParentUid).Grid!.TileSize).Floored();

    /// <summary>
    ///     Mirrors something that fills its tile, or hangs on what does, about the edges of the tile.
    /// </summary>
    /// <returns>Height of the lowest point of those edges.</returns>
    private float AddTileReflections(
        Entity<SpriteComponent, TransformComponent> entity,
        Vector2 position,
        Angle rotation,
        in Box2Rotated bounds,
        Angle frame,
        Box2 atlasBox,
        float opacity,
        bool isWallMount)
    {
        var transformComponent = entity.Comp2;
        var gridUid = transformComponent.ParentUid;
        var tile = GetTile(transformComponent);
        var tree = GetTree(gridUid);
        var tileSize = (float)tree.Grid!.TileSize;
        var center = position + tree.Rotation.RotateVec((tile + new Vector2(0.5f, 0.5f)) * tileSize - transformComponent.LocalPosition);

        var count = KsMirrorMath.GetLowerEdges(tree.Rotation, _edges);
        KsMirrorMath.Reflection first = default;
        KsMirrorMath.Reflection second = default;
        Vector2 firstStand = default;
        Vector2 secondStand = default;
        var found = 0;
        var lowest = center.Y;
        for (var i = 0; i < count; i++)
        {
            var edge = _edges[i];
            if (_filledTiles.Contains((gridUid, tile + edge.Neighbour)))
                continue;

            var distance = tileSize / 2f;
            if (!isWallMount)
            {
                distance = GetExtent(entity.Comp1, rotation, edge.Rotation);
                if (float.IsNegativeInfinity(distance))
                    return lowest; // nothing to see
            }

            var foot = edge.GetFoot(center, distance);
            lowest = MathF.Min(lowest, foot.Y);

            var reflection = KsMirrorMath.GetReflection(foot, tileSize, opacity, slope: edge.Slope);
            var stand = edge.GetFoot(center, tileSize / 2f);
            if (found++ == 0)
                (first, firstStand) = (reflection, stand);
            else
                (second, secondStand) = (reflection, stand);
        }

        if (found == 2)
            KsMirrorMath.SplitAtCorner(ref first, ref second);

        SetShape(bounds);
        if (found > 0)
            AddReflection(first, firstStand, first.Slope, position, frame, atlasBox);
        if (found > 1)
            AddReflection(second, secondStand, second.Slope, position, frame, atlasBox);

        return lowest;
    }

    /// <summary>
    ///     How far from its middle a sprite reaches towards what south is turned to by <paramref name="direction"/>.
    /// </summary>
    private float GetExtent(SpriteComponent spriteComponent, Angle rotation, Angle direction)
    {
        var lowest = float.PositiveInfinity;
        var toSouth = Matrix3Helpers.CreateRotation(-direction);
        var layers = spriteComponent.LayerData;
        for (var i = 0; i < layers.Count; i++)
        {
            var layer = layers[i];
            if (!IsDrawn(layer))
                continue;

            var matrix = GetLayerMatrix(spriteComponent, layer, Vector2.Zero, rotation, out var rsiDirection);
            lowest = MathF.Min(lowest, KsMirrorMath.GetLowest(GetHull(layer, rsiDirection), Matrix3x2.Multiply(matrix, toSouth)));
        }

        return -lowest;
    }

    private void SetShape(in Box2Rotated box)
    {
        _shape[0] = box.BottomLeft;
        _shape[1] = box.BottomRight;
        _shape[2] = box.TopRight;
        _shape[3] = box.TopLeft;
    }

    /// <summary>
    ///     Adds the reflection of <see cref="_shape"/> to <see cref="_corners"/>, as triangles, without what the walls hide.
    /// </summary>
    /// <param name="stand">A point of the line that it stands on, see <see cref="KsMirrorMath.WallShadows.Split"/>.</param>
    /// <param name="standSlope">Slope of that line.</param>
    private void AddReflection(in KsMirrorMath.Reflection reflection, Vector2 stand, float standSlope, Vector2 position, Angle frame, Box2 atlasBox)
    {
        if (reflection.Length <= 0f)
            return;

        var left = float.PositiveInfinity;
        var right = float.NegativeInfinity;
        foreach (var corner in _shape)
        {
            left = MathF.Min(left, corner.X);
            right = MathF.Max(right, corner.X);
        }

        left = MathF.Max(left, reflection.Left);
        right = MathF.Min(right, reflection.Right);
        if (!_wallShadows.Split(reflection, stand, standSlope, left, right))
        {
            AddCorners(_clipper.Clip(_shape, reflection), reflection, position, frame, atlasBox);
            return;
        }

        foreach (var part in _wallShadows.Parts)
        {
            var count = _clipper.Clip(_shape, reflection with { Left = part.Left, Right = part.Right });
            for (var i = 0; i < part.WallCount && count > 0; i++)
                count = _clipper.HideBelow(count, _wallShadows.PartWalls[part.FirstWall + i], reflection);

            AddCorners(count, reflection, position, frame, atlasBox);
        }
    }

    /// <summary>
    ///     Adds the first <paramref name="count"/> points the clipper left to <see cref="_corners"/>.
    /// </summary>
    private void AddCorners(int count, in KsMirrorMath.Reflection reflection, Vector2 position, Angle frame, Box2 atlasBox)
    {
        if (count == 0)
            return;

        var points = _clipper.Points;
        var toAtlas = Matrix3Helpers.CreateTranslation(-position) * Matrix3Helpers.CreateRotation(-frame) * Matrix3Helpers.CreateTranslation(-atlasBox.BottomLeft);
        var first = GetCorner(points[0], reflection, toAtlas);
        var previous = GetCorner(points[1], reflection, toAtlas);
        for (var i = 2; i < count; i++)
        {
            var next = GetCorner(points[i], reflection, toAtlas);
            _corners.Add(first);
            _corners.Add(previous);
            _corners.Add(next);
            previous = next;
        }

        static Corner GetCorner(Vector2 point, in KsMirrorMath.Reflection reflection, in Matrix3x2 toAtlas)
            => new(reflection.Mirror(point), Vector2.Transform(point, toAtlas), reflection.GetAlpha(reflection.GetHeight(point)));
    }

    private Box2 GetImageBox(int cornerStart)
    {
        var min = _corners[cornerStart].Position;
        var max = min;
        for (var i = cornerStart + 1; i < _corners.Count; i++)
        {
            min = Vector2.Min(min, _corners[i].Position);
            max = Vector2.Max(max, _corners[i].Position);
        }

        return new Box2(min, max);
    }

    /// <summary>
    ///     Where an entity is drawn: its position from the middle of the view and its rotation, both as seen on screen.
    /// </summary>
    private (Vector2 Position, Angle Rotation) GetViewPlacement(Entity<SpriteComponent, TransformComponent> entity)
        => GetViewPlacement(entity.Comp1.TreeUid, entity.Comp2);

    /// <param name="treeUid">The grid or map that the engine draws it with.</param>
    private (Vector2 Position, Angle Rotation) GetViewPlacement(EntityUid? treeUid, TransformComponent transformComponent)
    {
        // Nearly everything sits right on a grid.
        if (treeUid is { } parentUid && transformComponent.ParentUid == parentUid && GetTree(parentUid) is { Grid: not null } parentTree)
            return (Vector2.Transform(transformComponent.LocalPosition, parentTree.ViewMatrix), transformComponent.LocalRotation + parentTree.Rotation);

        // Through world space, so what the entity is parented to doesn't matter.
        var (worldPosition, worldRotation) = _transformSystem.GetWorldPositionRotation(transformComponent);

        if (treeUid is { } uid)
            worldPosition += GetTree(uid).SnapOffset;

        return (_view.Rotation.RotateVec(worldPosition - _view.Origin), worldRotation + _view.Rotation);
    }

    private TreeDatum GetTree(EntityUid treeUid)
    {
        if (_trees.TryGetValue(treeUid, out var datum))
            return datum;

        // The engine moves a grid's sprites and tiles to whole pixels together, but not what is off-grid.
        if (_gridQuery.TryComp(treeUid, out var gridComponent))
        {
            var (gridPosition, gridRotation) = _transformSystem.GetWorldPositionRotation(treeUid);
            var snapOffset = KsPixelSnap.GetOffset(
                gridPosition,
                _view.EyePosition,
                _view.Rotation,
                _view.PixelScale,
                _view.PixelSize);

            var viewRotation = gridRotation + _view.Rotation;
            datum = new TreeDatum(
                snapOffset,
                gridComponent,
                viewRotation,
                Matrix3Helpers.CreateTransform(_view.Rotation.RotateVec(gridPosition + snapOffset - _view.Origin), viewRotation));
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

    /// <summary>
    ///     Whether <see cref="Gather"/> found that an entity is reflected at a point of the world, if there is a reflector.
    ///         For tests, which have nothing drawn to look at.
    /// </summary>
    internal bool IsReflectedAt(EntityUid uid, Vector2 worldPosition)
    {
        var point = _view.Rotation.RotateVec(worldPosition - _view.Origin);
        foreach (var reflected in _reflected)
        {
            if (reflected.Entity.Owner != uid)
                continue;

            for (var i = reflected.CornerStart; i < reflected.CornerStart + reflected.CornerCount; i += 3)
            {
                var (a, b, c) = (_corners[i].Position, _corners[i + 1].Position, _corners[i + 2].Position);
                var ab = Vector2Helpers.Cross(b - a, point - a);
                var bc = Vector2Helpers.Cross(c - b, point - b);
                var ca = Vector2Helpers.Cross(a - c, point - c);
                if (ab >= 0f && bc >= 0f && ca >= 0f || ab <= 0f && bc <= 0f && ca <= 0f)
                    return true;
            }
        }

        return false;
    }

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
                (int)MathF.Ceiling(reflected.AtlasBox.Width * density - 0.01f),
                (int)MathF.Ceiling(reflected.AtlasBox.Height * density - 0.01f));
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
            spriteComponent.LocalMatrix = reflected.Frame == Angle.Zero
                ? localMatrix * Matrix3x2.CreateScale(density)
                : localMatrix * Matrix3x2.CreateScale(density) * Matrix3Helpers.CreateRotation(-reflected.Frame);
            try
            {
                _spriteSystem.RenderSprite(
                    reflected.Entity,
                    _worldHandle,
                    Angle.Zero,
                    reflected.Rotation,
                    reflected.AtlasPosition - reflected.AtlasBox.BottomLeft * density);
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
            var offset = new Vector2(-reflected.AtlasBox.Left, reflected.AtlasBox.Top);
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
        WriteVertices();

        var vertices = new ReadOnlySpan<DrawVertexUV2DColor>(_vertices, 0, _vertexCount);
        var opaqueVertices = new ReadOnlySpan<DrawVertexUV2DColor>(_opaqueVertices, 0, _opaqueVertexCount);
        var viewMatrix = Matrix3Helpers.CreateTransform(_view.Origin, -_view.Rotation);
        var atlasTexture = _atlas!.Texture;

        _worldHandle.SetTransform(viewMatrix);
        _worldHandle.UseShader(_stencilResetShader);
        _worldHandle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, atlasTexture, vertices);

        var level = 0;
        foreach (var reflector in _reflectors)
        {
            if (reflector.Level != level)
            {
                level = reflector.Level;
                _worldHandle.UseShader(GetLevelShaders(level).Mask);
            }

            DrawMask(reflector, viewMatrix);
        }

        // Solid pixels go first, the nearest ones before the others, and take the pixel they are drawn on out of the
        //     mask. So reflections hide each other instead of adding up. Then what can be seen through, over the rest.
        _worldHandle.SetTransform(viewMatrix);
        level = 0;
        foreach (var reflector in _reflectors)
        {
            if (reflector.Level == level)
                continue;

            level = reflector.Level;
            var shaders = GetLevelShaders(level);
            if (_opaqueVertexCount > 0)
            {
                _worldHandle.UseShader(shaders.Opaque);
                _worldHandle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, atlasTexture, opaqueVertices);
            }

            _worldHandle.UseShader(shaders.Translucent);
            _worldHandle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, atlasTexture, vertices);
        }

        _worldHandle.UseShader(null);
        _worldHandle.SetTransform(Matrix3x2.Identity);
    }

    internal LevelShaders GetLevelShaders(int level)
    {
        if (_levelShaders[level] is { } shaders)
            return shaders;

        var reference = level << LevelShift;
        var strength = (float)level / Levels;

        // Take the parameters from the original: a duplicate draws with the same ones, but says it has the default ones, with
        //     the stencil off.
        var mask = _stencilMaskShader.Duplicate();
        mask.Stencil = _stencilMaskShader.Stencil with { Ref = reference };

        var opaque = _reflectionShader.Duplicate();
        opaque.Stencil = _reflectionShader.Stencil with { Ref = reference, Op = StencilOp.Zero };
        opaque.SetParameter("STRENGTH", strength);
        opaque.SetParameter("MIN_ALPHA", OpaqueAlpha);

        var translucent = _reflectionShader.Duplicate();
        translucent.Stencil = _reflectionShader.Stencil with { Ref = reference };
        translucent.SetParameter("STRENGTH", strength);
        translucent.SetParameter("MIN_ALPHA", 0.004f);

        return _levelShaders[level] = new LevelShaders(mask, opaque, translucent);
    }

    private void WriteVertices()
    {
        if (_vertices.Length < _corners.Count)
        {
            var length = Math.Max(_corners.Count, _vertices.Length * 2);
            _vertices = new DrawVertexUV2DColor[length];
            _opaqueVertices = new DrawVertexUV2DColor[length];
        }

        _vertexCount = 0;
        foreach (var reflected in _reflected)
            WriteVertices(reflected, _vertices, ref _vertexCount);

        _opaqueVertexCount = 0;
        for (var i = _reflected.Count - 1; i >= 0; i--)
        {
            if (_reflected[i].Hides)
                WriteVertices(_reflected[i], _opaqueVertices, ref _opaqueVertexCount);
        }
    }

    private void WriteVertices(in Reflected reflected, DrawVertexUV2DColor[] vertices, ref int count)
    {
        var density = (float)_view.Density;
        var atlasSize = (Vector2)_atlas!.Size;

        // V runs up the texture, and rows of the atlas down it. All but the post-shaded are upside down in it.
        var origin = new Vector2(reflected.AtlasPosition.X, reflected.AtlasPosition.Y);
        var scale = new Vector2(density, density);
        if (reflected.PostShaded)
        {
            origin.Y += reflected.AtlasBox.Height * density;
            scale.Y = -density;
        }

        origin /= atlasSize;
        scale /= atlasSize;

        for (var i = 0; i < reflected.CornerCount; i++)
        {
            var corner = _corners[reflected.CornerStart + i];
            var uv = origin + corner.Source * scale;
            vertices[count++] = new DrawVertexUV2DColor(corner.Position, new Vector2(uv.X, 1f - uv.Y), Color.White.WithAlpha(corner.Alpha));
        }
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

        for (var i = 0; i < _levelShaders.Length; i++)
        {
            if (_levelShaders[i] is not { } shaders)
                continue;

            shaders.Mask.Dispose();
            shaders.Opaque.Dispose();
            shaders.Translucent.Dispose();
            _levelShaders[i] = null;
        }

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
    /// <param name="Grid">Null if it isn't a grid, but a map. The rest is only set if it is one.</param>
    /// <param name="Rotation">Rotation of the grid on screen.</param>
    /// <param name="ViewMatrix">From the grid to view space, snap included.</param>
    private readonly record struct TreeDatum(
        Vector2 SnapOffset,
        MapGridComponent? Grid,
        Angle Rotation,
        Matrix3x2 ViewMatrix);

    /// <param name="Level">How strongly it reflects, from 1 to <see cref="Levels"/>.</param>
    private readonly record struct Reflector(SpriteComponent Sprite, Vector2 Position, Angle Rotation, Box2 Box, int Level);

    /// <summary>
    ///     A corner of a triangle of a reflection.
    /// </summary>
    /// <param name="Position">Where it's drawn, in view space.</param>
    /// <param name="Source">What it shows, in metres from the corner of <see cref="Reflected.AtlasBox"/>.</param>
    private readonly record struct Corner(Vector2 Position, Vector2 Source, float Alpha);

    /// <param name="Opaque">Draws the solid parts of sprites, each pixel only once.</param>
    /// <param name="Translucent">Draws the rest.</param>
    internal sealed record LevelShaders(ShaderInstance Mask, ShaderInstance Opaque, ShaderInstance Translucent);

    /// <param name="Frame">Rotation on screen of <paramref name="AtlasBox"/>, i.e. what is undone to draw it square.</param>
    /// <param name="Box">Bounds of the sprite, in view space.</param>
    /// <param name="AtlasBox">What of it is in the atlas, from its position and turned by <paramref name="Frame"/>.</param>
    /// <param name="ReflectionBox">Bounds of its reflection, in view space.</param>
    /// <param name="Depth">How far up the screen its foot is, in steps of <see cref="DepthStep"/>.</param>
    /// <param name="PostShaded">Whether it has post-shaders to be drawn with.</param>
    /// <param name="Hides">Whether the solid parts of it hide the reflections of what is behind it.</param>
    /// <param name="CornerStart">The first of its triangles' corners.</param>
    /// <param name="AtlasPosition">Pixel in the atlas that the corner of <paramref name="AtlasBox"/> with the lowest coordinates is drawn at.</param>
    private readonly record struct Reflected(
        Entity<SpriteComponent> Entity,
        Vector2 Position,
        Angle Rotation,
        Angle Frame,
        Box2 Box,
        Box2 AtlasBox,
        Box2 ReflectionBox,
        int Depth,
        bool PostShaded,
        bool Hides,
        int CornerStart,
        int CornerCount,
        Vector2i AtlasPosition = default);
}
