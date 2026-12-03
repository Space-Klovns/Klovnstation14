namespace Content.Server._KS14.Extraction.Scoring;

/// <summary>
///     Marks units of an item as raid loot: it was on the raid map when the raid started. Loot is what scores on
///         extraction and what the fence buys. Written by <see cref="KsRaidLootSystem"/> only.
/// </summary>
[RegisterComponent, Access(typeof(KsRaidLootSystem))]
public sealed partial class KsRaidLootComponent : Component
{
    /// <summary>
    ///     Units of this entity that are raid loot: the stack count when stamped, 1 for a non-stack. Read clamped to
    ///         the current count.
    /// </summary>
    [DataField]
    public int LootUnits = 1;

    /// <summary>
    ///     Of those, how many have been scored already. Read clamped to <see cref="LootUnits"/>.
    /// </summary>
    [DataField]
    public int ScoredUnits;
}
