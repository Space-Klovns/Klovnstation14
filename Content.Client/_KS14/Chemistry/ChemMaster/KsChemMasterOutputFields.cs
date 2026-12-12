using Content.Shared.Chemistry;

namespace Content.Client._KS14.Chemistry.ChemMaster;

/// <summary>
///     What the ChemMaster windows put in their output fields: the value the machine remembers, clamped to what the
///         field allows, or one worked out from what is in the buffer or beaker. Both windows use it, so they agree.
/// </summary>
public static class KsChemMasterOutputFields
{
    /// <summary>
    ///     The units in one pill: remembered, or all of the output, and at most what a pill holds.
    /// </summary>
    public static int PillDosage(ChemMasterBoundUserInterfaceState state, int outputVolume)
    {
        var wanted = state.KsRemembered.PillDosage ?? (uint)Math.Max(outputVolume, 0);
        return (int)Math.Min(wanted, state.PillDosageLimit);
    }

    /// <summary>
    ///     The number of pills: remembered, or as many as the output fills at <paramref name="dosage"/> a pill.
    /// </summary>
    /// <param name="dosage">The pill dosage the window shows, which may be one the player is typing.</param>
    public static int PillNumber(ChemMasterBoundUserInterfaceState state, int outputVolume, int pillNumberMax, int dosage)
    {
        if (state.KsRemembered.PillNumber is { } number)
            return (int)Math.Min(number, (uint)Math.Max(pillNumberMax, 0));

        // Avoid division by zero
        return dosage > 0 ? Math.Min(outputVolume / dosage, pillNumberMax) : 0;
    }

    /// <summary>
    ///     The units in a bottle: remembered, or all of the output, and at most what the container has room for.
    /// </summary>
    public static int BottleDosage(ChemMasterBoundUserInterfaceState state, int outputVolume, int bottleAmountMax)
    {
        return state.KsRemembered.BottleDosage is { } bottle
            ? (int)Math.Min(bottle, (uint)Math.Max(bottleAmountMax, 0))
            : Math.Min(bottleAmountMax, outputVolume);
    }
}

/// <summary>
///     Decides when a ChemMaster window's label box takes the label the machine remembers, and when a made one.
/// </summary>
public sealed class KsRememberedLabel
{
    /// <summary>
    ///     Whether the label box currently shows a remembered label, to be replaced by a made one once the machine
    ///         forgets it.
    /// </summary>
    private bool _showsRemembered;

    /// <summary>
    ///     A remembered label stays; otherwise one is made from the reagents, also once the machine forgets the
    ///         remembered one (cleared, buffer emptied, input changed). Never while the player is typing.
    /// </summary>
    /// <param name="typing">Whether the player is typing in the label box.</param>
    /// <param name="generate">Makes a label from the reagents.</param>
    /// <param name="label">What the label box should show, when this returns true.</param>
    /// <returns>True if the label box should change.</returns>
    public bool TryGetLabel(ChemMasterBoundUserInterfaceState state, bool typing, Func<string> generate, out string label)
    {
        label = string.Empty;

        if (state.KsRemembered.Label is { } remembered)
        {
            _showsRemembered = true;
            label = remembered;
            return !typing;
        }

        if (!state.UpdateLabel && !(_showsRemembered && !typing))
            return false;

        _showsRemembered = false;
        label = generate();
        return true;
    }
}
