namespace Content.Shared._KS14.Vendors;

/// <summary>
///     What an automated vendor's section still asks of a player, from
///         <c>SharedCMAutomatedVendorSystem.KsGetSectionStatus</c>. Each window maps it to its own text and colour.
/// </summary>
public enum KsVendorSectionStatus : byte
{
    /// <summary>
    ///     Nothing: no rule on the section, or it is met.
    /// </summary>
    None,

    /// <summary>
    ///     A take-all section with an entry the player has yet to take.
    /// </summary>
    TakeAll,

    /// <summary>
    ///     A take-one section the player has yet to take from.
    /// </summary>
    TakeOne,

    /// <summary>
    ///     A section with choices left, as many as the status's count says.
    /// </summary>
    Choose,
}
