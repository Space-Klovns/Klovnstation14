using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Weapons.Ranged.AimRecoil;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Wieldable.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Weapons;

/// <summary>
///     The guns that push their shooter's aim, as they really are.
/// </summary>
public sealed class KsAimRecoilPrototypeTest : GameTest
{
    // One under each base the partials change, and those of the same classes that stand alone.
    private static readonly EntProtoId[] Guns =
        ["WeaponRifleAk", "WeaponSubMachineGunAtreides", "WeaponRifleAR2", "WeaponSubMachineGunC20rROW"];

    /// <summary>
    ///     Rounds a second from which holding the trigger is a spray.
    /// </summary>
    private const float SprayRate = 3f;

    /// <summary>
    ///     The partials reach the guns under the bases they change, and leave upstream's own data on them, on both sides.
    /// </summary>
    [Test]
    public void RiflesAndSubMachineGunsHaveRecoil()
    {
        foreach (var (protoMan, factory) in new[] { (SProtoMan, SEntMan.ComponentFactory), (CProtoMan, CEntMan.ComponentFactory) })
        {
            foreach (var id in Guns)
            {
                var prototype = protoMan.Index(id);
                Assert.That(prototype.TryComp<KsAimRecoilComponent>(out var aimRecoilComponent, factory), $"{id} has no recoil");
                Assert.That(aimRecoilComponent!.Pattern, Is.Not.Empty);
                Assert.That(prototype.TryComp<GunComponent>(out var gunComponent, factory));
                Assert.That(gunComponent!.SoundGunshot, Is.Not.Null, $"{id} lost upstream's data");
            }
        }
    }

    /// <summary>
    ///     Held down, every one of them spreads: a gun whose spread settles faster than it fires stays as accurate as its
    ///         first round for ever, which is what the rifles did by accident. A slow gun is meant to settle in between. And none swings all one way: a pattern
    ///         that never comes back only sits at its limit.
    /// </summary>
    [Test]
    public void SpraysOpenUpAndSwingBothWays()
    {
        var guns = new List<string>();
        Assert.Multiple(() =>
        {
            foreach (var prototype in SProtoMan.EnumeratePrototypes<EntityPrototype>())
            {
                if (prototype.Abstract || Pair.IsTestPrototype(prototype) ||
                    !prototype.TryComp<KsAimRecoilComponent>(out var aimRecoilComponent, SEntMan.ComponentFactory) ||
                    !prototype.TryComp<GunComponent>(out var gunComponent, SEntMan.ComponentFactory))
                    continue;

                guns.Add(prototype.ID);
                var increase = gunComponent.AngleIncrease;
                var decay = gunComponent.AngleDecay;
                if (prototype.TryComp<GunWieldBonusComponent>(out var wieldBonusComponent, SEntMan.ComponentFactory))
                {
                    increase += wieldBonusComponent.AngleIncrease;
                    decay += wieldBonusComponent.AngleDecay;
                }

                var rate = gunComponent.SelectedMode == SelectiveFire.Burst ? gunComponent.BurstFireRate : gunComponent.FireRate;
                if (rate >= SprayRate)
                    Assert.That(increase.Theta, Is.GreaterThan(decay.Theta / rate), $"{prototype.ID} never spreads however long it is fired");

                var sum = 0.0;
                var reach = 0.0;
                foreach (var push in aimRecoilComponent.Pattern)
                {
                    sum += push.Theta;
                    reach = Math.Max(reach, Math.Abs(sum));
                }

                Assert.That(Math.Abs(sum), Is.LessThan(reach * 0.25), $"{prototype.ID}'s recoil runs away to one side");
                Assert.That(reach, Is.LessThanOrEqualTo(aimRecoilComponent.MaxOffset.Theta), $"{prototype.ID}'s pattern is cut short by its limit");
            }
        });

        Assert.That(guns, Is.Not.Empty);
    }
}
