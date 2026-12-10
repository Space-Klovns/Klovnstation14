using Content.Client.UserInterface;
using Content.Shared._KS14.Chemistry.ChemMaster;
using Content.Shared._KS14.Labels;
using Content.Shared.Chemistry;
using Robust.Client.Timing;

namespace Content.Client.Chemistry.UI;

// Output fields the player changes are sent for the machine to remember, at most one message a field a tick,
// and laid over states the server built before it handled them, so the fields don't snap back.
public sealed partial class ChemMasterBoundUserInterface : IBuiPreTickUpdate
{
    [Dependency] private IClientGameTiming _ksGameTiming = default!;

    private BuiPredictionState? _ksPrediction;
    private InputCoalescer<uint> _ksPillDosage;
    private InputCoalescer<uint> _ksPillNumber;
    private InputCoalescer<uint> _ksBottleDosage;
    private InputCoalescer<string?> _ksLabel;

    private void KsOpenRemember()
    {
        _ksPrediction = new BuiPredictionState(this, _ksGameTiming);
    }

    private void KsRemember(KsChemMasterRememberField field, uint amount, string? label)
    {
        switch (field)
        {
            case KsChemMasterRememberField.PillDosage:
                _ksPillDosage.Set(amount);
                break;
            case KsChemMasterRememberField.PillNumber:
                _ksPillNumber.Set(amount);
                break;
            case KsChemMasterRememberField.BottleDosage:
                _ksBottleDosage.Set(amount);
                break;
            case KsChemMasterRememberField.Label:
                _ksLabel.Set(label);
                break;
        }
    }

    void IBuiPreTickUpdate.PreTickUpdate()
    {
        if (_ksPrediction == null)
            return;

        if (_ksPillDosage.CheckIsModified(out var pillDosage))
            _ksPrediction.SendMessage(new KsChemMasterRememberMessage(KsChemMasterRememberField.PillDosage, pillDosage, null));
        if (_ksPillNumber.CheckIsModified(out var pillNumber))
            _ksPrediction.SendMessage(new KsChemMasterRememberMessage(KsChemMasterRememberField.PillNumber, pillNumber, null));
        if (_ksBottleDosage.CheckIsModified(out var bottleDosage))
            _ksPrediction.SendMessage(new KsChemMasterRememberMessage(KsChemMasterRememberField.BottleDosage, bottleDosage, null));
        if (_ksLabel.CheckIsModified(out var label))
            _ksPrediction.SendMessage(new KsChemMasterRememberMessage(KsChemMasterRememberField.Label, 0, label));
    }

    private void KsReplayRemembered(ChemMasterBoundUserInterfaceState state)
    {
        if (_ksPrediction == null)
            return;

        foreach (var message in _ksPrediction.MessagesToReplay())
        {
            if (message is KsSlotLabelerSetLabelMessage relabel)
            {
                state.KsInputLabel = string.IsNullOrWhiteSpace(relabel.Label) ? null : relabel.Label.Trim();
                continue;
            }

            if (message is not KsChemMasterRememberMessage remember)
                continue;

            switch (remember.Field)
            {
                case KsChemMasterRememberField.PillDosage:
                    state.KsPillDosage = remember.Amount;
                    break;
                case KsChemMasterRememberField.PillNumber:
                    state.KsPillNumber = remember.Amount;
                    break;
                case KsChemMasterRememberField.BottleDosage:
                    state.KsBottleDosage = remember.Amount;
                    break;
                case KsChemMasterRememberField.Label:
                    state.KsLabel = string.IsNullOrEmpty(remember.Label) ? null : remember.Label;
                    break;
            }
        }
    }
}
