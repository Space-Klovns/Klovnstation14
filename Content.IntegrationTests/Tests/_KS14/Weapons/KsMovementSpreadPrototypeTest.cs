using Content.IntegrationTests.Fixtures;
using Content.Server.Weapons.Ranged.Components;
using Content.Shared._KS14.Weapons.Ranged.MovementSpread;
using Content.Shared.Item;
using Content.Shared.Mech.Equipment.Components;
using Content.Shared.Weapons.Ranged;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Weapons;

/// <summary>
///     The guns that moving widens, as they really are.
/// </summary>
public sealed class KsMovementSpreadPrototypeTest : GameTest
{
    // One under each base the partials change.
    private static readonly EntProtoId[] Guns =
    [
        "WeaponPistolMk58", "WeaponRevolverInspector", "WeaponSubMachineGunC20r", "WeaponShotgunKammerer", "WeaponRifleAk",
        "WeaponLaserCarbine", "WeaponLaserSvalinn", "WeaponSniperMosin", "WeaponLightMachineGunL6", "WeaponMinigun",
    ];

    /// <summary>
    ///     What counts its rounds as a firearm does and is none that is aimed like one: toys, launchers and tools.
    /// </summary>
    private static readonly EntProtoId[] Exempt =
    [
        "RevolverCapGun", "RevolverCapGunFake", "WeaponLauncherChinaLake", "WeaponLauncherHydra", "WeaponLauncherHydraLethal",
        "WeaponTileGun", "WeaponTileGunEmpty", "KsWeaponLauncherRocketAt4", "KsWeaponLauncherRocketAt4FieldCommander", "KsFloodLauncher",
    ];

    /// <summary>
    ///     No firearm a player holds is left out, as one that does not build on its class's base is: it would be better
    ///         on the move than its like for no reason.
    /// </summary>
    [Test]
    public void NoFirearmIsLeftOut()
    {
        Assert.Multiple(() =>
        {
            foreach (var prototype in SProtoMan.EnumeratePrototypes<EntityPrototype>())
            {
                if (prototype.Abstract || Pair.IsTestPrototype(prototype) || Array.Exists(Exempt, id => id == prototype.ID) ||
                    !IsHeldFirearm(prototype))
                    continue;

                Assert.That(prototype.HasComp<KsMovementSpreadComponent>(SEntMan.ComponentFactory),
                    $"moving does not widen {prototype.ID}: give it a KsMovementSpread, or list it here if it is no firearm");
            }
        });
    }

    // Loaded with rounds or magazines, and held in a hand, not by a mech.
    private bool IsHeldFirearm(EntityPrototype prototype)
    {
        var factory = SEntMan.ComponentFactory;
        return prototype.HasComp<GunComponent>(factory) &&
               prototype.HasComp<ItemComponent>(factory) &&
               prototype.HasComp<AmmoCounterComponent>(factory) &&
               !prototype.HasComp<MechEquipmentComponent>(factory) &&
               (prototype.HasComp<BallisticAmmoProviderComponent>(factory) ||
                prototype.HasComp<RevolverAmmoProviderComponent>(factory) ||
                prototype.HasComp<MagazineAmmoProviderComponent>(factory) ||
                prototype.HasComp<ChamberMagazineAmmoProviderComponent>(factory));
    }

    /// <summary>
    ///     Dodging sideways is free with every gun, and backing off costs at least as much as pushing up.
    /// </summary>
    [Test]
    public void DodgingIsFreeAndBackingOffIsNot()
    {
        Assert.Multiple(() =>
        {
            foreach (var id in Guns)
            {
                var prototype = SProtoMan.Index(id);
                Assert.That(prototype.TryComp<GunComponent>(out var gunComponent, SEntMan.ComponentFactory) && gunComponent.SoundGunshot != null, $"{id} lost upstream's data");
                Assert.That(prototype.HasComp<KsMovementSpreadComponent>(SEntMan.ComponentFactory), $"moving does not widen {id}");
            }

            foreach (var prototype in SProtoMan.EnumeratePrototypes<EntityPrototype>())
            {
                if (Pair.IsTestPrototype(prototype) || !prototype.TryComp<KsMovementSpreadComponent>(out var component, SEntMan.ComponentFactory))
                    continue;

                Assert.That(component.Sideways, Is.EqualTo(Angle.Zero), $"dodging widens {prototype.ID}");
                Assert.That(component.Away.Theta, Is.GreaterThan(0.0).And.GreaterThanOrEqualTo(component.Toward.Theta), prototype.ID);
            }
        });
    }
}
