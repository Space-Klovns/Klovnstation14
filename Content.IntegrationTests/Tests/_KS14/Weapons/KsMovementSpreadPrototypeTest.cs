using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Weapons.Ranged.MovementSpread;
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
