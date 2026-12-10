using Content.Client._KS14.Tgui;
using Content.Client._KS14.Tgui.Windows.Chem;
using Content.Shared._KS14.Labels;
using Content.Shared.Chemistry;
using Content.Shared.Containers.ItemSlots;
using Robust.Client.GameObjects;
using Robust.Client.UserInterface;

namespace Content.Client.Chemistry.UI;

// The tgui-styled window, picked in place of the stock one.
public sealed partial class ChemMasterBoundUserInterface
{
    [ViewVariables]
    private KsTguiChemMasterWindow? _ksTguiWindow;

    /// <summary>
    ///     Opens the tgui window and wires its buttons to the same messages as the stock one. False leaves the stock window to the caller.
    /// </summary>
    private bool KsTryOpenTgui()
    {
        if (!KsTguiTheme.UsePortedWindows())
            return false;

        var window = this.CreateWindow<KsTguiChemMasterWindow>();
        _ksTguiWindow = window;
        window.Title = EntMan.GetComponent<MetaDataComponent>(Owner).EntityName;

        window.OnInputEjectPressed += message => SendMessage(message);
        window.OnOutputEjectPressed += message => SendMessage(message);
        window.OnModePressed += mode => SendMessage(new ChemMasterSetModeMessage(mode));
        window.OnCreatePillsPressed += (dosage, number, label) => SendMessage(new ChemMasterCreatePillsMessage(dosage, number, label));
        window.OnCreateBottlePressed += (dosage, label) => SendMessage(new ChemMasterOutputToBottleMessage(dosage, label));
        window.OnSortPressed += () => SendMessage(new ChemMasterSortingTypeCycleMessage());
        window.OnDrawSourcePressed += source => SendMessage(new ChemMasterOutputDrawSourceMessage(source));
        window.OnPillTypePressed += pillType => SendMessage(new ChemMasterSetPillTypeMessage(pillType));
        window.OnReagentButtonPressed += (id, amount, isBuffer) => SendMessage(new ChemMasterReagentAmountButtonMessage(id, amount, isBuffer));
        window.OnToggleValveButtonPressed += () => SendMessage(new ChemMasterToggleValveMessage());
        window.OnRemember += KsRemember;
        window.OnRelabel += label => _ksPrediction?.SendMessage(new KsSlotLabelerSetLabelMessage(label));
        if (EntMan.TryGetComponent<KsSlotLabelerComponent>(Owner, out var labeler))
            window.SetRelabelMaxLength(labeler.MaxLength);
        return true;
    }
}
