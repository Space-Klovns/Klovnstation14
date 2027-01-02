using System.Numerics;
using Content.Shared._KS14.Atmos.HazeEdges;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Graphics;
using Robust.Shared.Map.Components;

namespace Content.Client._KS14.Atmos.HazeSight;

/// <summary>
///     Knows from where haze on a grid is seen, so that a wall doesn't give away the haze behind it.
/// </summary>
public sealed partial class KsHazeSightSystem : EntitySystem
{
    [Dependency] private ILightManager _lightManager = default!;
    [Dependency] private MapSystem _mapSystem = default!;
    [Dependency] private TransformSystem _transformSystem = default!;
    [Dependency] private EntityQuery<MapComponent> _mapQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;
    [Dependency] private EntityQuery<OccluderComponent> _occluderQuery = default!;

    [Dependency] private EntityQuery<KsHazeEdgesComponent> _edgesQuery = default!;

    /// <summary>
    ///     One for each grid and place it is looked at from. The first <see cref="_sightCount"/> are of this frame, as all that is drawn in it
    ///         shares them; the others are kept for the next.
    /// </summary>
    private readonly List<KsHazeSight> _sights = new();

    private int _sightCount;

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        _sightCount = 0;
    }

    /// <param name="eye">Of the viewport that is being drawn, which isn't always the player's.</param>
    /// <returns>Null when nothing is hidden from that eye. Only good for this frame.</returns>
    public KsHazeSight? Get(IEye? eye, EntityUid gridUid)
    {
        if (eye == null || !HasFov(eye) || !_gridQuery.TryComp(gridUid, out var gridComponent))
            return null;

        var position = Vector2.Transform(eye.Position.Position, _transformSystem.GetInvWorldMatrix(gridUid));
        for (var i = 0; i < _sightCount; i++)
        {
            if (_sights[i].GridUid == gridUid && _sights[i].Position == position)
                return _sights[i];
        }

        if (_sightCount == _sights.Count)
            _sights.Add(new KsHazeSight(new KsSightBlockers(FindBlockers)));

        var sight = _sights[_sightCount++];
        sight.LookFrom(position, (gridUid, gridComponent), _edgesQuery.CompOrNull(gridUid)?.Chunks);
        return sight;
    }

    /// <summary>
    ///     Whether the engine blacks out what the eye can't see, by the same conditions.
    /// </summary>
    private bool HasFov(IEye eye)
    {
        return eye is { DrawFov: true, DrawLight: true }
               && _lightManager is { Enabled: true, DrawHardFov: true }
               && _mapQuery.CompOrNull(_mapSystem.GetMapOrInvalid(eye.Position.MapId)) is { LightingEnabled: true };
    }

    private void FindBlockers(Entity<MapGridComponent> grid, Vector2i tile, KsSightBlockers blockers)
    {
        foreach (var uid in _mapSystem.GetAnchoredEntities(grid, tile))
        {
            if (!_occluderQuery.TryComp(uid, out var occluderComponent) || !occluderComponent.Enabled)
                continue;

            var transformComponent = Transform(uid);
            blockers.Add(occluderComponent.Polygon, Matrix3Helpers.CreateTransform(transformComponent.LocalPosition, transformComponent.LocalRotation));
        }
    }
}
