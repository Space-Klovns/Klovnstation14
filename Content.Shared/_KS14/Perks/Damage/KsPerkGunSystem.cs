using Content.Shared._KS14.Weapons.Hitscan;
using Content.Shared._KS14.Weapons.ShotDamage;
using Content.Shared.Mobs.Components;
using Content.Shared.Projectiles;
using Content.Shared.Mobs.Systems;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Containers;

namespace Content.Shared._KS14.Perks.Damage;

/// <summary>
///     What the gun abilities of the Damage perk ask about a gun and what it hit.
/// </summary>
public sealed partial class KsPerkGunSystem : EntitySystem
{
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private SharedGunSystem _gunSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private EntityQuery<MobStateComponent> _mobStateQuery = default!;
    [Dependency] private EntityQuery<BatteryAmmoProviderComponent> _batteryAmmoQuery = default!;
    [Dependency] private EntityQuery<RechargeBasicEntityAmmoComponent> _rechargeBasicEntityAmmoQuery = default!;
    [Dependency] private EntityQuery<BallisticAmmoSelfRefillerComponent> _ballisticSelfRefillerQuery = default!;

    /// <summary>
    ///     Where a gun's rounds come from: the magazine in its magazine slot, or the gun itself when it holds them
    ///         directly (a tube, a cylinder, a battery). False for a gun that takes magazines and has none in, which
    ///         may still fire the round in its chamber.
    /// </summary>
    public bool TryGetAmmoSource(EntityUid gunUid, out EntityUid sourceUid)
    {
        if (!_containerSystem.TryGetContainer(gunUid, SharedGunSystem.MagazineSlot, out var container))
        {
            sourceUid = gunUid;
            return true;
        }

        if (container is ContainerSlot { ContainedEntity: { } magazineUid })
        {
            sourceUid = magazineUid;
            return true;
        }

        sourceUid = default;
        return false;
    }

    /// <summary>
    ///     The magazine in a gun's magazine slot, if it takes them and has one in.
    /// </summary>
    public bool TryGetMagazine(EntityUid gunUid, out EntityUid magazineUid)
    {
        magazineUid = default;
        if (!_containerSystem.TryGetContainer(gunUid, SharedGunSystem.MagazineSlot, out var container) ||
            container is not ContainerSlot { ContainedEntity: { } containedUid })
            return false;

        magazineUid = containedUid;
        return true;
    }

    /// <summary>
    ///     Whether a gun, or the magazine in it, fills back up by itself (a battery, a recharging or self-refilling ammo
    ///         provider): more rounds than at the last shot is then no sign of a reload.
    /// </summary>
    public bool RefillsItself(EntityUid gunUid)
    {
        return RefillsItselfDirectly(gunUid) ||
               TryGetMagazine(gunUid, out var magazineUid) && RefillsItselfDirectly(magazineUid);
    }

    private bool RefillsItselfDirectly(EntityUid uid)
    {
        return _batteryAmmoQuery.HasComp(uid) ||
               _rechargeBasicEntityAmmoQuery.HasComp(uid) ||
               _ballisticSelfRefillerQuery.HasComp(uid);
    }

    /// <inheritdoc cref="SharedGunSystem.GetAmmoCount"/>
    public int GetAmmoCount(EntityUid uid) => _gunSystem.GetAmmoCount(uid);

    /// <inheritdoc cref="SharedGunSystem.GetAmmoCapacity"/>
    public int GetAmmoCapacity(EntityUid uid) => _gunSystem.GetAmmoCapacity(uid);

    /// <summary>
    ///     Remembers where a projectile was fired from, so its hit raises <see cref="KsModifyPerkShotRangeDamageEvent"/>
    ///         on the shooter with the distance it flew. A projectile fired again counts from its last shot.
    /// </summary>
    public void StampOrigin(EntityUid projectileUid, EntityUid shooterUid)
    {
        var originComponent = EnsureComp<KsPerkShotOriginComponent>(projectileUid);
        var origin = _transformSystem.GetMapCoordinates(projectileUid);
        originComponent.Shooter = shooterUid;
        originComponent.OriginMap = origin.MapId;
        originComponent.OriginPosition = origin.Position;
    }

    [SubscribeLocalEvent]
    private void OnProjectileShotBegins(Entity<KsPerkShotOriginComponent> entity, ref KsProjectileShotBeginsEvent args)
    {
        // Whoever fires it now may have no such perk.
        RemComp(entity.Owner, entity.Comp);
    }

    /// <summary>
    ///     A round carried on as a fresh one (through a crew vehicle) keeps where and by whom it was fired.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnProjectileCarried(ref Content.Shared._KS14.Projectiles.KsProjectileCarriedEvent args)
    {
        if (!TryComp<KsPerkShotOriginComponent>(args.Original, out var originalComponent))
            return;

        var copyComponent = EnsureComp<KsPerkShotOriginComponent>(args.Copy);
        copyComponent.Shooter = originalComponent.Shooter;
        copyComponent.OriginMap = originalComponent.OriginMap;
        copyComponent.OriginPosition = originalComponent.OriginPosition;
    }

    /// <summary>
    ///     How far from its shooter a hitscan shot landed; null if that can't be told.
    /// </summary>
    public float? GetHitscanDistance(in KsHitscanDamageModifyEvent args)
    {
        if (args.Data.Shooter is not { } shooterUid || args.Data.HitCoordinates is not { } hitCoordinates)
            return null;

        var shooterCoordinates = _transformSystem.GetMapCoordinates(shooterUid);
        if (shooterCoordinates.MapId != hitCoordinates.MapId)
            return null;

        return (hitCoordinates.Position - shooterCoordinates.Position).Length();
    }

    [SubscribeLocalEvent]
    private void OnOriginProjectileHit(Entity<KsPerkShotOriginComponent> entity, ref ProjectileHitEvent args)
    {
        var hitCoordinates = _transformSystem.GetMapCoordinates(entity.Owner);
        if (entity.Comp.OriginMap != hitCoordinates.MapId || TerminatingOrDeleted(entity.Comp.Shooter))
            return;

        var ev = new KsModifyPerkShotRangeDamageEvent((hitCoordinates.Position - entity.Comp.OriginPosition).Length(), 1f);
        RaiseLocalEvent(entity.Comp.Shooter, ref ev);
        if (ev.Multiplier != 1f)
            args.Damage *= ev.Multiplier;
    }

    /// <summary>
    ///     Whether a hit landed on a mob that is still alive (critical counts).
    /// </summary>
    public bool IsLivingMob(EntityUid targetUid)
    {
        return _mobStateQuery.TryComp(targetUid, out var mobStateComponent) &&
               !_mobStateSystem.IsDead(targetUid, mobStateComponent);
    }
}
