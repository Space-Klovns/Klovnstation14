using Content.Shared.Damage;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.GunBalance;

/// <summary>
///     What a gun does, read from its prototype and the round it is loaded with (<see cref="KsGunBalanceSystem.TryGetProfile"/>).
///         <see cref="Unsupported"/> says why a gun cannot be worked out (hitscan, an energy weapon, no ammo): the rest is then empty.
/// </summary>
public sealed record KsGunProfile
{
    public required EntProtoId GunId { get; init; }

    /// <summary>The ammunition the gun comes loaded with: a cartridge, or the projectile itself.</summary>
    public EntProtoId? AmmoId { get; init; }

    /// <summary>The magazine it comes with, if it takes one.</summary>
    public EntProtoId? MagazineId { get; init; }

    public EntProtoId? ProjectileId { get; init; }

    /// <summary>Why this gun cannot be modelled. Null when it can.</summary>
    public KsGunUnsupported? Unsupported { get; init; }

    /// <summary>Shots a second, after the semi-automatic cap.</summary>
    public float FireRate { get; init; }

    public bool FullAuto { get; init; }

    /// <summary>Rounds in the magazine it comes with.</summary>
    public int Capacity { get; init; }

    /// <summary>Projectiles a trigger pull sends out: more than one for a shotgun shell.</summary>
    public int Pellets { get; init; } = 1;

    /// <summary>The cone the pellets are spread evenly across.</summary>
    public Angle PelletSpread { get; init; }

    /// <summary>One projectile's damage, with its armour penetration.</summary>
    public DamageSpecifier Damage { get; init; } = new();

    /// <summary>Falloff of the projectile as fired from this gun, if it has any (full-damage range, range of the floor, floor).</summary>
    public (float Full, float Min, float Multiplier)? Falloff { get; init; }

    public Angle MinAngle { get; init; }
    public Angle MaxAngle { get; init; }
    public Angle AngleIncrease { get; init; }
    public Angle AngleDecay { get; init; }
}

/// <summary>
///     Why a gun cannot be modelled (<see cref="KsGunProfile.Unsupported"/>).
/// </summary>
public enum KsGunUnsupported : byte
{
    /// <summary>The prototype has no gun component.</summary>
    NotAGun,

    /// <summary>It comes with no ammo, or fires a hitscan beam, which gives no round to read.</summary>
    NoAmmo,

    /// <summary>Its round is not a projectile with damage.</summary>
    NotAProjectile,
}

/// <summary>
///     A set of clothing a target wears for a calculation: a name and the clothing prototypes.
/// </summary>
public sealed record KsArmorLoadout(string Name, IReadOnlyList<EntProtoId> Clothing);

/// <summary>
///     How one gun does against one armour at one range: the time to bring the target down, and how it got there.
/// </summary>
public readonly record struct KsTtkResult(
    float Seconds,
    int Shots,
    float DamagePerHit,
    float HitChance);

/// <summary>
///     The knobs of a calculation. Every default is a stated assumption, not a measurement of play.
/// </summary>
public sealed record KsGunBalanceSettings
{
    /// <summary>The width of the target, in tiles, a shot has to land within.</summary>
    public float TargetWidth { get; init; } = 0.6f;

    /// <summary>A semi-automatic gun is fired no faster than this, shots a second, whatever its own rate.</summary>
    public float SemiAutoCap { get; init; } = 4f;

    /// <summary>The seconds a magazine change takes.</summary>
    public float ReloadSeconds { get; init; } = 2f;

    /// <summary>Whether the target is brought to critical (false: to death).</summary>
    public bool ToCritical { get; init; } = true;

    /// <summary>Whether a gun with a wield bonus is shot wielded (its spread is the steadier one). False: held in one hand's way.</summary>
    public bool Wielded { get; init; } = true;

    /// <summary>The ranges, in tiles, the tables are worked out at.</summary>
    public IReadOnlyList<float> Ranges { get; init; } = [ 2f, 4f, 7f, 10f, 14f, 20f ];
}

/// <summary>
///     How much each range and each armour counts towards a gun's price (<see cref="KsGunBalanceSystem.GetPowerScore"/>).
///         The weights are the model's judgement of a raid: mostly mid-range fights, mostly lightly armoured targets.
/// </summary>
public sealed record KsGunScenarioWeights
{
    /// <summary>Range and its weight.</summary>
    public IReadOnlyList<(float Range, float Weight)> Ranges { get; init; } =
        [ (3f, 0.2f), (7f, 0.35f), (12f, 0.3f), (18f, 0.15f) ];

    /// <summary>Armour loadout name and its weight. A name no loadout has counts for nothing.</summary>
    public IReadOnlyList<(string Armor, float Weight)> Armors { get; init; } =
        [ ("none", 0.4f), ("vest", 0.35f), ("bulletproof", 0.25f) ];

    /// <summary>
    ///     How much a gun's staying power (the kills a magazine holds) counts beside how fast it kills: the power it is raised
    ///         to before it multiplies the kill rate. Zero ignores the magazine.
    /// </summary>
    public float EnduranceExponent { get; init; } = 0.5f;
}

/// <summary>
///     What a price is worked out from, and the points it is anchored on (<see cref="KsGunBalanceSystem.GetPrice"/>). The
///         defaults are the shop's: the Mk58 and the pistol magazine are what the fence's older prices were set around.
/// </summary>
public sealed record KsGunPriceSettings
{
    public EntProtoId AnchorGun { get; init; } = "WeaponPistolMk58";
    public int AnchorGunPrice { get; init; } = 700;
    public EntProtoId AnchorMagazine { get; init; } = "MagazinePistol";
    public int AnchorMagazinePrice { get; init; } = 120;

    /// <summary>The gun whose score is where the curve bends, or null for a single exponent.</summary>
    public EntProtoId? KneeGun { get; init; } = "WeaponSubMachineGunC20r";

    /// <summary>The exponent up to the knee gun's score (2 reproduces the older Mk58 700 and WT550 2200).</summary>
    public float Exponent { get; init; } = 2f;

    /// <summary>The exponent above it, so the dearer guns climb faster.</summary>
    public float UpperExponent { get; init; } = 2.2f;

    public KsGunScenarioWeights Weights { get; init; } = new();
}
