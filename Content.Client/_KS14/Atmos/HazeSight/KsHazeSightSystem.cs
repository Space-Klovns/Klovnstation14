using System.Numerics;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Graphics;
using Robust.Shared.Map.Components;

namespace Content.Client._KS14.Atmos.HazeSight;

/// <summary>
///     Knows from where haze on a grid is seen, so that haze that crept into a wall doesn't show from behind it.
/// </summary>
public sealed partial class KsHazeSightSystem : EntitySystem
{
    [Dependency] private ILightManager _lightManager = default!;
    [Dependency] private MapSystem _mapSystem = default!;
    [Dependency] private TransformSystem _transformSystem = default!;
    [Dependency] private EntityQuery<MapComponent> _mapQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;
    [Dependency] private EntityQuery<OccluderComponent> _occluderQuery = default!;

    /// <summary>
    ///     Kept, as a new one would be made for every grid and frame.
    /// </summary>
    private readonly Func<Entity<MapGridComponent>, Vector2i, bool> _blocksSight;

    public KsHazeSightSystem()
    {
        _blocksSight = BlocksSight;
    }

    /// <param name="eye">Of the viewport that is being drawn, which isn't always the player's.</param>
    /// <returns>Null when nothing is hidden from that eye.</returns>
    public KsHazeSight? Get(IEye? eye, EntityUid gridUid)
    {
        if (eye == null || !HasFov(eye) || !_gridQuery.TryComp(gridUid, out var gridComponent))
            return null;

        var position = Vector2.Transform(eye.Position.Position, _transformSystem.GetInvWorldMatrix(gridUid));
        return new KsHazeSight(position, (gridUid, gridComponent), _blocksSight);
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

    private bool BlocksSight(Entity<MapGridComponent> grid, Vector2i tile)
    {
        foreach (var uid in _mapSystem.GetAnchoredEntities(grid, tile))
        {
            if (_occluderQuery.TryComp(uid, out var occluderComponent) && occluderComponent.Enabled)
                return true;
        }

        return false;
    }
}
