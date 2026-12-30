using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.BatteryShielding;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Piping.Unary.Components;
using Content.Shared.Emag.Components;
using Content.Shared.Emag.Systems;
using Content.Shared.Power.EntitySystems;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.BatteryShielding;

[TestFixture]
[TestOf(typeof(SharedBatteryShieldingSystem))]
public sealed class KsBatteryShieldingTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private const int MaxTicks = 600;

    private readonly EntProtoId _canister = "KsBatteryShieldingTestCanister";
    private readonly EntProtoId _user = "MobHuman";
    private readonly EntProtoId _emag = "Emag";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: GasCanister
  id: KsBatteryShieldingTestCanister
  components:
  - type: GasCanister
    air:
      volume: 1000
  - type: BatteryShielding
    chargeUseRateMultiplier: 1
    emagMalfunctionDuration: 0.5
    emagImplosionDamage:
      types:
        Blunt: 100000
  - type: BatterySelfRecharger
    autoRechargeRate: 0
  - type: Battery
    maxCharge: 1000000
    startingCharge: 1000000
";

    /// <summary>
    ///     Shielding holds an over-full canister together for as long as it has charge, and no longer.
    /// </summary>
    [Test]
    public async Task ShieldingHoldsPressureUntilTheBatteryIsFlat()
    {
        var map = await Pair.CreateTestMap();
        var batterySystem = Server.System<SharedBatterySystem>();
        EntityUid shieldedUid = default, plainUid = default;
        GasCanisterComponent shieldedCanister = default!, plainCanister = default!;
        BatteryShieldingComponent shieldingComponent = default!;
        var charge = 0f;
        var fullIntegrity = 0f;

        await Server.WaitAssertion(() =>
        {
            shieldedUid = SSpawnAtPosition(_canister, map.GridCoords);
            plainUid = SSpawnAtPosition(_canister, map.GridCoords);
            shieldedCanister = Overfill(shieldedUid);
            plainCanister = Overfill(plainUid);
            fullIntegrity = shieldedCanister.Integrity;

            shieldingComponent = SEntMan.GetComponent<BatteryShieldingComponent>(shieldedUid);
            Toggle(shieldedUid, SSpawnAtPosition(_user, map.GridCoords));
            Assert.That(shieldingComponent.Enabled, "the shielding did not switch on");
            charge = batterySystem.GetCharge(shieldedUid);
        });

        await RunUntil(() => SEntMan.Deleted(plainUid) || plainCanister.Integrity < fullIntegrity);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(plainUid) || plainCanister.Integrity < fullIntegrity, "control: an unshielded canister was not strained");
            Assert.That(shieldedCanister.Integrity, Is.EqualTo(fullIntegrity), "a shielded canister was strained");
            Assert.That(batterySystem.GetCharge(shieldedUid), Is.LessThan(charge), "holding the pressure cost no charge");
            batterySystem.SetCharge(shieldedUid, 0f);
            Assert.That(shieldingComponent.Enabled, Is.False, "the shielding stayed on with a flat battery");
        });

        await RunUntil(() => SEntMan.Deleted(shieldedUid) || shieldedCanister.Integrity < fullIntegrity);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.Deleted(shieldedUid) || shieldedCanister.Integrity < fullIntegrity, "a flat battery still held the pressure"));
    }

    /// <summary>
    ///     Switching on an emagged canister's shielding destroys it instead.
    /// </summary>
    [Test]
    public async Task AnEmaggedCanisterImplodesWhenSwitchedOn()
    {
        var map = await Pair.CreateTestMap();
        EntityUid canisterUid = default, userUid = default;

        await Server.WaitAssertion(() =>
        {
            canisterUid = SSpawnAtPosition(_canister, map.GridCoords);
            userUid = SSpawnAtPosition(_user, map.GridCoords);
            var emagUid = SSpawnAtPosition(_emag, map.GridCoords);
            var shieldingComponent = SEntMan.GetComponent<BatteryShieldingComponent>(canisterUid);

            Toggle(canisterUid, userUid);
            Assert.That(shieldingComponent.Enabled, "precondition: the shielding is on");
            Server.System<EmagSystem>().TryEmagEffect((emagUid, SEntMan.GetComponent<EmagComponent>(emagUid)), userUid, canisterUid);
            Assert.That(shieldingComponent.Enabled, Is.False, "emagging left the shielding on");

            Toggle(canisterUid, userUid);
            Assert.That(shieldingComponent.Enabled, Is.False, "an emagged canister's shielding came on");
        });

        await RunUntil(() => SEntMan.Deleted(canisterUid));
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.Deleted(canisterUid), "an emagged canister did not implode when switched on"));
    }

    private GasCanisterComponent Overfill(EntityUid canisterUid)
    {
        var canisterComponent = SEntMan.GetComponent<GasCanisterComponent>(canisterUid);
        var air = canisterComponent.Air;
        air.Temperature = Atmospherics.T20C;
        air.SetMoles(Gas.Nitrogen, 2f * canisterComponent.Overpressure * air.Volume / (Atmospherics.R * air.Temperature));
        return canisterComponent;
    }

    private void Toggle(EntityUid canisterUid, EntityUid userUid)
    {
        SEntMan.EventBus.RaiseLocalEvent(canisterUid, new BatteryShieldingToggleMessage { Actor = userUid });
    }

    private async Task RunUntil(System.Func<bool> happened)
    {
        for (var tick = 0; tick < MaxTicks && !happened(); tick++)
            await Server.WaitRunTicks(1);
    }
}
