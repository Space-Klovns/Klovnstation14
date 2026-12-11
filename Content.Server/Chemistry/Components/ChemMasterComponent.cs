using Content.Server.Chemistry.EntitySystems;
using Content.Shared.Chemistry;
using Robust.Shared.Audio;

namespace Content.Server.Chemistry.Components
{
    /// <summary>
    /// An industrial grade chemical manipulator with pill and bottle production included.
    /// <seealso cref="ChemMasterSystem"/>
    /// </summary>
    [RegisterComponent]
    [Access(typeof(ChemMasterSystem))]
    public sealed partial class ChemMasterComponent : Component
    {
        [DataField("pillType"), ViewVariables(VVAccess.ReadWrite)]
        public uint PillType = 0;

        [DataField("mode"), ViewVariables(VVAccess.ReadWrite)]
        public ChemMasterMode Mode = ChemMasterMode.Transfer;

        [DataField]
        public ChemMasterSortingType SortingType = ChemMasterSortingType.None;

        [DataField("pillDosageLimit", required: true), ViewVariables(VVAccess.ReadWrite)]
        public uint PillDosageLimit;

        [DataField("clickSound"), ViewVariables(VVAccess.ReadWrite)]
        public SoundSpecifier ClickSound = new SoundPathSpecifier("/Audio/Machines/machine_switch.ogg");

        /// <summary>
        /// Which source the chem master should draw from when making pills/bottles.
        /// </summary>
        [DataField]
        public ChemMasterDrawSource DrawSource = ChemMasterDrawSource.Internal;

        // KS14 start: output fields the window remembers. Null lets the window fill in its own value.
        [DataField]
        public uint? KsPillDosage;

        [DataField]
        public uint? KsPillNumber;

        [DataField]
        public uint? KsBottleDosage;

        [DataField]
        public string? KsLabel;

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
        // KS14 end
    }
}
