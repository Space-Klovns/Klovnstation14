using Content.Client._KS14.Chemistry.ChemMaster;
using Content.Shared._KS14.Chemistry.ChemMaster;
using Content.Shared.Chemistry;
using Robust.Client.UserInterface.Controls;

namespace Content.Client.Chemistry.UI
{
    // The player's own edits to the output fields are remembered by the machine, and the container in the input slot
    // can be relabelled.
    public sealed partial class ChemMasterWindow
    {
        public event Action<KsChemMasterRememberField, uint, string?>? OnKsRemember;

        /// <summary>
        ///     The player relabelled the input container; empty removes its label.
        /// </summary>
        public event Action<string>? OnKsRelabel;

        private readonly KsRememberedLabel _ksLabel = new();

        /// <summary>
        ///     OverrideValue and Text raise nothing, so state updates don't echo back. A typed number the box refused
        ///         isn't sent.
        /// </summary>
        private void KsInitializeRemember()
        {
            PillDosage.ValueChanged += args => KsRememberSpin(PillDosage, KsChemMasterRememberField.PillDosage, args.Value);
            PillNumber.ValueChanged += args => KsRememberSpin(PillNumber, KsChemMasterRememberField.PillNumber, args.Value);
            BottleDosage.ValueChanged += args => KsRememberSpin(BottleDosage, KsChemMasterRememberField.BottleDosage, args.Value);
            LabelLineEdit.OnTextChanged += args => OnKsRemember?.Invoke(KsChemMasterRememberField.Label, 0, args.Text);

            // Sent on Enter or the button.
            KsRelabelLineEdit.OnTextEntered += args => OnKsRelabel?.Invoke(args.Text);
            KsRelabelButton.OnPressed += _ => OnKsRelabel?.Invoke(KsRelabelLineEdit.Text);
        }

        private void KsRememberSpin(SpinBox box, KsChemMasterRememberField field, int value)
        {
            if (box.Value != value || value < 0)
                return;

            OnKsRemember?.Invoke(field, (uint)value, null);
        }

        /// <summary>
        ///     Shows a value from the server, unless the player is typing in the box.
        /// </summary>
        private static void KsShowSpin(SpinBox box, int value)
        {
            if (box.LineEditControl.HasKeyboardFocus())
                return;

            box.OverrideValue(value);
        }

        /// <summary>
        ///     The longest label the machine writes, from its <c>KsSlotLabeler</c>.
        /// </summary>
        public void KsSetRelabelMaxLength(int maxLength)
        {
            KsRelabelLineEdit.IsValid = text => text.Length <= maxLength;
        }

        private void KsUpdateRelabel(ChemMasterBoundUserInterfaceState state)
        {
            KsRelabelRow.Visible = state.InputContainerInfo is not null;
            if (!KsRelabelLineEdit.HasKeyboardFocus())
                KsRelabelLineEdit.Text = state.KsInputLabel ?? string.Empty;
        }
    }
}
