using System.Numerics;
using Robust.Shared.Map.Components;
using Robust.Shared.Network;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.ConnectedFixture;

/// <summary>
///     Reshapes <see cref="KsConnectedFixtureComponent"/> fixtures when one is built, anchored, unanchored, removed or
///         turned: its own, and its neighbours', whose sides facing it join or part.
/// </summary>
/// <remarks>
///     The events that say so are raised in the middle of the engine's own work (a tile removed, a grid split, a move), where
///         the broadphase is not to be touched, so they only queue the entities, and <see cref="Update"/> reshapes them.
/// </summary>
public sealed partial class KsConnectedFixtureSystem : EntitySystem
{
    [Dependency] private INetManager _netManager = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedPhysicsSystem _physicsSystem = default!;

    [Dependency] private EntityQuery<KsConnectedFixtureComponent> _connectedQuery = default!;
    [Dependency] private EntityQuery<FixturesComponent> _fixturesQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;

    private static readonly Vector2i[] Neighbours = [new(-1, 0), new(1, 0), new(0, -1), new(0, 1)];

    // Waiting to be reshaped, and the batch being reshaped, so that nothing queued meanwhile is lost.
    private readonly HashSet<EntityUid> _pending = new();
    private readonly List<EntityUid> _draining = new();

    public override void Update(float frameTime)
    {
        if (_pending.Count == 0)
            return;

        _draining.AddRange(_pending);
        _pending.Clear();
        foreach (var uid in _draining)
        {
            if (_connectedQuery.TryComp(uid, out var connectedComponent))
                Refresh((uid, connectedComponent));
        }

        _draining.Clear();
    }

    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsConnectedFixtureComponent> entity, ref MapInitEvent args)
    {
        QueueAround(entity);
    }

    /// <summary>
    ///     Also how one that is deleted parts from its neighbours: it is detached, and so unanchored, while still on its
    ///         tile.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnAnchorStateChanged(Entity<KsConnectedFixtureComponent> entity, ref AnchorStateChangedEvent args)
    {
        QueueAround(entity);
    }

    [SubscribeLocalEvent]
    private void OnMove(Entity<KsConnectedFixtureComponent> entity, ref MoveEvent args)
    {
        if (!args.NewRotation.EqualsApprox(args.OldRotation) && !_netManager.IsClient)
            _pending.Add(entity.Owner);
    }

    /// <summary>
    ///     Queues <paramref name="entity"/> and whatever joins it on the four tiles beside it.
    /// </summary>
    private void QueueAround(Entity<KsConnectedFixtureComponent> entity)
    {
        if (_netManager.IsClient)
            return;

        _pending.Add(entity.Owner);

        var transformComponent = Transform(entity);
        if (transformComponent.GridUid is not { } gridUid ||
            TerminatingOrDeleted(gridUid) ||
            !_gridQuery.TryComp(gridUid, out var gridComponent))
        {
            return;
        }

        var tile = _mapSystem.TileIndicesFor(gridUid, gridComponent, transformComponent.Coordinates);
        foreach (var offset in Neighbours)
        {
            var anchoredEnumerator = _mapSystem.GetAnchoredEntitiesEnumerator(gridUid, gridComponent, tile + offset);
            while (anchoredEnumerator.MoveNext(out var neighbourUid))
            {
                if (neighbourUid != entity.Owner &&
                    _connectedQuery.TryComp(neighbourUid, out var neighbourComponent) &&
                    neighbourComponent.Key == entity.Comp.Key)
                {
                    _pending.Add(neighbourUid.Value);
                }
            }
        }
    }

    private void Refresh(Entity<KsConnectedFixtureComponent> entity)
    {
        if (TerminatingOrDeleted(entity))
            return;

        var transformComponent = Transform(entity);
        // A map being mapped keeps the prototype's fixtures: a reshaped one is written into its save. MapInit joins them.
        if (!_mapSystem.IsInitialized(transformComponent.MapUid) ||
            !_fixturesQuery.TryComp(entity, out var fixturesComponent) ||
            !fixturesComponent.Fixtures.TryGetValue(entity.Comp.Fixture, out var fixture) ||
            fixture.Shape is not PolygonShape polygon ||
            GetUnjoinedBounds(entity) is not { } bounds)
        {
            return;
        }

        // Only an anchored one joins; one torn from its tile (an explosion, the tile gone) goes back to its own shape.
        if (transformComponent.Anchored &&
            transformComponent.GridUid is { } gridUid &&
            _gridQuery.TryComp(gridUid, out var gridComponent))
        {
            var tile = _mapSystem.TileIndicesFor(gridUid, gridComponent, transformComponent.Coordinates);
            if (Joins(entity, (gridUid, gridComponent), tile + new Vector2i(-1, 0)))
                bounds.Left = -0.5f;
            if (Joins(entity, (gridUid, gridComponent), tile + new Vector2i(1, 0)))
                bounds.Right = 0.5f;
            if (Joins(entity, (gridUid, gridComponent), tile + new Vector2i(0, -1)))
                bounds.Bottom = -0.5f;
            if (Joins(entity, (gridUid, gridComponent), tile + new Vector2i(0, 1)))
                bounds.Top = 0.5f;
        }

        // From the grid's frame into the entity's own, which is turned by its rotation on the grid.
        var toLocal = -transformComponent.LocalRotation;
        var vertices = new[]
        {
            toLocal.RotateVec(bounds.BottomLeft),
            toLocal.RotateVec(bounds.BottomRight),
            toLocal.RotateVec(bounds.TopRight),
            toLocal.RotateVec(bounds.TopLeft),
        };

        if (SameVertices(polygon, vertices))
            return;

        _physicsSystem.SetVertices(entity, entity.Comp.Fixture, fixture, polygon, vertices, fixturesComponent);
    }

    /// <summary>
    ///     The bounds of <paramref name="entity"/>'s fixture in its prototype, if that is a polygon.
    /// </summary>
    private Box2? GetUnjoinedBounds(Entity<KsConnectedFixtureComponent> entity)
    {
        if (MetaData(entity).EntityPrototype is not { } prototype ||
            !prototype.TryComp<FixturesComponent>(out var prototypeFixtures, Factory) ||
            !prototypeFixtures.Fixtures.TryGetValue(entity.Comp.Fixture, out var prototypeFixture) ||
            prototypeFixture.Shape is not PolygonShape prototypePolygon ||
            prototypePolygon.VertexCount == 0)
        {
            return null;
        }

        var bounds = new Box2(prototypePolygon.Vertices[0], prototypePolygon.Vertices[0]);
        for (var i = 1; i < prototypePolygon.VertexCount; i++)
            bounds = bounds.ExtendToContain(prototypePolygon.Vertices[i]);

        return bounds;
    }

    private bool Joins(Entity<KsConnectedFixtureComponent> entity, Entity<MapGridComponent> grid, Vector2i tile)
    {
        var anchoredEnumerator = _mapSystem.GetAnchoredEntitiesEnumerator(grid.Owner, grid.Comp, tile);
        while (anchoredEnumerator.MoveNext(out var neighbourUid))
        {
            if (neighbourUid != entity.Owner &&
                _connectedQuery.TryComp(neighbourUid, out var neighbourComponent) &&
                neighbourComponent.Key == entity.Comp.Key)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Whether <paramref name="polygon"/> already has these corners, in whatever order it keeps them.
    /// </summary>
    private static bool SameVertices(PolygonShape polygon, Vector2[] vertices)
    {
        if (polygon.VertexCount != vertices.Length)
            return false;

        foreach (var vertex in vertices)
        {
            var found = false;
            for (var i = 0; i < polygon.VertexCount && !found; i++)
                found = polygon.Vertices[i].EqualsApprox(vertex, 0.0001);

            if (!found)
                return false;
        }

        return true;
    }
}
