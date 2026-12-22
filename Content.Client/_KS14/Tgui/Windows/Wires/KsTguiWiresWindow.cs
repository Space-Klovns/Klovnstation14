using Content.Client._KS14.Tgui.Controls;
using Content.Client.UserInterface.Controls;
using Content.Shared.Wires;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._KS14.Tgui.Windows.Wires;

/// <summary>
///     The wire panel in a tgui window: the stock panel's wires (click a wire to cut or mend it, its contacts to pulse it)
///         and its status lights, under tgui's title bar and in Sections.
/// </summary>
public sealed partial class KsTguiWiresWindow : FancyWindow
{
    [Dependency] private IResourceCache _resourceCache = default!;

    // The stock panel's gap at each end of the row of wires.
    private const float WireRowEndMargin = 20f;
    // Room for a cut wire's halves to tilt without meeting the next wire.
    private const int WireGap = 8;
    private const int StatusColumns = 3;
    private const int StatusGap = 6;

    private readonly KsTguiSection _wireSection;
    private readonly BoxContainer _wiresBox;
    private readonly KsTguiSection _statusSection;
    private readonly GridContainer _statusGrid;

    // The wires shown, in order, and the seed that bent them: a state with the same wires only updates them, so a cut can
    //     spring apart.
    private readonly List<(int Id, WireColor Color, WireLetter Letter)> _shownWires = new();
    private readonly List<KsTguiWireControl> _wires = new();
    private int _shownSeed;

    public event Action<int, WiresAction>? OnAction;

    public KsTguiWiresWindow()
    {
        IoCManager.InjectDependencies(this);

        Title = Loc.GetString("ks-tgui-wires-title");
        Resizable = false;
        MinWidth = 320f;

        var root = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = KsTguiSection.Gap,
            Margin = new Thickness(6f),
        };

        // The title bar has the guidebook's "?", so the panel's own help is the bay's tooltip. A wire's tooltip wins over it.
        _wireSection = new KsTguiSection
        {
            ToolTip = Loc.GetString("wires-menu-help-popup"),
            MouseFilter = MouseFilterMode.Pass,
        };
        _wiresBox = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            SeparationOverride = WireGap,
            HorizontalAlignment = HAlignment.Center,
            Margin = new Thickness(WireRowEndMargin, 0f),
        };
        _wireSection.AddChild(_wiresBox);
        root.AddChild(_wireSection);

        _statusSection = new KsTguiSection();
        // Equal gaps both ways: GridContainer measures and arranges them crossed (see the ui skill).
        _statusGrid = new GridContainer
        {
            Columns = StatusColumns,
            HSeparationOverride = StatusGap,
            VSeparationOverride = StatusGap,
        };
        _statusSection.AddChild(_statusGrid);
        root.AddChild(_statusSection);

        ContentsContainer.AddChild(root);
    }

    public void Populate(WiresBoundUserInterfaceState state)
    {
        Title = state.BoardName;
        _wireSection.Title = state.SerialNumber == null
            ? null
            : Loc.GetString("ks-tgui-wires-serial", ("serial", state.SerialNumber));

        if (SameWires(state))
        {
            for (var i = 0; i < _wires.Count; i++)
            {
                _wires[i].SetCut(state.WiresList[i].IsCut);
            }
        }
        else
        {
            BuildWires(state);
        }

        _statusGrid.RemoveAllChildren();
        foreach (var status in state.Statuses)
        {
            if (status.Value is StatusLightData lightData)
                _statusGrid.AddChild(new KsTguiStatusLight(lightData, _resourceCache));
            else
                _statusGrid.AddChild(new Label { Text = status.ToString() });
        }

        _statusSection.Visible = state.Statuses.Length > 0;
    }

    private bool SameWires(WiresBoundUserInterfaceState state)
    {
        var wires = state.WiresList;
        if (state.WireSeed != _shownSeed || wires.Length != _shownWires.Count)
            return false;

        for (var i = 0; i < wires.Length; i++)
        {
            if (_shownWires[i] != (wires[i].Id, wires[i].Color, wires[i].Letter))
                return false;
        }

        return true;
    }

    private void BuildWires(WiresBoundUserInterfaceState state)
    {
        _wiresBox.RemoveAllChildren();
        _shownWires.Clear();
        _wires.Clear();
        _shownSeed = state.WireSeed;

        // Seeded by the board, so each wire hangs the same way every time the panel is opened.
        var random = new Random(state.WireSeed);
        foreach (var wire in state.WiresList)
        {
            var control = new KsTguiWireControl(wire.Color, wire.Letter, wire.IsCut, KsTguiWireShape.FromRandom(random), _resourceCache)
            {
                VerticalAlignment = VAlignment.Bottom,
            };
            _wiresBox.AddChild(control);
            _shownWires.Add((wire.Id, wire.Color, wire.Letter));
            _wires.Add(control);

            var wireId = wire.Id;
            control.WireClicked += () => OnAction?.Invoke(wireId, control.IsCut ? WiresAction.Mend : WiresAction.Cut);
            control.ContactsClicked += () => OnAction?.Invoke(wireId, WiresAction.Pulse);
        }
    }
}
