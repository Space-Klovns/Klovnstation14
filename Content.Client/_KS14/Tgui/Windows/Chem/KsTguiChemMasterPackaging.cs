using System.Linq;
using Content.Client._KS14.Chemistry.ChemMaster;
using Content.Client._KS14.Tgui.Controls;
using Content.Client.Stylesheets;
using Content.Shared._KS14.Chemistry.ChemMaster;
using Content.Shared.Chemistry;
using Content.Shared.Chemistry.Reagent;
using Robust.Client.GameObjects;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Client._KS14.Tgui.Windows.Chem;

/// <summary>
///     The ChemMaster's packaging section: where to draw from, the label, the pill type, and how much to put in how many pills
///         or in a bottle.
/// </summary>
public sealed class KsTguiChemMasterPackaging : KsTguiSection
{
    private static readonly ResPath PillsRsi = new("/Textures/Objects/Specific/Chemistry/pills.rsi");

    private readonly IPrototypeManager _prototypeManager;
    private readonly KsRememberedLabel _rememberedLabel = new();

    public event Action<ChemMasterDrawSource>? OnDrawSourcePressed;
    public event Action<uint>? OnPillTypePressed;

    /// <summary>
    ///     Dosage, number and label of the pills to make.
    /// </summary>
    public event Action<uint, uint, string>? OnCreatePillsPressed;

    /// <summary>
    ///     Dosage and label of the bottle to fill.
    /// </summary>
    public event Action<uint, string>? OnCreateBottlePressed;

    /// <summary>
    ///     The player changed an output field, for the machine to remember.
    /// </summary>
    public event Action<KsChemMasterRememberField, uint, string?>? OnRemember;

    public KsTguiChemMasterPackaging(IPrototypeManager prototypeManager, SpriteSystem spriteSystem)
    {
        _prototypeManager = prototypeManager;
        PillTypeButtons = MakePillTypeButtons(spriteSystem);
        LabelLineEdit.IsValid = text => text.Length <= SharedChemMaster.LabelMaxLength;
        PillDosage.SetValue(1f);

        BufferDraw.OnPressed += _ => OnDrawSourcePressed?.Invoke(ChemMasterDrawSource.Internal);
        BeakerDraw.OnPressed += _ => OnDrawSourcePressed?.Invoke(ChemMasterDrawSource.External);
        CreatePillButton.OnPressed += _ => OnCreatePillsPressed?.Invoke((uint)PillDosage.Value, (uint)PillNumber.Value, LabelLineEdit.Text);
        CreateBottleButton.OnPressed += _ => OnCreateBottlePressed?.Invoke((uint)BottleDosage.Value, LabelLineEdit.Text);

        // Only the player's own edits: SetValue, the limits and Text raise nothing.
        PillDosage.OnCommitted += value => OnRemember?.Invoke(KsChemMasterRememberField.PillDosage, (uint)value, null);
        PillNumber.OnCommitted += value => OnRemember?.Invoke(KsChemMasterRememberField.PillNumber, (uint)value, null);
        BottleDosage.OnCommitted += value => OnRemember?.Invoke(KsChemMasterRememberField.BottleDosage, (uint)value, null);
        LabelLineEdit.OnTextChanged += args => OnRemember?.Invoke(KsChemMasterRememberField.Label, 0, args.Text);

        Title = Loc.GetString("chem-master-window-packaging-text");
        Buttons = MakeSourceButtons();
        AddChild(MakeRows());
    }

    public KsTguiButton BufferDraw { get; } = new() { Text = Loc.GetString("chem-master-output-buffer-draw") };

    public KsTguiButton BeakerDraw { get; } = new() { Text = Loc.GetString("chem-master-output-beaker-draw") };

    public LineEdit LabelLineEdit { get; } = new() { HorizontalExpand = true };

    public KsTguiImageButton[] PillTypeButtons { get; }

    public KsTguiNumberInput PillNumber { get; } = new() { Format = "0", WidthPixels = 100f };

    public KsTguiNumberInput PillDosage { get; } = new() { Format = "0", WidthPixels = 100f, MinValue = 1f };

    public KsTguiNumberInput BottleDosage { get; } = new() { Format = "0", WidthPixels = 100f };

    public KsTguiButton CreatePillButton { get; } = MakeCreateButton();

    public KsTguiButton CreateBottleButton { get; } = MakeCreateButton();

    /// <summary>
    ///     Where to draw from: a toggle in the title row, so it has no row of its own.
    /// </summary>
    private BoxContainer MakeSourceButtons()
    {
        var source = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, VerticalAlignment = VAlignment.Center };
        source.AddChild(new Label
        {
            Text = Loc.GetString("chem-master-output-source"),
            StyleClasses = { StyleClass.LabelWeak },
            Margin = new Thickness(0f, 0f, 5f, 0f),
        });
        source.AddChild(BufferDraw);
        source.AddChild(BeakerDraw);
        return source;
    }

    private KsTguiLabeledList MakeRows()
    {
        var list = new KsTguiLabeledList();
        AddRow("chem-master-current-text-label", LabelLineEdit);

        // tgui's pill buttons are ImageButtons that pick one; the small card lets all 20 fit in two rows.
        var pillGrid = new KsTguiCardGrid { HorizontalExpand = true, Gap = 4f, VerticalGap = 4f };
        foreach (var button in PillTypeButtons)
            pillGrid.AddChild(button);

        AddRow("chem-master-window-pill-type-label", pillGrid);
        AddRow("chem-master-window-pills-label", KsTguiChemMasterWindow.MakeRow(
            MakeFieldLabel("chem-master-window-pills-number-label"), PillNumber,
            MakeFieldLabel("chem-master-window-dose-label"), PillDosage,
            CreatePillButton));
        AddRow("chem-master-window-bottles-label", KsTguiChemMasterWindow.MakeRow(
            MakeFieldLabel("chem-master-window-dose-label"), BottleDosage,
            CreateBottleButton));
        return list;

        void AddRow(LocId label, Control contents)
        {
            list.AddItem(Loc.GetString(label).TrimEnd(':')).XamlChildren.Add(contents);
        }
    }

    private static Label MakeFieldLabel(LocId key)
    {
        return new Label { Text = Loc.GetString(key), StyleClasses = { StyleClass.LabelWeak }, Margin = new Thickness(5f, 0f, 3f, 0f) };
    }

    private static KsTguiButton MakeCreateButton()
    {
        return new KsTguiButton { Text = Loc.GetString("chem-master-window-create-button"), Icon = KsTguiIcons.Flask };
    }

    private KsTguiImageButton[] MakePillTypeButtons(SpriteSystem spriteSystem)
    {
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
                    spriteSystem.Frame0(new SpriteSpecifier.Rsi(PillsRsi, "pill" + (i + 1))), UIBox2.FromDimensions(4f, 4f, 24f, 24f)),
            };
            button.OnPressed += _ => OnPillTypePressed?.Invoke(pillType);
            buttons[i] = button;
        }

        return buttons;
    }

    public void UpdateState(ChemMasterBoundUserInterfaceState state)
    {
        if (_rememberedLabel.TryGetLabel(state, LabelLineEdit.HasKeyboardFocus(), () => GenerateLabel(state), out var label))
            LabelLineEdit.Text = label;

        BufferDraw.Selected = state.DrawSource == ChemMasterDrawSource.Internal;
        BeakerDraw.Selected = state.DrawSource == ChemMasterDrawSource.External;
        CreateBottleButton.Disabled = state.OutputContainerInfo?.Reagents == null;

        for (var i = 0; i < PillTypeButtons.Length; i++)
            PillTypeButtons[i].Selected = i == state.SelectedPillType;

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
}
