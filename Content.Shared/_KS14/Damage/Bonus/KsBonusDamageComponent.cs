using Content.Shared.Damage;
using Content.Shared.Whitelist;
using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Damage.Bonus;

/// <summary>
///     Deals extra damage to some targets: with a melee weapon's swing, a thrown item's hit, or a shot. For shots it goes on
///         the gun, for every bullet and hitscan fired from it, or on the bullet or hitscan itself, or on both, which adds
///         up. Each pellet of a shotgun's shot is a hit of its own, and gets all of it.
/// </summary>
/// <remarks>
///     What the Damage verb says of it comes from here, a round's own bonus being listed with its cartridge or the battery
///         weapon that fires it. For a line in the examine text, give the weapon a
///         <see cref="Examine.KsExamineTextComponent"/> too.
/// </remarks>
[RegisterComponent, NetworkedComponent]
public sealed partial class KsBonusDamageComponent : Component
{
    /// <summary>
    ///     Each looked at on its own: a target several apply to takes them all.
    /// </summary>
    [DataField(required: true)]
    public List<KsBonusDamage> Bonuses = new();
}

/// <summary>
///     Extra damage for one kind of target.
/// </summary>
[DataDefinition]
public sealed partial class KsBonusDamage
{
    /// <summary>
    ///     What takes the extra damage. Null: everything not on the <see cref="Blacklist"/>.
    /// </summary>
    [DataField]
    public EntityWhitelist? Whitelist;

    [DataField]
    public EntityWhitelist? Blacklist;

    [DataField(required: true)]
    public DamageSpecifier Damage = new();

    /// <summary>
    ///     Which kinds of hit it goes for: a gun with a bonus to its shots need not hit any harder as a club.
    /// </summary>
    [DataField]
    public KsBonusDamageHits Hits = KsBonusDamageHits.All;

    /// <summary>
    ///     What the bonus is against, for the Damage verb: "mining fauna". A noun on its own, so each language can place it in
    ///         its own sentence.
    /// </summary>
    [DataField(required: true)]
    public LocId TargetName;
}

[Flags]
public enum KsBonusDamageHits : byte
{
    None = 0,
    Melee = 1 << 0,
    Thrown = 1 << 1,
    Shot = 1 << 2,
    All = Melee | Thrown | Shot,
}
