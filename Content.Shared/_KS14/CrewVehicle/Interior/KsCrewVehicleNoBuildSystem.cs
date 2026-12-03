using Content.Shared._KS14.Construction;
using Content.Shared._KS14.Construction.TilePlacement;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Construction;
using Content.Shared.Construction.Components;
using Content.Shared.Interaction;
using Content.Shared.Lock;
using Content.Shared.Popups;
using Content.Shared.Security.Components;
using Content.Shared.Tiles;
using Content.Shared.Tools.Components;
using Content.Shared.Tools.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Shared._KS14.CrewVehicle.Interior;

/// <summary>
///     Nothing is built inside a crew vehicle: no anchoring, no floor tiles, no construction ghosts, and nothing placed
///         from an item (flatpacks, sandbags and other <see cref="KsPlaceOnTileComponent"/> structures, deployable
///         barriers). RCDs are refused by the server marking each interior map blocked when it loads
///         (<c>KsNoBuildZoneSystem.SetBlocked</c>), and cable and spawn-on-click placers by
///         <c>KsCrewVehicleNoBuildServerSystem</c>. A <see cref="KsPlaceOnTileComponent"/> item is refused in the place
///         that would build it (<see cref="KsCanPlaceOnTileEvent"/>), so it is still used on a stack or a crate there.
/// </summary>
/// <remarks>
///     <para>
///         Everything that puts an anchored structure down from an item does it from an interaction on the item, with
///             nothing in common to hook but where the structure lands. So each such path is stopped at its start by
///             <see cref="IsBuildForbidden"/>, before the system that would build gets the click, and is told why. A path
///             added later needs one handler like these, or it bypasses the rule.
///     </para>
///     <para>
///         Not covered on purpose: bolting down what is already there is not building something (a nuke's anchor, a
///             defusable bomb arming, anchor-on-trigger grenades).
///     </para>
/// </remarks>
public sealed partial class KsCrewVehicleNoBuildSystem : EntitySystem
{
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private SharedKsCrewVehicleInteriorSystem _interiorSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private SharedToolSystem _toolSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private LockSystem _lockSystem = default!;

    /// <summary>
    ///     What a player trying to build inside a crew vehicle is told.
    /// </summary>
    public static readonly LocId NoBuildMessage = "ks-crew-vehicle-interior-no-build";

    // AnchorAttemptEvent is a by-value class event, which only the (uid, component, args) handler form accepts (RA0054).
    [SubscribeLocalEvent]
    private void OnAnchorAttempt(EntityUid uid, AnchorableComponent component, AnchorAttemptEvent args)
    {
        if (args.Cancelled || !_interiorSystem.IsInInterior(uid))
            return;

        // A locale key, not text: AnchorableSystem.TryAnchor turns it into a KsPopupMessage.
        args.FailMessage = NoBuildMessage;
        args.Cancel();
    }

    [SubscribeLocalEvent]
    private void OnFloorTileAttempt(Entity<MapGridComponent> grid, ref FloorTileAttemptEvent args)
    {
        if (_interiorSystem.IsInInterior(grid.Owner))
            args.Cancelled = true;
    }

    [SubscribeLocalEvent]
    private void OnCanStartConstruction(ref KsCanStartConstructionEvent args)
    {
        if (args.Cancelled || !_interiorSystem.TryGetInteriorMap(_transformSystem.GetMap(args.Location), out _))
            return;

        args.Cancelled = true;
        args.Message = NoBuildMessage;
    }

    // Sandbags, barbed wire, inflatables and the like, which spawn their structure anchored on the clicked tile. Asked
    //      by KsPlaceOnTileSystem only when it would place, so the same item used on a stack to merge with or a crate to
    //      go into inside a vehicle is left to that interaction, and the refusal is predicted with the placing.
    [SubscribeLocalEvent]
    private void OnCanPlaceOnTile(ref KsCanPlaceOnTileEvent args)
    {
        if (args.Cancelled || !IsBuildForbidden(args.Location))
            return;

        args.Cancelled = true;
        args.Message = NoBuildMessage;
    }

    /// <summary>
    ///     Whether putting a structure down at <paramref name="location"/> is forbidden, for being inside a crew vehicle.
    /// </summary>
    public bool IsBuildForbidden(EntityCoordinates location)
    {
        return _interiorSystem.TryGetInteriorMap(_transformSystem.GetMap(location), out _);
    }

    /// <summary>
    ///     Tells <paramref name="userUid"/> why what they are doing with <paramref name="usedUid"/> builds nothing.
    /// </summary>
    public void Refuse(EntityUid usedUid, EntityUid userUid)
    {
        _popupSystem.PopupEntity(KsPopupMessage.Create(NoBuildMessage), usedUid, userUid);
    }

    // The flatpack below is stopped in BeforeRangedInteractEvent, raised on the tool before it is used on anything: the
    //      engine takes one subscription per component and event pair, and SharedFlatpackSystem already holds the one for
    //      InteractUsingEvent, so there is no ordering ahead of it there. BeforeRangedInteractEvent is a by-value class
    //      event: the (uid, component, args) handler form (RA0054).

    // Unpacking is an interaction of the flatpack and a tool, handled (and the machine spawned anchored) by
    //      SharedFlatpackSystem; the same conditions as its own, so a flatpack hit with something else is left alone.
    [SubscribeLocalEvent]
    private void OnToolBeforeRangedInteract(EntityUid uid, ToolComponent component, BeforeRangedInteractEvent args)
    {
        if (args.Handled ||
            !args.CanReach ||
            args.Target is not { } flatpackUid ||
            !TryComp<FlatpackComponent>(flatpackUid, out var flatpack) ||
            !_toolSystem.HasQuality(uid, flatpack.QualityNeeded) ||
            _containerSystem.IsEntityInContainer(flatpackUid) ||
            !_interiorSystem.IsInInterior(flatpackUid))
            return;

        args.Handled = true;
        Refuse(flatpackUid, args.User);
    }

    // A deployable barrier is deployed by locking it, which anchors it. Refusing that is refusing the lock, which
    //      the attempt event is for; the barrier stays unlocked, and so a movable thing.
    [SubscribeLocalEvent]
    private void OnBarrierLockToggleAttempt(Entity<DeployableBarrierComponent> entity, ref LockToggleAttemptEvent args)
    {
        if (args.Cancelled ||
            _lockSystem.IsLocked(entity.Owner) ||
            !_interiorSystem.IsInInterior(entity))
            return;

        args.Cancelled = true;
        if (!args.Silent)
            Refuse(entity, args.User);
    }
}
