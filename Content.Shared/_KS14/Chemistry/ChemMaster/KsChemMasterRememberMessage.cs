using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Chemistry.ChemMaster;

/// <summary>
///     An output field of the ChemMaster window that the machine remembers between uses.
/// </summary>
[Serializable, NetSerializable]
public enum KsChemMasterRememberField : byte
{
    PillDosage,
    PillNumber,
    BottleDosage,
    Label,
}

/// <summary>
///     The player changed an output field, so the ChemMaster keeps it instead of filling in its own value.
/// </summary>
/// <param name="Amount">The new number, for every field but <see cref="KsChemMasterRememberField.Label"/>.</param>
/// <param name="Label">The new label. Null or empty goes back to the label made from the reagents.</param>
[Serializable, NetSerializable]
public sealed class KsChemMasterRememberMessage(KsChemMasterRememberField field, uint amount, string? label) : BoundUserInterfaceMessage
{
    public readonly KsChemMasterRememberField Field = field;
    public readonly uint Amount = amount;
    public readonly string? Label = label;
}
