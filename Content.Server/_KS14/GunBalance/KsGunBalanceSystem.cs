using System.Linq;
using System.Diagnostics.CodeAnalysis;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Projectiles;
using Content.Shared.Clothing.Components;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Inventory;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.GunBalance;

/// <summary>
///     The numbers behind <c>ks_gunbalance</c>: what a gun fires, how fast a person wearing some armour goes down to it at some
///         range, and what that is worth in scrip. Everything is read from the live prototypes and run through the game's own
///         damage code (<see cref="DamageableSystem.PreviewDamage"/> on a dummy wearing the armour), so a change to a gun, a
///         round or a suit shows up here without touching this file.
///     <para>
///         It is a model of an average shooter, not a simulation: shots land as the share of the gun's spread cone that
///             overlaps the target, damage is the expected damage, and nobody dodges, flinches or takes cover. Numbers are good
///             for comparing guns with each other, which is what a price needs.
///     </para>
/// </summary>
public sealed partial class KsGunBalanceSystem : EntitySystem
{
    private static readonly EntProtoId DummyPrototype = "MobHuman";
    private static readonly EntProtoId HelmetPrototype = "ClothingHeadHelmetBasic";
    private static readonly EntProtoId VestPrototype = "ClothingOuterArmorBasic";
    private static readonly EntProtoId BulletproofVestPrototype = "ClothingOuterArmorBulletproof";

    [Dependency] private DamageableSystem _damageableSystem = default!;
    [Dependency] private InventorySystem _inventorySystem = default!;
    [Dependency] private MobThresholdSystem _mobThresholdSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private IConfigurationManager _configurationManager = default!;

    [Dependency] private EntityQuery<CartridgeAmmoComponent> _cartridgeQuery = default!;

    private EntityUid? _scratchMapUid;
    private readonly Dictionary<string, EntityUid> _dummies = new();

    /// <summary>
    ///     The armour the tables use unless told otherwise: nothing, the shop's helmet and vest, and the bulletproof vest.
    /// </summary>
    public static readonly IReadOnlyList<KsArmorLoadout> DefaultArmors =
    [
        new("none", []),
        new("vest", [ HelmetPrototype, VestPrototype ]),
        new("bulletproof", [ HelmetPrototype, BulletproofVestPrototype ]),
    ];

    /// <summary>
    ///     Every gun prototype that is not abstract, in id order.
    /// </summary>
    public IEnumerable<EntityPrototype> GetGunPrototypes()
    {
        return ProtoMan.EnumeratePrototypes<EntityPrototype>()
            .Where(prototype => !prototype.Abstract && prototype.TryComp<GunComponent>(out _, Factory))
            .OrderBy(prototype => prototype.ID, StringComparer.Ordinal);
    }

    /// <summary>
    ///     Works out what <paramref name="gunId"/> fires, as it comes loaded. Spawns the gun on a scratch map and takes one
    ///         round from it, so every kind of ammo provider is read the way the game reads it.
    /// </summary>
    public KsGunProfile GetProfile(EntProtoId gunId, KsGunBalanceSettings settings)
    {
        if (!ProtoMan.TryIndex(gunId, out var gunPrototype) ||
            !gunPrototype.TryComp<GunComponent>(out var gunComponent, Factory))
            return new KsGunProfile { GunId = gunId, Unsupported = KsGunUnsupported.NotAGun };

        var coordinates = new EntityCoordinates(GetScratchMap(), 0f, 0f);
        var gunUid = SpawnAtPosition(gunId, coordinates);
        try
        {
            var countEvent = new GetAmmoCountEvent();
            RaiseLocalEvent(gunUid, ref countEvent);

            var ammoList = new List<(EntityUid? Entity, IShootable Shootable)>();
            var takeEvent = new TakeAmmoEvent(1, ammoList, coordinates, null);
            RaiseLocalEvent(gunUid, takeEvent);

            EntProtoId? ammoId = null;
            EntProtoId? cartridgeId = null;
            if (ammoList.Count > 0 && ammoList[0].Entity is { } ammoUid)
            {
                ammoId = MetaData(ammoUid).EntityPrototype?.ID;
                cartridgeId = _cartridgeQuery.HasComp(ammoUid) ? ammoId : null;
                QueueDel(ammoUid);
            }
            var hasMagazine = TryGetMagazineCartridge(gunUid, out var magazineCartridgeId, out var magazineCapacity, out var magazineId);
            if (ammoId == null && hasMagazine)
            {
                // A magazine-fed gun with its chamber empty gives nothing yet: read the round from its magazine.
                ammoId = magazineCartridgeId;
                cartridgeId = magazineCartridgeId;
                countEvent.Capacity = Math.Max(countEvent.Capacity, magazineCapacity);
            }

            if (ammoId == null)
                return new KsGunProfile { GunId = gunId, Unsupported = KsGunUnsupported.NoAmmo };

            if (!TryGetAmmo(ammoId.Value, out var ammo))
                return new KsGunProfile { GunId = gunId, AmmoId = ammoId, Unsupported = KsGunUnsupported.NotAProjectile };

            var minAngle = gunComponent.MinAngle;
            var maxAngle = gunComponent.MaxAngle;
            var angleIncrease = gunComponent.AngleIncrease;
            var angleDecay = gunComponent.AngleDecay;
            if (settings.Wielded && gunPrototype.TryComp<GunWieldBonusComponent>(out var wieldComponent, Factory))
            {
                // Rifles are shot wielded: their wield bonus is how steady they are.
                minAngle = ClampAngle(minAngle + wieldComponent.MinAngle);
                maxAngle = ClampAngle(maxAngle + wieldComponent.MaxAngle);
                angleIncrease = ClampAngle(angleIncrease + wieldComponent.AngleIncrease);
                angleDecay = ClampAngle(angleDecay + wieldComponent.AngleDecay);
            }

            var fullAuto = gunComponent.SelectedMode == SelectiveFire.FullAuto;
            var fireRate = fullAuto ? gunComponent.FireRate : MathF.Min(gunComponent.FireRate, settings.SemiAutoCap);
            gunPrototype.TryComp<KsGunProjectileFalloffComponent>(out var gunFalloffComponent, Factory);

            return new KsGunProfile
            {
                GunId = gunId,
                AmmoId = cartridgeId ?? ammoId,
                MagazineId = magazineId,
                ProjectileId = ammo.ProjectileId,
                FireRate = fireRate,
                FullAuto = fullAuto,
                Capacity = Math.Max(1, countEvent.Capacity),
                Pellets = ammo.Pellets,
                PelletSpread = ammo.PelletSpread,
                Damage = ammo.Damage,
                Falloff = GetFalloff(ammo.PelletId, gunFalloffComponent),
                MinAngle = minAngle,
                MaxAngle = Angle.FromDegrees(Math.Max(minAngle.Degrees, maxAngle.Degrees)),
                AngleIncrease = angleIncrease,
                AngleDecay = angleDecay,
            };
        }
        finally
        {
            QueueDel(gunUid);
        }
    }

    /// <summary>
    ///     The round in a magazine sitting in one of the gun's slots, and the magazine's capacity.
    /// </summary>
    private bool TryGetMagazineCartridge(EntityUid gunUid, out EntProtoId cartridgeId, out int capacity, out EntProtoId? magazineId)
    {
        cartridgeId = default;
        magazineId = null;
        capacity = 0;
        if (!TryComp<ItemSlotsComponent>(gunUid, out var slotsComponent))
            return false;

        foreach (var slot in slotsComponent.Slots.Values)
        {
            if (slot.Item is not { } magazineUid ||
                !TryComp<BallisticAmmoProviderComponent>(magazineUid, out var providerComponent) ||
                providerComponent.Proto is not { } protoId)
                continue;

            cartridgeId = protoId;
            capacity = providerComponent.Capacity;
            magazineId = MetaData(magazineUid).EntityPrototype?.ID;
            return true;
        }

        return false;
    }

    private static Angle ClampAngle(Angle angle)
    {
        return angle.Theta < 0d ? Angle.Zero : angle;
    }

    /// <summary>
    ///     What a round does, read from its prototype alone: the projectile, its damage, and how many pellets leave the
    ///         barrel. <paramref name="ammoId"/> is a cartridge, or a projectile.
    /// </summary>
    public bool TryGetAmmo(EntProtoId ammoId, [NotNullWhen(true)] out KsAmmoStats? ammo)
    {
        ammo = null;
        if (!ProtoMan.TryIndex(ammoId, out var ammoPrototype))
            return false;

        var projectileId = ammoId;
        if (ammoPrototype.TryComp<CartridgeAmmoComponent>(out var cartridgeComponent, Factory))
            projectileId = cartridgeComponent.Prototype;

        // The pellet spread sits on whatever is spawned when the round is fired: the cartridge's projectile (a shell's spread
        //      projectile), or the ammo itself.
        var pellets = 1;
        var pelletSpread = Angle.Zero;
        var pelletId = projectileId;
        ProjectileSpreadComponent? spreadComponent = null;
        if ((ProtoMan.TryIndex(projectileId, out var spawnedPrototype) && spawnedPrototype.TryComp(out spreadComponent, Factory)) ||
            ammoPrototype.TryComp(out spreadComponent, Factory))
        {
            pellets = Math.Max(1, spreadComponent.Count);
            pelletSpread = spreadComponent.Spread;
            pelletId = spreadComponent.Proto;
        }

        if (!ProtoMan.TryIndex(pelletId, out var pelletPrototype) ||
            !pelletPrototype.TryComp<ProjectileComponent>(out var projectileComponent, Factory))
            return false;

        ammo = new KsAmmoStats(projectileId, pelletId, pellets, pelletSpread, projectileComponent.Damage);
        return true;
    }

    private (float Full, float Min, float Multiplier)? GetFalloff(EntProtoId projectileId, KsGunProjectileFalloffComponent? gunFalloffComponent)
    {
        if (!_configurationManager.GetCVar(KsCCVars.ProjectileDamageFalloff))
            return null;

        // The same rule as KsProjectileFalloffSystem: a gun's own component, or the cvar that opts every bullet in.
        var everywhere = _configurationManager.GetCVar(KsCCVars.ProjectileDamageFalloffEverywhere);
        if (!everywhere && gunFalloffComponent == null)
            return null;

        KsProjectileFalloffComponent? bulletComponent = null;
        if (ProtoMan.TryIndex(projectileId, out var projectilePrototype))
            projectilePrototype.TryComp(out bulletComponent, Factory);

        // Falloff needs the bullet's own component or the gun's; with only the gun's, the bullet gets the component's defaults.
        if (bulletComponent == null && gunFalloffComponent == null)
            return null;

        bulletComponent ??= new KsProjectileFalloffComponent();
        var full = bulletComponent.FullDamageRange;
        var min = bulletComponent.MinDamageRange;
        var multiplier = bulletComponent.MinMultiplier;

        if (gunFalloffComponent != null)
        {
            full = (gunFalloffComponent.FullDamageRange ?? full) * gunFalloffComponent.RangeScale;
            min = (gunFalloffComponent.MinDamageRange ?? min) * gunFalloffComponent.RangeScale;
            multiplier = gunFalloffComponent.MinMultiplier ?? multiplier;
        }

        return (full, min, multiplier);
    }

    /// <summary>
    ///     The damage multiplier at <paramref name="range"/> tiles: the game's own falloff curve.
    /// </summary>
    public float GetFalloffMultiplier(KsGunProfile profile, float range)
    {
        if (profile.Falloff is not { } falloff)
            return 1f;

        var component = new KsProjectileFalloffComponent
        {
            FullDamageRange = falloff.Full,
            MinDamageRange = falloff.Min,
            MinMultiplier = falloff.Multiplier,
        };

        return KsProjectileFalloff.GetMultiplier(range, component);
    }

    /// <summary>
    ///     What one projectile with <paramref name="damage"/> does to someone in <paramref name="armor"/> at
    ///         <paramref name="falloffMultiplier"/> of its damage: the real damage code, species and armour included.
    /// </summary>
    public float GetDamagePerHit(DamageSpecifier damage, KsArmorLoadout armor, float falloffMultiplier)
    {
        var dummyUid = GetDummy(armor);
        var scaled = damage * (_damageableSystem.UniversalProjectileDamageModifier * falloffMultiplier);
        return (float) _damageableSystem.PreviewDamage(dummyUid, scaled).GetTotal();
    }

    /// <summary>
    ///     The health a target has to lose: to critical, or to death.
    /// </summary>
    public float GetHealth(KsGunBalanceSettings settings)
    {
        var dummyUid = GetDummy(DefaultArmors[0]);
        var state = settings.ToCritical ? MobState.Critical : MobState.Dead;
        return _mobThresholdSystem.TryGetThresholdForState(dummyUid, state, out var threshold)
            ? (float) threshold.Value
            : 100f;
    }

    /// <summary>
    ///     How long <paramref name="profile"/> takes to bring someone in <paramref name="armor"/> down at <paramref name="range"/>,
    ///         firing without a pause from the first shot (which is at time zero) and changing magazines when one runs dry.
    ///         Expected damage per shot, summed until it reaches the target's health; infinite if it never does.
    /// </summary>
    public KsTtkResult GetTtk(KsGunProfile profile, KsArmorLoadout armor, float range, KsGunBalanceSettings settings)
    {
        var health = GetHealth(settings);
        var interval = 1f / profile.FireRate;
        var falloff = GetFalloffMultiplier(profile, range);
        var damagePerHit = GetDamagePerHit(profile.Damage, armor, falloff);
        if (damagePerHit <= 0f)
            return new KsTtkResult(float.PositiveInfinity, 0, 0f, 0f);

        var halfWidthAngle = MathF.Atan(settings.TargetWidth / 2f / range);
        var shotAngle = profile.MinAngle.Theta;
        var dealt = 0f;
        var firstChance = 0f;
        var limit = profile.Capacity * 6;
        for (var shot = 0; shot < limit; shot++)
        {
            var chance = GetExpectedHits(profile.Pellets, profile.PelletSpread, shotAngle, halfWidthAngle);
            if (shot == 0)
                firstChance = chance / profile.Pellets;

            dealt += chance * damagePerHit;
            if (dealt >= health)
            {
                var reloads = shot / profile.Capacity;
                return new KsTtkResult(shot * interval + reloads * settings.ReloadSeconds, shot + 1, damagePerHit, firstChance);
            }

            // The next shot's spread: it grows by the gun's increase and shrinks by its decay over the gap, within its limits.
            shotAngle = Math.Clamp(shotAngle + profile.AngleIncrease.Theta - profile.AngleDecay.Theta * interval,
                profile.MinAngle.Theta,
                profile.MaxAngle.Theta);
        }

        return new KsTtkResult(float.PositiveInfinity, limit, damagePerHit, firstChance);
    }

    /// <summary>
    ///     The pellets of one trigger pull that land on a target whose edges are <paramref name="halfWidthAngle"/> off the aim
    ///         either side, when the gun's error is anywhere within <paramref name="shotAngle"/> (the game rolls it evenly, half
    ///         either way). Each pellet leaves at its own place in the pellet cone; it lands for the share of the error range that
    ///         puts it inside the target.
    /// </summary>
    private static float GetExpectedHits(int pellets, Angle pelletSpread, double shotAngle, double halfWidthAngle)
    {
        var total = 0d;
        for (var pellet = 0; pellet < pellets; pellet++)
        {
            var offset = pellets == 1
                ? 0d
                : -pelletSpread.Theta / 2d + pelletSpread.Theta * pellet / (pellets - 1);

            if (shotAngle <= 1e-9)
            {
                total += Math.Abs(offset) <= halfWidthAngle ? 1d : 0d;
                continue;
            }

            var low = Math.Max(offset - shotAngle / 2d, -halfWidthAngle);
            var high = Math.Min(offset + shotAngle / 2d, halfWidthAngle);
            total += Math.Max(0d, high - low) / shotAngle;
        }

        return (float) total;
    }

    /// <summary>
    ///     How good the gun is, as numbers to price: how fast it kills (the kills a second it makes, reloads included) and how
    ///         long it keeps killing (the kills a magazine holds), each averaged over the ranges and armours in
    ///         <paramref name="weights"/>, and the two combined. An armour the gun cannot get through counts for nothing.
    /// </summary>
    public KsGunScore GetPowerScore(
        KsGunProfile profile,
        IReadOnlyList<KsArmorLoadout> armors,
        KsGunScenarioWeights weights,
        KsGunBalanceSettings settings)
    {
        var rate = 0f;
        var magazineKills = 0f;
        foreach (var (armorName, armorWeight) in weights.Armors)
        {
            var armor = armors.FirstOrDefault(loadout => loadout.Name == armorName);
            if (armor == null)
                continue;

            foreach (var (range, rangeWeight) in weights.Ranges)
            {
                var result = GetTtk(profile, armor, range, settings);
                if (!float.IsFinite(result.Seconds))
                    continue;

                rate += armorWeight * rangeWeight / MathF.Max(result.Seconds, 1f / profile.FireRate);
                magazineKills += armorWeight * rangeWeight * profile.Capacity / result.Shots;
            }
        }

        return new KsGunScore(rate, magazineKills, rate * MathF.Pow(magazineKills, weights.EnduranceExponent));
    }

    /// <summary>
    ///     What a round is worth: the damage it does on average to the armours in <paramref name="weights"/>, with a shell's pellets
    ///         counted as they land at the ranges in the weights, from a gun with a typical spread (<c>1.5</c> degrees).
    /// </summary>
    public float GetRoundPower(KsAmmoStats ammo, IReadOnlyList<KsArmorLoadout> armors, KsGunScenarioWeights weights, KsGunBalanceSettings settings)
    {
        var typicalSpread = Angle.FromDegrees(1.5).Theta;
        var landed = 0f;
        foreach (var (range, rangeWeight) in weights.Ranges)
        {
            var halfWidthAngle = MathF.Atan(settings.TargetWidth / 2f / range);
            landed += rangeWeight * GetExpectedHits(ammo.Pellets, ammo.PelletSpread, typicalSpread, halfWidthAngle);
        }

        var total = 0f;
        foreach (var (armorName, armorWeight) in weights.Armors)
        {
            var armor = armors.FirstOrDefault(loadout => loadout.Name == armorName);
            if (armor != null)
                total += armorWeight * landed * GetDamagePerHit(ammo.Damage, armor, 1f);
        }

        return total;
    }

    /// <summary>
    ///     A price from a score, on a power law through the anchor: <c>anchorPrice * (score / anchorScore) ^ exponent</c>, rounded to
    ///         the nearest 10 scrip under a thousand and 50 above. With a <paramref name="kneeScore"/> the curve bends there: a
    ///         score above it continues from the knee's price on <paramref name="upperExponent"/>, so the dearer guns get steadily
    ///         dearer than a single exponent would make them.
    /// </summary>
    public static int GetPrice(
        float score,
        float anchorScore,
        int anchorPrice,
        float exponent,
        float? kneeScore = null,
        float? upperExponent = null)
    {
        if (score <= 0f || anchorScore <= 0f)
            return 0;

        float raw;
        if (kneeScore is { } knee && score > knee)
        {
            var kneePrice = anchorPrice * MathF.Pow(knee / anchorScore, exponent);
            raw = kneePrice * MathF.Pow(score / knee, upperExponent ?? exponent);
        }
        else
        {
            raw = anchorPrice * MathF.Pow(score / anchorScore, exponent);
        }

        var step = raw < 1000f ? 10f : 50f;
        return (int) (MathF.Round(raw / step) * step);
    }

    private EntityUid GetScratchMap()
    {
        if (_scratchMapUid is { } mapUid && Exists(mapUid))
            return mapUid;

        _scratchMapUid = _mapSystem.CreateMap(runMapInit: true);
        return _scratchMapUid.Value;
    }

    /// <summary>
    ///     A human dressed in <paramref name="armor"/>, made on first use and kept until the session (<see cref="BeginSession"/>) ends.
    /// </summary>
    private EntityUid GetDummy(KsArmorLoadout armor)
    {
        if (_dummies.TryGetValue(armor.Name, out var existingUid) && Exists(existingUid))
            return existingUid;

        var coordinates = new EntityCoordinates(GetScratchMap(), 0f, 0f);
        var dummyUid = SpawnAtPosition(DummyPrototype, coordinates);
        foreach (var clothingId in armor.Clothing)
        {
            var clothingUid = SpawnAtPosition(clothingId, coordinates);
            if (!TryComp<ClothingComponent>(clothingUid, out var clothingComponent) ||
                !_inventorySystem.TryGetSlots(dummyUid, out var slots))
            {
                QueueDel(clothingUid);
                continue;
            }

            var equipped = false;
            foreach (var slot in slots)
            {
                if ((clothingComponent.Slots & slot.SlotFlags) == 0)
                    continue;

                if (_inventorySystem.TryEquip(dummyUid, clothingUid, slot.Name, silent: true, force: true))
                {
                    equipped = true;
                    break;
                }
            }

            if (!equipped)
                QueueDel(clothingUid);
        }

        _dummies[armor.Name] = dummyUid;
        return dummyUid;
    }

    /// <summary>
    ///     Starts a piece of work on the scratch map: dispose it when done, and the scratch map and the dummies on it are
    ///         deleted, so nothing is left in the world (also when what is done in between throws).
    /// </summary>
    public IDisposable BeginSession()
    {
        return new Session(this);
    }

    private void Cleanup()
    {
        _dummies.Clear();
        if (_scratchMapUid is { } mapUid && Exists(mapUid))
            Del(mapUid);

        _scratchMapUid = null;
    }

    private sealed class Session(KsGunBalanceSystem system) : IDisposable
    {
        public void Dispose()
        {
            system.Cleanup();
        }
    }
}

/// <summary>
///     What a round does: its projectile, damage and pellets.
/// </summary>
public sealed record KsAmmoStats(EntProtoId ProjectileId, EntProtoId PelletId, int Pellets, Angle PelletSpread, DamageSpecifier Damage);

/// <summary>
///     A gun's worth in numbers: <see cref="Rate"/> kills a second, <see cref="MagazineKills"/> kills to a magazine, and
///         <see cref="Combined"/>, the rate times the magazine kills to the weights' endurance exponent, which is what a price follows.
/// </summary>
public readonly record struct KsGunScore(float Rate, float MagazineKills, float Combined);
