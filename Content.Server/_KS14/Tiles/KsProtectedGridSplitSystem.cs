using Content.Server._KS14.Maps;
using Content.Shared.Tiles;
using Robust.Server.Physics;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Tiles;

/// <summary>
///     Keeps the tiles of a locked grid (<see cref="ProtectedGridComponent.TilesLocked"/>) locked when it splits. Nothing
///         but what may change them, such as its own lift, can split one.
/// </summary>
public sealed partial class KsProtectedGridSplitSystem : EntitySystem
{
    [Dependency] private ProtectedGridSystem _protectedGridSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private EntityQuery<MapGridComponent> _mapGridQuery = default!;

    /// <remarks>
    ///     Not for a grid that is protected but not locked, whose tiles anyone may take away: a piece blown off one is
    ///         free to be built on.
    /// </remarks>
    [SubscribeLocalEvent]
    private void OnGridSplit(Entity<ProtectedGridComponent> entity, ref GridSplitEvent args)
    {
        if (!entity.Comp.TilesLocked || !_mapGridQuery.TryComp(entity.Owner, out var gridComponent))
            return;

        foreach (var newGridUid in args.NewGrids)
        {
            if (!_mapGridQuery.TryComp(newGridUid, out var newGridComponent))
                continue;

            var tileOffset = _mapSystem.KsGetSplitTileOffset((entity.Owner, gridComponent), (newGridUid, newGridComponent));
            _protectedGridSystem.CopyProtection(entity, newGridUid, tileOffset);
        }
    }
}
