#pragma warning disable RA0002 // the test sets component state by hand
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.MassDriver.EntitySystems;
using Content.Server.Power.Components;
using Content.Shared._KS14.MassDriver;
using Content.Shared._KS14.MassDriver.Components;
using Content.Shared.Audio;
using Content.Shared.DeviceLinking;
using Content.Shared.DeviceLinking.Events;
using Content.Shared.Throwing;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.MassDriver;

/// <summary>
///     When a mass driver runs, what stops it, and which way it throws.
/// </summary>
[TestOf(typeof(MassDriverSystem))]
public sealed class KsMassDriverLaunchTest : GameTest
{
    private static readonly EntProtoId LiveDriver = "MassDriver";
    private static readonly ProtoId<SinkPortPrototype> ConsoleReceiverPort = "MassDriverConsoleReceiver";
    private readonly EntProtoId _driver = "KsMassDriverLaunchTestDriver";
    private readonly EntProtoId _console = "KsMassDriverLaunchTestConsole";
    private readonly EntProtoId _item = "KsMassDriverLaunchTestItem";

    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    // Each item after the first takes more off than there is, so two are enough to go below every minimum.
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsMassDriverLaunchTestDriver
  components:
  - type: Transform
    anchored: true
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeAabb
          bounds: '-0.3,-0.3,0.3,0.3'
        hard: false
  - type: Appearance
  - type: ApcPowerReceiver
    needsPower: false
  - type: AmbientSound
    enabled: false
    sound:
      path: /Audio/_KS14/Effects/mass_driver_launching.ogg
  - type: DeviceLinkSink
    ports:
    - MassDriverConsoleReceiver
    - Launch
  - type: MassDriver
    mode: Manual
    throwDelay: 0.5
    throwCountDelta: 50

- type: entity
  id: KsMassDriverLaunchTestConsole
  components:
  - type: DeviceLinkSource
    ports:
    - MassDriverConsoleSender
  - type: MassDriverConsole

- type: entity
  id: KsMassDriverLaunchTestItem
  components:
  - type: Physics
    bodyType: Dynamic
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeCircle
          radius: 0.1
        density: 10
        hard: false
";

    /// <summary>What can set a driver running.</summary>
    public enum Starter
    {
        LaunchButton,
        LaunchSignal,
        AutoMode,
    }

    [Test]
    public async Task ChoosingAutoStartsTheDriver()
    {
        var (driverUid, consoleUid) = await SpawnLinkedDriver();
        var itemUid = await SpawnItem(driverUid);

        await Start(Starter.AutoMode, driverUid, consoleUid);
        await RunUntil(() => HasLeft(itemUid, driverUid), "the item on an automatic driver was never thrown");

        await Server.WaitAssertion(() => Assert.That(IsActive(driverUid), "an automatic driver keeps waiting for the next item"));
    }

    [Test]
    public async Task StoppingMidLaunchEndsTheLaunch([Values] bool byPowerLoss)
    {
        var (driverUid, consoleUid) = await SpawnLinkedDriver();
        await Start(Starter.AutoMode, driverUid, consoleUid);
        await SpawnItem(driverUid);
        await RunUntil(() => IsLaunching(driverUid), "the driver never launched");

        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<ApcPowerReceiverComponent>(driverUid).Load, Is.EqualTo(SComp<MassDriverComponent>(driverUid).LaunchPowerLoad));

            if (byPowerLoss)
                SComp<ApcPowerReceiverComponent>(driverUid).PowerDisabled = true;
            else
                SEntMan.EventBus.RaiseLocalEvent(consoleUid, new MassDriverModeMessage(MassDriverMode.Manual));
        });
        await RunTicksSync(3);

        await Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(IsActive(driverUid), Is.False, "the driver still runs");
                Assert.That(IsLaunching(driverUid), Is.False, "the driver still looks like it is launching");
                Assert.That(SComp<AmbientSoundComponent>(driverUid).Enabled, Is.False, "the launch hum still plays");
                Assert.That(SComp<ApcPowerReceiverComponent>(driverUid).Load, Is.EqualTo(SComp<MassDriverComponent>(driverUid).MassDriverPowerLoad),
                    "the driver still draws its launch load");
            });
        });
    }

    [Test]
    public async Task UnpoweredDriverDoesNotLaunch([Values] Starter starter)
    {
        var (driverUid, consoleUid) = await SpawnLinkedDriver();
        await Server.WaitPost(() => SComp<ApcPowerReceiverComponent>(driverUid).PowerDisabled = true);
        await RunTicksSync(3);
        var itemUid = await SpawnItem(driverUid);

        await Start(starter, driverUid, consoleUid);
        await RunSeconds(5f);
        await Server.WaitAssertion(() => Assert.That(HasLeft(itemUid, driverUid), Is.False, "a driver without power threw the item"));

        // The control: with power, the same thing throws it.
        await Server.WaitPost(() => SComp<ApcPowerReceiverComponent>(driverUid).PowerDisabled = false);
        await RunTicksSync(3);
        await Start(starter, driverUid, consoleUid);
        await RunUntil(() => HasLeft(itemUid, driverUid), "the driver did not throw the item with power either");
    }

    [Test]
    public async Task ManualDriverStopsChargingWhenPowerIsLost()
    {
        var (driverUid, consoleUid) = await SpawnLinkedDriver();
        var itemUid = await SpawnItem(driverUid);
        await Start(Starter.LaunchButton, driverUid, consoleUid);
        await RunUntil(() => SEntMan.TryGetComponent<ActiveMassDriverComponent>(driverUid, out var active) && active.NextThrowTime != default,
            "the driver never started charging");

        await Server.WaitPost(() => SComp<ApcPowerReceiverComponent>(driverUid).PowerDisabled = true);
        await RunSeconds(5f);

        await Server.WaitAssertion(() => Assert.That(HasLeft(itemUid, driverUid), Is.False, "the driver threw the item after losing power"));
    }

    /// <summary>Content check: the live driver waits for power instead of starting out running.</summary>
    [Test]
    public async Task LiveDriverPlacedWithoutPowerDoesNotLaunch()
    {
        var map = await Pair.CreateTestMap();
        EntityUid driverUid = default;
        await Server.WaitPost(() => driverUid = SEntMan.SpawnEntity(LiveDriver, map.GridCoords));
        var itemUid = await SpawnItem(driverUid);

        await RunSeconds((float)SComp<MassDriverComponent>(driverUid).ThrowDelay.TotalSeconds + 3f);
        await Server.WaitAssertion(() => Assert.That(HasLeft(itemUid, driverUid), Is.False, "a driver that never had power threw the item"));
    }

    [Test]
    public async Task CrowdedDriverStillThrowsForwards()
    {
        var (driverUid, consoleUid) = await SpawnLinkedDriver();
        var itemUids = new List<EntityUid> { await SpawnItem(driverUid), await SpawnItem(driverUid) };

        await Start(Starter.LaunchButton, driverUid, consoleUid);
        await RunUntil(() => itemUids.All(itemUid => HasLeft(itemUid, driverUid)), "the items were never thrown");

        await Server.WaitAssertion(() =>
        {
            var facing = SComp<TransformComponent>(driverUid).LocalRotation.ToWorldVec();
            foreach (var itemUid in itemUids)
                Assert.That(Vector2.Dot(Offset(itemUid, driverUid), facing), Is.GreaterThan(0f), "an item was thrown backwards");
        });
    }

    /// <summary>
    ///     The client doesn't know the server's timers. Running the driver on its own would throw items at another time.
    /// </summary>
    [Test]
    public async Task ClientDoesNotThrowByItself()
    {
        var (driverUid, consoleUid) = await SpawnLinkedDriver();
        // Only the server waits this long: the client keeps the prototype's delay.
        await Server.WaitPost(() => SComp<MassDriverComponent>(driverUid).ThrowDelay = TimeSpan.FromHours(1));
        var itemUid = await SpawnItem(driverUid);
        await Start(Starter.LaunchButton, driverUid, consoleUid);
        await RunTicksSync(5);
        await Client.WaitAssertion(() => Assert.That(CEntMan.HasComponent<ActiveMassDriverComponent>(ToClientUid(driverUid)), "the client was not told the driver runs"));

        var thrown = false;
        for (var i = 0; i < 100 && !thrown; i++)
        {
            await RunTicksSync(2);
            await Client.WaitPost(() => thrown = CEntMan.HasComponent<ThrownItemComponent>(ToClientUid(itemUid)));
        }

        Assert.That(thrown, Is.False, "the client threw the item while the server was still charging");
    }

    [Test]
    public async Task ASecondInputDoesNotListTheDriverTwice()
    {
        var (driverUid, consoleUid) = await SpawnLinkedDriver();

        await Server.WaitAssertion(() =>
        {
            var deviceLinkSystem = SEntMan.System<SharedDeviceLinkSystem>();
            var consoleComponent = SComp<MassDriverConsoleComponent>(consoleUid);
            var driverComponent = SComp<MassDriverComponent>(driverUid);

            deviceLinkSystem.ToggleLink(null, consoleUid, driverUid, consoleComponent.LinkingPort, driverComponent.LaunchPort);
            Assert.That(consoleComponent.MassDrivers, Is.EqualTo(new[] { driverUid }), "the driver is listed once");

            // The link made first still unlinks as before.
            deviceLinkSystem.ToggleLink(null, consoleUid, driverUid, consoleComponent.LinkingPort, ConsoleReceiverPort);
            Assert.That(consoleComponent.MassDrivers, Is.Empty);
        });
    }

    /// <summary>
    ///     Whoever links a driver a second time is told why it is refused.
    /// </summary>
    [Test]
    public async Task ARefusedSecondLinkSaysWhy()
    {
        var (driverUid, consoleUid) = await SpawnLinkedDriver();
        await Server.WaitPost(() =>
        {
            var userUid = SEntMan.SpawnEntity(null, SComp<TransformComponent>(consoleUid).Coordinates);
            Server.PlayerMan.SetAttachedEntity(ServerSession!, userUid);
            SEntMan.System<SharedDeviceLinkSystem>().ToggleLink(userUid, consoleUid, driverUid,
                SComp<MassDriverConsoleComponent>(consoleUid).LinkingPort, SComp<MassDriverComponent>(driverUid).LaunchPort);
        });
        await RunTicksSync(10);

        await Client.WaitAssertion(() => Assert.That(
            CEntMan.System<Content.Client.Popups.PopupSystem>().CursorLabels.Select(label => label.Text),
            Is.EqualTo(new[] { Client.ResolveDependency<ILocalizationManager>().GetString("ks-mass-driver-link-refused-already-linked") })));
    }

    private async Task<(EntityUid Driver, EntityUid Console)> SpawnLinkedDriver()
    {
        var map = await Pair.CreateTestMap();
        EntityUid driverUid = default;
        EntityUid consoleUid = default;
        await Server.WaitPost(() =>
        {
            driverUid = SEntMan.SpawnEntity(_driver, map.GridCoords);
            consoleUid = SEntMan.SpawnEntity(_console, map.GridCoords.Offset(new Vector2(0f, 2f)));
            SEntMan.System<SharedDeviceLinkSystem>().LinkDefaults(null, consoleUid, driverUid);
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() => Assert.That(SComp<MassDriverConsoleComponent>(consoleUid).MassDrivers, Is.EqualTo(new[] { driverUid })));
        return (driverUid, consoleUid);
    }

    private async Task<EntityUid> SpawnItem(EntityUid driverUid)
    {
        EntityUid itemUid = default;
        await Server.WaitPost(() => itemUid = SEntMan.SpawnEntity(_item, SComp<TransformComponent>(driverUid).Coordinates));
        return itemUid;
    }

    private Task Start(Starter starter, EntityUid driverUid, EntityUid consoleUid)
    {
        return Server.WaitPost(() =>
        {
            switch (starter)
            {
                case Starter.LaunchButton:
                    SEntMan.EventBus.RaiseLocalEvent(consoleUid, new MassDriverLaunchMessage());
                    break;
                case Starter.LaunchSignal:
                    var ev = new SignalReceivedEvent(SComp<MassDriverComponent>(driverUid).LaunchPort);
                    SEntMan.EventBus.RaiseLocalEvent(driverUid, ref ev);
                    break;
                case Starter.AutoMode:
                    SEntMan.EventBus.RaiseLocalEvent(consoleUid, new MassDriverModeMessage(MassDriverMode.Auto));
                    break;
            }
        });
    }

    private Vector2 Offset(EntityUid itemUid, EntityUid driverUid)
    {
        var transformSystem = SEntMan.System<SharedTransformSystem>();
        return transformSystem.GetWorldPosition(itemUid) - transformSystem.GetWorldPosition(driverUid);
    }

    /// <summary>Further than any item lies from the driver without being thrown.</summary>
    private bool HasLeft(EntityUid itemUid, EntityUid driverUid) => Offset(itemUid, driverUid).Length() > 0.5f;

    private bool IsActive(EntityUid driverUid) => SEntMan.HasComponent<ActiveMassDriverComponent>(driverUid);

    private bool IsLaunching(EntityUid driverUid)
    {
        return SEntMan.System<SharedAppearanceSystem>().TryGetData<bool>(driverUid, MassDriverVisuals.Launching, out var launching) && launching;
    }

    private async Task RunUntil(Func<bool> condition, string message)
    {
        for (var i = 0; i < 100; i++)
        {
            var met = false;
            await Server.WaitPost(() => met = condition());
            if (met)
                return;

            await RunTicksSync(5);
        }

        Assert.Fail(message);
    }
}
