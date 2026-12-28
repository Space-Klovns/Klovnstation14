#nullable enable
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared._KS14.Execution;
using Content.Shared.Mobs.Systems;
using Content.Shared.Weapons.Hitscan.Components;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Execution;

/// <summary>
///     What a gun execution does once its do-after is over, with each kind of ammunition, and what it leaves behind.
/// </summary>
[TestOf(typeof(SharedGunExecutionSystem))]
public sealed class KsGunExecutionTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    private const string Victim = "MobHuman";
    private const string Laser = "KsGunExecutionTestLaser";
    private const string Ray = "KsGunExecutionTestRay";

    private const int Shots = 5;

    [TestPrototypes]
    private const string Prototypes = $@"
- type: entity
  id: {Ray}
  components:
  - type: HitscanAmmo
  - type: HitscanBasicRaycast
  - type: HitscanBasicDamage
    damage:
      types:
        Heat: 30

- type: entity
  parent: BaseItem
  id: {Laser}
  components:
  - type: Gun
    gunExecutionTime: 1
  - type: GunExecutionWhitelist
  - type: UnrestrictedExecution
  - type: Battery
    maxCharge: 500
    startingCharge: 500
  - type: BatteryAmmoProvider
    proto: {Ray}
    fireCost: 100
";

    [Test]
    public async Task ALaserExecutes()
    {
        var (weaponUid, victimUid) = await StartExecution(Laser);
        await AwaitDoAfters();

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<MobStateSystem>().IsDead(victimUid), Is.True, "the victim survived");
            Assert.That(SGun.GetAmmoCount(weaponUid), Is.EqualTo(Shots - 1), "it should cost one shot");
            Assert.That(SEntMan.Count<HitscanAmmoComponent>(), Is.Zero, "the shot was left in the world");
        });
    }

    /// <summary>
    ///     Otherwise they could never execute anyone again.
    /// </summary>
    [Test]
    public async Task LosingTheWeaponEndsTheExecution()
    {
        var (weaponUid, _) = await StartExecution(Laser);
        await Server.WaitPost(() => SEntMan.DeleteEntity(weaponUid));
        await RunSeconds(2);
        Assert.That(SEntMan.HasComponent<KsActiveExecutionComponent>(SPlayer), Is.False, "the attacker is still taken to be executing");
    }

    private async Task<(EntityUid WeaponUid, EntityUid VictimUid)> StartExecution(string weapon)
    {
        await SpawnTarget(Victim);
        var weaponUid = SEntMan.GetEntity(await PlaceInHands(weapon));
        await RunSeconds(2); // the pickup cooldown
        var victimUid = STarget!.Value;
        await Server.WaitPost(() =>
            SEntMan.System<SharedGunExecutionSystem>().TryStartGunExecutionDoafter(weaponUid, victimUid, SPlayer,
                SEntMan.GetComponent<GunComponent>(weaponUid).GunExecutionTime));
        await RunTicks(5);
        Assert.That(SEntMan.HasComponent<KsActiveExecutionComponent>(SPlayer), Is.True, "the execution should have started");
        return (weaponUid, victimUid);
    }
}
