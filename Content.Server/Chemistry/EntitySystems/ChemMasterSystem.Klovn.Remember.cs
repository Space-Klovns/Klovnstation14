using Content.Server.Chemistry.Components;
using Content.Shared._KS14.Chemistry.ChemMaster;
using Content.Shared._KS14.Labels;
using Content.Shared.Labels.Components;
using Content.Shared.Chemistry;
using Content.Shared.FixedPoint;
using Robust.Shared.Utility;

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

        // A client can send any number; clamp it to what the machine could ever make.
        var outputMax = KsGetOutputMax(chemMaster);
        switch (message.Field)
        {
            case KsChemMasterRememberField.PillDosage:
                comp.KsPillDosage = Math.Clamp(message.Amount, 1u, Math.Max(comp.PillDosageLimit, 1u));
                break;
            case KsChemMasterRememberField.PillNumber:
                comp.KsPillNumber = Math.Min(message.Amount, outputMax);
                break;
            case KsChemMasterRememberField.BottleDosage:
                comp.KsBottleDosage = Math.Min(message.Amount, outputMax);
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

    /// <summary>
    ///     The most units the machine could put out in one go, the size of its buffer: no batch can have more pills,
    ///         or a bottle more units.
    /// </summary>
    private uint KsGetOutputMax(Entity<ChemMasterComponent> chemMaster)
    {
        return _solutionContainerSystem.TryGetSolution(chemMaster.Owner, SharedChemMaster.BufferSolutionName, out _, out var buffer)
            ? (uint) Math.Max(buffer.MaxVolume.Int(), 0)
            : 0u;
    }

    /// <summary>
    ///     Forgets the remembered pill count and label once they were for a batch that is gone: when the buffer has been
    ///         emptied, or another container (or none) is in the input slot. The window goes back to working them out.
    /// </summary>
    private void KsForgetBatch(Entity<ChemMasterComponent> chemMaster, EntityUid? input, bool bufferFilled)
    {
        var comp = chemMaster.Comp;
        if (comp.KsLastInput != input || comp.KsBufferFilled && !bufferFilled)
        {
            comp.KsPillNumber = null;
            comp.KsLabel = null;
        }

        comp.KsLastInput = input;
        comp.KsBufferFilled = bufferFilled;
    }

    private void KsFillRemembered(Entity<ChemMasterComponent> chemMaster, ChemMasterBoundUserInterfaceState state)
    {
        var comp = chemMaster.Comp;
        var input = _itemSlotsSystem.GetItemOrNull(chemMaster.Owner, SharedChemMaster.InputSlotName);
        KsForgetBatch(chemMaster, input, state.BufferCurrentVolume is { } bufferVolume && bufferVolume > FixedPoint2.Zero);

        // LabelSystem stores the label escaped for markup; the window edits the text itself.
        state.KsInputLabel = input is { } inputUid && TryComp<LabelComponent>(inputUid, out var label) && label.CurrentLabel is { } current
            ? FormattedMessage.RemoveMarkupPermissive(current)
            : null;
        state.KsPillDosage = comp.KsPillDosage;
        state.KsPillNumber = comp.KsPillNumber;
        state.KsBottleDosage = comp.KsBottleDosage;
        state.KsLabel = comp.KsLabel;
    }
}
