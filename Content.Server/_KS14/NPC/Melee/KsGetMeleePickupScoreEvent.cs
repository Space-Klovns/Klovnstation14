using Content.Shared.Weapons.Melee;

namespace Content.Server._KS14.NPC.Melee;

/// <summary>
/// Raised on an NPC to ask how much it wants to take up a melee weapon.
/// </summary>
[ByRefEvent]
public record struct KsGetMeleePickupScoreEvent(Entity<MeleeWeaponComponent> Weapon)
{
    /// <summary>
    /// Replaces the usual score, 0 meaning not worth fetching. Null keeps it.
    /// </summary>
    public float? Score;
}
