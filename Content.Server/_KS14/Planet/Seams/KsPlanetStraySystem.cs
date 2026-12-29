using System.Numerics;
using Content.Shared._KS14.Planet;
using Robust.Shared.Player;

namespace Content.Server._KS14.Planet.Seams;

/// <summary>
///     A last resort for wrapping planets: puts anything found past an edge without having crossed a seam back at the
///         opposite one.
/// </summary>
public sealed partial class KsPlanetStraySystem : EntitySystem
{
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    [Dependency] private EntityQuery<KsPlanetDataComponent> _dataQuery = default!;
    [Dependency] private EntityQuery<KsPlanetMirrorEyeComponent> _mirrorQuery = default!;
    [Dependency] private EntityQuery<KsPlanetSeamProxyComponent> _proxyQuery = default!;

    /// <summary>
    ///     How far past an edge something has to be before it is put back: further than a seam could have let it get.
    /// </summary>
    private const float StrayMargin = 0.5f;

    /// <summary>
    ///     How far past an edge strays are looked for.
    /// </summary>
    private const float StraySearch = 64f;

    private readonly HashSet<EntityUid> _strays = new();

    /// <summary>
    ///     Puts back anything past an edge of a wrapping planet that got there without crossing a seam, by a
    ///         teleport or in a single step. What players are attached to is put back in <see cref="WrapPlayer"/>.
    /// </summary>
    public void WrapStrays(EntityUid planet)
    {
        if (!_dataQuery.TryComp(planet, out var data) || data.Terrain is not { Wrap: true } layout)
            return;

        var mapId = Transform(planet).MapID;
        var bounds = layout.Bounds;
        var outer = new Box2(bounds.BottomLeft, bounds.TopRight).Enlarged(StraySearch);

        _strays.Clear();
        _lookup.GetEntitiesIntersecting(mapId, new Box2(outer.Left, outer.Bottom, outer.Right, bounds.Bottom), _strays, LookupFlags.Dynamic | LookupFlags.Sundries);
        _lookup.GetEntitiesIntersecting(mapId, new Box2(outer.Left, bounds.Top, outer.Right, outer.Top), _strays, LookupFlags.Dynamic | LookupFlags.Sundries);
        _lookup.GetEntitiesIntersecting(mapId, new Box2(outer.Left, bounds.Bottom, bounds.Left, bounds.Top), _strays, LookupFlags.Dynamic | LookupFlags.Sundries);
        _lookup.GetEntitiesIntersecting(mapId, new Box2(bounds.Right, bounds.Bottom, outer.Right, bounds.Top), _strays, LookupFlags.Dynamic | LookupFlags.Sundries);

        foreach (var uid in _strays)
        {
            WrapStray(planet, layout, uid);
        }
    }

    /// <summary>
    ///     Puts a player past an edge back. A ghost above all: no seam carries it, and as it streams nothing in, the
    ///         planet need not be among the active ones whose strays are looked for.
    /// </summary>
    public void WrapPlayer(ICommonSession session)
    {
        if (session.AttachedEntity is { } attached &&
            EntityManager.TransformQuery.TryComp(attached, out var xform) &&
            _dataQuery.TryComp(xform.MapUid, out var data) &&
            data.Terrain is { Wrap: true } layout)
        {
            WrapStray(xform.MapUid.Value, layout, attached);
        }
    }

    /// <summary>
    ///     Puts something loose on a wrapping planet back at the opposite edge if it is past one.
    /// </summary>
    private void WrapStray(EntityUid planet, KsPlanetTerrain layout, EntityUid uid)
    {
        if (_proxyQuery.HasComp(uid) ||
            _mirrorQuery.HasComp(uid) ||
            !EntityManager.TransformQuery.TryComp(uid, out var xform) ||
            xform.Anchored ||
            xform.ParentUid != planet)
        {
            return;
        }

        var bounds = layout.Bounds;
        var position = _transform.GetWorldPosition(xform);
        var x = position.X;
        var y = position.Y;

        if (x < bounds.Left - StrayMargin || x > bounds.Right + StrayMargin)
            x = bounds.Left + KsPlanetWrap.Mod(x - bounds.Left, layout.Width);

        if (y < bounds.Bottom - StrayMargin || y > bounds.Top + StrayMargin)
            y = bounds.Bottom + KsPlanetWrap.Mod(y - bounds.Bottom, layout.Height);

        if (x != position.X || y != position.Y)
            _transform.SetWorldPosition((uid, xform), new Vector2(x, y));
    }
}
