namespace Content.Server._KS14.NPC.Lights;

/// <summary>
///     What an NPC does with its flashlight while it can see a hostile it has reacted to: see
///         <see cref="KsNpcFlashlightComponent.CombatRule"/>.
/// </summary>
public enum KsNpcFlashlightCombatRule : byte
{
    /// <summary>
    ///     Leaves the light as it was when the fight began: whoever came round the corner dark stays dark, whoever was lit
    ///         stays lit. No clicking mid-firefight.
    /// </summary>
    Keep,

    /// <summary>
    ///     Goes on judging by the light around it, as out of a fight: it may light up to aim, making itself a target.
    /// </summary>
    Free,

    /// <summary>
    ///     Lights out in any fight.
    /// </summary>
    Off,
}
