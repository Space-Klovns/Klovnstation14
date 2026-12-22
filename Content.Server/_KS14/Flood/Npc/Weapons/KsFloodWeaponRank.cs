namespace Content.Server._KS14.Flood.Npc.Weapons;

/// <summary>
/// How good a weapon is to a Flood form. Higher values outrank lower ones.
/// </summary>
public enum KsFloodWeaponRank : byte
{
    None,
    Melee,
    Grenade,
    Gun,
}
