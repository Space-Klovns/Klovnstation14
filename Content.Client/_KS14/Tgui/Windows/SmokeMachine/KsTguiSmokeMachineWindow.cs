using System.Numerics;
using Content.Client._KS14.Tgui.Controls;
using Content.Client.UserInterface.Controls;
using Content.Shared._KS14.Chemistry.SmokeMachine;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;

namespace Content.Client._KS14.Tgui.Windows.SmokeMachine;

/// <summary>
///     tgui's SmokeMachine: the dispersal tank with its power switch, a range button per setting, and the tank's contents
///         with a purge button.
/// </summary>
public sealed partial class KsTguiSmokeMachineWindow : FancyWindow
{
    /// <summary>
    ///     tg's tank bar turns bad below 30%.
    /// </summary>
    private const float LowTankFraction = 0.3f;

    [Dependency] private IPrototypeManager _prototypeManager = default!;

    private readonly KsTguiButton _powerButton;
    private readonly KsTguiProgressBar _tankBar;
    private readonly BoxContainer _rangeButtons;
    private readonly BoxContainer _contents;

    /// <summary>
    ///     The power the player asked for: the opposite of what the window shows.
    /// </summary>
    public event Action<bool>? OnSetPower;
    public event Action<int>? OnSetSetting;
    public event Action? OnPurge;

    public KsTguiSmokeMachineWindow()
    {
        IoCManager.InjectDependencies(this);

        Title = Loc.GetString("ks-tgui-smoke-machine-title");
        MinSize = new Vector2(350f, 0f);
        SetWidth = 350f;

        var root = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = KsTguiSection.Gap,
            Margin = new Thickness(6f),
        };

        _powerButton = new KsTguiButton();
        _powerButton.OnPressed += _ => OnSetPower?.Invoke(!_powerButton.Selected);
        var tankSection = new KsTguiSection { Title = Loc.GetString("ks-tgui-smoke-machine-tank"), Buttons = _powerButton };
        var tankBody = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = KsTguiSection.Gap };
        _tankBar = new KsTguiProgressBar { HorizontalExpand = true };
        _tankBar.AddRange(KsTguiColor.Bad, float.NegativeInfinity, LowTankFraction);
        tankBody.AddChild(_tankBar);
        var settings = new KsTguiLabeledList();
        _rangeButtons = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal };
        settings.AddItem(Loc.GetString("ks-tgui-smoke-machine-range")).XamlChildren.Add(_rangeButtons);
        tankBody.AddChild(settings);
        tankSection.AddChild(tankBody);
        root.AddChild(tankSection);

        var purgeButton = new KsTguiButton { Text = Loc.GetString("ks-tgui-smoke-machine-purge"), Icon = KsTguiIcons.Trash };
        purgeButton.OnPressed += _ => OnPurge?.Invoke();
        var contentsSection = new KsTguiSection { Title = Loc.GetString("ks-tgui-smoke-machine-contents"), Buttons = purgeButton };
        _contents = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical };
        contentsSection.AddChild(_contents);
        root.AddChild(contentsSection);

        ContentsContainer.AddChild(root);
    }

    /// <summary>
    ///     The power the window last showed.
    /// </summary>
    public bool ShownOn { get; private set; }

    public void Update(KsSmokeMachineComponent machine, Solution? tank)
    {
        var volume = tank?.Volume ?? FixedPoint2.Zero;
        var maxVolume = tank?.MaxVolume ?? FixedPoint2.Zero;
        ShownOn = machine.On;
        _powerButton.Text = Loc.GetString(machine.On ? "ks-tgui-smoke-machine-on" : "ks-tgui-smoke-machine-off");
        _powerButton.Icon = machine.On ? KsTguiIcons.Power : KsTguiIcons.Times;
        _powerButton.Selected = machine.On;

        // As tg: the bar is the fraction full, so its colour ranges are fractions too.
        _tankBar.Value = maxVolume > 0 ? volume.Float() / maxVolume.Float() : 0f;
        _tankBar.Text = Loc.GetString("ks-tgui-smoke-machine-volume", ("volume", volume.Float()), ("max", maxVolume.Float()));

        _rangeButtons.RemoveAllChildren();
        for (var setting = 1; setting <= machine.MaxSetting; setting++)
        {
            var chosen = setting;
            var button = new KsTguiButton
            {
                Text = (setting * machine.RangePerSetting).ToString(),
                Icon = KsTguiIcons.Plus,
                Selected = setting == machine.Setting,
            };
            button.OnPressed += _ => OnSetSetting?.Invoke(chosen);
            _rangeButtons.AddChild(button);
        }

        _contents.RemoveAllChildren();
        foreach (var quantity in tank?.Contents ?? [])
        {
            var name = _prototypeManager.TryIndex<ReagentPrototype>(quantity.Reagent.Prototype, out var reagent)
                ? reagent.LocalizedName
                : quantity.Reagent.Prototype.ToString();
            // The reagent's colour as a strip beside it, as the dispenser's reagent cards show it.
            var row = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 4 };
            row.AddChild(new PanelContainer
            {
                SetWidth = 4f,
                VerticalExpand = true,
                PanelOverride = new StyleBoxFlat { BackgroundColor = reagent?.SubstanceColor ?? Color.White },
            });
            row.AddChild(new Label
            {
                Text = Loc.GetString("ks-tgui-smoke-machine-reagent", ("amount", quantity.Quantity.Float()), ("reagent", name)),
                StyleClasses = { "KsTguiLabelKey" },
            });
            _contents.AddChild(row);
        }
    }
}
