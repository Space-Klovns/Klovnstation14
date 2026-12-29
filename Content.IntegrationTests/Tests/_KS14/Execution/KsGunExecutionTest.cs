#nullable enable
using System.Linq;
using Content.Client.Popups;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared._KS14.Execution;
using Content.Shared.DoAfter;
using Content.Shared.Execution;
using Content.Shared.Mobs.Systems;
using Content.Shared.Weapons.Hitscan.Components;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;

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

    private const string Revolver = "KsGunExecutionTestSpentGun";
    private const string SpentCartridge = "KsGunExecutionTestSpentCartridge";

    private const string Crusher = "KsGunExecutionTestCrusher";

    private const string ForcedLaser = "KsGunExecutionTestForcedLaser";
    private const string CaselessGun = "KsGunExecutionTestCaselessGun";
    private const string CaselessCartridge = "KsGunExecutionTestCaselessCartridge";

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

- type: entity
  parent: BaseItem
  id: {ForcedLaser}
  components:
  - type: Gun
    gunExecutionTime: 1
  - type: UnrestrictedExecution
  - type: Battery
    maxCharge: 500
    startingCharge: 500
  - type: BatteryAmmoProvider
    proto: {Ray}
    fireCost: 100

- type: entity
  parent: BaseItem
  id: {Crusher}
  components:
  - type: Gun
  - type: UnrestrictedExecution # or the gun would refuse them for being awake
  - type: Execution
  - type: MeleeWeapon
    damage:
      types:
        Slash: 15
  - type: BasicEntityAmmoProvider
    proto: {Ray}
    capacity: 5

- type: entity
  id: {CaselessCartridge}
  components:
  - type: CartridgeAmmo
    proto: BulletPistol
    deleteOnSpawn: true

- type: entity
  parent: {Revolver}
  id: {CaselessGun}
  components:
  - type: BallisticAmmoProvider
    proto: {CaselessCartridge}

- type: entity
  id: {SpentCartridge}
  components:
  - type: CartridgeAmmo
    proto: BulletPistol
    spent: true

- type: entity
  parent: BaseItem
  id: {Revolver}
  components:
  - type: Gun
    gunExecutionTime: 1
  - type: GunExecutionWhitelist
  - type: UnrestrictedExecution
  - type: BallisticAmmoProvider
    proto: {SpentCartridge}
    capacity: 5
  - type: ContainerContainer
    containers:
      ballistic-ammo: !type:Container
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
    ///     A gun that offers no execution of its own can still be made to carry one out.
    /// </summary>
    [Test]
    public async Task AGunMadeToExecuteFires()
    {
        var (weaponUid, victimUid) = await StartExecution(ForcedLaser);
        await AwaitDoAfters();

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<MobStateSystem>().IsDead(victimUid), Is.True, "the victim survived");
            Assert.That(SGun.GetAmmoCount(weaponUid), Is.EqualTo(Shots - 1), "it should cost one shot");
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

    /// <summary>
    ///     A spent round deals no damage either, but that is not what is wrong with it.
    /// </summary>
    [Test]
    public async Task ASpentRoundIsReportedAsEmpty()
    {
        var (weaponUid, _) = await StartExecution(Revolver);
        await AwaitDoAfters();

        await Client.WaitAssertion(() =>
        {
            var loc = Client.ResolveDependency<ILocalizationManager>();
            var labels = Client.System<PopupSystem>().WorldLabels;
            var weakText = loc.GetString("execution-popup-gun-weak-ammo");
            Assert.That(labels.Any(label => label.Text.Contains(weakText)), Is.False, "a spent round was reported as too weak");
            Assert.That(labels.Any(label => label.Text.Contains(loc.GetString("execution-popup-gun-empty", ("weapon", CEntMan.GetEntity(SEntMan.GetNetEntity(weaponUid)))))), Is.True, "the empty click was not reported");
        });
    }

    /// <summary>
    ///     A melee weapon that also shoots hears the end of the same do-after as a gun does.
    /// </summary>
    [Test]
    public async Task AMeleeExecutionFiresNothing()
    {
        await SpawnTarget(Victim);
        var weaponUid = SEntMan.GetEntity(await PlaceInHands(Crusher));
        await RunSeconds(2); // the pickup cooldown, in which it could not fire anyway
        await Server.WaitPost(() => SEntMan.EventBus.RaiseLocalEvent(weaponUid, new ExecutionDoAfterEvent
        {
            DoAfter = new Content.Shared.DoAfter.DoAfter(0, new DoAfterArgs(SEntMan, SPlayer, 1f, new ExecutionDoAfterEvent(), weaponUid, target: STarget, used: weaponUid), TimeSpan.Zero),
        }));
        Assert.That(SGun.GetAmmoCount(weaponUid), Is.EqualTo(Shots), "a shot was spent");
    }

    [Test]
    public async Task ACaselessRoundLeavesNoCasing()
    {
        await StartExecution(CaselessGun);
        await AwaitDoAfters();

        await Server.WaitAssertion(() =>
        {
            var query = SEntMan.EntityQueryEnumerator<CartridgeAmmoComponent>();
            while (query.MoveNext(out var uid, out var cartridgeComponent))
                Assert.That(cartridgeComponent.Spent, Is.False, $"{SEntMan.ToPrettyString(uid)} was left behind");
        });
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
