using System.Numerics;
using Content.Client._KS14.Tgui.Controls;
using Content.Client.UserInterface.Controls;
using Content.Shared._KS14.Atmos.ThresholdGate;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._KS14.Atmos.ThresholdGate;

/// <summary>
///     The threshold gate's window, laid out after tgui's device windows: a Status section with what the inlet holds,
///         an Operation section with the power switch, then a Temperature and a Pressure section side by side. Both
///         stay on screen; the one the gate isn't using is dimmed below its title row, where a notice says why, and the
///         dimmer takes the clicks. Every field and dropdown applies as soon as it changes, as tgui's number inputs do.
/// </summary>
public sealed class KsThresholdGateWindow : FancyWindow
{
    public event Action<bool>? ToggleStatusButtonPressed;
    public event Action<KsThresholdGateCriteria>? CriteriaChanged;
    public event Action<KsThresholdGateTemperatureMode>? TemperatureModeChanged;
    public event Action<bool>? TemperatureInvertedChanged;
    public event Action<bool>? PressureInvertedChanged;
    public event Action<float>? PressureChanged;
    public event Action<float, float>? TargetAndToleranceChanged;
    public event Action<float, float>? RangeChanged;

    public KsTguiButton PowerButton { get; } = new() { Icon = KsTguiIcons.Power };

    public OptionButton CriteriaOption { get; } = new() { HorizontalExpand = true };
    public OptionButton ModeOption { get; } = new() { HorizontalExpand = true };
    public OptionButton TemperatureInvertedOption { get; } = new() { HorizontalExpand = true };
    public OptionButton PressureInvertedOption { get; } = new() { HorizontalExpand = true };

    public KsTguiNumberInput FirstInput { get; } = MakeInput("ks-threshold-gate-ui-unit-kelvin");
    public KsTguiNumberInput SecondInput { get; } = MakeInput("ks-threshold-gate-ui-unit-kelvin");
    public KsTguiNumberInput PressureInput { get; } = MakeInput("ks-threshold-gate-ui-unit-kilopascal");

    public KsTguiLabeledListItem InletTemperatureRow { get; }
    public KsTguiLabeledListItem InletPressureRow { get; }
    public KsTguiLabeledListItem FlowRow { get; }
    public KsTguiLabeledListItem CriteriaRow { get; }
    public KsTguiSection TemperatureSection { get; } = new() { Title = Loc.GetString("ks-threshold-gate-ui-temperature-heading"), HorizontalExpand = true, VerticalExpand = true };
    public KsTguiSection PressureSection { get; } = new() { Title = Loc.GetString("ks-threshold-gate-ui-pressure-heading"), HorizontalExpand = true, VerticalExpand = true };
    private readonly Label TemperatureNotice = new() { Text = Loc.GetString("ks-threshold-gate-ui-not-used"), Visible = false };
    private readonly Label PressureNotice = new() { Text = Loc.GetString("ks-threshold-gate-ui-not-used"), Visible = false };
    public KsTguiDimmer TemperatureDimmer { get; }
    public KsTguiDimmer PressureDimmer { get; }

    private readonly KsTguiLabeledListItem _firstRow;
    private readonly KsTguiLabeledListItem _secondRow;

    private KsThresholdGateTemperatureMode? _shownMode;
    private KsThresholdGateCriteria _criteria;
    private bool _allowedShown;

    public KsThresholdGateWindow()
    {
        Resizable = false;
        MinSize = new Vector2(600f, 0f);

        var root = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = KsTguiSection.Gap,
            Margin = new Thickness(6f),
        };

        // Status: what the gate sees and whether it is letting anything through.
        var status = new KsTguiSection { Title = Loc.GetString("ks-threshold-gate-ui-status-heading") };
        var statusList = new KsTguiLabeledList();
        InletTemperatureRow = statusList.AddItem(Loc.GetString("ks-threshold-gate-ui-inlet-temperature"));
        InletTemperatureRow.Text = string.Empty;
        InletPressureRow = statusList.AddItem(Loc.GetString("ks-threshold-gate-ui-inlet-pressure"));
        InletPressureRow.Text = string.Empty;
        FlowRow = statusList.AddItem(Loc.GetString("ks-threshold-gate-ui-flow"));
        status.AddChild(statusList);
        root.AddChild(status);

        // Operation: the power switch is the section's own action.
        var operation = new KsTguiSection { Title = Loc.GetString("ks-threshold-gate-ui-operation-heading") };
        operation.Buttons = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            SeparationOverride = 4,
            Children = { PowerButton },
        };
        var operationList = new KsTguiLabeledList();
        CriteriaRow = operationList.AddItem(Loc.GetString("ks-threshold-gate-ui-criteria-label"));
        CriteriaRow.XamlChildren.Add(CriteriaOption);
        operation.AddChild(operationList);
        root.AddChild(operation);

        // Temperature
        var temperatureList = new KsTguiLabeledList();
        var modeRow = temperatureList.AddItem(Loc.GetString("ks-threshold-gate-ui-mode-label"));
        modeRow.XamlChildren.Add(ModeOption);
        _firstRow = temperatureList.AddItem(string.Empty);
        _firstRow.XamlChildren.Add(FirstInput);
        _secondRow = temperatureList.AddItem(string.Empty);
        _secondRow.XamlChildren.Add(SecondInput);
        AddUnlabeled(temperatureList, TemperatureInvertedOption);
        TemperatureSection.AddChild(temperatureList);

        // Pressure
        var pressureList = new KsTguiLabeledList();
        pressureList.AddItem(Loc.GetString("ks-threshold-gate-ui-pressure")).XamlChildren.Add(PressureInput);
        AddUnlabeled(pressureList, PressureInvertedOption);
        PressureSection.AddChild(pressureList);

        var sections = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = KsTguiSection.Gap, HorizontalExpand = true };
        var temperatureHost = KsTguiDimmer.Over(TemperatureSection, out var temperatureDimmer);
        var pressureHost = KsTguiDimmer.Over(PressureSection, out var pressureDimmer);
        TemperatureDimmer = temperatureDimmer;
        PressureDimmer = pressureDimmer;
        // The notice sits in the inactive section's title row, above the dimming, as a section button would.
        TemperatureSection.Buttons = TemperatureNotice;
        PressureSection.Buttons = PressureNotice;
        temperatureDimmer.StartAt = temperatureList;
        pressureDimmer.StartAt = pressureList;
        temperatureHost.HorizontalExpand = true;
        pressureHost.HorizontalExpand = true;
        sections.AddChild(temperatureHost);
        sections.AddChild(pressureHost);
        root.AddChild(sections);
        ContentsContainer.AddChild(root);

        ModeOption.AddItem(Loc.GetString("ks-threshold-gate-ui-mode-tolerance"), (int)KsThresholdGateTemperatureMode.Tolerance);
        ModeOption.AddItem(Loc.GetString("ks-threshold-gate-ui-mode-range"), (int)KsThresholdGateTemperatureMode.Range);
        ModeOption.OnItemSelected += args => TemperatureModeChanged?.Invoke((KsThresholdGateTemperatureMode)args.Id);
        CriteriaOption.OnItemSelected += args => CriteriaChanged?.Invoke((KsThresholdGateCriteria)args.Id);

        PowerButton.OnPressed += _ => ToggleStatusButtonPressed?.Invoke(!PowerButton.Selected);
        TemperatureInvertedOption.AddItem(Loc.GetString("ks-threshold-gate-ui-temperature-inverted-off"), 0);
        TemperatureInvertedOption.AddItem(Loc.GetString("ks-threshold-gate-ui-temperature-inverted"), 1);
        TemperatureInvertedOption.OnItemSelected += args => TemperatureInvertedChanged?.Invoke(args.Id == 1);
        PressureInvertedOption.AddItem(Loc.GetString("ks-threshold-gate-ui-pressure-inverted-off"), 0);
        PressureInvertedOption.AddItem(Loc.GetString("ks-threshold-gate-ui-pressure-inverted"), 1);
        PressureInvertedOption.OnItemSelected += args => PressureInvertedChanged?.Invoke(args.Id == 1);

        FirstInput.OnCommitted += _ => SendTemperature();
        SecondInput.OnCommitted += _ => SendTemperature();
        PressureInput.OnCommitted += _ => PressureChanged?.Invoke(PressureInput.Value);

    }

    /// <summary>
    ///     A row whose control says what it is, so it has no label to end in a colon.
    /// </summary>
    private static void AddUnlabeled(KsTguiLabeledList list, Control control)
    {
        var row = list.AddItem(string.Empty);
        row.Colon = false;
        row.XamlChildren.Add(control);
    }

    private static KsTguiNumberInput MakeInput(string unitKey)
    {
        return new KsTguiNumberInput { Unit = Loc.GetString(unitKey), WidthPixels = 90f, HorizontalExpand = true };
    }

    /// <summary>
    ///     Sends both temperature boxes, as one message sets the pair. Both are read before it goes, as a predicted
    ///         message runs its handler at once, which writes the gate's values back into these inputs.
    /// </summary>
    private void SendTemperature()
    {
        var first = FirstInput.Value;
        var second = SecondInput.Value;

        if (_shownMode == KsThresholdGateTemperatureMode.Range)
            RangeChanged?.Invoke(first, second);
        else
            TargetAndToleranceChanged?.Invoke(first, second);
    }

    /// <summary>
    ///     A number from the gate, unless the player is in the middle of typing or dragging one into the box.
    /// </summary>
    private static void Show(KsTguiNumberInput input, float value, bool force)
    {
        if (force || !input.IsEditing && !input.IsDragging)
            input.SetValue(value);
    }

    /// <summary>
    ///     What the gate's inlet holds, as the server last said.
    /// </summary>
    public void UpdateInlet(float temperature, float pressure)
    {
        InletTemperatureRow.Text = Loc.GetString("ks-threshold-gate-ui-value-kelvin", ("value", temperature));
        InletPressureRow.Text = Loc.GetString("ks-threshold-gate-ui-value-kilopascal", ("value", pressure));
    }

    public void UpdateState(KsThresholdGateComponent gate)
    {
        FlowRow.Text = Loc.GetString(gate.Flowing ? "ks-threshold-gate-ui-flowing" : "ks-threshold-gate-ui-closed");
        FlowRow.TextColor = KsTguiColors.Bright(gate.Flowing ? KsTguiColor.Good : KsTguiColor.Bad);
        _criteria = gate.Criteria;
        PowerButton.Selected = gate.Enabled;
        PowerButton.Text = Loc.GetString(gate.Enabled ? "ks-threshold-gate-ui-on" : "ks-threshold-gate-ui-off");
        PowerButton.Icon = gate.Enabled ? KsTguiIcons.Power : KsTguiIcons.Times;

        if (!_allowedShown)
        {
            _allowedShown = true;
            var temperature = KsSharedThresholdGateSystem.IsAllowed(gate, KsThresholdGateCriteria.Temperature);
            var pressure = KsSharedThresholdGateSystem.IsAllowed(gate, KsThresholdGateCriteria.Pressure);
            if (temperature)
                CriteriaOption.AddItem(Loc.GetString("ks-threshold-gate-ui-criteria-temperature"), (int)KsThresholdGateCriteria.Temperature);
            if (pressure)
                CriteriaOption.AddItem(Loc.GetString("ks-threshold-gate-ui-criteria-pressure"), (int)KsThresholdGateCriteria.Pressure);
            if (temperature && pressure)
                CriteriaOption.AddItem(Loc.GetString("ks-threshold-gate-ui-criteria-both"), (int)KsThresholdGateCriteria.Both);

            // With one thing to measure there is nothing to choose.
            CriteriaRow.Visible = CriteriaOption.ItemCount > 1;

            FirstInput.MinValue = gate.MinTemperature;
            FirstInput.MaxValue = gate.MaxTemperature;
            SecondInput.MaxValue = gate.MaxTemperature;
            PressureInput.MinValue = gate.MinPressure;
            PressureInput.MaxValue = gate.MaxPressure;
        }

        CriteriaOption.TrySelectId((int)gate.Criteria);
        TemperatureDimmer.Visible = TemperatureNotice.Visible = !KsSharedThresholdGateSystem.UsesTemperature(gate);
        PressureDimmer.Visible = PressureNotice.Visible = !KsSharedThresholdGateSystem.UsesPressure(gate);
        TemperatureInvertedOption.TrySelectId(gate.TemperatureInverted ? 1 : 0);
        PressureInvertedOption.TrySelectId(gate.PressureInverted ? 1 : 0);
        ModeOption.TrySelectId((int)gate.TemperatureMode);

        var range = gate.TemperatureMode == KsThresholdGateTemperatureMode.Range;
        var modeChanged = _shownMode != gate.TemperatureMode;
        if (modeChanged)
        {
            _shownMode = gate.TemperatureMode;
            _firstRow.Label = Loc.GetString(range ? "ks-threshold-gate-ui-minimum" : "ks-threshold-gate-ui-target");
            _secondRow.Label = Loc.GetString(range ? "ks-threshold-gate-ui-maximum" : "ks-threshold-gate-ui-tolerance");
            SecondInput.MinValue = range ? gate.MinTemperature : 0.1f;

        }

        // The gate's flow changes its state all the time, and that mustn't throw away what is being typed here.
        Show(FirstInput, range ? gate.RangeMinimum : gate.TargetTemperature, modeChanged);
        Show(SecondInput, range ? gate.RangeMaximum : gate.Tolerance, modeChanged);
        Show(PressureInput, gate.PressureThreshold, force: false);
    }
}
