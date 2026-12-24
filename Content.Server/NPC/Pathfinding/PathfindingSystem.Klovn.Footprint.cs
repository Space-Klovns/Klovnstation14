// KS14: added in this fork
using Content.Shared._KS14.NPC.Pathfinding;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Components;
using Content.Shared.NPC;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;

namespace Content.Server.NPC.Pathfinding;

/// <summary>
/// Which entities the navmesh counts on more tiles than the one their centre is on.
/// </summary>
public sealed partial class PathfindingSystem
{
    /// <summary>
    /// How far, in tiles, a hard fixture reaches past the tile its entity's centre is on before the entity counts on the
    /// tiles it reaches into too: a quarter of a tile, so a door's frame or a table's lip never does, and a wreck three
    /// tiles long does.
    /// </summary>
    public const float FootprintReachThreshold = 0.25f;

    [Dependency] private EntityQuery<KsNavmeshOwnTileOnlyComponent> _ownTileOnlyQuery = default!;
    [Dependency] private EntityQuery<MobStateComponent> _mobStateQuery = default!;
    [Dependency] private EntityQuery<InputMoverComponent> _inputMoverQuery = default!;
    [Dependency] private EntityQuery<ActiveNPCComponent> _activeNpcQuery = default!;

    /// <summary>
    /// Whether an entity counts on the tiles it reaches into besides the one its centre is on: a loose vehicle does, so a
    /// parked crew vehicle, three tiles long, blocks all three, where it used to block only the middle one and paths ran
    /// through both ends. So does any other body, anchored or loose, whose hard fixtures reach more than
    /// <see cref="FootprintReachThreshold"/> past the edge of a tile centred on it (a vehicle wreck): worked out from its fixtures, so a new
    /// big thing needs nothing marking. The point test decides which of a tile's points it covers. Not a mob, since a big
    /// NPC (a tank, its turret welded on) would wall itself in, its own body blocking every tile its path starts on, and
    /// not something marked <see cref="KsNavmeshOwnTileOnlyComponent"/>.
    /// </summary>
    private bool KsReachesOtherTiles(EntityUid uid, TransformComponent transformComponent)
    {
        if (!transformComponent.Anchored && _vehicleQuery.HasComponent(uid))
            return true;

        if (_ownTileOnlyQuery.HasComponent(uid) ||
            _mobStateQuery.HasComponent(uid) ||
            _inputMoverQuery.HasComponent(uid) ||
            _activeNpcQuery.HasComponent(uid) ||
            !_fixturesQuery.TryGetComponent(uid, out var fixturesComponent) ||
            !_mapGridQuery.TryGetComponent(transformComponent.ParentUid, out var mapGridComponent))
        {
            return false;
        }

        // How far the fixtures reach from the entity's own position, not past the tile it is on, so a closet that stands
        //      off-centre on its tile does not count for reaching over the edge: only a body bigger than a tile does.
        var reach = mapGridComponent.TileSize * (0.5f + FootprintReachThreshold);
        var localTransform = new Transform(transformComponent.LocalPosition, transformComponent.LocalRotation);
        var position = transformComponent.LocalPosition;

        foreach (var fixture in fixturesComponent.Fixtures.Values)
        {
            if (!fixture.Hard)
                continue;

            for (var childIndex = 0; childIndex < fixture.Shape.ChildCount; childIndex++)
            {
                var box = fixture.Shape.ComputeAABB(localTransform, childIndex);

                if (position.X - box.Left > reach ||
                    box.Right - position.X > reach ||
                    position.Y - box.Bottom > reach ||
                    box.Top - position.Y > reach)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Whether the navmesh counts an entity on tiles besides the one its centre is on (<see cref="KsReachesOtherTiles"/>),
    /// so that what walks in a straight line treats it as in the way too, loose as it may be.
    /// </summary>
    public bool KsBlocksOtherTiles(EntityUid uid)
    {
        return TryComp(uid, out TransformComponent? transformComponent) && KsReachesOtherTiles(uid, transformComponent);
    }

    /// <summary>
    /// Whether the navmesh counts an entity on tiles besides its own, and did not before the footprint rule (that is, it
    /// is no loose vehicle): the entities the rule changed. For the test that guards the station maps.
    /// </summary>
    public bool KsNewlyReachesOtherTiles(EntityUid uid)
    {
        if (!_fixturesQuery.TryGetComponent(uid, out var fixturesComponent) ||
            !IsBodyRelevant(fixturesComponent) ||
            !TryComp(uid, out TransformComponent? transformComponent))
        {
            return false;
        }

        return !(!transformComponent.Anchored && _vehicleQuery.HasComponent(uid)) &&
            KsReachesOtherTiles(uid, transformComponent);
    }
}
