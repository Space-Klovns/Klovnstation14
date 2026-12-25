using System.Numerics;
using Content.Shared._KS14.Planet;
using Content.Shared.Teleportation.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Physics.Events;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Planet;

/// <summary>
///     The edges of a planet that wraps around: portal seams that carry whoever crosses to the opposite edge,
///         stand-ins for whatever is solid along the far edge so that it can be bumped into across the seam, and a
///         last resort that puts back anything found past an edge without having crossed a seam.
/// </summary>
/// <remarks>
///     Seams and stand-ins only exist along streamed chunks, so a planet nobody is on has none.
/// </remarks>
public sealed partial class KsPlanetSystem
{
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private FixtureSystem _fixtures = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private LinkedEntitySystem _links = default!;

    [Dependency] private EntityQuery<FixturesComponent> _fixturesQuery = default!;
    [Dependency] private EntityQuery<KsPlanetMirrorEyeComponent> _mirrorQuery = default!;
    [Dependency] private EntityQuery<KsPlanetSeamProxyComponent> _proxyQuery = default!;

    private static readonly EntProtoId SeamPrototype = "KsPlanetSeam";
    private static readonly EntProtoId ProxyPrototype = "KsPlanetSeamProxy";

    /// <summary>
    ///     Tiles from an edge within which solid things get a stand-in past the opposite edge.
    /// </summary>
    private const int ProxyBand = 2;

    /// <summary>
    ///     How far past an edge something has to be before it is put back: further than a seam could have let it get.
    /// </summary>
    private const float StrayMargin = 0.5f;

    /// <summary>
    ///     How far past an edge strays are looked for.
    /// </summary>
    private const float StraySearch = 64f;

    private readonly HashSet<EntityUid> _strays = new();

    #region Seams

    /// <summary>
    ///     Every seam along an edge chunk: one doorway on each of the two edges it joins, linked to the other.
    /// </summary>
    /// <returns>Keys: (0, column) for the south and north edges, (1, row) for the west and east.</returns>
    private static IEnumerable<Vector2i> SeamsOf(KsPlanetTerrain layout, Vector2i chunk)
    {
        var bounds = layout.Bounds;
        var origin = chunk * ChunkSize;

        if (origin.Y == bounds.Bottom || origin.Y + ChunkSize == bounds.Top)
            yield return new Vector2i(0, chunk.X);

        if (origin.X == bounds.Left || origin.X + ChunkSize == bounds.Right)
            yield return new Vector2i(1, chunk.Y);
    }

    /// <summary>
    ///     The two chunks a seam joins.
    /// </summary>
    private static (Vector2i First, Vector2i Second) ChunksOf(KsPlanetTerrain layout, Vector2i seam)
    {
        var bounds = layout.Bounds;

        return seam.X == 0
            ? (new Vector2i(seam.Y, bounds.Bottom / ChunkSize), new Vector2i(seam.Y, bounds.Top / ChunkSize - 1))
            : (new Vector2i(bounds.Left / ChunkSize, seam.Y), new Vector2i(bounds.Right / ChunkSize - 1, seam.Y));
    }

    private void OnWrapChunkLoaded(Entity<KsPlanetDataComponent, MapGridComponent> planet, KsPlanetTerrain layout, Vector2i chunk)
    {
        if (!layout.Wrap)
            return;

        foreach (var seam in SeamsOf(layout, chunk))
        {
            if (!planet.Comp1.Seams.ContainsKey(seam))
                planet.Comp1.Seams[seam] = SpawnSeam(planet, layout, seam);
        }

        // What the chunk just put down near an edge gets its stand-in.
        var origin = chunk * ChunkSize;

        for (var y = 0; y < ChunkSize; y++)
        {
            for (var x = 0; x < ChunkSize; x++)
            {
                var indices = origin + new Vector2i(x, y);

                if (!NearEdge(layout, indices))
                    continue;

                var anchored = _map.GetAnchoredEntitiesEnumerator(planet, planet.Comp2, indices);

                while (anchored.MoveNext(out var uid))
                {
                    if (!planet.Comp1.Proxies.ContainsKey(uid.Value))
                        UpdateProxies(planet, layout, uid.Value);
                }
            }
        }
    }

    private void OnWrapChunkUnloaded(Entity<KsPlanetDataComponent> planet, KsPlanetTerrain layout, Vector2i chunk)
    {
        if (!layout.Wrap)
            return;

        foreach (var seam in SeamsOf(layout, chunk))
        {
            var (first, second) = ChunksOf(layout, seam);

            if (planet.Comp.Loaded.ContainsKey(first) || planet.Comp.Loaded.ContainsKey(second))
                continue;

            if (!planet.Comp.Seams.Remove(seam, out var pair))
                continue;

            QueueDel(pair.A);
            QueueDel(pair.B);
        }
    }

    /// <summary>
    ///     A pair of doorways on opposite edges, at rotation 0 or a quarter turn, so the crossing is a plain shift by
    ///         the planet's size.
    /// </summary>
    private (EntityUid A, EntityUid B) SpawnSeam(EntityUid planet, KsPlanetTerrain layout, Vector2i seam)
    {
        var bounds = layout.Bounds;
        var along = seam.Y * ChunkSize + ChunkSize / 2f;

        var (first, second, rotation) = seam.X == 0
            ? (new Vector2(along, bounds.Bottom), new Vector2(along, bounds.Top), Angle.Zero)
            : (new Vector2(bounds.Left, along), new Vector2(bounds.Right, along), Angle.FromDegrees(90));

        var a = Spawn(SeamPrototype, new EntityCoordinates(planet, first));
        var b = Spawn(SeamPrototype, new EntityCoordinates(planet, second));
        _transform.SetLocalRotation(a, rotation);
        _transform.SetLocalRotation(b, rotation);
        _links.TryLink(a, b);
        return (a, b);
    }

    #endregion

    #region Stand-ins

    private static bool NearEdge(KsPlanetTerrain layout, Vector2i indices)
    {
        var bounds = layout.Bounds;

        return indices.X < bounds.Left + ProxyBand || indices.X >= bounds.Right - ProxyBand ||
               indices.Y < bounds.Bottom + ProxyBand || indices.Y >= bounds.Top - ProxyBand;
    }

    /// <summary>
    ///     Where stand-ins for something at this tile go: shifted across each edge it is near, and across both at a
    ///         corner.
    /// </summary>
    private static IEnumerable<Vector2> ShiftsFor(KsPlanetTerrain layout, Vector2i indices)
    {
        var bounds = layout.Bounds;
        var x = indices.X < bounds.Left + ProxyBand ? layout.Width : indices.X >= bounds.Right - ProxyBand ? -layout.Width : 0;
        var y = indices.Y < bounds.Bottom + ProxyBand ? layout.Height : indices.Y >= bounds.Top - ProxyBand ? -layout.Height : 0;

        if (x != 0)
            yield return new Vector2(x, 0);

        if (y != 0)
            yield return new Vector2(0, y);

        if (x != 0 && y != 0)
            yield return new Vector2(x, y);
    }

    [SubscribeLocalEvent]
    private void OnAnchorStateChanged(ref AnchorStateChangedEvent args)
    {
        if (_proxyQuery.HasComp(args.Entity) ||
            args.Transform.GridUid is not { } gridUid ||
            !_dataQuery.TryComp(gridUid, out var data) ||
            data.Terrain is not { Wrap: true } layout)
        {
            return;
        }

        if (!args.Anchored || args.Detaching)
        {
            RemoveProxies(data, args.Entity);
            return;
        }

        if (_gridQuery.TryComp(gridUid, out var grid))
            UpdateProxies((gridUid, data, grid), layout, args.Entity);
    }

    /// <summary>
    ///     Gives an anchored entity near an edge a stand-in past each opposite edge, made of its hard fixtures, or takes
    ///         them away if it has none.
    /// </summary>
    private void UpdateProxies(Entity<KsPlanetDataComponent, MapGridComponent> planet, KsPlanetTerrain layout, EntityUid source)
    {
        RemoveProxies(planet.Comp1, source);

        if (!EntityManager.TransformQuery.TryComp(source, out var xform) ||
            !xform.Anchored ||
            !_fixturesQuery.TryComp(source, out var fixtures))
        {
            return;
        }

        var hasHard = false;

        foreach (var fixture in fixtures.Fixtures.Values)
        {
            hasHard |= fixture.Hard;
        }

        if (!hasHard)
            return;

        var indices = _map.LocalToTile(planet, planet.Comp2, xform.Coordinates);

        if (!NearEdge(layout, indices))
            return;

        var (position, rotation) = _transform.GetWorldPositionRotation(xform);
        var collides = _physicsQuery.TryComp(source, out var body) && body.CanCollide;
        var proxies = new List<EntityUid>();

        foreach (var shift in ShiftsFor(layout, indices))
        {
            proxies.Add(SpawnProxy(planet, (source, fixtures), position + shift, rotation, collides));
        }

        planet.Comp1.Proxies[source] = proxies;
    }

    private EntityUid SpawnProxy(EntityUid planet, Entity<FixturesComponent> source, Vector2 position, Angle rotation, bool collides)
    {
        var proxy = Spawn(ProxyPrototype, new EntityCoordinates(planet, position));
        _transform.SetLocalRotation(proxy, rotation);
        EnsureComp<KsPlanetSeamProxyComponent>(proxy).Source = source;

        foreach (var (id, fixture) in source.Comp.Fixtures)
        {
            if (!fixture.Hard)
                continue;

            _fixtures.TryCreateFixture(proxy,
                _serialization.CreateCopy(fixture.Shape, notNullableOverride: true),
                id,
                density: fixture.Density,
                hard: true,
                collisionLayer: fixture.CollisionLayer,
                collisionMask: fixture.CollisionMask,
                friction: fixture.Friction,
                restitution: fixture.Restitution);
        }

        // Spawned with no fixtures, so collision starts off. An open door's stays off.
        if (collides)
            _physics.SetCanCollide(proxy, true);

        return proxy;
    }

    /// <summary>
    ///     A door near an edge that opens or shuts takes its stand-ins with it. Raised for every body there is, so anything
    ///         not on a planet with stand-ins is turned away first.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnCollisionChange(ref CollisionChangeEvent args)
    {
        if (!EntityManager.TransformQuery.TryComp(args.BodyUid, out var xform) ||
            !_dataQuery.TryComp(xform.GridUid, out var data) ||
            !data.Proxies.TryGetValue(args.BodyUid, out var proxies))
        {
            return;
        }

        foreach (var proxy in proxies)
        {
            if (!TerminatingOrDeleted(proxy))
                _physics.SetCanCollide(proxy, args.CanCollide);
        }
    }

    private void RemoveProxies(KsPlanetDataComponent data, EntityUid source)
    {
        if (!data.Proxies.Remove(source, out var proxies))
            return;

        foreach (var proxy in proxies)
        {
            QueueDel(proxy);
        }
    }

    #endregion

    #region Strays

    /// <summary>
    ///     Puts back anything past an edge of a streamed wrapping planet that got there without crossing a seam, by a
    ///         teleport or in a single step. What players are attached to is put back in <see cref="UpdateMirrorEyes()"/>.
    /// </summary>
    private void WrapStrays()
    {
        foreach (var planet in _active)
        {
            if (!_dataQuery.TryComp(planet, out var data) || data.Terrain is not { Wrap: true } layout)
                continue;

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
            x = bounds.Left + PositiveMod(x - bounds.Left, layout.Width);

        if (y < bounds.Bottom - StrayMargin || y > bounds.Top + StrayMargin)
            y = bounds.Bottom + PositiveMod(y - bounds.Bottom, layout.Height);

        if (x != position.X || y != position.Y)
            _transform.SetWorldPosition((uid, xform), new Vector2(x, y));
    }

    private static float PositiveMod(float value, float size)
    {
        var mod = value % size;
        return mod < 0f ? mod + size : mod;
    }

    #endregion
}
