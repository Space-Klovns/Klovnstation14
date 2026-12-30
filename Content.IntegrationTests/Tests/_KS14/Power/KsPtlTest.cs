#nullable enable
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server._KS14.Power.PTL;
using Content.Shared._KS14.Power.PTL;
using Content.Shared.Damage.Systems;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Stacks;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Power;

/// <summary>
///     The power transmission laser turns its whole charge into one shot, which hurts, up to a limit, and pays by that charge.
/// </summary>
[TestOf(typeof(PtlSystem))]
public sealed class KsPtlTest : InteractionTest
{
    private const float Megajoule = 1e6f;
    private const float ShotMegajoules = 4f;
    private const float DamagePerMegajoule = 10f;
    private const float MaxDamage = 60f;
    private const float SpesosPerMegajoule = 5f;
    private const float ShootDelaySeconds = 0.5f;

    private static readonly ProtoId<StackPrototype> Credits = "Credit";

    private readonly EntProtoId _laser = "KsTestPtl";
    private readonly EntProtoId _victim = "KsTestPtlVictim";

    /// <summary>
    ///     With fixtures, so that reach is measured to the machine's edge rather than its centre.
    /// </summary>
    protected override string PlayerPrototype => "MobHuman";

    [TestPrototypes]
    private static readonly string Prototypes = @$"
- type: entity
  parent: MachinePowerTransmissionLaser
  id: KsTestPtl
  components:
  - type: Ptl
    minShootPower: 2000000
    shootDelay: {ShootDelaySeconds}
    minShootDelay: {ShootDelaySeconds}
    spesosMultiplier: {SpesosPerMegajoule}
    damageMultiplier: 2
    baseBeamDamage:
      types:
        Heat: {DamagePerMegajoule / 2f}
    maxBeamDamage: {MaxDamage}
    shootOffset: 0, -2
  - type: PowerNetworkBattery
    maxChargeRate: 0
    maxSupply: 0

- type: entity
  id: KsTestPtlVictim
  components:
  - type: Damageable
  - type: Injurable
    damageContainer: Inorganic
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeAabb
          bounds: '-0.5,-0.5,0.5,0.5'
        layer:
        - WallLayer
";

    [Test]
    public async Task AShotSpendsTheChargeHurtsAndPays()
    {
        var machineCoords = SEntMan.GetCoordinates(PlayerCoords).Offset(new Vector2(2f, 0f));
        var laser = ToServer(await SpawnTarget(_laser, SEntMan.GetNetCoordinates(machineCoords)));
        var victim = EntityUid.Invalid;
        await Server.WaitPost(() => victim = SEntMan.SpawnEntity(_victim, machineCoords.Offset(new Vector2(0f, -4f))));
        var ptlComponent = SEntMan.GetComponent<PtlComponent>(laser);

        await SetCharge(laser, ShotMegajoules);
        await RunSeconds(ShootDelaySeconds * 4f);
        await AssertNotFired(laser, victim, ShotMegajoules, "a laser that is off");

        await SetCharge(laser, 1f);
        await Activate();
        await RunTicks(10); // for the window to open
        await SendBui(PTLUiKey.Key, new PtlToggleMessage());
        Assert.That(ptlComponent.Active, "precondition: the window's button switches it on");
        await RunSeconds(ShootDelaySeconds * 4f);
        await AssertNotFired(laser, victim, 1f, "a laser charged below its minimum");

        await SetCharge(laser, ShotMegajoules);
        await WaitForPay(ptlComponent);

        await Server.WaitAssertion(() =>
        {
            using (Assert.EnterMultipleScope())
            {
                Assert.That(ptlComponent.SpesosHeld, Is.EqualTo(ShotMegajoules * SpesosPerMegajoule).Within(1), "the shot should pay by the charge it spent");
                Assert.That(Charge(laser), Is.LessThan(0.1f), "the shot should spend the whole charge");
                Assert.That(HeatDamage(victim), Is.EqualTo(ShotMegajoules * DamagePerMegajoule).Within(1f), "the shot should hurt by the charge it spent");
            }
        });

        var owed = (int)ptlComponent.SpesosHeld;
        await SendBui(PTLUiKey.Key, new PtlWithdrawMessage());
        await SendBui(PTLUiKey.Key, new PtlWithdrawMessage());
        await Server.WaitAssertion(() =>
            Assert.That(CreditsOnTheFloor(), Is.EqualTo(owed), "withdrawing should pay out what was earned, once"));

        // Twice what it takes to reach the limit.
        var damageBefore = HeatDamage(victim);
        await SetCharge(laser, 2f * MaxDamage / DamagePerMegajoule);
        await WaitForPay(ptlComponent);
        await Server.WaitAssertion(() =>
            Assert.That(HeatDamage(victim) - damageBefore, Is.EqualTo(MaxDamage).Within(1f), "a shot should not hurt more than its limit"));
    }

    /// <summary>
    ///     Until the laser, with nothing owed yet, has fired.
    /// </summary>
    private async Task WaitForPay(PtlComponent ptlComponent)
    {
        for (var waited = 0; waited < 300 && ptlComponent.SpesosHeld <= 0; waited++)
            await RunTicks(1);

        await RunTicks(2);
    }

    private async Task AssertNotFired(EntityUid laser, EntityUid victim, float megajoules, string what)
    {
        await Server.WaitAssertion(() =>
        {
            Assert.That(Charge(laser), Is.EqualTo(megajoules).Within(0.1f), $"{what} spent its charge");
            Assert.That(HeatDamage(victim), Is.Zero, $"{what} fired");
        });
    }

    private async Task SetCharge(EntityUid laser, float megajoules)
    {
        await Server.WaitPost(() => SEntMan.System<SharedBatterySystem>().SetCharge(laser, megajoules * Megajoule));
    }

    private float Charge(EntityUid laser)
    {
        return SEntMan.System<SharedBatterySystem>().GetCharge(laser) / Megajoule;
    }

    private float HeatDamage(EntityUid uid)
    {
        return (float)SEntMan.System<DamageableSystem>().GetTotalDamage(uid);
    }

    private int CreditsOnTheFloor()
    {
        var count = 0;
        var query = SEntMan.EntityQueryEnumerator<StackComponent, TransformComponent>();
        while (query.MoveNext(out _, out var stackComponent, out var transformComponent))
        {
            if (stackComponent.StackTypeId == Credits && transformComponent.MapID == MapId)
                count += stackComponent.Count;
        }

        return count;
    }
}
