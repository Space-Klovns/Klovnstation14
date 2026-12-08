namespace Content.Shared._KS14.ComplexShove;

/// <summary>
///     Makes whoever wears or holds this immune to shoves: riot armour, a security hardsuit, a riot shield. Put it in a
///         <c>ComponentToggler</c> for something that only protects while switched on, like an energy shield.
/// </summary>
[RegisterComponent]
public sealed partial class KsShoveImmuneComponent : Component
{
    /// <summary>
    ///     Protects while held in a hand. Otherwise it protects while worn, in any slot but the pockets.
    /// </summary>
    [DataField]
    public bool WhileHeld;
}
