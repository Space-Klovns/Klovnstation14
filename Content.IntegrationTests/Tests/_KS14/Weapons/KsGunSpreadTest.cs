#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Weapons.Ranged;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared.Wieldable;
using Content.Shared.Wieldable.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Weapons;

/// <summary>
///     The spread a gun ends up with held in one hand and in two (<see cref="KsGunSpread"/>).
/// </summary>
[TestOf(typeof(KsGunSpread))]
public sealed class KsGunSpreadTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private readonly EntProtoId _wildGun = "KsGunSpreadTestWildGun";
    private readonly EntProtoId _slowGun = "KsGunSpreadTestSlowGun";
    private readonly EntProtoId _tunedGun = "KsGunSpreadTestTunedGun";
    private readonly EntProtoId _sameEitherWayGun = "KsGunSpreadTestSameEitherWayGun";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsGunSpreadTestWildGun
  components:
  - type: Item
  - type: Wieldable
  - type: Gun
    fireRate: 5
    minAngle: 180
    maxAngle: 180
    angleIncrease: 2
    angleDecay: 40
    selectedMode: SemiAuto
    availableModes:
    - SemiAuto
  - type: GunWieldBonus
    minAngle: -178
    maxAngle: -176
  - type: BasicEntityAmmoProvider
    proto: CartridgePistol

- type: entity
  parent: KsGunSpreadTestWildGun
  id: KsGunSpreadTestSlowGun
  components:
  - type: Gun
    fireRate: 0.5

- type: entity
  parent: KsGunSpreadTestWildGun
  id: KsGunSpreadTestTunedGun
  components:
  - type: GunWieldBonus
    minAngle: -178
    maxAngle: -176
    oneHandedExtraMin: 20
    oneHandedExtraMax: 50

- type: entity
  parent: KsGunSpreadTestWildGun
  id: KsGunSpreadTestSameEitherWayGun
  components:
  - type: GunWieldBonus
    minAngle: 0
    maxAngle: 0
";

    /// <summary>
    ///     A wield bonus is a flat number of degrees, often inherited from a much wilder gun: taken off a steadier one it
    ///         made the cone negative, which scatters shots as widely as a positive one.
    /// </summary>
    [Test]
    public async Task EveryGunsSpreadCanExist()
    {
        await Server.WaitAssertion(() =>
        {
            var mapUid = SEntMan.System<SharedMapSystem>().CreateMap(out var mapId);
            var factory = SEntMan.ComponentFactory;
            var gunPrototypes = SProtoMan.EnumeratePrototypes<EntityPrototype>()
                .Where(prototype => !prototype.Abstract &&
                                    prototype.HasComp<GunComponent>(factory) &&
                                    prototype.HasComp<GunWieldBonusComponent>(factory))
                .ToArray();
            Assert.That(gunPrototypes, Is.Not.Empty);

            Assert.Multiple(() =>
            {
                foreach (var prototype in gunPrototypes)
                {
                    var gunUid = SEntMan.SpawnEntity(prototype.ID, new MapCoordinates(0f, 0f, mapId));
                    var oneHanded = GetSpread(gunUid, wielded: false);
                    var wielded = GetSpread(gunUid, wielded: true);

                    foreach (var spread in new[] { oneHanded, wielded })
                    {
                        Assert.That(spread, Is.EqualTo(spread.Clamped()), $"{prototype.ID} has a spread no cone can have");
                    }

                    var gunComponent = SEntMan.GetComponent<GunComponent>(gunUid);
                    Assert.That(oneHanded.Min.Theta, Is.LessThanOrEqualTo(gunComponent.MinAngle.Theta), $"{prototype.ID} is wilder in one hand than its own numbers");
                    Assert.That(oneHanded.Max.Theta, Is.LessThanOrEqualTo(gunComponent.MaxAngle.Theta), $"{prototype.ID} is wilder in one hand than its own numbers");
                    Assert.That(wielded.Max.Theta, Is.LessThanOrEqualTo(oneHanded.Max.Theta), $"{prototype.ID} is wilder in two hands");
                    SEntMan.DeleteEntity(gunUid);
                }
            });

            SEntMan.DeleteEntity(mapUid);
        });
    }

    /// <summary>
    ///     One-handed fire starts out close to the wielded spread, is at its widest after a few held shots, and is slow
    ///         to settle; wielded it settles at once.
    /// </summary>
    [Test]
    public async Task OneHandedFireBuildsUpFast()
    {
        var gunUid = EntityUid.Invalid;
        var bonusComponent = new GunWieldBonusComponent();
        var oneHanded = default(KsGunSpread);
        var wielded = default(KsGunSpread);
        await Server.WaitPost(() =>
        {
            SEntMan.System<SharedMapSystem>().CreateMap(out var mapId);
            gunUid = SEntMan.SpawnEntity(_wildGun, new MapCoordinates(0f, 0f, mapId));
            bonusComponent = SEntMan.GetComponent<GunWieldBonusComponent>(gunUid);
            wielded = GetSpread(gunUid, wielded: true);
            oneHanded = GetSpread(gunUid, wielded: false);
        });

        // A shot comes up to a tick late, and the spread settles for that much longer.
        var tickRate = (float)Server.Timing.TickRate;
        var tolerance = oneHanded.Decay.Theta / tickRate * bonusComponent.OneHandedShotsToMax;

        Assert.That(await Shoot(gunUid), Is.EqualTo(oneHanded.Min.Theta).Within(tolerance), "the first shot is not the narrowest");
        for (var shot = 1; shot < bonusComponent.OneHandedShotsToMax; shot++)
        {
            Assert.That(await Shoot(gunUid), Is.InRange(oneHanded.Min.Theta + tolerance, oneHanded.Max.Theta - tolerance),
                $"held shot {shot} did not widen the spread part of the way");
        }

        Assert.That(await Shoot(gunUid), Is.EqualTo(oneHanded.Max.Theta).Within(tolerance), "the spread is not at its widest in time");

        await Server.WaitRunTicks((int)(bonusComponent.OneHandedRecovery.TotalSeconds * 0.5 * tickRate));
        Assert.That(await Shoot(gunUid), Is.GreaterThan((oneHanded.Min.Theta + oneHanded.Max.Theta) * 0.5),
            "the spread settled in half the time it should take");

        Assert.Multiple(() =>
        {
            Assert.That(oneHanded.Min.Theta, Is.EqualTo((wielded.Min + bonusComponent.OneHandedExtraMin).Theta).Within(0.0001));
            Assert.That(oneHanded.Decay.Theta, Is.LessThan(wielded.Decay.Theta));
            Assert.That(oneHanded.Max.Theta, Is.GreaterThan(wielded.Max.Theta));
        });
    }

    /// <summary>
    ///     A gun too slow to build up starts out wider instead, a gun may have numbers of its own, and one that two
    ///         hands don't help is left as it is.
    /// </summary>
    [Test]
    public async Task OneHandedSpreadFollowsTheGun()
    {
        await Server.WaitAssertion(() =>
        {
            var mapUid = SEntMan.System<SharedMapSystem>().CreateMap(out var mapId);
            KsGunSpread Spread(EntProtoId gunId) => GetSpread(SEntMan.SpawnEntity(gunId, new MapCoordinates(0f, 0f, mapId)), wielded: false);

            var ordinary = Spread(_wildGun);
            var slow = Spread(_slowGun);
            var tuned = Spread(_tunedGun);
            var same = Spread(_sameEitherWayGun);
            Assert.Multiple(() =>
            {
                Assert.That(slow.Min.Theta, Is.GreaterThan(ordinary.Min.Theta), "a slow gun should start out wider");
                Assert.That(tuned.Min.Theta, Is.GreaterThan(ordinary.Min.Theta), "the gun's own extra minimum was ignored");
                Assert.That(tuned.Max.Theta, Is.GreaterThan(ordinary.Max.Theta), "the gun's own extra maximum was ignored");
                Assert.That(same.Min, Is.EqualTo(Angle.FromDegrees(180)), "a gun with no wield bonus was changed");
            });
            SEntMan.DeleteEntity(mapUid);
        });
    }

    /// <summary>
    ///     Fires the gun as soon as it can and returns how wide that shot's cone was, in radians.
    /// </summary>
    private async Task<double> Shoot(EntityUid gunUid)
    {
        var gunComponent = SEntMan.GetComponent<GunComponent>(gunUid);
        for (var tick = 0; tick < Server.Timing.TickRate * 5; tick++)
        {
            var fired = false;
            await Server.WaitPost(() => fired = SEntMan.System<SharedGunSystem>().AttemptShoot((gunUid, gunComponent)));
            await Server.WaitRunTicks(1);
            if (fired)
                return gunComponent.CurrentAngle.Theta;
        }

        Assert.Fail("the gun never fired");
        return 0d;
    }

    /// <summary>
    ///     What the gun system shoots <paramref name="gunUid"/> with, held in one hand or in two.
    /// </summary>
    private KsGunSpread GetSpread(EntityUid gunUid, bool wielded)
    {
        if (SEntMan.TryGetComponent<WieldableComponent>(gunUid, out var wieldableComponent))
            SEntMan.System<SharedWieldableSystem>().KsSetWieldedUnsafe((gunUid, wieldableComponent), wielded);

        SEntMan.System<SharedGunSystem>().RefreshModifiers(gunUid);
        var gunComponent = SEntMan.GetComponent<GunComponent>(gunUid);
        return new KsGunSpread(gunComponent.MinAngleModified,
            gunComponent.MaxAngleModified,
            gunComponent.AngleIncreaseModified,
            gunComponent.AngleDecayModified);
    }
}
