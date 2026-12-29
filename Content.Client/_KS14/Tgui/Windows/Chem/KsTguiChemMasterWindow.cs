using System.Linq;
using System.Numerics;
using Content.Client._KS14.Tgui.Controls;
using Content.Client.UserInterface.Controls;
using Content.Shared._KS14.Chemistry.ChemMaster;
using Content.Shared.Chemistry;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;
using Robust.Client.GameObjects;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;

namespace Content.Client._KS14.Tgui.Windows.Chem;

/// <summary>
///     The ChemMaster laid out after tgui's <c>ChemMaster</c>: one scrolling page of sections (the input container, the
///         buffer, the output container and packaging) in place of the stock window's two tabs. The reagent rows carry
///         the stock transfer amounts, and the plumbing valve, the sort cycle and the draw source keep their buttons.
/// </summary>
public sealed partial class KsTguiChemMasterWindow : FancyWindow
{
    [Dependency] private IPrototypeManager _prototypeManager = default!;
    [Dependency] private IEntityManager _entityManager = default!;

    private readonly KsTguiSection _inputSection;
    private readonly KsTguiSection _bufferSection;
    private readonly KsTguiSection _outputSection;
    private readonly KsTguiReagentList _inputList = new();
    private readonly KsTguiReagentList _bufferList = new();
    private readonly KsTguiReagentList _outputList = new();
    private readonly KsTguiChemMasterPackaging _packaging;
    private readonly KsTguiButton _sortButton;

    public event Action<ItemSlotButtonPressedEvent>? OnInputEjectPressed;
    public event Action<ItemSlotButtonPressedEvent>? OnOutputEjectPressed;
    public event Action? OnToggleValveButtonPressed;
    public event Action<ChemMasterMode>? OnModePressed;
    public event Action? OnSortPressed;
    public event Action<ChemMasterDrawSource>? OnDrawSourcePressed;
    public event Action<uint>? OnPillTypePressed;
    public event Action<uint, uint, string>? OnCreatePillsPressed;
    public event Action<uint, string>? OnCreateBottlePressed;
    public event Action<ReagentId, ChemMasterReagentAmount, bool>? OnReagentButtonPressed;

    /// <summary>
    ///     The player changed an output field, for the machine to remember.
    /// </summary>
    public event Action<KsChemMasterRememberField, uint, string?>? OnRemember;

    /// <summary>
    ///     The player relabelled the input container; empty removes its label.
    /// </summary>
    public event Action<string>? OnRelabel;

    private readonly BoxContainer _inputLabelRow;

    private readonly LineEdit _inputLabelEdit;

    /// <summary>
    ///     The longest label the machine writes, from its <c>KsSlotLabeler</c>.
    /// </summary>
    public void SetRelabelMaxLength(int maxLength)
    {
        _inputLabelEdit.IsValid = text => text.Length <= maxLength;
    }

    public KsTguiChemMasterWindow()
    {
        IoCManager.InjectDependencies(this);

        Title = Loc.GetString("chem-master-bound-user-interface-title");
        MinSize = new Vector2(640f, 360f);
        SetSize = new Vector2(640f, 760f);

        // Input container.
        ValveButton = new KsTguiButton { Text = Loc.GetString("chem-master-window-valve-closed") };
        ValveButton.OnPressed += _ => OnToggleValveButtonPressed?.Invoke();
        InputEjectButton = new KsTguiItemSlotButton { SlotId = SharedChemMaster.InputSlotName };
        InputEjectButton.SlotPressed += message => OnInputEjectPressed?.Invoke(message);
        _inputSection = new KsTguiSection
        {
            Title = Loc.GetString("ks-tgui-chem-input-container"),
            Buttons = MakeRow(ValveButton, InputEjectButton),
        };

        // Relabelling the container in the slot, sent on Enter or the button.
        _inputLabelEdit = new LineEdit
        {
            HorizontalExpand = true,
            PlaceHolder = Loc.GetString("ks-tgui-chem-container-label-placeholder"),
        };
        _inputLabelEdit.OnTextEntered += args => OnRelabel?.Invoke(args.Text);
        var relabelButton = new KsTguiButton { Text = Loc.GetString("ks-tgui-chem-container-relabel"), Icon = KsTguiIcons.Edit };
        relabelButton.OnPressed += _ => OnRelabel?.Invoke(_inputLabelEdit.Text);
        _inputLabelRow = MakeRow(_inputLabelEdit, relabelButton);
        _inputLabelRow.Margin = new Thickness(0f, 0f, 0f, 4f);
        _inputSection.AddChild(_inputLabelRow);
        _inputList.OnAmountPressed += (reagent, amount) => OnReagentButtonPressed?.Invoke(reagent, amount, false);
        _inputSection.AddChild(_inputList);

        // Buffer.
        _sortButton = new KsTguiButton { Text = Loc.GetString("chem-master-window-sort-type-none"), Icon = KsTguiIcons.Exchange };
        _sortButton.OnPressed += _ => OnSortPressed?.Invoke();
        BufferTransferButton = new KsTguiButton { Text = Loc.GetString("chem-master-window-transfer-button"), Icon = KsTguiIcons.Exchange };
        BufferTransferButton.OnPressed += _ => OnModePressed?.Invoke(ChemMasterMode.Transfer);
        BufferDiscardButton = new KsTguiButton { Text = Loc.GetString("chem-master-window-discard-button"), Icon = KsTguiIcons.Trash };
        BufferDiscardButton.OnPressed += _ => OnModePressed?.Invoke(ChemMasterMode.Discard);
        _bufferSection = new KsTguiSection
        {
            Title = Loc.GetString("chem-master-window-buffer-text"),
            Buttons = MakeRow(_sortButton, BufferTransferButton, BufferDiscardButton),
        };
        _bufferList.OnAmountPressed += (reagent, amount) => OnReagentButtonPressed?.Invoke(reagent, amount, true);
        _bufferSection.AddChild(_bufferList);

        // Output container.
        OutputEjectButton = new KsTguiItemSlotButton { SlotId = SharedChemMaster.OutputSlotName };
        OutputEjectButton.SlotPressed += message => OnOutputEjectPressed?.Invoke(message);
        _outputSection = new KsTguiSection
        {
            Title = Loc.GetString("ks-tgui-chem-output-container"),
            Buttons = OutputEjectButton,
        };
        _outputSection.AddChild(_outputList);

        _packaging = new KsTguiChemMasterPackaging(_prototypeManager, _entityManager.System<SpriteSystem>());
        _packaging.OnDrawSourcePressed += source => OnDrawSourcePressed?.Invoke(source);
        _packaging.OnPillTypePressed += type => OnPillTypePressed?.Invoke(type);
        _packaging.OnCreatePillsPressed += (dosage, number, label) => OnCreatePillsPressed?.Invoke(dosage, number, label);
        _packaging.OnCreateBottlePressed += (dosage, label) => OnCreateBottlePressed?.Invoke(dosage, label);
        _packaging.OnRemember += (field, amount, label) => OnRemember?.Invoke(field, amount, label);

        var root = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = KsTguiSection.Gap,
            Margin = new Thickness(6f),
            HorizontalExpand = true,
        };
        root.AddChild(_inputSection);
        root.AddChild(_bufferSection);
        root.AddChild(_outputSection);
        root.AddChild(_packaging);

        // Window.Content scrollable is overflow-y: scroll, so the bar's column is there whether or not anything overflows.
        var scroll = new KsTguiScrollContainer { HScrollEnabled = false, ReserveVertical = true, HorizontalExpand = true, VerticalExpand = true };
        scroll.AddChild(root);
        ContentsContainer.AddChild(scroll);
    }

    public KsTguiButton ValveButton { get; }

    public KsTguiItemSlotButton InputEjectButton { get; }

    public KsTguiItemSlotButton OutputEjectButton { get; }

    public KsTguiButton BufferTransferButton { get; }

    public KsTguiButton BufferDiscardButton { get; }

    public KsTguiButton OutputBufferDraw => _packaging.BufferDraw;

    public KsTguiButton OutputBeakerDraw => _packaging.BeakerDraw;

    public KsTguiButton CreatePillButton => _packaging.CreatePillButton;

    public KsTguiButton CreateBottleButton => _packaging.CreateBottleButton;

    public KsTguiButton SortButton => _sortButton;

    public KsTguiImageButton[] PillTypeButtons => _packaging.PillTypeButtons;

    public LineEdit LabelLineEdit => _packaging.LabelLineEdit;

    public KsTguiNumberInput PillNumber => _packaging.PillNumber;

    public KsTguiNumberInput PillDosage => _packaging.PillDosage;

    public KsTguiNumberInput BottleDosage => _packaging.BottleDosage;

    public string LabelLine
    {
        get => LabelLineEdit.Text;
        set => LabelLineEdit.Text = value;
    }

    internal static BoxContainer MakeRow(params Control[] children)
    {
        var row = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal };
        foreach (var child in children)
        {
            row.AddChild(child);
        }

        return row;
    }

    public void UpdateState(ChemMasterBoundUserInterfaceState state)
    {
        UpdatePanelInfo(state);

        InputEjectButton.Filled = state.InputContainerInfo is not null;
        _inputLabelRow.Visible = state.InputContainerInfo is not null;
        if (!_inputLabelEdit.HasKeyboardFocus())
            _inputLabelEdit.Text = state.KsInputLabel ?? string.Empty;
        OutputEjectButton.Filled = state.OutputContainerInfo is not null;

        ValveButton.Text = Loc.GetString(state.ValveOpen
            ? "chem-master-window-valve-open"
            : "chem-master-window-valve-closed");
        ValveButton.Selected = state.ValveOpen;

        _packaging.UpdateState(state);
    }

    private void UpdatePanelInfo(ChemMasterBoundUserInterfaceState state)
    {
        // tg's one toggle is green while moving reagents and red while destroying them (ChemMaster.tsx:199), so the chosen
        //      mode takes its colour here and not Selected's green.
        BufferTransferButton.Selected = state.Mode == ChemMasterMode.Transfer;
        BufferDiscardButton.Color = state.Mode == ChemMasterMode.Discard ? KsTguiColor.Red : KsTguiColor.Default;

        ShowContainer(_inputList, state.InputContainerInfo, canMove: true);
        ShowContainer(_outputList, state.OutputContainerInfo, canMove: false);
        ShowBuffer(state);

        _sortButton.Text = state.SortingType switch
        {
            ChemMasterSortingType.Alphabetical => Loc.GetString("chem-master-window-sort-type-alphabetical"),
            ChemMasterSortingType.Quantity => Loc.GetString("chem-master-window-sort-type-quantity"),
            ChemMasterSortingType.Latest => Loc.GetString("chem-master-window-sort-type-latest"),
            _ => Loc.GetString("chem-master-window-sort-type-none"),
        };
    }

    private void ShowBuffer(ChemMasterBoundUserInterfaceState state)
    {
        if (!state.BufferReagents.Any())
        {
            _bufferList.ShowEmpty(Loc.GetString("chem-master-window-buffer-empty-text"));
            return;
        }

        var rows = state.BufferReagents.Select(ToRow);
        rows = state.SortingType switch
        {
            ChemMasterSortingType.Alphabetical => rows.OrderBy(row => row.Name),
            ChemMasterSortingType.Quantity => rows.OrderByDescending(row => row.Quantity),
            ChemMasterSortingType.Latest => rows.Reverse(),
            _ => rows,
        };

        _bufferList.Show(
            $"{Loc.GetString("chem-master-window-buffer-label")} ",
            state.BufferCurrentVolume ?? FixedPoint2.Zero,
            unit: "u",
            rows,
            canMove: true);
    }

    private void ShowContainer(KsTguiReagentList list, ContainerInfo? info, bool canMove)
    {
        if (info is null)
        {
            list.ShowEmpty(Loc.GetString("chem-master-window-no-container-loaded-text"));
            return;
        }

        var rows = new List<KsReagentListRow>();
        foreach (var (id, quantity) in info.Entities ?? [])
            rows.Add(new KsReagentListRow(default, id, null, quantity));

        rows.AddRange((info.Reagents ?? []).Select(ToRow));
        list.Show($"{info.DisplayName}: ", info.CurrentVolume, unit: $"/{info.MaxVolume}", rows, canMove);
    }

    private KsReagentListRow ToRow(ReagentQuantity reagent)
    {
        _prototypeManager.TryIndex(reagent.Reagent.Prototype, out ReagentPrototype? prototype);
        var name = prototype?.LocalizedName ?? Loc.GetString("chem-master-window-unknown-reagent-text");
        return new KsReagentListRow(reagent.Reagent, name, prototype?.SubstanceColor, reagent.Quantity);
    }
}
