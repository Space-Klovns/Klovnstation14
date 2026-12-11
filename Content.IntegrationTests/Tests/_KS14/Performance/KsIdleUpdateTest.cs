using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.MassDriver.EntitySystems;
using Content.Server._Starlight.Plumbing.Components;
using Content.Server._Starlight.Plumbing.EntitySystems;
using Content.Server.Doors.Systems;
using Content.Shared._KS14.MassDriver.Components;
using Content.Shared.Doors;
using Content.Shared.Doors.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Performance;

[TestFixture]
public sealed class KsIdleUpdateTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Dirty = true };

    private readonly EntProtoId _door = "KsIdleUpdateTestDoor";
    private readonly EntProtoId _massDriver = "KsIdleUpdateTestMassDriver";
    private readonly EntProtoId _plumbingDevice = "KsIdleUpdateTestPlumbingDevice";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsIdleUpdateTestDoor
  components:
  - type: Door

- type: entity
  id: KsIdleUpdateTestMassDriver
  components:
  - type: Transform
    anchored: true
  - type: MassDriver

- type: entity
  id: KsIdleUpdateTestPlumbingDevice
  components:
  - type: Transform
    anchored: true
  - type: PlumbingDevice
";

    [Test]
    public async Task IdleMachineUpdatesAllocateNothing()
    {
        await Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Measure(SEntMan.System<DoorSystem>());
                Measure(SEntMan.System<MassDriverSystem>());
                Measure(SEntMan.System<PlumbingDeviceSystem>());
            });
        });
    }

    [Test]
    public async Task ActiveMachineUpdatesAllocateNothing()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            // A door mid-transition stays in the active set, the clock being still while the systems are driven by hand.
            var door = SEntMan.SpawnEntity(_door, map.GridCoords);
            Assert.That(SEntMan.System<DoorSystem>().SetState(door, DoorState.Opening), Is.True);

            // An active driver with nothing on it, and no delay between updates, searches its tile on every update.
            var driver = SEntMan.SpawnEntity(_massDriver, map.GridCoords);
            Assert.That(SEntMan.GetComponent<TransformComponent>(driver).Anchored, Is.True);
            var active = SEntMan.EnsureComponent<ActiveMassDriverComponent>(driver);
            active.UpdateDelay = TimeSpan.Zero;

            var device = SEntMan.SpawnEntity(_plumbingDevice, map.GridCoords);
            var plumbing = SEntMan.GetComponent<PlumbingDeviceComponent>(device);
            Assert.That(SEntMan.GetComponent<TransformComponent>(device).Anchored, Is.True);

            Assert.Multiple(() =>
            {
                Measure(SEntMan.System<DoorSystem>());
                // The engine's own tile search allocates a little on each call, which is not the driver's to fix.
                var searched = new HashSet<EntityUid>();
                var lookup = SEntMan.System<EntityLookupSystem>();
                Measure(SEntMan.System<MassDriverSystem>(), allowance: AllocatedBy(() => lookup.GetEntitiesIntersecting(driver, searched)));
                // Due on every update, as it would be once its interval had passed.
                Measure(SEntMan.System<PlumbingDeviceSystem>(), () => plumbing.NextUpdateTime = TimeSpan.Zero);
            });

            Assert.That(SEntMan.HasComponent<ActiveMassDriverComponent>(driver), "the driver stayed active");
            Assert.That(SEntMan.GetComponent<DoorComponent>(door).State, Is.EqualTo(DoorState.Opening), "the door stayed mid-transition");
        });
    }

    private static long AllocatedBy(Action action)
    {
        action();
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1024; i++)
            action();

        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    private static void Measure(EntitySystem system, Action beforeEachUpdate = null, long allowance = 0)
    {
        const float dt = 1f / 60f;
        beforeEachUpdate?.Invoke();
        system.Update(dt);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1024; i++)
        {
            beforeEachUpdate?.Invoke();
            system.Update(dt);
        }

        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        TestContext.Out.WriteLine($"{system.GetType().Name}: {bytes} bytes in 1024 ticks");
        Assert.That(bytes, Is.LessThanOrEqualTo(allowance), system.GetType().Name);
    }
}
