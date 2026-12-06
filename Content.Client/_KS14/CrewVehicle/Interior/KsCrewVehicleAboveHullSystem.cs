using Content.Client._KS14.Graphics;
using System.Numerics;
using Content.Shared._KS14.CrewVehicle.Interior;
using Content.Shared._KS14.CrewVehicle.Mounts;
using Robust.Client.ComponentTrees;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.ComponentTrees;
using Robust.Shared.Map;
using Robust.Shared.Physics;

namespace Content.Client._KS14.CrewVehicle.Interior;

/// <summary>
///     One sprite outside a crew vehicle that draws above its hull, where and in what order it is drawn.
/// </summary>
/// <param name="ViewBottom">
///     The lowest point of its sprite on screen, in the eye's view frame: lower draws later, as the engine y-sorts.
/// </param>
public readonly record struct KsCrewVehicleAboveHullSprite(
    Entity<SpriteComponent> Sprite,
    Vector2 WorldPosition,
    Angle WorldRotation,
    float ViewBottom);

/// <summary>
///     Seen from inside a crew vehicle, the world outside is the backdrop and the cabin is drawn over it, so whatever
///         outside draws above the hull (riders on the roof, the roof gun, someone in front of it) ends up under the
///         cabin. This finds those, for <see cref="KsCrewVehicleAboveHullOverlay"/> to draw again over the cabin, see
///         through, and to hide in the backdrop meanwhile.
/// </summary>
/// <remarks>
///     The <c>ScalingViewport</c> brackets its backdrop with <see cref="BeginBackdrop"/> and <see cref="EndBackdrop"/>,
///         and the interior pass follows straight after, so one viewport's state at a time is enough, as for
///         <see cref="KsCrewVehicleInteriorLightSystem"/>. Hidden sprites are hidden by colour, as
///         <c>ESWallMountVisibilityOverlay</c> hides wallmounts: the sprite tree only picks up a change of visibility
///         on its next update, while the colour is read as each sprite is drawn. Every one is given its colour back
///         when the backdrop ends, before anything else draws.
/// </remarks>
public sealed partial class KsCrewVehicleAboveHullSystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlayManager = default!;
    [Dependency] private SpriteSystem _spriteSystem = default!;
    [Dependency] private SpriteTreeSystem _spriteTreeSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    [Dependency] private EntityQuery<SpriteComponent> _spriteQuery = default!;
    [Dependency] private EntityQuery<KsCrewVehicleInteriorComponent> _interiorQuery = default!;
    [Dependency] private EntityQuery<KsCrewVehicleWeaponComponent> _weaponQuery = default!;

    private List<(EntityUid Uid, SpriteTreeComponent Comp)> _trees = new();
    private List<Entity<SpriteComponent, TransformComponent>> _candidates = new();
    private readonly List<(Entity<SpriteComponent> Sprite, Color Color)> _hidden = new();

    private static readonly Comparison<KsCrewVehicleAboveHullSprite> DrawOrder = static (a, b) => Compare(
        a.Sprite.Comp, a.ViewBottom, a.Sprite.Owner,
        b.Sprite.Comp, b.ViewBottom, b.Sprite.Owner);

    private IClydeViewport? _viewport;
    private EntityUid _hullUid;
    private MapId _backdropMapId;
    private MapId _interiorMapId;
    private float _alpha;
    private bool _inBackdrop;
    private Texture? _capture;

    public override void Initialize()
    {
        base.Initialize();

        _overlayManager.AddOverlay(new KsCrewVehicleAboveHullOverlay());
    }

    public override void Shutdown()
    {
        base.Shutdown();

        RestoreHidden();
        Forget();
        _overlayManager.KsRemoveAndDisposeOverlay<KsCrewVehicleAboveHullOverlay>(); // disposed too, or its render targets outlive the connection
    }

    /// <summary>
    ///     A viewport is about to draw the backdrop of this interior, on the vehicle's map.
    /// </summary>
    public void BeginBackdrop(IClydeViewport viewport, Entity<KsCrewVehicleInteriorMapComponent> interiorMap, MapId backdropMapId)
    {
        RestoreHidden();
        Forget();

        var vehicleUid = interiorMap.Comp.Vehicle;
        var alpha = _interiorQuery.CompOrNull(vehicleUid)?.AboveHullAlpha ?? 0f;
        if (alpha <= 0f || !_spriteQuery.HasComp(vehicleUid))
            return;

        _viewport = viewport;
        _hullUid = vehicleUid;
        _backdropMapId = backdropMapId;
        _interiorMapId = Transform(interiorMap.Owner).MapID;
        _alpha = MathF.Min(alpha, 1f);
        _inBackdrop = true;
    }

    /// <summary>
    ///     The backdrop is drawn: everything hidden in it is shown again, and what was captured waits for the interior
    ///         pass.
    /// </summary>
    public void EndBackdrop()
    {
        _inBackdrop = false;
        RestoreHidden();
    }

    /// <summary>
    ///     Forgets a viewport's capture from an earlier frame, leaving another viewport's alone.
    /// </summary>
    public void ClearCapture(IClydeViewport viewport)
    {
        if (_viewport == viewport)
            Forget();
    }

    /// <summary>
    ///     Whether the overlay has anything to do in a pass of this viewport.
    /// </summary>
    public bool IsActive(IClydeViewport viewport)
    {
        return _viewport == viewport;
    }

    /// <summary>
    ///     The hull whose above-hull sprites a pass of this viewport and map captures: only a pass of the backdrop, on
    ///         the vehicle's map.
    /// </summary>
    public bool TryGetBackdropPass(IClydeViewport viewport, MapId mapId, out EntityUid hullUid)
    {
        hullUid = _hullUid;
        return _inBackdrop && _viewport == viewport && mapId == _backdropMapId;
    }

    /// <summary>
    ///     What the backdrop captured, for the pass of the interior map in the same viewport.
    /// </summary>
    public bool TryGetCapture(IClydeViewport viewport, MapId mapId, out Texture capture, out float alpha)
    {
        capture = _capture!;
        alpha = _alpha;
        return !_inBackdrop && _capture != null && _viewport == viewport && mapId == _interiorMapId;
    }

    public void SetCapture(Texture? capture)
    {
        _capture = capture;
    }

    /// <summary>
    ///     Hides the sprites for the rest of the backdrop.
    /// </summary>
    public void Hide(List<KsCrewVehicleAboveHullSprite> sprites)
    {
        foreach (var sprite in sprites)
        {
            var color = sprite.Sprite.Comp.Color;
            _hidden.Add((sprite.Sprite, color));
            _spriteSystem.SetColor(sprite.Sprite.AsNullable(), color.WithAlpha(0f));
        }
    }

    /// <summary>
    ///     Gives every hidden sprite its own colour back.
    /// </summary>
    public void RestoreHidden()
    {
        foreach (var (sprite, color) in _hidden)
        {
            if (!sprite.Comp.Deleted)
                _spriteSystem.SetColor(sprite.AsNullable(), color);
        }

        _hidden.Clear();
    }

    /// <summary>
    ///     Every sprite on the hull's map that overlaps its sprite and draws above it, in the order the engine would draw
    ///         them, for an eye turned by <paramref name="eyeRotation"/>. Not the hull's own weapons, unless they ask to be
    ///         (<see cref="KsCrewVehicleWeaponComponent.DrawnOverCabin"/>).
    /// </summary>
    /// <remarks>
    ///     Candidates come from the sprite tree the renderer itself draws from, by the bounding box of the hull's turned
    ///         sprite and approximately (the tree's fattened boxes); each is then kept only if its own sprite overlaps the
    ///         hull's turned one. What is captured skips the FOV, so whatever is merely near the hull must not be. Above
    ///         means sorting after the hull as the engine sorts sprites: by draw depth, then render order, then how low on
    ///         screen, then uid.
    /// </remarks>
    public void CollectAboveHull(EntityUid hullUid, MapId mapId, Angle eyeRotation, List<KsCrewVehicleAboveHullSprite> results)
    {
        results.Clear();

        if (!_spriteQuery.TryComp(hullUid, out var hullSpriteComponent) ||
            !hullSpriteComponent.Visible ||
            !EntityManager.TransformQuery.TryComp(hullUid, out var hullTransformComponent) ||
            hullTransformComponent.MapID != mapId)
            return;

        var hullSprite = new Entity<SpriteComponent>(hullUid, hullSpriteComponent);
        var (hullPosition, hullRotation) = _transformSystem.GetWorldPositionRotation(hullTransformComponent);
        var hullBounds = _spriteSystem.CalculateBounds(hullSprite, hullPosition, hullRotation, eyeRotation);
        var hullViewBottom = GetViewBottom(hullBounds, eyeRotation);
        var queryBounds = hullBounds.CalcBoundingBox();

        _trees.Clear();
        _spriteTreeSystem.GetIntersectingTrees(mapId, queryBounds, ref _trees);
        _candidates.Clear();
        foreach (var (treeUid, treeComponent) in _trees)
        {
            var treeBounds = _transformSystem.GetInvWorldMatrix(treeUid).TransformBox(queryBounds);
            treeComponent.Tree.QueryAabb(ref _candidates,
                static (ref List<Entity<SpriteComponent, TransformComponent>> state, in ComponentTreeEntry<SpriteComponent> value) =>
                {
                    state.Add(value);
                    return true;
                },
                treeBounds,
                approx: true);
        }

        var hullDrawDepth = hullSpriteComponent.DrawDepth;
        foreach (var candidate in _candidates)
        {
            var spriteComponent = candidate.Comp1;

            // Cheapest first: most of what overlaps a hull is the floor and what lies on it.
            if (spriteComponent.DrawDepth < hullDrawDepth ||
                candidate.Owner == hullUid ||
                spriteComponent.Color.A <= 0f)
                continue;

            var (worldPosition, worldRotation) = _transformSystem.GetWorldPositionRotation(candidate.Comp2);
            var sprite = new Entity<SpriteComponent>(candidate.Owner, spriteComponent);
            var candidateBounds = _spriteSystem.CalculateBounds(sprite, worldPosition, worldRotation, eyeRotation);
            var viewBottom = GetViewBottom(candidateBounds, eyeRotation);

            if (Compare(spriteComponent, viewBottom, candidate.Owner, hullSpriteComponent, hullViewBottom, hullUid) <= 0 ||
                !Overlaps(candidateBounds, hullBounds) ||
                _weaponQuery.TryComp(candidate.Owner, out var weaponComponent) &&
                weaponComponent.Vehicle == hullUid &&
                !weaponComponent.DrawnOverCabin)
                continue;

            results.Add(new KsCrewVehicleAboveHullSprite(sprite, worldPosition, worldRotation, viewBottom));
        }

        _candidates.Clear();
        results.Sort(DrawOrder);
    }

    /// <summary>
    ///     The engine's sprite order (<c>Clyde.SpriteSortItem</c>): negative when <paramref name="a"/> draws first.
    /// </summary>
    private static int Compare(
        SpriteComponent a, float aViewBottom, EntityUid aUid,
        SpriteComponent b, float bViewBottom, EntityUid bUid)
    {
        var cmp = a.DrawDepth.CompareTo(b.DrawDepth);
        if (cmp != 0)
            return cmp;

        cmp = a.RenderOrder.CompareTo(b.RenderOrder);
        if (cmp != 0)
            return cmp;

        // Lower on screen draws later; the view frame's y is up.
        cmp = bViewBottom.CompareTo(aViewBottom);
        if (cmp != 0)
            return cmp;

        return aUid.CompareTo(bUid);
    }

    /// <summary>
    ///     Whether two turned boxes overlap, by separating axes: each box's two edge directions. The bounding boxes the
    ///         tree is queried with take in a turned hull's empty corners, as far again as its width at 45°.
    /// </summary>
    private static bool Overlaps(Box2Rotated a, Box2Rotated b)
    {
        return !IsSeparatedAlong(a, b, a.Rotation.ToVec()) &&
               !IsSeparatedAlong(a, b, a.Rotation.RotateVec(Vector2.UnitY)) &&
               !IsSeparatedAlong(a, b, b.Rotation.ToVec()) &&
               !IsSeparatedAlong(a, b, b.Rotation.RotateVec(Vector2.UnitY));
    }

    private static bool IsSeparatedAlong(Box2Rotated a, Box2Rotated b, Vector2 axis)
    {
        var (aMin, aMax) = Project(a, axis);
        var (bMin, bMax) = Project(b, axis);
        return aMax < bMin || bMax < aMin;
    }

    private static (float Min, float Max) Project(Box2Rotated box, Vector2 axis)
    {
        box.GetCorners(out var bottomLeft, out var bottomRight, out var topRight, out var topLeft);
        var p0 = Vector2.Dot(bottomLeft, axis);
        var p1 = Vector2.Dot(bottomRight, axis);
        var p2 = Vector2.Dot(topRight, axis);
        var p3 = Vector2.Dot(topLeft, axis);
        return (MathF.Min(MathF.Min(p0, p1), MathF.Min(p2, p3)), MathF.Max(MathF.Max(p0, p1), MathF.Max(p2, p3)));
    }

    /// <summary>
    ///     The lowest point of a world-space box, in the view frame of an eye turned by <paramref name="eyeRotation"/>.
    /// </summary>
    private static float GetViewBottom(Box2Rotated worldBounds, Angle eyeRotation)
    {
        worldBounds.GetCorners(out var bottomLeft, out var bottomRight, out var topRight, out var topLeft);
        return MathF.Min(
            MathF.Min(eyeRotation.RotateVec(bottomLeft).Y, eyeRotation.RotateVec(bottomRight).Y),
            MathF.Min(eyeRotation.RotateVec(topRight).Y, eyeRotation.RotateVec(topLeft).Y));
    }

    private void Forget()
    {
        _viewport = null;
        _hullUid = EntityUid.Invalid;
        _backdropMapId = MapId.Nullspace;
        _interiorMapId = MapId.Nullspace;
        _inBackdrop = false;
        _capture = null;
    }
}
