using Content.Server.Chemistry.Components;
using Content.Shared._KS14.Chemistry.ChemMaster;
using Content.Shared._KS14.Labels;
using Content.Shared.Labels.Components;
using Content.Shared.Chemistry;

namespace Content.Server.Chemistry.EntitySystems;

// The machine keeps the output fields a player set, so the window opens with them and updates don't overwrite them.
public sealed partial class ChemMasterSystem
{
    private void KsInitializeRemember()
    {
        SubscribeLocalEvent<ChemMasterComponent, KsChemMasterRememberMessage>(OnKsRememberMessage);
        SubscribeLocalEvent<ChemMasterComponent, KsSlotLabelChangedEvent>(OnKsSlotLabelChanged);
    }

    private void OnKsSlotLabelChanged(Entity<ChemMasterComponent> chemMaster, ref KsSlotLabelChangedEvent args)
    {
        UpdateUiState(chemMaster);
    }

    private void OnKsRememberMessage(Entity<ChemMasterComponent> chemMaster, ref KsChemMasterRememberMessage message)
    {
        var comp = chemMaster.Comp;

        switch (message.Field)
        {
            case KsChemMasterRememberField.PillDosage:
                if (message.Amount == 0 || message.Amount > comp.PillDosageLimit)
                    return;
                comp.KsPillDosage = message.Amount;
                break;
            case KsChemMasterRememberField.PillNumber:
                comp.KsPillNumber = message.Amount;
                break;
            case KsChemMasterRememberField.BottleDosage:
                comp.KsBottleDosage = message.Amount;
                break;
            case KsChemMasterRememberField.Label:
                if (message.Label != null && message.Label.Length > SharedChemMaster.LabelMaxLength)
                    return;
                comp.KsLabel = string.IsNullOrEmpty(message.Label) ? null : message.Label;
                break;
            default:
                return;
        }

        UpdateUiState(chemMaster);
    }

    private void KsFillRemembered(Entity<ChemMasterComponent> chemMaster, ChemMasterBoundUserInterfaceState state)
    {
        var comp = chemMaster.Comp;
        state.KsInputLabel = _itemSlotsSystem.GetItemOrNull(chemMaster.Owner, SharedChemMaster.InputSlotName) is { } input
            && TryComp<LabelComponent>(input, out var label)
                ? label.CurrentLabel
                : null;
        state.KsPillDosage = comp.KsPillDosage;
        state.KsPillNumber = comp.KsPillNumber;
        state.KsBottleDosage = comp.KsBottleDosage;
        state.KsLabel = comp.KsLabel;
    }
}
