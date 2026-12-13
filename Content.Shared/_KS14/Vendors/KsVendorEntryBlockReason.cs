namespace Content.Shared._KS14.Vendors;

/// <summary>
///     Why a player can't take an automated vendor's entry right now, the first that applies, from
///         <c>SharedCMAutomatedVendorSystem.KsGetEntryBlockReason</c>. Each window maps it to its own text and colour.
/// </summary>
public enum KsVendorEntryBlockReason : byte
{
    /// <summary>
    ///     It can be taken.
    /// </summary>
    None,

    /// <summary>
    ///     The entry needs a perk the player doesn't have.
    /// </summary>
    MissingPerk,

    /// <summary>
    ///     The player has made every choice the section allows.
    /// </summary>
    ChoicesUsedUp,

    /// <summary>
    ///     None left.
    /// </summary>
    OutOfStock,

    /// <summary>
    ///     A take-all entry the player has, or a take-one section they have taken from.
    /// </summary>
    Taken,

    /// <summary>
    ///     The player has too few points, or none at all.
    /// </summary>
    CannotAfford,
}
