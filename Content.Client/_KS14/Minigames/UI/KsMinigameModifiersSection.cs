using Content.Client._KS14.Tgui.Controls;
using Content.Shared._KS14.Minigames;
using Content.Shared._KS14.Minigames.Modifiers;
using Content.Shared.Eui;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;

namespace Content.Client._KS14.Minigames.UI;

/// <summary>
///     The modifiers the host can turn on for the lobby: one row per offered modifier with a checkbox (name, description
///         tooltip) and, for a slider modifier, a slider to its right. Rows persist across states, so a drag is not
///         interrupted. Everyone in the lobby sees what is on; only the host can change it while gathering.
/// </summary>
public sealed class KsMinigameModifiersSection : BoxContainer
{
    private const float RowsMaxHeight = 220f;

    private readonly IPrototypeManager _prototypes;
    private readonly Action<EuiMessageBase> _send;
    private readonly KsTguiSection _section = new();
    private readonly BoxContainer _rows = new() { Orientation = LayoutOrientation.Vertical, SeparationOverride = 4 };
    private readonly Dictionary<ProtoId<KsMinigameModifierPrototype>, KsMinigameModifierRow> _rowByModifier = new();

    public KsMinigameModifiersSection(IPrototypeManager prototypes, Action<EuiMessageBase> send)
    {
        _prototypes = prototypes;
        _send = send;

        Orientation = LayoutOrientation.Vertical;

        _section.Title = Loc.GetString("ks-tgui-minigames-modifiers-heading");
        // ReturnMeasure: a scroll container otherwise measures zero tall, and the window, which sizes to its content,
        //      gave the rows no room at all.
        var scroll = new KsTguiScrollContainer { MaxHeight = RowsMaxHeight, HScrollEnabled = false, ReturnMeasure = true };
        scroll.AddChild(_rows);
        _section.AddChild(scroll);
        AddChild(_section);
    }

    public void SetState(
        ProtoId<KsMinigamePrototype> type,
        IReadOnlyDictionary<ProtoId<KsMinigameModifierPrototype>, float> modifiers,
        bool enabled)
    {
        var offered = KsMinigameModifierRules.GetOffered(_prototypes, type);
        Visible = offered.Count > 0;
        if (!Visible)
            return;

        foreach (var modifier in offered)
        {
            if (!_rowByModifier.TryGetValue(modifier.ID, out var row))
            {
                row = new KsMinigameModifierRow(_prototypes, _send, modifier);
                _rowByModifier[modifier.ID] = row;
                _rows.AddChild(row);
            }

            row.Update(modifiers, enabled);
        }
    }

    private sealed class KsMinigameModifierRow : BoxContainer
    {
        private readonly IPrototypeManager _prototypes;
        private readonly Action<EuiMessageBase> _send;
        private readonly KsMinigameModifierPrototype _modifier;
        private readonly KsTguiCheckboxButton _checkbox = new();
        private readonly KsTguiSlider _slider = new() { MinWidth = 140 };

        private bool _checked;

        public KsMinigameModifierRow(IPrototypeManager prototypes, Action<EuiMessageBase> send, KsMinigameModifierPrototype modifier)
        {
            _prototypes = prototypes;
            _send = send;
            _modifier = modifier;

            Orientation = LayoutOrientation.Horizontal;
            SeparationOverride = 8;

            _checkbox.Text = Loc.GetString(modifier.Name);
            _checkbox.ToolTip = Loc.GetString(modifier.Description);
            _checkbox.HorizontalExpand = true;

            if (modifier.Slider is { } slider)
            {
                _slider.MinValue = slider.Min;
                _slider.MaxValue = slider.Max;
                _slider.Step = slider.Step;
                _slider.Format = value => Loc.GetString(slider.Format, ("value", RoundToStep(value, slider.Step)));
                _slider.Value = slider.Default;
            }
            else
            {
                _slider.Visible = false;
            }

            _checkbox.Toggled += on =>
            {
                _checked = on;
                _slider.Disabled = !on;
                _send(new KsMinigamesSetModifierMessage(modifier.ID, on, _slider.Value));
            };
            _slider.OnChanged += value =>
            {
                if (_checked)
                    _send(new KsMinigamesSetModifierMessage(modifier.ID, true, value));
            };

            AddChild(_checkbox);
            AddChild(_slider);
        }

        public void Update(IReadOnlyDictionary<ProtoId<KsMinigameModifierPrototype>, float> modifiers, bool enabled)
        {
            _checked = modifiers.TryGetValue(_modifier.ID, out var value);
            if (_checkbox.Checked != _checked)
                _checkbox.Checked = _checked;

            var conflict = _checked ? null : KsMinigameModifierRules.FindConflict(_modifier, modifiers, _prototypes);
            var rowEnabled = enabled && conflict == null;

            _checkbox.Disabled = !rowEnabled;
            _checkbox.ToolTip = conflict is { } conflictId
                ? Loc.GetString("ks-tgui-minigames-modifier-conflict", ("name", Loc.GetString(_prototypes.Index(conflictId).Name)))
                : Loc.GetString(_modifier.Description);

            if (_modifier.Slider is { } slider)
            {
                // Disabled while unchecked, as the checkbox's own toggle leaves it: a value set there would be lost on
                //      the next state anyway.
                _slider.Disabled = !rowEnabled || !_checked;
                if (!_slider.IsPressed && !_slider.IsEditing)
                    _slider.Value = _checked ? value : slider.Default;
            }
        }

        /// <summary>A double, rounded as one: a float 1.3 widened for the locale reads 1.2999999523162842.</summary>
        private static double RoundToStep(float value, float step)
        {
            var decimals = 0;
            var scaled = step;
            while (decimals < 6 && MathF.Abs(scaled - MathF.Round(scaled)) > 1e-4f)
            {
                scaled *= 10f;
                decimals++;
            }

            return Math.Round((double) value, decimals);
        }
    }
}
