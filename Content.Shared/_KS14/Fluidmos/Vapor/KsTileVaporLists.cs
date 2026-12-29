namespace Content.Shared._KS14.Fluidmos.Vapor;

/// <summary>
///     The lists of <c>KsTileVaporComponent</c> that a tile is in.
/// </summary>
[Flags]
public enum KsTileVaporLists : byte
{
    None = 0,

    /// <summary>
    ///     Its vapor spreads, fades or condenses.
    /// </summary>
    Awake = 1 << 0,

    /// <summary>
    ///     It holds vapor that does neither, or did until lately: one that woke stays in the list until it is next looked at.
    /// </summary>
    Resting = 1 << 1,

    /// <summary>
    ///     It was handled since the haze was last worked out.
    /// </summary>
    Handled = 1 << 2,
}
