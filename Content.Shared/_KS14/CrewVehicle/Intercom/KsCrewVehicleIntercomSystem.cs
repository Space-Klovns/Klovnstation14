using Content.Shared._KS14.CrewVehicle.Interior;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Examine;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Robust.Shared.Audio.Systems;
using Robust.Shared.ViewVariables;

namespace Content.Shared._KS14.CrewVehicle.Intercom;

/// <summary>
///     Switches a crew vehicle's intercom from the panel inside it. The switch is predicted: the hull's state is
///         networked and the verb runs on the client too.
/// </summary>
public sealed partial class KsCrewVehicleIntercomSystem : EntitySystem
{
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedKsCrewVehicleInteriorSystem _interiorSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private IViewVariablesManager _viewVariablesManager = default!;

    public override void Initialize()
    {
        base.Initialize();

        // VV writes fields by reflection, past [Access], so Enabled is read-only in the VV window. This path is what
        //      vvwrite resolves instead of the field, and sends the edit through SetEnabled.
        _viewVariablesManager.GetTypeHandler<KsCrewVehicleIntercomComponent>().AddPath(
            nameof(KsCrewVehicleIntercomComponent.Enabled),
            (_, intercom) => intercom.Enabled,
            (uid, enabled, intercom) =>
            {
                if (intercom != null)
                    SetEnabled((uid, intercom), enabled);
            });
    }

    public override void Shutdown()
    {
        base.Shutdown();

        // The manager outlives this system, and its lambdas would keep it alive.
        _viewVariablesManager.GetTypeHandler<KsCrewVehicleIntercomComponent>().RemovePath(nameof(KsCrewVehicleIntercomComponent.Enabled));
    }

    /// <summary>
    ///     Switches the intercom on the hull on or off.
    /// </summary>
    /// <returns>Whether that changed anything.</returns>
    public bool SetEnabled(Entity<KsCrewVehicleIntercomComponent> intercom, bool enabled)
    {
        if (intercom.Comp.Enabled == enabled)
            return false;

        intercom.Comp.Enabled = enabled;
        Dirty(intercom);

        var ev = new KsCrewVehicleIntercomToggledEvent(enabled);
        RaiseLocalEvent(intercom.Owner, ref ev);
        return true;
    }

    /// <summary>
    ///     Whether <paramref name="insideUid"/>, anything on a crew vehicle's interior, is inside a vehicle whose intercom
    ///         is on.
    /// </summary>
    public bool TryGetEnabledIntercom(EntityUid insideUid, out Entity<KsCrewVehicleIntercomComponent> intercom)
    {
        intercom = default;
        if (!_interiorSystem.TryGetVehicle(insideUid, out var vehicle) ||
            !TryComp<KsCrewVehicleIntercomComponent>(vehicle.Value.Owner, out var intercomComponent) ||
            !intercomComponent.Enabled)
            return false;

        intercom = (vehicle.Value.Owner, intercomComponent);
        return true;
    }

    /// <summary>
    ///     Whether <paramref name="panelUid"/>'s vehicle has an intercom, with it.
    /// </summary>
    private bool TryGetIntercom(EntityUid panelUid, out Entity<KsCrewVehicleIntercomComponent> intercom)
    {
        intercom = default;
        if (!_interiorSystem.TryGetVehicle(panelUid, out var vehicle) ||
            !TryComp<KsCrewVehicleIntercomComponent>(vehicle.Value.Owner, out var intercomComponent))
            return false;

        intercom = (vehicle.Value.Owner, intercomComponent);
        return true;
    }

    /// <summary>
    ///     Has <paramref name="userUid"/> switch the intercom of <paramref name="panel"/>'s vehicle, telling them what
    ///         happened.
    /// </summary>
    public bool TrySetEnabled(Entity<KsCrewVehicleIntercomPanelComponent> panel, EntityUid userUid, bool enabled)
    {
        if (!TryGetIntercom(panel.Owner, out var intercom))
        {
            _popupSystem.PopupEntity(KsPopupMessage.Create("ks-crew-vehicle-intercom-none"), panel.Owner, userUid);
            return false;
        }

        if (!SetEnabled(intercom, enabled))
            return false;

        _audioSystem.PlayPredicted(intercom.Comp.ToggleSound, panel.Owner, userUid);
        _popupSystem.PopupEntity(KsPopupMessage.Create("ks-crew-vehicle-intercom-switched", ("enabled", enabled)), panel.Owner, userUid);
        return true;
    }

    // GetVerbsEvent is a by-value class event, which only the (uid, component, args) handler form accepts (RA0054).
    [SubscribeLocalEvent]
    private void OnGetVerbs(EntityUid uid, KsCrewVehicleIntercomPanelComponent component, GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract)
            return;

        var panel = new Entity<KsCrewVehicleIntercomPanelComponent>(uid, component);
        var user = args.User;

        // The wanted state is fixed with the verb: its text says which it is, so a request made before somebody else's
        //      switch no longer matches the server's verb, and does not undo it.
        var isOn = TryGetIntercom(uid, out var intercom) && intercom.Comp.Enabled;
        var enable = !isOn;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("ks-crew-vehicle-intercom-verb", ("enabled", isOn)),
            Act = () => TrySetEnabled(panel, user, enable),
        });
    }

    /// <remarks>
    ///     A by-value class event: the engine has <c>Entity&lt;T&gt;</c> handlers only for ref events. Formatted here,
    ///         in the examiner's culture.
    /// </remarks>
    [SubscribeLocalEvent]
    private void OnExamined(EntityUid uid, KsCrewVehicleIntercomPanelComponent component, ExaminedEvent args)
    {
        if (!TryGetIntercom(uid, out var intercom))
            return;

        args.PushMarkup(Loc.GetString("ks-crew-vehicle-intercom-examine", ("enabled", intercom.Comp.Enabled)));
    }

    [SubscribeLocalEvent]
    private void OnGetInteriorErrors(Entity<KsCrewVehicleIntercomPanelComponent> panel, ref KsGetCrewVehicleInteriorErrorsEvent args)
    {
        if (!HasComp<KsCrewVehicleIntercomComponent>(args.Vehicle.Owner))
            args.Validation.AddError($"intercom panel {ToPrettyString(panel)} switches an intercom, which {ToPrettyString(args.Vehicle.Owner)} does not have");
    }
}
