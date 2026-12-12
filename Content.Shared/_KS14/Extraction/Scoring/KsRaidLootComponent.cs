using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Extraction.Scoring;

/// <summary>
///     Marks units of an item as raid loot: it was on the raid map when the raid started. Loot is what scores on
///         extraction and what the fence buys. Networked, so a client predicts a sale: which units sell and what they
///         fetch. What is sent is about items the client already sees: the price is the prototype's, which every
///         client has anyway, and being loot says only that the item lay on the raid map when it opened, not a
///         contractor's own gear or debris. Whether units were scored is the server's alone (not networked): it would tell
///         which items someone has carried out before. Stamped by the server's <see cref="SharedKsRaidLootSystem"/>;
///         the sell hatch spends it on both sides.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
[Access(typeof(SharedKsRaidLootSystem))]
public sealed partial class KsRaidLootComponent : Component
{
    /// <summary>
    ///     Units of this entity that are raid loot: the stack count when stamped, 1 for a non-stack. Read clamped to
    ///         the current count.
    /// </summary>
    [DataField, AutoNetworkedField]
    public int LootUnits = 1;

    /// <summary>
    ///     Of those, how many have been scored already. Read clamped to <see cref="LootUnits"/>. Server only: not
    ///         networked, as a sale doesn't need it.
    /// </summary>
    [DataField]
    public int ScoredUnits;

    /// <summary>
    ///     What one unit was worth when stamped, without what it holds. Both the hatch and extraction pay by it, so
    ///         the client works out the same sale the server makes.
    /// </summary>
    [DataField, AutoNetworkedField]
    public double UnitPrice;

    /// <summary>
    ///     The raid this was stamped in. Missions count only what came out of their own raid.
    /// </summary>
    [DataField, AutoNetworkedField]
    public int RaidIndex;
}
