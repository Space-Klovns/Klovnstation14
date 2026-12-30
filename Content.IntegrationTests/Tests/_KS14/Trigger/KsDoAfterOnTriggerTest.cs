using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Trigger.Components;
using Content.Shared._KS14.Trigger.Systems;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Trigger.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Trigger;

[TestFixture]
[TestOf(typeof(DoAfterOnTriggerSystem))]
public sealed class KsDoAfterOnTriggerTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private readonly EntProtoId _device = "KsDoAfterOnTriggerTestDevice";
    private static readonly EntProtoId User = "MobHuman";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsDoAfterOnTriggerTestDevice
  components:
  - type: DoAfterOnTrigger
    duration: 60
    keysIn:
    - start
    keyOut: done
";

    /// <summary>
    ///     A device that names no key for an interrupted do-after does nothing when it is interrupted. A trigger with
    ///         no key would set off everything on the device, the do-after itself included.
    /// </summary>
    [Test]
    public async Task AnInterruptedDoAfterSetsNothingOff()
    {
        var map = await Pair.CreateTestMap();
        EntityUid userUid = default;
        DoAfterOnTriggerComponent doAfterComponent = default!;

        await Server.WaitAssertion(() =>
        {
            var deviceUid = SSpawnAtPosition(_device, map.GridCoords);
            userUid = SSpawnAtPosition(User, map.GridCoords);
            doAfterComponent = SEntMan.GetComponent<DoAfterOnTriggerComponent>(deviceUid);

            Server.System<TriggerSystem>().Trigger(deviceUid, user: userUid, key: "start");
            Assert.That(doAfterComponent.CurrentUserUid, Is.EqualTo(userUid), "precondition: the do-after started");
        });
        await Server.WaitRunTicks(2);

        await Server.WaitAssertion(() =>
        {
            var damage = new DamageSpecifier { DamageDict = new() { { "Blunt", 10 } } };
            Assert.That(Server.System<DamageableSystem>().TryChangeDamage(userUid, damage, ignoreResistances: true), "precondition: the user was hurt");
        });
        await Server.WaitRunTicks(5);

        await Server.WaitAssertion(() =>
            Assert.That(doAfterComponent.CurrentUserUid, Is.Null, "the interrupted do-after started again by itself, or never ended"));
    }
}
