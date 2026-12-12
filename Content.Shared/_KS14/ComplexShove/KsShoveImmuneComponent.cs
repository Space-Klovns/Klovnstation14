namespace Content.Shared._KS14.ComplexShove;

/// <summary>
///     Makes whoever wears or holds this immune to shoves while they stand: riot armour, a security hardsuit, a riot
///         shield. Set <see cref="RequiresActivated"/> for something that only protects while switched on, like an
///         energy shield.
/// </summary>
[RegisterComponent]
public sealed partial class KsShoveImmuneComponent : Component
{
    /// <summary>
    ///     Where it has to be to protect.
    /// </summary>
    [DataField]
    public KsShoveImmuneSource Source = KsShoveImmuneSource.Worn;

    /// <summary>
    ///     Protects only while the item's <c>ItemToggle</c> is on. Read from the toggle itself, which is networked, so
    ///         a shover's client agrees with the server (a component added by a toggler is only on the holder's machine).
    /// </summary>
    [DataField]
    public bool RequiresActivated;
}

/// <summary>
///     Where a <see cref="KsShoveImmuneComponent"/> has to be to protect.
/// </summary>
public enum KsShoveImmuneSource : byte
{
    /// <summary>
    ///     Worn, in any slot but the pockets.
    /// </summary>
    Worn,

    /// <summary>
    ///     Held in a hand.
    /// </summary>
    Held,
}
