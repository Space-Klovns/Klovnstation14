using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Chemistry.ChemMaster;

/// <summary>
///     The output fields a ChemMaster remembers between uses. Null lets the window fill in its own value.
/// </summary>
[DataDefinition, Serializable, NetSerializable]
public partial struct KsChemMasterRemembered
{
    [DataField]
    public uint? PillDosage;

    [DataField]
    public uint? PillNumber;

    [DataField]
    public uint? BottleDosage;

    [DataField]
    public string? Label;
}
