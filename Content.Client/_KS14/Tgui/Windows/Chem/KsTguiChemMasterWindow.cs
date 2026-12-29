using System.Linq;
using System.Numerics;
using Content.Client._KS14.Tgui.Controls;
using Content.Client.Stylesheets;
using Content.Client.UserInterface.Controls;
using Content.Client._KS14.Chemistry.ChemMaster;
using Content.Shared._KS14.Chemistry.ChemMaster;
using Content.Shared.Chemistry;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Client._KS14.Tgui.Windows.Chem;

/// <summary>
///     The ChemMaster laid out after tgui's <c>ChemMaster</c>: one scrolling page of sections (the input container, the
///         buffer, the output container and packaging) in place of the stock window's two tabs. The reagent rows carry
///         the stock transfer amounts, and the plumbing valve, the sort cycle and the draw source keep their buttons.
/// </summary>
public sealed partial class KsTguiChemMasterWindow : FancyWindow
{
    private const string PillsRsiPath = "/Textures/Objects/Specific/Chemistry/pills.rsi";

    [Dependency] private IPrototypeManager _prototypeManager = default!;
    [Dependency] private IEntityManager _entityManager = default!;

    private readonly KsTguiSection _inputSection;
    private readonly KsTguiSection _bufferSection;
    private readonly KsTguiSection _outputSection;
    private readonly KsTguiReagentList _inputList = new();
    private readonly KsTguiReagentList _bufferList = new();
    private readonly KsTguiReagentList _outputList = new();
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

    private readonly KsRememberedLabel _rememberedLabel = new();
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

        // Packaging.
        OutputBufferDraw = new KsTguiButton { Text = Loc.GetString("chem-master-output-buffer-draw") };
        OutputBufferDraw.OnPressed += _ => OnDrawSourcePressed?.Invoke(ChemMasterDrawSource.Internal);
        OutputBeakerDraw = new KsTguiButton { Text = Loc.GetString("chem-master-output-beaker-draw") };
        OutputBeakerDraw.OnPressed += _ => OnDrawSourcePressed?.Invoke(ChemMasterDrawSource.External);

        var sourceTitle = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, VerticalAlignment = Control.VAlignment.Center };
        sourceTitle.AddChild(new Label
        {
            Text = Loc.GetString("chem-master-output-source"),
            StyleClasses = { StyleClass.LabelWeak },
            Margin = new Thickness(0f, 0f, 5f, 0f),
        });
        sourceTitle.AddChild(OutputBufferDraw);
        sourceTitle.AddChild(OutputBeakerDraw);

        LabelLineEdit = new LineEdit { HorizontalExpand = true };
        LabelLineEdit.IsValid = text => text.Length <= SharedChemMaster.LabelMaxLength;

        PillTypeButtons = MakePillTypeButtons(out var pillGrid);

        PillNumber = new KsTguiNumberInput { Format = "0", WidthPixels = 100f };
        PillDosage = new KsTguiNumberInput { Format = "0", WidthPixels = 100f, MinValue = 1f };
        PillDosage.SetValue(1f);
        BottleDosage = new KsTguiNumberInput { Format = "0", WidthPixels = 100f };

        // Only the player's own edits: SetValue, the limits and Text raise nothing.
        PillDosage.OnCommitted += value => OnRemember?.Invoke(KsChemMasterRememberField.PillDosage, (uint)value, null);
        PillNumber.OnCommitted += value => OnRemember?.Invoke(KsChemMasterRememberField.PillNumber, (uint)value, null);
        BottleDosage.OnCommitted += value => OnRemember?.Invoke(KsChemMasterRememberField.BottleDosage, (uint)value, null);
        LabelLineEdit.OnTextChanged += args => OnRemember?.Invoke(KsChemMasterRememberField.Label, 0, args.Text);

        CreatePillButton = new KsTguiButton { Text = Loc.GetString("chem-master-window-create-button"), Icon = KsTguiIcons.Flask };
        CreatePillButton.OnPressed += _ => OnCreatePillsPressed?.Invoke(
            (uint)PillDosage.Value, (uint)PillNumber.Value, LabelLine);
        CreateBottleButton = new KsTguiButton { Text = Loc.GetString("chem-master-window-create-button"), Icon = KsTguiIcons.Flask };
        CreateBottleButton.OnPressed += _ => OnCreateBottlePressed?.Invoke((uint)BottleDosage.Value, LabelLine);

        var packagingList = new KsTguiLabeledList();
        // The source is the toggle in the title row, so it has no row of its own.
        var labelRow = packagingList.AddItem(Loc.GetString("chem-master-current-text-label").TrimEnd(':'));
        labelRow.XamlChildren.Add(LabelLineEdit);
        var typeRow = packagingList.AddItem(Loc.GetString("chem-master-window-pill-type-label").TrimEnd(':'));
        typeRow.XamlChildren.Add(pillGrid);
        var pillsRow = packagingList.AddItem(Loc.GetString("chem-master-window-pills-label").TrimEnd(':'));
        pillsRow.XamlChildren.Add(MakeRow(
            LabelOf("chem-master-window-pills-number-label"), PillNumber,
            LabelOf("chem-master-window-dose-label"), PillDosage,
            CreatePillButton));
        var bottlesRow = packagingList.AddItem(Loc.GetString("chem-master-window-bottles-label").TrimEnd(':'));
        bottlesRow.XamlChildren.Add(MakeRow(
            LabelOf("chem-master-window-dose-label"), BottleDosage,
            CreateBottleButton));

        var packagingSection = new KsTguiSection
        {
            Title = Loc.GetString("chem-master-window-packaging-text"),
            Buttons = sourceTitle,
        };
        packagingSection.AddChild(packagingList);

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
        root.AddChild(packagingSection);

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

    public KsTguiButton OutputBufferDraw { get; }

    public KsTguiButton OutputBeakerDraw { get; }

    public KsTguiButton CreatePillButton { get; }

    public KsTguiButton CreateBottleButton { get; }

    public KsTguiButton SortButton => _sortButton;

    public KsTguiImageButton[] PillTypeButtons { get; }

    public LineEdit LabelLineEdit { get; }

    public KsTguiNumberInput PillNumber { get; }

    public KsTguiNumberInput PillDosage { get; }

    public KsTguiNumberInput BottleDosage { get; }

    public string LabelLine
    {
        get => LabelLineEdit.Text;
        set => LabelLineEdit.Text = value;
    }

    private static Label LabelOf(string key)
    {
        return new Label { Text = Loc.GetString(key), StyleClasses = { StyleClass.LabelWeak }, Margin = new Thickness(5f, 0f, 3f, 0f) };
    }

    private static BoxContainer MakeRow(params Control[] children)
    {
        var row = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal };
        foreach (var child in children)
        {
            row.AddChild(child);
        }

        return row;
    }

    private KsTguiImageButton[] MakePillTypeButtons(out KsTguiCardGrid grid)
    {
        var sprite = _entityManager.System<SpriteSystem>();
        var resourcePath = new ResPath(PillsRsiPath);

        // tgui's pill buttons are ImageButtons that pick one; the small card lets all 20 fit in two rows.
        grid = new KsTguiCardGrid { HorizontalExpand = true, Gap = 4f, VerticalGap = 4f };
        var buttons = new KsTguiImageButton[SharedChemMaster.PillTypes];
        for (uint i = 0; i < buttons.Length; i++)
        {
            var pillType = i;
            var button = new KsTguiImageButton
            {
                ImageSize = 40f,
                Color = KsTguiColor.Default, // a visible card, so the row reads as a picker; the chosen one turns green

                // The pill is small in the middle of its 32px frame: the middle 24px fill the slot, as at 1.67x.
                ImageTexture = KsTguiImageButton.CropTexture(
                    sprite.Frame0(new SpriteSpecifier.Rsi(resourcePath, "pill" + (i + 1))), UIBox2.FromDimensions(4f, 4f, 24f, 24f)),
            };
            button.OnPressed += _ => OnPillTypePressed?.Invoke(pillType);
            buttons[i] = button;
            grid.AddChild(button);
        }

        return buttons;
    }

    public void UpdateState(ChemMasterBoundUserInterfaceState state)
    {
        if (_rememberedLabel.TryGetLabel(state, LabelLineEdit.HasKeyboardFocus(), () => GenerateLabel(state), out var label))
            LabelLine = label;

        UpdatePanelInfo(state);

        InputEjectButton.Filled = state.InputContainerInfo is not null;
        _inputLabelRow.Visible = state.InputContainerInfo is not null;
        if (!_inputLabelEdit.HasKeyboardFocus())
            _inputLabelEdit.Text = state.KsInputLabel ?? string.Empty;
        OutputEjectButton.Filled = state.OutputContainerInfo is not null;
        CreateBottleButton.Disabled = state.OutputContainerInfo?.Reagents == null;

        ValveButton.Text = Loc.GetString(state.ValveOpen
            ? "chem-master-window-valve-open"
            : "chem-master-window-valve-closed");
        ValveButton.Selected = state.ValveOpen;

        UpdateDosageFields(state);
    }

    private void UpdateDosageFields(ChemMasterBoundUserInterfaceState state)
    {
        var output = state.OutputContainerInfo;
        var remainingCapacity = output is null ? 0 : (output.MaxVolume - output.CurrentVolume).Int();
        var holdsReagents = output?.Reagents != null;
        var pillNumberMax = holdsReagents ? 0 : remainingCapacity;
        var bottleAmountMax = holdsReagents ? remainingCapacity : 0;
        var outputVolume = state.DrawSource switch
        {
            ChemMasterDrawSource.Internal => state.BufferCurrentVolume?.Int() ?? 0,
            ChemMasterDrawSource.External => state.InputContainerInfo?.CurrentVolume.Int() ?? 0,
            _ => 0,
        };

        // Remembered values beat the computed ones. SetValue leaves a box the player is typing in alone.
        PillDosage.MaxValue = state.PillDosageLimit;
        PillDosage.SetValue(KsChemMasterOutputFields.PillDosage(state, outputVolume));

        for (var i = 0; i < PillTypeButtons.Length; i++)
        {
            PillTypeButtons[i].Selected = i == state.SelectedPillType;
        }

        PillNumber.MaxValue = pillNumberMax;
        BottleDosage.MaxValue = bottleAmountMax;

        PillNumber.SetValue(KsChemMasterOutputFields.PillNumber(state, outputVolume, pillNumberMax, (int)PillDosage.Value));
        BottleDosage.SetValue(KsChemMasterOutputFields.BottleDosage(state, outputVolume, bottleAmountMax));
    }

    /// <summary>
    ///     A product label from the reagent there is least of in the buffer or beaker.
    /// </summary>
    private string GenerateLabel(ChemMasterBoundUserInterfaceState state)
    {
        if (
            state.BufferCurrentVolume == 0 && state.DrawSource == ChemMasterDrawSource.Internal ||
            state.InputContainerInfo?.CurrentVolume == 0 && state.DrawSource == ChemMasterDrawSource.External ||
            state.InputContainerInfo?.Reagents == null
        )
            return "";

        var reagent = (state.DrawSource switch
        {
            ChemMasterDrawSource.Internal => state.BufferReagents,
            ChemMasterDrawSource.External => state.InputContainerInfo.Reagents ?? [],
            _ => throw new($"Chemmaster {state.OutputContainerInfo} draw source is not set"),
        }).MinBy(r => r.Quantity)
            .Reagent;
        _prototypeManager.TryIndex(reagent.Prototype, out ReagentPrototype? prototype);
        return prototype?.LocalizedName ?? "";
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

        OutputBufferDraw.Selected = state.DrawSource == ChemMasterDrawSource.Internal;
        OutputBeakerDraw.Selected = state.DrawSource == ChemMasterDrawSource.External;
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
