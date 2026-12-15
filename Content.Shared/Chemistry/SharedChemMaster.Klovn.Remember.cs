using Content.Shared._KS14.Chemistry.ChemMaster;

namespace Content.Shared.Chemistry
{
    public sealed partial class ChemMasterBoundUserInterfaceState
    {
        /// <summary>
        /// The output fields the machine remembers. Mutable so the window can lay its unanswered changes over them.
        /// </summary>
        public KsChemMasterRemembered KsRemembered;

        /// <summary>
        /// The label on the container in the input slot, null if none.
        /// </summary>
        public string? KsInputLabel;
    }
}
