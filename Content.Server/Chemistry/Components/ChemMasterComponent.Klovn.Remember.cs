using Content.Shared._KS14.Chemistry.ChemMaster;

namespace Content.Server.Chemistry.Components
{
    public sealed partial class ChemMasterComponent
    {
        /// <summary>
        /// The output fields the window remembers.
        /// </summary>
        [DataField]
        public KsChemMasterRemembered KsRemembered;

        /// <summary>
        /// The input container the remembered pill count and label were for. Another one forgets them.
        /// </summary>
        [DataField]
        public EntityUid? KsLastInput;

        /// <summary>
        /// Whether the buffer had anything in it at the last update. Emptying it forgets the pill count and label.
        /// </summary>
        [DataField]
        public bool KsBufferFilled;
    }
}
