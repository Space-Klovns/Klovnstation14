using System.Numerics;
using Robust.Shared.Map.Components;
using Robust.Shared.Network;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Physics.Systems;

namespace Content.Shared._KS14.ConnectedFixture;

/// <summary>
///     Reshapes <see cref="KsConnectedFixtureComponent"/> fixtures when one is built, anchored, unanchored, removed or
///         turned: its own, and its neighbours', whose sides facing it join or part.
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

    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsConnectedFixtureComponent> entity, ref MapInitEvent args)
    {
        RefreshAround(entity);
    }

    /// <summary>
    ///     Also how one that is deleted parts from its neighbours: it is detached, and so unanchored, while still on its
    ///         tile.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnAnchorStateChanged(Entity<KsConnectedFixtureComponent> entity, ref AnchorStateChangedEvent args)
    {
        RefreshAround(entity);
    }

    [SubscribeLocalEvent]
    private void OnMove(Entity<KsConnectedFixtureComponent> entity, ref MoveEvent args)
    {
        if (!args.NewRotation.EqualsApprox(args.OldRotation))
            Refresh(entity);
    }

    /// <summary>
    ///     Refreshes <paramref name="entity"/>, if it is anchored, and whatever joins it on the four tiles beside it.
    /// </summary>
    private void RefreshAround(Entity<KsConnectedFixtureComponent> entity)
    {
        if (_netManager.IsClient)
            return;

        var transformComponent = Transform(entity);
        if (transformComponent.GridUid is not { } gridUid ||
            TerminatingOrDeleted(gridUid) ||
            !_gridQuery.TryComp(gridUid, out var gridComponent))
        {
            return;
        }

        Refresh(entity);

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
                    Refresh((neighbourUid.Value, neighbourComponent));
                }
            }
        }
    }

    private void Refresh(Entity<KsConnectedFixtureComponent> entity)
    {
        if (_netManager.IsClient || TerminatingOrDeleted(entity))
            return;

        var transformComponent = Transform(entity);
        if (!transformComponent.Anchored ||
            transformComponent.GridUid is not { } gridUid ||
            !_gridQuery.TryComp(gridUid, out var gridComponent) ||
            !_fixturesQuery.TryComp(entity, out var fixturesComponent) ||
            !fixturesComponent.Fixtures.TryGetValue(entity.Comp.Fixture, out var fixture) ||
            fixture.Shape is not PolygonShape polygon)
        {
            return;
        }

        var tile = _mapSystem.TileIndicesFor(gridUid, gridComponent, transformComponent.Coordinates);
        var bounds = entity.Comp.Bounds;
        if (Joins(entity, (gridUid, gridComponent), tile + new Vector2i(-1, 0)))
            bounds.Left = -0.5f;
        if (Joins(entity, (gridUid, gridComponent), tile + new Vector2i(1, 0)))
            bounds.Right = 0.5f;
        if (Joins(entity, (gridUid, gridComponent), tile + new Vector2i(0, -1)))
            bounds.Bottom = -0.5f;
        if (Joins(entity, (gridUid, gridComponent), tile + new Vector2i(0, 1)))
            bounds.Top = 0.5f;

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
