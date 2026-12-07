using System.Globalization;
using System.Linq;
using Content.Shared._KS14.Procedural.Editor;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._KS14.Procedural.Editor;

public sealed partial class KsProcgenThemeEditorPanel
{
    private sealed record GasRow(BoxContainer Container, OptionButton Gas, LineEdit Fraction);
    private readonly List<GasRow> _gasRows = new();
    private string[] _gasChoices = [];

    private void InitializeUtilityControls()
    {
        RebaseElectrical.OnPressed += _ => Request(KsProcgenThemeEditorAction.RebaseElectrical);
        PowerExplanation.SetMessage(Loc.GetString("ks-procgen-theme-power-help"));
        foreach (var checkbox in new[] { CustomGas, GasVacuum, StableGas, CustomPower, OperatingPower, OverrideCharge, BatteryOnly })
            checkbox.OnToggled += _ => { UpdateUtilityVisibility(); UpdateButtons(); };
        foreach (var input in new[] { GasTemperature, GasPressure, GasTicks, PowerMargin, PowerStartup, PowerTicks, PowerCharge })
            input.OnTextChanged += _ => UpdateButtons();
        AddGas.OnPressed += _ =>
        {
            if (_gasRows.Count >= KsProcgenThemeUtilityValues.MaximumGases) return;
            var unused = _gasChoices.FirstOrDefault(id => !_gasRows.Any(row => Selected(row.Gas) == id));
            if (unused == null) return;
            AddGasRow(unused, 0f);
            UpdateButtons();
        };
    }

    private void WriteUtilityValues(KsProcgenThemeUtilityValues values, string[]? choices)
    {
        if (choices != null) _gasChoices = choices;
        CustomGas.Pressed = values.CustomAtmosphere; GasVacuum.Pressed = values.Vacuum;
        GasTemperature.Text = Number(values.TemperatureKelvin); GasPressure.Text = Number(values.PressureKPa);
        StableGas.Pressed = values.StableGas; GasTicks.Text = values.GasObservationTicks.ToString(CultureInfo.InvariantCulture);
        CustomPower.Pressed = values.CustomElectrical; PowerMargin.Text = Number(values.DemandMargin);
        OperatingPower.Pressed = values.OperatingPower; PowerStartup.Text = values.StartupTicks.ToString(CultureInfo.InvariantCulture);
        PowerTicks.Text = values.PowerObservationTicks.ToString(CultureInfo.InvariantCulture);
        OverrideCharge.Pressed = values.OverrideCharge; PowerCharge.Text = Number(values.InitialChargeFraction);
        BatteryOnly.Pressed = values.AllowBatteryOnly;
        foreach (var row in _gasRows)
        {
            _choices.Remove(row.Gas);
            GasRows.RemoveChild(row.Container);
        }
        _gasRows.Clear();
        foreach (var pair in values.Fractions.OrderBy(pair => pair.Key, StringComparer.Ordinal)) AddGasRow(pair.Key, pair.Value);
        UpdateUtilityVisibility();
    }

    private void AddGasRow(string gasId, float fraction)
    {
        var container = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 4 };
        var gas = new OptionButton { HorizontalExpand = true };
        Fill(gas, _gasChoices, gasId);
        var amount = new LineEdit { Text = Number(fraction), MinWidth = 100 };
        var remove = new Button { Text = Loc.GetString("ks-procgen-theme-gas-remove") };
        var row = new GasRow(container, gas, amount);
        container.AddChild(gas); container.AddChild(amount); container.AddChild(remove);
        GasRows.AddChild(container); _gasRows.Add(row);
        gas.OnItemSelected += args => { gas.SelectId(args.Id); UpdateButtons(); };
        amount.OnTextChanged += _ => UpdateButtons();
        remove.OnPressed += _ =>
        {
            _gasRows.Remove(row); _choices.Remove(gas); GasRows.RemoveChild(container); UpdateButtons();
        };
    }

    private KsProcgenThemeUtilityValues ReadUtilityValues()
    {
        var fractions = new Dictionary<string, float>(StringComparer.Ordinal);
        foreach (var row in _gasRows)
        {
            var id = Selected(row.Gas);
            if (!fractions.TryAdd(id, Float(row.Fraction.Text))) fractions[id] = float.NaN;
        }
        return new()
        {
            CustomAtmosphere = CustomGas.Pressed, Vacuum = GasVacuum.Pressed,
            TemperatureKelvin = Float(GasTemperature.Text), PressureKPa = Float(GasPressure.Text), Fractions = fractions,
            StableGas = StableGas.Pressed, GasObservationTicks = Integer(GasTicks.Text),
            CustomElectrical = CustomPower.Pressed, DemandMargin = Float(PowerMargin.Text), OperatingPower = OperatingPower.Pressed,
            StartupTicks = Integer(PowerStartup.Text), PowerObservationTicks = Integer(PowerTicks.Text),
            OverrideCharge = OverrideCharge.Pressed, InitialChargeFraction = Float(PowerCharge.Text), AllowBatteryOnly = BatteryOnly.Pressed,
        };
    }

    private bool UtilityFieldsValid(KsProcgenThemeEditorValues values)
    {
        var settings = values.Utilities;
        var valid = settings.ValidFields() && (!settings.CustomAtmosphere || settings.Vacuum ||
            settings.Fractions.Count != 0 && Math.Abs(settings.Fractions.Values.Sum(value => (double) value) - 1.0) <= 0.000001) &&
            (!settings.CustomElectrical || values.ElectricalProfile.Length != 0);
        UtilityValidation.Visible = !valid;
        UtilityValidation.SetMessage(Loc.GetString("ks-procgen-theme-utility-invalid"));
        return valid;
    }

    private void ApplyUtilityEvidence(KsProcgenThemeEditorState state)
    {
        ElectricalBaseStatus.SetMessage(Loc.GetString(!state.HasCapturedElectricalBase ? "ks-procgen-theme-base-uncaptured" :
            state.ElectricalBaseOrigin == KsProcgenElectricalBaseOrigin.RecoveredEffective
                ? "ks-procgen-theme-base-recovered" : "ks-procgen-theme-base-captured"));
        ElectricalRebaseReview.Visible = state.ElectricalRebaseChanges.Length != 0;
        ElectricalRebaseReview.Text = Loc.GetString("ks-procgen-theme-rebase-review") + "\n" + string.Join("\n", state.ElectricalRebaseChanges);
    }

    private void UpdateUtilityVisibility()
    {
        GasEditor.Visible = CustomGas.Pressed; PowerEditor.Visible = CustomPower.Pressed;
        GasRows.Visible = !GasVacuum.Pressed; AddGas.Visible = !GasVacuum.Pressed;
        GasPressure.Editable = !GasVacuum.Pressed; GasTicks.Editable = StableGas.Pressed;
        PowerCharge.Editable = OverrideCharge.Pressed;
    }

    private static string Number(float value) => value.ToString("R", CultureInfo.InvariantCulture);
    private static float Float(string text) => float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : float.NaN;
    private static int Integer(string text) => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : int.MinValue;
}
