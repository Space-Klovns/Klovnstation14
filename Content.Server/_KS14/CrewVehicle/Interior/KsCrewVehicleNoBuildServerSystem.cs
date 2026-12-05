using Content.Server.Engineering.Components;
using Content.Server.Engineering.EntitySystems;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Shared._KS14.CrewVehicle.Interior;
using Content.Shared.Interaction;
using Content.Shared.Stacks;

namespace Content.Server._KS14.CrewVehicle.Interior;

/// <summary>
///     The server-only placers' share of <see cref="KsCrewVehicleNoBuildSystem"/>: nothing is laid or spawned on click
///         inside a crew vehicle.
/// </summary>
/// <remarks>
///     <para>
///         Cable coils and carpets place only in <see cref="AfterInteractEvent"/>, which is raised only when whatever
///             was clicked did not handle the click, so a coil used on a borg or on another coil still does that inside a
///             vehicle. The engine takes one subscription per component and event pair, and <see cref="CableSystem"/> and
///             <see cref="SpawnAfterInteractSystem"/> already hold theirs, so this subscribes on the one component every
///             such item has in common, <see cref="StackComponent"/>, ordered before both. A placer that is not a stack
///             would not be covered: <c>KsCrewVehicleNoBuildTest.EveryServerPlacerIsAStack</c> finds one.
///     </para>
///     <para>
///         <see cref="SpawnAfterInteractSystem"/> did not look at <see cref="AfterInteractEvent.Handled"/> and spawned
///             on a handled click all the same; it now does (a marked one-line edit there).
///     </para>
/// </remarks>
public sealed partial class KsCrewVehicleNoBuildServerSystem : EntitySystem
{
    [Dependency] private KsCrewVehicleNoBuildSystem _noBuildSystem = default!;
    [Dependency] private EntityQuery<CablePlacerComponent> _cablePlacerQuery = default!;
    [Dependency] private EntityQuery<SpawnAfterInteractComponent> _spawnAfterInteractQuery = default!;

    [SubscribeLocalEvent(before: [typeof(CableSystem), typeof(SpawnAfterInteractSystem)])]
    private void OnStackAfterInteract(Entity<StackComponent> entity, ref AfterInteractEvent args)
    {
        if (args.Handled || !_noBuildSystem.IsBuildForbidden(args.ClickLocation))
            return;

        // The conditions of the placers' own handlers: cable lays only within reach, a spawner also from afar if it says so.
        var placing = args.CanReach && _cablePlacerQuery.HasComp(entity) ||
                      _spawnAfterInteractQuery.TryComp(entity, out var spawner) && (args.CanReach || spawner.IgnoreDistance);
        if (!placing)
            return;

        args.Handled = true;
        _noBuildSystem.Refuse(entity, args.User);
    }
}
