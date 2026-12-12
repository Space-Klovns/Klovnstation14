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

    /// <summary>
    ///     What <paramref name="remembered"/> becomes once this change is made to it. The only place that decodes
    ///         <see cref="Field"/>; the server and the window's prediction both use it.
    /// </summary>
    /// <param name="maxPillDosage">The most one pill can hold, which a pill dosage is clamped to.</param>
    /// <param name="maxOutput">The most units one batch can come to, which a pill count or bottle dosage is clamped to.</param>
    public KsChemMasterRemembered ApplyTo(KsChemMasterRemembered remembered, uint maxPillDosage = uint.MaxValue, uint maxOutput = uint.MaxValue)
    {
        switch (Field)
        {
            case KsChemMasterRememberField.PillDosage:
                remembered.PillDosage = Math.Clamp(Amount, 1u, Math.Max(maxPillDosage, 1u));
                break;
            case KsChemMasterRememberField.PillNumber:
                remembered.PillNumber = Math.Min(Amount, maxOutput);
                break;
            case KsChemMasterRememberField.BottleDosage:
                remembered.BottleDosage = Math.Min(Amount, maxOutput);
                break;
            case KsChemMasterRememberField.Label:
                // An empty label goes back to the one made from the reagents.
                remembered.Label = string.IsNullOrEmpty(Label) ? null : Label;
                break;
        }

        return remembered;
    }
}
