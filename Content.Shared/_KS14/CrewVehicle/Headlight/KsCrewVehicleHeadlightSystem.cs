using Content.Shared.Actions;
using Content.Shared.Light.Components;
using Content.Shared.Light.EntitySystems;
using Content.Shared.Vehicle;
using Content.Shared.Vehicle.Systems;
using Content.Shared.Verbs;

namespace Content.Shared._KS14.CrewVehicle.Headlight;

/// <summary>
///     Gives a crew vehicle's driver its headlight switch while they drive. Nobody else switches it: the flashlight's
///         own verb, which would let anyone beside the hull, is taken away from all but the driver.
/// </summary>
public sealed partial class KsCrewVehicleHeadlightSystem : EntitySystem
{
    [Dependency] private SharedActionsSystem _actionsSystem = default!;
    [Dependency] private VehicleSystem _vehicleSystem = default!;

    [Dependency] private EntityQuery<UnpoweredFlashlightComponent> _flashlightQuery = default!;

    [SubscribeLocalEvent]
    private void OnOperatorSet(Entity<KsCrewVehicleHeadlightComponent> vehicle, ref VehicleOperatorSetEvent args)
    {
        // A predicting client may not have been sent the action yet; the server's state brings it.
        if (TerminatingOrDeleted(vehicle.Owner) ||
            !_flashlightQuery.TryComp(vehicle.Owner, out var flashlightComponent) ||
            _actionsSystem.GetAction(flashlightComponent.ToggleActionEntity, logError: false) is not { } action)
            return;

        KsCrewVehicleDriverActions.Hand(_actionsSystem, vehicle.Owner, action, args);
    }

    /// <summary>
    ///     Takes the flashlight's "toggle" verb from whoever is not driving the hull. After the flashlight's own handler, which
    ///         adds it to the same set; a verb is told apart by its text, as it carries nothing else of its origin.
    /// </summary>
    /// <remarks>
    ///     The verb event is a by-value class, so the handler takes the uid and component, not an <c>Entity</c>.
    /// </remarks>
    [SubscribeLocalEvent(after: [typeof(UnpoweredFlashlightSystem)])]
    private void OnGetActivationVerbs(EntityUid uid, KsCrewVehicleHeadlightComponent component, GetVerbsEvent<ActivationVerb> args)
    {
        if (_vehicleSystem.GetOperatorOrNull(uid) == args.User)
            return;

        var toggleText = Loc.GetString("toggle-flashlight-verb-get-data-text");
        args.Verbs.RemoveWhere(verb => verb.Text == toggleText);
    }
}
