using Content.Shared._KS14.Examine;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Administration.Logs;
using Content.Shared.Atmos.Piping.Components;
using Content.Shared.Construction.Components;
using Content.Shared.Database;
using Content.Shared.Examine;
using Content.Shared.Popups;
using Content.Shared.Power;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Verbs;

namespace Content.Shared._KS14.Atmos.ThresholdGate;

/// <summary>
///     Everything a player does to a <see cref="KsThresholdGateComponent"/>, which runs on both sides so that it's
///         predicted. The gate's flow is server-only, in its subclass.
/// </summary>
public abstract partial class KsSharedThresholdGateSystem : EntitySystem
{
    [Dependency] private ISharedAdminLogManager _adminLogManager = default!;
    [Dependency] private SharedAppearanceSystem _appearanceSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private SharedPowerReceiverSystem _powerReceiverSystem = default!;
    [Dependency] private IViewVariablesManager _viewVariablesManager = default!;
    [Dependency] protected SharedUserInterfaceSystem UserInterfaceSystem = default!;

    public override void Initialize()
    {
        base.Initialize();

        AddViewVariablesPath(nameof(KsThresholdGateComponent.Enabled), gate => gate.Enabled, (entity, value) => SetEnabled(entity, value));
        AddViewVariablesPath(nameof(KsThresholdGateComponent.Criteria), gate => gate.Criteria, (entity, value) => SetCriteria(entity, value));
        AddViewVariablesPath(nameof(KsThresholdGateComponent.TemperatureMode), gate => gate.TemperatureMode, (entity, value) => SetTemperatureMode(entity, value));
        AddViewVariablesPath(nameof(KsThresholdGateComponent.TemperatureInverted), gate => gate.TemperatureInverted, (entity, value) => SetTemperatureInverted(entity, value));
        AddViewVariablesPath(nameof(KsThresholdGateComponent.PressureThreshold), gate => gate.PressureThreshold, (entity, value) => SetPressure(entity, value));
        AddViewVariablesPath(nameof(KsThresholdGateComponent.PressureInverted), gate => gate.PressureInverted, (entity, value) => SetPressureInverted(entity, value));
        AddViewVariablesPath(nameof(KsThresholdGateComponent.TargetTemperature), gate => gate.TargetTemperature, (entity, value) => SetTarget(entity, value));
        AddViewVariablesPath(nameof(KsThresholdGateComponent.Tolerance), gate => gate.Tolerance, (entity, value) => SetTolerance(entity, value));
        AddViewVariablesPath(nameof(KsThresholdGateComponent.RangeMinimum), gate => gate.RangeMinimum, (entity, value) => SetRange(entity, value, entity.Comp.RangeMaximum));
        AddViewVariablesPath(nameof(KsThresholdGateComponent.RangeMaximum), gate => gate.RangeMaximum, (entity, value) => SetRange(entity, entity.Comp.RangeMinimum, value));
    }

    public override void Shutdown()
    {
        base.Shutdown();

        // The manager outlives this system, and its lambdas would keep it alive.
        var handler = _viewVariablesManager.GetTypeHandler<KsThresholdGateComponent>();
        handler.RemovePath(nameof(KsThresholdGateComponent.Enabled));
        handler.RemovePath(nameof(KsThresholdGateComponent.Criteria));
        handler.RemovePath(nameof(KsThresholdGateComponent.TemperatureMode));
        handler.RemovePath(nameof(KsThresholdGateComponent.TemperatureInverted));
        handler.RemovePath(nameof(KsThresholdGateComponent.PressureThreshold));
        handler.RemovePath(nameof(KsThresholdGateComponent.PressureInverted));
        handler.RemovePath(nameof(KsThresholdGateComponent.TargetTemperature));
        handler.RemovePath(nameof(KsThresholdGateComponent.Tolerance));
        handler.RemovePath(nameof(KsThresholdGateComponent.RangeMinimum));
        handler.RemovePath(nameof(KsThresholdGateComponent.RangeMaximum));
    }

    /// <summary>
    ///     Makes <c>vvwrite</c> on a field go through its setter, which is what clamps it and keeps its sprite right.
    /// </summary>
    private void AddViewVariablesPath<T>(string name, Func<KsThresholdGateComponent, T> getter, Action<Entity<KsThresholdGateComponent>, T> setter)
    {
        _viewVariablesManager.GetTypeHandler<KsThresholdGateComponent>().AddPath(
            name,
            (_, gate) => getter(gate),
            (uid, value, gate) =>
            {
                if (gate != null)
                    setter((uid, gate), value);
            });
    }

    [SubscribeLocalEvent]
    private void OnInit(Entity<KsThresholdGateComponent> entity, ref ComponentInit args)
    {
        // A prototype that sets criteria its gate doesn't allow would otherwise start out in force.
        if (!IsAllowed(entity.Comp, entity.Comp.Criteria))
        {
            entity.Comp.Criteria = (entity.Comp.AllowedCriteria & KsThresholdGateCriteria.Temperature) != 0
                ? KsThresholdGateCriteria.Temperature
                : KsThresholdGateCriteria.Pressure;
        }

        UpdateAppearance(entity);
    }

    [SubscribeLocalEvent]
    private void OnPowerChanged(Entity<KsThresholdGateComponent> entity, ref PowerChangedEvent args)
    {
        UpdateAppearance(entity);
    }

    [SubscribeLocalEvent]
    private void OnToggleStatusMessage(Entity<KsThresholdGateComponent> entity, ref KsThresholdGateToggleStatusMessage args)
    {
        SetEnabled(entity, args.Enabled, args.Actor);
    }

    [SubscribeLocalEvent]
    private void OnChangeTargetAndToleranceMessage(Entity<KsThresholdGateComponent> entity, ref KsThresholdGateChangeTargetAndToleranceMessage args)
    {
        SetTargetAndTolerance(entity, args.Temperature, args.Tolerance, args.Actor);
    }

    [SubscribeLocalEvent]
    private void OnChangeTemperatureModeMessage(Entity<KsThresholdGateComponent> entity, ref KsThresholdGateChangeTemperatureModeMessage args)
    {
        SetTemperatureMode(entity, args.Mode, args.Actor);
    }

    [SubscribeLocalEvent]
    private void OnChangeCriteriaMessage(Entity<KsThresholdGateComponent> entity, ref KsThresholdGateChangeCriteriaMessage args)
    {
        SetCriteria(entity, args.Criteria, args.Actor);
    }

    [SubscribeLocalEvent]
    private void OnChangePressureMessage(Entity<KsThresholdGateComponent> entity, ref KsThresholdGateChangePressureMessage args)
    {
        SetPressure(entity, args.Pressure, args.Actor);
    }

    [SubscribeLocalEvent]
    private void OnSetTemperatureInvertedMessage(Entity<KsThresholdGateComponent> entity, ref KsThresholdGateSetTemperatureInvertedMessage args)
    {
        SetTemperatureInverted(entity, args.Inverted, args.Actor);
    }

    [SubscribeLocalEvent]
    private void OnSetPressureInvertedMessage(Entity<KsThresholdGateComponent> entity, ref KsThresholdGateSetPressureInvertedMessage args)
    {
        SetPressureInverted(entity, args.Inverted, args.Actor);
    }

    [SubscribeLocalEvent]
    private void OnChangeRangeMessage(Entity<KsThresholdGateComponent> entity, ref KsThresholdGateChangeRangeMessage args)
    {
        SetRange(entity, args.Minimum, args.Maximum, args.Actor);
    }

    [SubscribeLocalEvent]
    private void OnLeaveAtmosphere(Entity<KsThresholdGateComponent> entity, ref AtmosDeviceDisabledEvent args)
    {
        entity.Comp.Enabled = false;
        entity.Comp.Flowing = false;
        Dirty(entity);
        UpdateAppearance(entity);
        UserInterfaceSystem.CloseUi(entity.Owner, KsThresholdGateUiKey.Key);
    }

    [SubscribeLocalEvent]
    private void OnExamined(Entity<KsThresholdGateComponent> entity, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        using (args.PushKsGroup(nameof(KsThresholdGateComponent), KsExaminePriority.State))
        {
            args.PushMarkup(Loc.GetString("ks-threshold-gate-examined-status", ("enabled", entity.Comp.Enabled)));

            if (UsesTemperature(entity.Comp))
            {
                if (entity.Comp.TemperatureMode == KsThresholdGateTemperatureMode.Range)
                {
                    args.PushMarkup(Loc.GetString("ks-threshold-gate-examined-range",
                        ("inverted", entity.Comp.TemperatureInverted),
                        ("minimum", entity.Comp.RangeMinimum),
                        ("maximum", entity.Comp.RangeMaximum)));
                }
                else
                {
                    args.PushMarkup(Loc.GetString("ks-threshold-gate-examined-tolerance",
                        ("inverted", entity.Comp.TemperatureInverted),
                        ("tolerance", entity.Comp.Tolerance),
                        ("temperature", entity.Comp.TargetTemperature)));
                }
            }

            if (UsesPressure(entity.Comp))
            {
                args.PushMarkup(Loc.GetString("ks-threshold-gate-examined-pressure",
                    ("inverted", entity.Comp.PressureInverted),
                    ("pressure", entity.Comp.PressureThreshold)));
            }
        }
    }

    [SubscribeLocalEvent]
    private void OnGetAlternativeVerbs(Entity<KsThresholdGateComponent> entity, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract)
            return;

        var user = args.User;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString(entity.Comp.Enabled ? "ks-threshold-gate-verb-off" : "ks-threshold-gate-verb-on"),
            Disabled = !_powerReceiverSystem.IsPowered(entity.Owner),
            Act = () => SetEnabled(entity, !entity.Comp.Enabled, user),
        });
    }

    // By value, as this event is a class: see "Entity<T>, not a uid and a component side by side" in CLAUDE.md.
    [SubscribeLocalEvent]
    private void OnUnanchorAttempt(EntityUid uid, KsThresholdGateComponent component, UnanchorAttemptEvent args)
    {
        if (!component.Enabled || !_powerReceiverSystem.IsPowered(uid))
            return;

        args.Cancel();
        _popupSystem.PopupEntity(KsPopupMessage.Create("ks-threshold-gate-unanchor-on"), uid, args.User);
    }

    public void SetEnabled(Entity<KsThresholdGateComponent> entity, bool enabled, EntityUid? user = null)
    {
        // Leaving its pipes turned it off, and nothing can come of turning it on until it's back on them.
        if (enabled && !Transform(entity).Anchored)
            return;

        entity.Comp.Enabled = enabled;
        Dirty(entity);
        UpdateAppearance(entity);
        UpdateUi(entity);

        _adminLogManager.Add(LogType.AtmosPowerChanged,
            LogImpact.Medium,
            $"{ToPrettyString(user):player} set the power on {ToPrettyString(entity):device} to {enabled}");
    }

    public void SetTarget(Entity<KsThresholdGateComponent> entity, float temperature, EntityUid? user = null)
    {
        // NaN and infinity are a client's doing, not a setting; the gate keeps what it had.
        if (!float.IsFinite(temperature))
            return;

        if (!IsAllowed(entity.Comp, KsThresholdGateCriteria.Temperature))
            return;

        entity.Comp.TargetTemperature = Math.Clamp(temperature, entity.Comp.MinTemperature, entity.Comp.MaxTemperature);
        Dirty(entity);
        UpdateUi(entity);

        _adminLogManager.Add(LogType.AtmosTemperatureChanged,
            LogImpact.Medium,
            $"{ToPrettyString(user):player} set the target on {ToPrettyString(entity):device} to {entity.Comp.TargetTemperature} K");
    }

    /// <summary>
    ///     Both ends of a tolerance band in one change, as the window sets them together.
    /// </summary>
    public void SetTargetAndTolerance(Entity<KsThresholdGateComponent> entity, float temperature, float tolerance, EntityUid? user = null)
    {
        // NaN and infinity are a client's doing, not a setting; the gate keeps what it had.
        if (!float.IsFinite(temperature) || !float.IsFinite(tolerance))
            return;

        if (!IsAllowed(entity.Comp, KsThresholdGateCriteria.Temperature))
            return;

        entity.Comp.TargetTemperature = Math.Clamp(temperature, entity.Comp.MinTemperature, entity.Comp.MaxTemperature);
        entity.Comp.Tolerance = Math.Clamp(tolerance, 0f, entity.Comp.MaxTemperature);
        Dirty(entity);
        UpdateUi(entity);

        _adminLogManager.Add(LogType.AtmosTemperatureChanged,
            LogImpact.Medium,
            $"{ToPrettyString(user):player} set the target on {ToPrettyString(entity):device} to {entity.Comp.TargetTemperature} K, tolerance {entity.Comp.Tolerance} K");
    }

    public void SetTemperatureMode(Entity<KsThresholdGateComponent> entity, KsThresholdGateTemperatureMode mode, EntityUid? user = null)
    {
        if (!IsAllowed(entity.Comp, KsThresholdGateCriteria.Temperature))
            return;

        // A client can send any byte here, and every viewer's window would then fail to show it.
        if (!Enum.IsDefined(mode))
            return;

        entity.Comp.TemperatureMode = mode;
        Dirty(entity);
        UpdateUi(entity);

        _adminLogManager.Add(LogType.AtmosDeviceSetting,
            LogImpact.Medium,
            $"{ToPrettyString(user):player} set {ToPrettyString(entity):device} to {mode} temperature mode");
    }

    /// <summary>
    ///     Refuses criteria this gate doesn't allow, which a client can ask for whatever its window shows.
    /// </summary>
    public void SetCriteria(Entity<KsThresholdGateComponent> entity, KsThresholdGateCriteria criteria, EntityUid? user = null)
    {
        if (!Enum.IsDefined(criteria) || !IsAllowed(entity.Comp, criteria))
            return;

        entity.Comp.Criteria = criteria;
        Dirty(entity);
        UpdateUi(entity);

        _adminLogManager.Add(LogType.AtmosDeviceSetting,
            LogImpact.Medium,
            $"{ToPrettyString(user):player} set {ToPrettyString(entity):device} to gate on {criteria}");
    }

    public void SetPressure(Entity<KsThresholdGateComponent> entity, float pressure, EntityUid? user = null)
    {
        // NaN and infinity are a client's doing, not a setting; the gate keeps what it had.
        if (!float.IsFinite(pressure))
            return;

        if (!IsAllowed(entity.Comp, KsThresholdGateCriteria.Pressure))
            return;

        entity.Comp.PressureThreshold = Math.Clamp(pressure, entity.Comp.MinPressure, entity.Comp.MaxPressure);
        Dirty(entity);
        UpdateUi(entity);

        _adminLogManager.Add(LogType.AtmosPressureChanged,
            LogImpact.Medium,
            $"{ToPrettyString(user):player} set the pressure threshold on {ToPrettyString(entity):device} to {entity.Comp.PressureThreshold} kPa");
    }

    public void SetTemperatureInverted(Entity<KsThresholdGateComponent> entity, bool inverted, EntityUid? user = null)
    {
        if (!IsAllowed(entity.Comp, KsThresholdGateCriteria.Temperature))
            return;

        entity.Comp.TemperatureInverted = inverted;
        Dirty(entity);
        UpdateUi(entity);

        _adminLogManager.Add(LogType.AtmosDeviceSetting,
            LogImpact.Medium,
            $"{ToPrettyString(user):player} set {ToPrettyString(entity):device} to open {(inverted ? "outside" : "inside")} its temperature limits");
    }

    public void SetPressureInverted(Entity<KsThresholdGateComponent> entity, bool inverted, EntityUid? user = null)
    {
        if (!IsAllowed(entity.Comp, KsThresholdGateCriteria.Pressure))
            return;

        entity.Comp.PressureInverted = inverted;
        Dirty(entity);
        UpdateUi(entity);

        _adminLogManager.Add(LogType.AtmosDeviceSetting,
            LogImpact.Medium,
            $"{ToPrettyString(user):player} set {ToPrettyString(entity):device} to open {(inverted ? "below" : "at or above")} its pressure threshold");
    }

    public void SetTolerance(Entity<KsThresholdGateComponent> entity, float tolerance, EntityUid? user = null)
    {
        // NaN and infinity are a client's doing, not a setting; the gate keeps what it had.
        if (!float.IsFinite(tolerance))
            return;

        if (!IsAllowed(entity.Comp, KsThresholdGateCriteria.Temperature))
            return;

        entity.Comp.Tolerance = Math.Clamp(tolerance, 0f, entity.Comp.MaxTemperature);
        Dirty(entity);
        UpdateUi(entity);

        _adminLogManager.Add(LogType.AtmosTemperatureChanged,
            LogImpact.Medium,
            $"{ToPrettyString(user):player} set the tolerance on {ToPrettyString(entity):device} to {entity.Comp.Tolerance} K");
    }

    /// <summary>
    ///     Clamps both ends, and takes them in either order, so the range can't end up empty.
    /// </summary>
    public void SetRange(Entity<KsThresholdGateComponent> entity, float minimum, float maximum, EntityUid? user = null)
    {
        // NaN and infinity are a client's doing, not a setting; the gate keeps what it had.
        if (!float.IsFinite(minimum) || !float.IsFinite(maximum))
            return;

        if (!IsAllowed(entity.Comp, KsThresholdGateCriteria.Temperature))
            return;

        minimum = Math.Clamp(minimum, entity.Comp.MinTemperature, entity.Comp.MaxTemperature);
        maximum = Math.Clamp(maximum, entity.Comp.MinTemperature, entity.Comp.MaxTemperature);
        entity.Comp.RangeMinimum = MathF.Min(minimum, maximum);
        entity.Comp.RangeMaximum = MathF.Max(minimum, maximum);
        Dirty(entity);
        UpdateUi(entity);

        _adminLogManager.Add(LogType.AtmosTemperatureChanged,
            LogImpact.Medium,
            $"{ToPrettyString(user):player} set the range on {ToPrettyString(entity):device} to {entity.Comp.RangeMinimum}-{entity.Comp.RangeMaximum} K");
    }

    public static bool UsesTemperature(KsThresholdGateComponent gate)
    {
        return (gate.Criteria & KsThresholdGateCriteria.Temperature) != 0;
    }

    public static bool UsesPressure(KsThresholdGateComponent gate)
    {
        return (gate.Criteria & KsThresholdGateCriteria.Pressure) != 0;
    }

    /// <summary>
    ///     Whether the gate offers every criterion that <paramref name="criteria"/> uses.
    /// </summary>
    public static bool IsAllowed(KsThresholdGateComponent gate, KsThresholdGateCriteria criteria)
    {
        return Enum.IsDefined(criteria) && (gate.AllowedCriteria & criteria) == criteria;
    }

    /// <summary>
    ///     Whether an inlet at <paramref name="temperature"/> and <paramref name="pressure"/> leaves the gate open: every
    ///         criterion in force has to pass.
    /// </summary>
    public static bool Passes(KsThresholdGateComponent gate, float temperature, float pressure)
    {
        if (UsesTemperature(gate))
        {
            var (minimum, maximum) = gate.TemperatureMode == KsThresholdGateTemperatureMode.Range
                ? (gate.RangeMinimum, gate.RangeMaximum)
                : (gate.TargetTemperature - gate.Tolerance, gate.TargetTemperature + gate.Tolerance);

            var inside = temperature >= minimum && temperature <= maximum;
            if (inside == gate.TemperatureInverted)
                return false;
        }

        return !UsesPressure(gate) || (pressure >= gate.PressureThreshold) != gate.PressureInverted;
    }

    /// <summary>
    ///     Only dirties when it changes, as the flow is checked on every atmos update.
    /// </summary>
    protected void SetFlowing(Entity<KsThresholdGateComponent> entity, bool flowing)
    {
        if (entity.Comp.Flowing == flowing)
            return;

        entity.Comp.Flowing = flowing;
        Dirty(entity);
        UpdateAppearance(entity);
    }

    private void UpdateAppearance(Entity<KsThresholdGateComponent> entity)
    {
        var state = KsThresholdGateState.Off;
        if (entity.Comp.Enabled && _powerReceiverSystem.IsPowered(entity.Owner))
            state = entity.Comp.Flowing ? KsThresholdGateState.Flowing : KsThresholdGateState.On;

        _appearanceSystem.SetData(entity.Owner, KsThresholdGateVisuals.State, state);
    }

    protected virtual void UpdateUi(Entity<KsThresholdGateComponent> entity)
    {
    }
}
