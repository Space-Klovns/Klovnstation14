using Content.Shared._KS14.PopupLocalization;
using Content.Shared._KS14.RCD;
using Content.Shared.RCD.Components;
using Content.Shared.Tiles;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Shared.RCD.Systems;

public sealed partial class RCDSystem
{
    private static readonly LocId KsTilesLockedMessage = "ks-rcd-tiles-locked";

    [Dependency] private KsNoBuildZoneSystem _ksNoBuildZoneSystem = default!;

    /// <summary>
    ///     Whether the tile at <paramref name="position"/> is on a map where RCDs are blocked, or lies in a no-build
    ///         zone: either refuses every RCD operation. Also whether it is a tile to deconstruct (no
    ///         <paramref name="target"/>) on a grid whose tiles are locked (<see cref="ProtectedGridComponent.TilesLocked"/>),
    ///         which would only be put back, after the charge for it was settled. Runs on the client too, predicted, and
    ///         for the placement ghost, which so shows the tile as impossible before anyone tries.
    /// </summary>
    private bool KsIsInNoBuildZone(EntityUid uid, EntityUid gridUid, MapGridComponent mapGrid, Vector2i position, EntityUid? target, EntityUid user, bool popMsgs)
    {
        if (target == null
            && TryComp<ProtectedGridComponent>(gridUid, out var protectedGridComponent)
            && protectedGridComponent.TilesLocked
            && TryComp<RCDComponent>(uid, out var rcdComponent)
            && ProtoMan.Index(rcdComponent.ProtoId).Mode == RcdMode.Deconstruct)
        {
            if (popMsgs)
                _popup.PopupEntity(KsPopupMessage.Create(KsTilesLockedMessage), uid, user);

            return true;
        }

        var mapCoordinates = _transform.ToMapCoordinates(_mapSystem.ToCenterCoordinates(gridUid, position, mapGrid));

        if (_ksNoBuildZoneSystem.IsBlocked(mapCoordinates.MapId, out var blockedMessage))
        {
            if (popMsgs)
                _popup.PopupEntity(KsPopupMessage.Create(blockedMessage), uid, user);

            return true;
        }

        if (!_ksNoBuildZoneSystem.IsForbidden(mapCoordinates))
            return false;

        if (popMsgs)
            _popup.PopupEntity(KsPopupMessage.Create("ks-rcd-no-build-zone"), uid, user);

        return true;
    }
}
