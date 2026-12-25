using System.Numerics;
using Content.Client._KS14.Graphics;
using Content.Shared._KS14.Planet;
using Content.Shared.Light.Components;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Client._KS14.Planet;

/// <summary>
///     Carries across the edges of a wrapping planet what the views past them can't: every light and occluder near an
///         edge gets a client-side copy one planet's width across, past the opposite edge, and every sprite hanging
///         over the far edge is listed for <see cref="KsPlanetWrapSpriteOverlay"/> to draw where it hangs over this side.
/// </summary>
/// <remarks>
///     Each view past an edge is lit in its own pass, from an eye across the planet, and this side's in the viewer's;
///         the copies make the two agree at the edge. A light's copy lights the ground past the edge it reaches over. An
///         occluder's copy casts shadows, sun shadows included, and blocks sight as the wall it copies would: those
///         across an edge in view are copied past this edge, for the viewer's pass, and those on this side between the
///         eye and that edge past the opposite one, for the view's, so a wall's shadow runs on over the edge in both.
///         Lights are copied when their light reaches over an edge; occluders and sprites when they show past an edge
///         in view.
/// </remarks>
public sealed partial class KsPlanetWrapCopySystem : EntitySystem
{
    [Dependency] private IEyeManager _eyeManager = default!;
    [Dependency] private IOverlayManager _overlayManager = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private OccluderSystem _occluders = default!;
    [Dependency] private PointLightSystem _pointLights = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SpriteSystem _sprites = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    [Dependency] private EntityQuery<KsPlanetComponent> _planetQuery = default!;
    [Dependency] private EntityQuery<KsPlanetWrapCopyComponent> _copyQuery = default!;
    [Dependency] private EntityQuery<OccluderComponent> _occluderQuery = default!;
    [Dependency] private EntityQuery<PointLightComponent> _lightQuery = default!;
    [Dependency] private EntityQuery<SunShadowCastComponent> _sunShadowQuery = default!;

    private static readonly EntProtoId LightPrototype = "KsPlanetWrapLight";
    private static readonly EntProtoId OccluderPrototype = "KsPlanetWrapOccluder";

    /// <summary>
    ///     How far from the eye, across the planet, a light is worth copying: the view plus a little.
    /// </summary>
    private const float RelevantRange = 48f;

    /// <summary>
    ///     How far each way from the eye occluders and sprites are looked for: the widest view, plus the reach of a
    ///         large light, whose shadows they cast.
    /// </summary>
    private const float ViewReach = 28f;

    /// <summary>
    ///     How many copies may be spawned in a frame. Walking up to a rocky edge wants hundreds of occluders at once;
    ///         the nearest come first and the rest over the next few frames.
    /// </summary>
    private const int MaxSpawnsPerFrame = 200;

    private enum CopyKind : byte
    {
        Light,
        Occluder,
    }

    private readonly Dictionary<(EntityUid Source, CopyKind Kind, Vector2 Shift), EntityUid> _copies = new();
    private readonly HashSet<(EntityUid Source, CopyKind Kind, Vector2 Shift)> _wanted = new();
    private readonly List<(EntityUid Source, CopyKind Kind, Vector2 Shift)> _stale = new();

    /// <summary>
    ///     The copies wanted this frame, gathered before any is spawned: a spawned copy is a light or occluder too, and
    ///         spawning one while going through them would change what is being gone through.
    /// </summary>
    private readonly List<(EntityUid Source, CopyKind Kind, Vector2 Position, Angle Rotation, Vector2 Shift)> _pending = new();

    private readonly List<(Vector2 Shift, Box2 Region)> _views = new();
    private readonly HashSet<Entity<OccluderComponent>> _foundOccluders = new();
    private readonly HashSet<Entity<SpriteComponent>> _foundSprites = new();

    /// <summary>
    ///     Sprites across an edge that hang over it, with the shift that brings them to where they hang over this side.
    /// </summary>
    public readonly List<(EntityUid Uid, Vector2 Shift)> Overhanging = new();

    /// <summary>
    ///     Orders <see cref="_pending"/> for <see cref="SpawnPending"/>: copies that exist already, then the rest by
    ///         distance from <see cref="_sortEye"/>.
    /// </summary>
    private Comparison<(EntityUid Source, CopyKind Kind, Vector2 Position, Angle Rotation, Vector2 Shift)> _spawnOrder = default!;

    private Vector2 _sortEye;

    public override void Initialize()
    {
        base.Initialize();

        _spawnOrder = (a, b) => SpawnPriority(a).CompareTo(SpawnPriority(b));

        _overlayManager.AddOverlay(new KsPlanetWrapSpriteOverlay());
    }

    public override void Shutdown()
    {
        base.Shutdown();

        _overlayManager.KsRemoveAndDisposeOverlay<KsPlanetWrapSpriteOverlay>();

        foreach (var copy in _copies.Values)
        {
            QueueDel(copy);
        }

        _copies.Clear();
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        _wanted.Clear();
        var eye = _eyeManager.CurrentEye;
        var mapId = eye.Position.MapId;

        if (mapId != MapId.Nullspace &&
            _planetQuery.TryComp(_map.GetMapOrInvalid(mapId), out var planet) &&
            planet.Wrap)
        {
            var centre = eye.Position.Position;
            CopyLights(planet, mapId, centre);
            CopyFarSide(planet, mapId, centre);
            SpawnPending(mapId, centre);
        }

        _pending.Clear();
        _stale.Clear();

        foreach (var (key, _) in _copies)
        {
            if (!_wanted.Contains(key))
                _stale.Add(key);
        }

        foreach (var key in _stale)
        {
            QueueDel(_copies[key]);
            _copies.Remove(key);
        }
    }

    private void CopyLights(KsPlanetComponent planet, MapId mapId, Vector2 eye)
    {
        var size = (Vector2) planet.Size;
        var half = size / 2f;
        var query = EntityQueryEnumerator<PointLightComponent, TransformComponent>();

        while (query.MoveNext(out var uid, out var light, out var xform))
        {
            if (!light.Enabled || light.ContainerOccluded || xform.MapID != mapId || _copyQuery.HasComp(uid))
                continue;

            // Where the engine draws it: the offset turns with the entity.
            var (worldPosition, worldRotation) = _transform.GetWorldPositionRotation(xform);
            var position = worldPosition + worldRotation.RotateVec(light.Offset);
            var reach = light.Radius;

            // Near an edge: its light runs over it.
            var shiftX = position.X + reach > half.X ? -size.X : position.X - reach < -half.X ? size.X : 0f;
            var shiftY = position.Y + reach > half.Y ? -size.Y : position.Y - reach < -half.Y ? size.Y : 0f;

            if (shiftX == 0f && shiftY == 0f)
                continue;

            // And near enough to the eye, across the planet, to be seen.
            if ((KsPlanetWrap.NearestImage(eye, position, size) - eye).Length() > RelevantRange + reach)
                continue;

            if (shiftX != 0f)
                _pending.Add((uid, CopyKind.Light, position, Angle.Zero, new Vector2(shiftX, 0f)));

            if (shiftY != 0f)
                _pending.Add((uid, CopyKind.Light, position, Angle.Zero, new Vector2(0f, shiftY)));

            if (shiftX != 0f && shiftY != 0f)
                _pending.Add((uid, CopyKind.Light, position, Angle.Zero, new Vector2(shiftX, shiftY)));
        }
    }

    /// <summary>
    ///     For every edge in reach of the eye, the occluders on the planet just across it, to be copied past this edge,
    ///         and those on this side between the eye and the edge, to be copied past the opposite one.
    /// </summary>
    private void CopyFarSide(KsPlanetComponent planet, MapId mapId, Vector2 eye)
    {
        var size = (Vector2) planet.Size;
        var half = size / 2f;
        var reach = Box2.CenteredAround(eye, new Vector2(ViewReach * 2f));
        KsPlanetWrap.ViewsAcross(size, reach, _views);

        foreach (var (shift, region) in _views)
        {
            // Where the part of the view past this edge lies on the planet, and the way back.
            var across = region.Translated(shift);
            var back = -shift;

            _foundOccluders.Clear();
            _lookup.GetEntitiesIntersecting(mapId, across, _foundOccluders);

            foreach (var (uid, occluder) in _foundOccluders)
            {
                if (!occluder.Enabled || _copyQuery.HasComp(uid))
                    continue;

                var (position, rotation) = _transform.GetWorldPositionRotation(uid);
                _pending.Add((uid, CopyKind.Occluder, position, rotation, back));
            }

            // The view past this edge is rendered from an eye across the planet, past the opposite edge, where the
            //      walls between this eye and this edge are not: they stand on this side. Copied there, they shade that
            //      view as they shade this side.
            var between = new Box2(
                shift.X < 0f ? MathF.Max(reach.Left, eye.X) : reach.Left,
                shift.Y < 0f ? MathF.Max(reach.Bottom, eye.Y) : reach.Bottom,
                shift.X > 0f ? MathF.Min(reach.Right, eye.X) : reach.Right,
                shift.Y > 0f ? MathF.Min(reach.Top, eye.Y) : reach.Top).Intersect(new Box2(-half, half));

            _foundOccluders.Clear();
            _lookup.GetEntitiesIntersecting(mapId, between, _foundOccluders);

            foreach (var (uid, occluder) in _foundOccluders)
            {
                if (!occluder.Enabled || _copyQuery.HasComp(uid))
                    continue;

                var (position, rotation) = _transform.GetWorldPositionRotation(uid);
                _pending.Add((uid, CopyKind.Occluder, position, rotation, shift));
            }
        }
    }

    /// <summary>
    ///     Fills <see cref="Overhanging"/> for <paramref name="eye"/>: what moves about just across an edge in view and
    ///         hangs over it. Done as the frame is drawn, with the eye it is drawn from, so a crossing never leaves a list
    ///         made for the side just left.
    /// </summary>
    /// <remarks>
    ///     Only what moves: a wall or rock never stands over an edge, though the lips it draws into the tiles around it
    ///         make its sprite look as if it does, and it is drawn whole by the view past the edge already.
    /// </remarks>
    public void GatherOverhanging(Robust.Shared.Graphics.IEye eye)
    {
        Overhanging.Clear();
        var mapId = eye.Position.MapId;

        if (mapId == MapId.Nullspace ||
            !_planetQuery.TryComp(_map.GetMapOrInvalid(mapId), out var planet) ||
            !planet.Wrap)
        {
            return;
        }

        var size = (Vector2) planet.Size;
        var half = size / 2f;
        KsPlanetWrap.ViewsAcross(size, Box2.CenteredAround(eye.Position.Position, new Vector2(ViewReach * 2f)), _views);

        foreach (var (shift, region) in _views)
        {
            _foundSprites.Clear();
            _lookup.GetEntitiesIntersecting(mapId, region.Translated(shift), _foundSprites, LookupFlags.Dynamic | LookupFlags.Sundries);

            foreach (var sprite in _foundSprites)
            {
                if (!sprite.Comp.Visible || _copyQuery.HasComp(sprite))
                    continue;

                var xform = Transform(sprite);

                if (xform.Anchored)
                    continue;

                var (position, rotation) = _transform.GetWorldPositionRotation(xform);
                var bounds = _sprites.CalculateBounds(sprite, position, rotation, eye.Rotation).CalcBoundingBox();

                if (bounds.Left < -half.X || bounds.Right > half.X || bounds.Bottom < -half.Y || bounds.Top > half.Y)
                    Overhanging.Add((sprite, -shift));
            }
        }
    }

    private void SpawnPending(MapId mapId, Vector2 eye)
    {
        // Those not yet copied, nearest the eye first, are the ones the spawn limit falls on. Sorted in place, with
        //      the eye in a field, so that nothing is allocated for it each frame.
        _sortEye = eye;
        _pending.Sort(_spawnOrder);
        var spawns = 0;

        foreach (var entry in _pending)
        {
            var key = (entry.Source, entry.Kind, entry.Shift);

            if (!_copies.TryGetValue(key, out var copy) || TerminatingOrDeleted(copy))
            {
                if (spawns >= MaxSpawnsPerFrame)
                    continue;

                spawns++;
                copy = Spawn(entry.Kind == CopyKind.Light ? LightPrototype : OccluderPrototype);
                EnsureComp<KsPlanetWrapCopyComponent>(copy).Source = entry.Source;
                // Placed by this system; left on, it would latch onto whatever grid it lands over.
                Transform(copy).GridTraversal = false;
                _copies[key] = copy;

                if (entry.Kind == CopyKind.Occluder && _occluderQuery.TryComp(entry.Source, out var source))
                    _occluders.SetPolygon(copy, source.Polygon.ToArray());

                if (_sunShadowQuery.TryComp(entry.Source, out var sunShadow))
                    EnsureComp<SunShadowCastComponent>(copy).Points = sunShadow.Points;
            }

            _wanted.Add(key);
            Place(copy, entry.Position + entry.Shift, entry.Rotation, mapId);

            if (entry.Kind == CopyKind.Light)
                MatchLight(entry.Source, copy);
            else
                _occluders.SetEnabled(copy, true);
        }
    }

    private float SpawnPriority((EntityUid Source, CopyKind Kind, Vector2 Position, Angle Rotation, Vector2 Shift) entry)
    {
        return _copies.ContainsKey((entry.Source, entry.Kind, entry.Shift)) ? -1f : (entry.Position + entry.Shift - _sortEye).LengthSquared();
    }

    private void Place(EntityUid copy, Vector2 target, Angle rotation, MapId mapId)
    {
        var xform = Transform(copy);

        if (xform.MapID != mapId || !_transform.GetWorldPosition(xform).EqualsApprox(target))
            _transform.SetMapCoordinates(copy, new MapCoordinates(target, mapId));

        if (!xform.LocalRotation.EqualsApprox(rotation))
            _transform.SetLocalRotation(copy, rotation);
    }

    private void MatchLight(EntityUid source, EntityUid copy)
    {
        if (!_lightQuery.TryComp(source, out var light) || !_lightQuery.TryComp(copy, out var copyLight))
            return;

        // Every one of these does nothing when the value has not moved.
        _pointLights.SetRadius(copy, light.Radius, copyLight);
        _pointLights.SetEnergy(copy, light.Energy, copyLight);
        _pointLights.SetColor(copy, light.Color, copyLight);
        _pointLights.SetSoftness(copy, light.Softness, copyLight);
        _pointLights.SetFalloff(copy, light.Falloff, copyLight);
        _pointLights.SetCurveFactor(copy, light.CurveFactor, copyLight);
        _pointLights.SetCastShadows(copy, light.CastShadows, copyLight);
        _pointLights.SetOffset(copy, Vector2.Zero, copyLight);
        _pointLights.SetEnabled(copy, true, copyLight);
    }
}
