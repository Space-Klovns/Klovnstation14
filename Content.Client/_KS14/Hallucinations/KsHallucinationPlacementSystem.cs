using Content.Client._KS14.Eye;
using Content.Shared._KS14.Hallucinations;
using Content.Shared.Examine;
using Content.Shared.Maps;
using Content.Shared.Physics;
using Robust.Client.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Random;

namespace Content.Client._KS14.Hallucinations;

/// <summary>
///     Finds somewhere around the player for something only they perceive.
/// </summary>
public sealed partial class KsHallucinationPlacementSystem : EntitySystem
{
    [Dependency] private IEyeManager _eyeManager = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private ExamineSystemShared _examineSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private TurfSystem _turfSystem = default!;

    private const int Attempts = 30;

    /// <summary>
    ///     How far from the screen's edge something must be to count as on or off screen.
    /// </summary>
    private const float ViewMargin = 0.5f;

    /// <summary>
    ///     The centre of a free floor tile that fits <paramref name="placement"/>, if one is found.
    /// </summary>
    public bool TryFindPosition(EntityUid playerUid, KsHallucinationPlacement placement, out EntityCoordinates coordinates)
    {
        coordinates = default;
        var viewBounds = default(Box2Rotated);
        if (placement.Visibility != KsHallucinationVisibility.Any && !_eyeManager.KsTryGetWorldViewbounds(out viewBounds))
            return false;

        return TryFindPosition(playerUid, placement, viewBounds, out coordinates);
    }

    /// <inheritdoc cref="TryFindPosition(EntityUid, KsHallucinationPlacement, out EntityCoordinates)"/>
    /// <param name="viewBounds">What is on screen. Unused for <see cref="KsHallucinationVisibility.Any"/>.</param>
    public bool TryFindPosition(
        EntityUid playerUid,
        KsHallucinationPlacement placement,
        Box2Rotated viewBounds,
        out EntityCoordinates coordinates)
    {
        var playerPosition = _transformSystem.GetMapCoordinates(playerUid);

        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            var offset = _random.NextAngle().ToVec() * _random.NextFloat(placement.MinDistance, placement.MaxDistance);
            if (TryGetFreeTile(playerPosition.Offset(offset), out coordinates) &&
                Fits(playerPosition, _transformSystem.ToMapCoordinates(coordinates), placement, viewBounds))
                return true;
        }

        coordinates = default;
        return false;
    }

    private bool TryGetFreeTile(MapCoordinates position, out EntityCoordinates coordinates)
    {
        coordinates = default;
        if (!_mapSystem.TryFindGridAt(position, out var gridUid, out var gridComponent))
            return false;

        var tile = _mapSystem.GetTileRef(gridUid, gridComponent, position);
        if (_turfSystem.IsSpace(tile) || _turfSystem.IsTileBlocked(tile, CollisionGroup.MobMask))
            return false;

        coordinates = _mapSystem.GridTileToLocal(gridUid, gridComponent, tile.GridIndices);
        return true;
    }

    private bool Fits(
        MapCoordinates playerPosition,
        MapCoordinates position,
        KsHallucinationPlacement placement,
        Box2Rotated viewBounds)
    {
        // The tile's centre, not the point that was picked in it.
        var distance = (position.Position - playerPosition.Position).Length();
        if (distance < placement.MinDistance || distance > placement.MaxDistance)
            return false;

        if (placement.Visibility == KsHallucinationVisibility.Any)
            return true;

        // Either way the margin is against us, so that nothing on the screen's edge passes for what was asked.
        var wantsInView = placement.Visibility == KsHallucinationVisibility.InView;
        var margin = wantsInView ? -ViewMargin : ViewMargin;
        var bounds = new Box2Rotated(viewBounds.Box.Enlarged(margin), viewBounds.Rotation, viewBounds.Origin);

        var seen = bounds.Contains(position.Position) &&
                   _examineSystem.InRangeUnOccluded(playerPosition, position, placement.MaxDistance + 1f, predicate: null);
        return seen == wantsInView;
    }
}
