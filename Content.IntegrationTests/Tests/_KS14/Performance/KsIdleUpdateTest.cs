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
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Performance;

[TestFixture]
public sealed class KsIdleUpdateTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Dirty = true };

    private readonly EntProtoId _door = "KsIdleUpdateTestDoor";
    private readonly EntProtoId _bumpDoor = "KsIdleUpdateTestBumpDoor";
    private readonly EntProtoId _bumper = "KsIdleUpdateTestBumper";
    private readonly EntProtoId _massDriver = "KsIdleUpdateTestMassDriver";
    private readonly EntProtoId _plumbingDevice = "KsIdleUpdateTestPlumbingDevice";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsIdleUpdateTestDoor
  components:
  - type: Door

- type: entity
  id: KsIdleUpdateTestBumpDoor
  parent: KsIdleUpdateTestDoor
  components:
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape: !type:PhysShapeAabb
          bounds: ""-0.4,-0.4,0.4,0.4""
        hard: true
        mask:
        - MobLayer
        layer:
        - MobLayer

- type: entity
  id: KsIdleUpdateTestBumper
  components:
  - type: Physics
    bodyType: Dynamic
  - type: Fixtures
    fixtures:
      fix1:
        shape: !type:PhysShapeCircle
          radius: 0.2
        hard: true
        mask:
        - MobLayer
        layer:
        - MobLayer
  - type: Tag
    tags:
    - DoorBumpOpener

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
    public async Task IdleAndActiveMachineUpdatesAllocateNothing()
    {
        await Server.WaitAssertion(() => Assert.Multiple(() =>
        {
            Measure(SEntMan.System<DoorSystem>(), "with no machines");
            Measure(SEntMan.System<MassDriverSystem>(), "with no machines");
            Measure(SEntMan.System<PlumbingDeviceSystem>(), "with no machines");
        }));

        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            // A door mid-transition stays in the active set, the clock being still while the systems are driven by hand.
            var door = SEntMan.SpawnEntity(_door, map.GridCoords);
            Assert.That(SEntMan.System<DoorSystem>().SetState(door, DoorState.Opening), Is.True);
            Assert.That(SEntMan.GetComponent<DoorComponent>(door).NextStateChange, Is.GreaterThan(Server.ResolveDependency<IGameTiming>().CurTime),
                "the door would finish its transition on the first update, leaving the active set");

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
                Measure(SEntMan.System<DoorSystem>(), "with a door moving");
                // The engine's own tile search allocates a little on each call, which is not the driver's to fix.
                var searched = new HashSet<EntityUid>();
                var lookup = SEntMan.System<EntityLookupSystem>();
                Measure(SEntMan.System<MassDriverSystem>(), "with a driver active", allowance: AllocatedBy(() => lookup.GetEntitiesIntersecting(driver, searched)));
                // Due on every update, as it would be once its interval had passed.
                Measure(SEntMan.System<PlumbingDeviceSystem>(), "with a device due", () => plumbing.NextUpdateTime = TimeSpan.Zero);

                // Inside the block, so that a failed measurement does not hide that the setup stopped holding.
                Assert.That(SEntMan.HasComponent<ActiveMassDriverComponent>(driver), "the driver stayed active");
                Assert.That(SEntMan.GetComponent<DoorComponent>(door).State, Is.EqualTo(DoorState.Opening), "the door stayed mid-transition");
            });
        });
    }

    /// <summary>
    ///     A door's transition can add doors to the active set while <c>Update</c> walks it: a closed door bumped
    ///         into while it closed opens again. Walking the set itself would throw.
    /// </summary>
    [Test]
    public async Task DoorFinishingItsTransitionDuringUpdateIsSafe()
    {
        var map = await Pair.CreateTestMap();
        EntityUid closing = default;
        EntityUid waiting = default;
        await Server.WaitPost(() =>
        {
            closing = SEntMan.SpawnEntity(_bumpDoor, map.GridCoords);
            SEntMan.SpawnEntity(_bumper, map.GridCoords);
            waiting = SEntMan.SpawnEntity(_door, map.GridCoords);
        });

        // Long enough for the physics step to find the contact.
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            var doorSystem = SEntMan.System<DoorSystem>();
            var physicsSystem = SEntMan.System<SharedPhysicsSystem>();
            Assert.That(physicsSystem.GetContactingEntities(closing, SEntMan.GetComponent<PhysicsComponent>(closing)), Is.Not.Empty,
                "the door was not touching what bumps it");

            Assert.That(doorSystem.SetState(waiting, DoorState.Opening), Is.True);
            Assert.That(doorSystem.SetState(closing, DoorState.Closing), Is.True);
            var closingComponent = SEntMan.GetComponent<DoorComponent>(closing);
            closingComponent.Partial = true;
            closingComponent.NextStateChange = TimeSpan.Zero;

            // The first door closes, finds the bumper against it, and opens again: that adds it back to the set.
            Assert.DoesNotThrow(() => doorSystem.Update(1f / 60f));

            Assert.That(closingComponent.State, Is.EqualTo(DoorState.Opening), "the bumped door did not open again");
            Assert.That(SEntMan.GetComponent<DoorComponent>(waiting).State, Is.EqualTo(DoorState.Opening), "the other door was disturbed");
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

    private static void Measure(EntitySystem system, string when, Action beforeEachUpdate = null, long allowance = 0)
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
        TestContext.Out.WriteLine($"{system.GetType().Name} {when}: {bytes} bytes in 1024 ticks");
        Assert.That(bytes, Is.LessThanOrEqualTo(allowance), $"{system.GetType().Name} {when}");
    }
}
