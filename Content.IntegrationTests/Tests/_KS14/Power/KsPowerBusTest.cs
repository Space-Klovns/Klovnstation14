#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Power;
using Content.Server._KS14.Power.Bus;
using Content.Shared._KS14.Power;
using Content.Shared._KS14.Power.Bus;
using Content.Shared._KS14.TeslaGate;
using Content.Shared.Input;
using Content.Shared.Light;
using Content.Shared.Power;
using NUnit.Framework;
using Robust.Client.GameObjects;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Power;

/// <summary>
///     The containment bus on a hand-built strip of floor: a test generator and injector on the stock LV cable feed a
///         powered light put on the bus at runtime (as the raid puts atlas lights on it) and a plain light that is a bus
///         load by its prototype. Every way of sabotaging the plant puts both out, every repair but destruction brings
///         them back, a light that needs no power is never touched, and a live LV network with a charged battery in
///         the light cannot keep a fed light on.
/// </summary>
[TestFixture]
[TestOf(typeof(KsPowerBusSystem))]
public sealed class KsPowerBusTest : GameTest
{
    private readonly EntProtoId _generator = "KsTestBusGenerator";
    private readonly EntProtoId _injector = "KsTestBusInjector";
    private readonly EntProtoId _strayGenerator = "KsTestBusStrayGenerator";
    private readonly EntProtoId _batteryLight = "KsTestBusBatteryLight";
    private readonly EntProtoId _plainBusLight = "KsTestBusPlainLight";
    private readonly EntProtoId _selfLight = "KsTestBusSelfLight";

    private static readonly EntProtoId CablePrototype = "CableApcExtension";
    private static readonly EntProtoId BusLightPrototype = "KsBusLightViolet";
    private static readonly EntProtoId BusGatePrototype = "KsTeslaGateBusFed";
    private static readonly EntProtoId HumanPrototype = "MobHuman";

    /// <summary>
    ///     Client ticks run after a click while the server stands still.
    /// </summary>
    private const int ClientOnlyTicks = 3;

    /// <summary>
    ///     Ticks for a change to go round the power network and reach the lights: one power update to see a source's
    ///         power change, one more for a load's.
    /// </summary>
    private const int SettleTicks = 10;

    // The battery light is a stock powered light with a battery it could run on, full. The stray generator stands for
    // an atlas APC: a live supply on a cable the fed light stands on.
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestBusGenerator
  components:
  - type: Transform
    anchored: true
  - type: NodeContainer
    nodes:
      output:
        !type:CableDeviceNode
        nodeGroupID: Apc
  - type: PowerSupplier
    voltage: Apc
    supplyRate: 10000
    supplyRampRate: 10000
    supplyRampTolerance: 10000
  - type: KsPowerSwitch

- type: entity
  id: KsTestBusStrayGenerator
  components:
  - type: Transform
    anchored: true
  - type: NodeContainer
    nodes:
      output:
        !type:CableDeviceNode
        nodeGroupID: Apc
  - type: PowerSupplier
    voltage: Apc
    supplyRate: 10000
    supplyRampRate: 10000
    supplyRampTolerance: 10000

- type: entity
  id: KsTestBusInjector
  components:
  - type: Transform
    anchored: true
  - type: ApcPowerReceiver
    powerLoad: 500
  - type: ExtensionCableReceiver
    receptionRange: 0
  - type: KsPowerSwitch
  - type: KsPowerBusSource

- type: entity
  parent: Poweredlight
  id: KsTestBusBatteryLight
  components:
  - type: Battery
    netsync: false
    maxCharge: 100000
    startingCharge: 100000
  - type: ApcPowerReceiverBattery
    idleLoad: 1
    batteryRechargeRate: 1

- type: entity
  id: KsTestBusPlainLight
  components:
  - type: Transform
    anchored: true
  - type: PointLight
    enabled: false
  - type: ApcPowerReceiver
  - type: LitOnPowered
  - type: KsPowerBusLoad

- type: entity
  id: KsTestBusSelfLight
  components:
  - type: Transform
    anchored: true
  - type: PointLight
";

    public enum Sabotage
    {
        GeneratorSwitchedOff,
        InjectorSwitchedOff,
        CableCut,
        GeneratorUnanchored,
        GeneratorDestroyed,
        InjectorDestroyed,
    }

    private sealed class Rig
    {
        public Entity<MapGridComponent> Grid;
        public EntityUid MapUid;
        public EntityUid Generator;
        public EntityUid Injector;
        public EntityUid FedLight;
        public EntityUid PlainBusLight;
        public EntityUid SelfLight;
    }

    // Plant at x 0 (generator) and 1 (injector); a gap; the stray supply at 4 with cable on 4 and 5; the lights at 5, 6, 7.
    private static readonly Vector2i GeneratorTile = new(0, 0);
    private static readonly Vector2i InjectorTile = new(1, 0);
    private static readonly Vector2i StrayTile = new(4, 0);
    private static readonly Vector2i FedLightTile = new(5, 0);
    private static readonly Vector2i PlainLightTile = new(6, 0);
    private static readonly Vector2i SelfLightTile = new(7, 0);
    private static readonly Vector2i BusLightTile = new(8, 0);
    private static readonly Vector2i BusGateTile = new(9, 0);

    private async Task<Rig> BuildRig(bool withPlant)
    {
        var testMap = await Pair.CreateTestMap();
        var rig = new Rig { Grid = testMap.Grid, MapUid = testMap.MapUid };

        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            for (var x = 0; x <= BusGateTile.X; x++)
            {
                mapSystem.SetTile(testMap.Grid, new Vector2i(x, 0), testMap.Tile.Tile);
            }

            EntityCoordinates At(Vector2i tile) => mapSystem.GridTileToLocal(testMap.Grid.Owner, testMap.Grid.Comp, tile);

            if (withPlant)
            {
                SEntMan.SpawnAtPosition(CablePrototype, At(GeneratorTile));
                SEntMan.SpawnAtPosition(CablePrototype, At(InjectorTile));
                rig.Generator = SEntMan.SpawnAtPosition(_generator, At(GeneratorTile));
                rig.Injector = SEntMan.SpawnAtPosition(_injector, At(InjectorTile));
            }

            SEntMan.SpawnAtPosition(CablePrototype, At(StrayTile));
            SEntMan.SpawnAtPosition(CablePrototype, At(FedLightTile));
            SEntMan.SpawnAtPosition(_strayGenerator, At(StrayTile));

            // Put on the bus at runtime, as the raid does with an atlas light.
            rig.FedLight = SEntMan.SpawnAtPosition(_batteryLight, At(FedLightTile));
            SEntMan.AddComponent<KsPowerBusLoadComponent>(rig.FedLight);

            rig.PlainBusLight = SEntMan.SpawnAtPosition(_plainBusLight, At(PlainLightTile));
            rig.SelfLight = SEntMan.SpawnAtPosition(_selfLight, At(SelfLightTile));
        });

        await Pair.RunTicksSync(SettleTicks);
        return rig;
    }

    private async Task AssertFedLights(Rig rig, bool lit, string when)
    {
        await Server.WaitAssertion(() =>
        {
            var busSystem = SEntMan.System<KsPowerBusSystem>();
            Assert.That(busSystem.IsLive(rig.MapUid), Is.EqualTo(lit), $"the bus should be {(lit ? "live" : "dead")} {when}");
            Assert.That(SComp<Robust.Server.GameObjects.PointLightComponent>(rig.FedLight).Enabled, Is.EqualTo(lit), $"the fed powered light should be {(lit ? "on" : "off")} {when}");
            Assert.That(SComp<Robust.Server.GameObjects.PointLightComponent>(rig.PlainBusLight).Enabled, Is.EqualTo(lit), $"the plain bus light should be {(lit ? "on" : "off")} {when}");
            Assert.That(SComp<Robust.Server.GameObjects.PointLightComponent>(rig.SelfLight).Enabled, Is.True, $"a light off the bus should stay on {when}");
        });
    }

    [Test]
    [TestCase(Sabotage.GeneratorSwitchedOff)]
    [TestCase(Sabotage.InjectorSwitchedOff)]
    [TestCase(Sabotage.CableCut)]
    [TestCase(Sabotage.GeneratorUnanchored)]
    [TestCase(Sabotage.GeneratorDestroyed)]
    [TestCase(Sabotage.InjectorDestroyed)]
    public async Task FedLightsFollowThePlant(Sabotage sabotage)
    {
        var rig = await BuildRig(withPlant: true);
        await AssertFedLights(rig, lit: true, "while the plant runs");

        var switchSystem = Server.System<KsPowerSwitchSystem>();
        var transformSystem = Server.System<SharedTransformSystem>();
        var mapSystem = Server.System<SharedMapSystem>();

        EntityUid CableUnderInjector()
        {
            var anchored = mapSystem.GetAnchoredEntitiesEnumerator(rig.Grid.Owner, rig.Grid.Comp, InjectorTile);
            while (anchored.MoveNext(out var uid))
            {
                if (SEntMan.GetComponent<MetaDataComponent>(uid.Value).EntityPrototype?.ID == CablePrototype.Id)
                    return uid.Value;
            }

            return EntityUid.Invalid;
        }

        await Server.WaitPost(() =>
        {
            switch (sabotage)
            {
                case Sabotage.GeneratorSwitchedOff:
                    switchSystem.SetOn(rig.Generator, false);
                    break;
                case Sabotage.InjectorSwitchedOff:
                    switchSystem.SetOn(rig.Injector, false);
                    break;
                case Sabotage.CableCut:
                    SEntMan.DeleteEntity(CableUnderInjector());
                    break;
                case Sabotage.GeneratorUnanchored:
                    transformSystem.Unanchor(rig.Generator);
                    break;
                case Sabotage.GeneratorDestroyed:
                    SEntMan.DeleteEntity(rig.Generator);
                    break;
                case Sabotage.InjectorDestroyed:
                    SEntMan.DeleteEntity(rig.Injector);
                    break;
            }
        });

        await Pair.RunTicksSync(SettleTicks);
        await AssertFedLights(rig, lit: false, $"after {sabotage}");

        var repairable = sabotage is not (Sabotage.GeneratorDestroyed or Sabotage.InjectorDestroyed);
        await Server.WaitPost(() =>
        {
            switch (sabotage)
            {
                case Sabotage.GeneratorSwitchedOff:
                    switchSystem.SetOn(rig.Generator, true);
                    break;
                case Sabotage.InjectorSwitchedOff:
                    switchSystem.SetOn(rig.Injector, true);
                    break;
                case Sabotage.CableCut:
                    SEntMan.SpawnAtPosition(CablePrototype, mapSystem.GridTileToLocal(rig.Grid.Owner, rig.Grid.Comp, InjectorTile));
                    break;
                case Sabotage.GeneratorUnanchored:
                    transformSystem.AnchorEntity(rig.Generator);
                    break;
            }
        });

        await Pair.RunTicksSync(SettleTicks);
        await AssertFedLights(rig, lit: repairable, repairable ? $"after {sabotage} was undone" : $"for good after {sabotage}");
    }

    /// <summary>
    ///     With no plant at all the bus is dead, and the fed light stands on a live LV cable with a full battery of its
    ///         own: it stays dark. The same light off the bus is lit by that cable, so the supply is real.
    /// </summary>
    [Test]
    public async Task StrayPowerNeverKeepsAFedLightOn()
    {
        var rig = await BuildRig(withPlant: false);
        await AssertFedLights(rig, lit: false, "with no plant, beside a live cable");

        EntityUid controlUid = default;
        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            controlUid = SEntMan.SpawnAtPosition(_batteryLight, mapSystem.GridTileToLocal(rig.Grid.Owner, rig.Grid.Comp, FedLightTile));
        });

        await Pair.RunTicksSync(SettleTicks);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<Robust.Server.GameObjects.PointLightComponent>(controlUid).Enabled, Is.True, "precondition: the stray cable lights the same light off the bus");
        });
    }

    /// <summary>
    ///     What a player sees of the bus's loads follows it, through the same power change as losing cable power: the
    ///         facility's own bus light loses its glow and its light when the plant is switched off and gets them back
    ///         when it is switched on, and a fed gate stops arcing and arcs again. Read on the client, from the
    ///         appearance data and sprite layers it draws.
    /// </summary>
    [Test]
    public async Task FedLoadsLookUnpoweredWhileTheBusIsDown()
    {
        var rig = await BuildRig(withPlant: true);
        EntityUid lightUid = default;
        EntityUid gateUid = default;
        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            lightUid = SEntMan.SpawnAtPosition(BusLightPrototype, mapSystem.GridTileToLocal(rig.Grid.Owner, rig.Grid.Comp, BusLightTile));
            gateUid = SEntMan.SpawnAtPosition(BusGatePrototype, mapSystem.GridTileToLocal(rig.Grid.Owner, rig.Grid.Comp, BusGateTile));
        });

        await Pair.RunTicksSync(SettleTicks);

        // Long enough for the gate to arc once from whenever it was armed, from its own cycle.
        var gateComponent = SComp<TeslaGateComponent>(gateUid);
        var arcWindowTicks = (int)Math.Ceiling((gateComponent.PulseInterval + gateComponent.ShockLength).TotalSeconds * Server.Timing.TickRate) + SettleTicks;

        await AssertLoadsLook(lightUid, gateUid, live: true, arcWindowTicks, "while the plant runs");

        var switchSystem = Server.System<KsPowerSwitchSystem>();
        await Server.WaitPost(() => switchSystem.SetOn(rig.Generator, false));
        await Pair.RunTicksSync(SettleTicks);
        await AssertLoadsLook(lightUid, gateUid, live: false, arcWindowTicks, "after the plant was switched off");

        await Server.WaitPost(() => switchSystem.SetOn(rig.Generator, true));
        await Pair.RunTicksSync(SettleTicks);
        await AssertLoadsLook(lightUid, gateUid, live: true, arcWindowTicks, "after the plant was switched back on");
    }

    private async Task AssertLoadsLook(EntityUid lightUid, EntityUid gateUid, bool live, int arcWindowTicks, string when)
    {
        var clientLightUid = ToClientUid(lightUid);
        var clientGateUid = ToClientUid(gateUid);
        var appearanceSystem = CEntMan.System<SharedAppearanceSystem>();
        var spriteSystem = CEntMan.System<SpriteSystem>();

        bool LightGlowing()
        {
            var spriteEntity = (clientLightUid, CComp<SpriteComponent>(clientLightUid));
            return spriteSystem.LayerMapTryGet(spriteEntity, PoweredLightLayers.Glow, out var index, logMissing: false)
                && spriteSystem.TryGetLayer(spriteEntity, index, out var layer, logMissing: false)
                && layer.Visible;
        }

        bool GateArcing()
        {
            var spriteEntity = (clientGateUid, CComp<SpriteComponent>(clientGateUid));
            return spriteSystem.LayerMapTryGet(spriteEntity, "electricity", out var index, logMissing: false)
                && spriteSystem.TryGetLayer(spriteEntity, index, out var layer, logMissing: false)
                && layer.Visible;
        }

        // The gate arcs only now and then: watch it for a whole cycle.
        var arced = false;
        for (var tick = 0; tick < arcWindowTicks && !arced; tick++)
        {
            await Pair.RunTicksSync(1);
            await Client.WaitPost(() => arced = GateArcing());
        }

        Assert.That(arced, Is.EqualTo(live), $"the fed gate should {(live ? "" : "not ")}arc on the client {when}");

        await Client.WaitAssertion(() =>
        {
            foreach (var clientUid in new[] { clientGateUid, clientLightUid })
            {
                Assert.That(appearanceSystem.TryGetData<bool>(clientUid, PowerDeviceVisuals.Powered, out var powered) && powered, Is.EqualTo(live),
                    $"the client should see {CEntMan.ToPrettyString(clientUid)} as {(live ? "powered" : "unpowered")} {when}");
            }

            Assert.That(LightGlowing(), Is.EqualTo(live), $"the bus light's glow should be {(live ? "shown" : "hidden")} on the client {when}");
            Assert.That(CComp<Robust.Client.GameObjects.PointLightComponent>(clientLightUid).Enabled, Is.EqualTo(live), $"the bus light should shine {(live ? "" : "no more ")}on the client {when}");
        });
    }

    /// <summary>
    ///     A load carried to another map follows that map's bus: dead on a map with no source, and untouched by the
    ///         bus of the map it left coming and going; carried back, it is live again.
    /// </summary>
    [Test]
    public async Task ALoadCarriedToAnotherMapFollowsThatMapsBus()
    {
        var rig = await BuildRig(withPlant: true);
        await AssertFedLights(rig, lit: true, "while the plant runs");

        var otherMap = await Pair.CreateTestMap();
        var switchSystem = SEntMan.System<KsPowerSwitchSystem>();
        var transformSystem = SEntMan.System<SharedTransformSystem>();

        bool PlainLightLit() => SComp<Robust.Server.GameObjects.PointLightComponent>(rig.PlainBusLight).Enabled;

        await Server.WaitPost(() =>
        {
            transformSystem.Unanchor(rig.PlainBusLight);
            transformSystem.SetCoordinates(rig.PlainBusLight, new EntityCoordinates(otherMap.Grid, 0.5f, 0.5f));
        });

        await Pair.RunTicksSync(SettleTicks);
        await Server.WaitAssertion(() => Assert.That(PlainLightLit(), Is.False, "a load on a map with no live source should be dead"));

        await Server.WaitPost(() => switchSystem.SetOn(rig.Generator, false));
        await Pair.RunTicksSync(SettleTicks);
        await Server.WaitPost(() => switchSystem.SetOn(rig.Generator, true));
        await Pair.RunTicksSync(SettleTicks);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<KsPowerBusSystem>().IsLive(rig.MapUid), Is.True, "precondition: the bus it left is live again");
            Assert.That(PlainLightLit(), Is.False, "the bus of the map a load left should not switch it on");
        });

        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            transformSystem.SetCoordinates(rig.PlainBusLight, mapSystem.GridTileToLocal(rig.Grid.Owner, rig.Grid.Comp, PlainLightTile));
        });

        await Pair.RunTicksSync(SettleTicks);
        await Server.WaitAssertion(() => Assert.That(PlainLightLit(), Is.True, "carried back, the load follows its live bus again"));
    }

    private static readonly EntProtoId PlantGeneratorPrototype = "KsRaidPlantGenerator";
    private static readonly EntProtoId PlantInjectorPrototype = "KsRaidPlantInjector";

    /// <summary>
    ///     The raid plant's switches take one throw at a time: used again at once, a switch stays where the first use
    ///         put it, so a player spamming it cannot flicker the whole bus; once the wait is over it switches again.
    /// </summary>
    [Test]
    public async Task ThePlantsSwitchesTakeOneThrowAtATime([Values] bool injector)
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid switchUid = default;
        EntityUid userUid = default;

        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            mapSystem.SetTile(testMap.Grid, new Vector2i(1, 0), testMap.Tile.Tile);
            switchUid = SEntMan.SpawnAtPosition(injector ? PlantInjectorPrototype : PlantGeneratorPrototype,
                mapSystem.GridTileToLocal(testMap.Grid.Owner, testMap.Grid.Comp, Vector2i.Zero));
            userUid = SEntMan.SpawnAtPosition(HumanPrototype, mapSystem.GridTileToLocal(testMap.Grid.Owner, testMap.Grid.Comp, new Vector2i(1, 0)));
        });

        await Pair.RunTicksSync(1);

        bool on = default;
        await Server.WaitPost(() =>
        {
            var interactionSystem = SEntMan.System<Content.Shared.Interaction.SharedInteractionSystem>();
            on = SComp<KsPowerSwitchComponent>(switchUid).On;
            // An even number of uses: unthrottled, they would put it back where it was.
            interactionSystem.InteractionActivate(userUid, switchUid);
            interactionSystem.InteractionActivate(userUid, switchUid);
        });

        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<KsPowerSwitchComponent>(switchUid).On, Is.EqualTo(!on), "two uses at once should throw the switch once");
        });

        // Until it switches again, up to a generous cap: the wait is the prototype's.
        var ticks = 0;
        var switchedBack = false;
        while (!switchedBack && ticks < 60 * 60)
        {
            await Pair.RunTicksSync(10);
            ticks += 10;
            await Server.WaitPost(() =>
            {
                SEntMan.System<Content.Shared.Interaction.SharedInteractionSystem>().InteractionActivate(userUid, switchUid);
                switchedBack = SComp<KsPowerSwitchComponent>(switchUid).On == on;
            });
        }

        Assert.That(switchedBack, Is.True, "once the wait is over, a use should throw the switch again");
    }

    /// <summary>
    ///     A player switching the injector off through their client: the client shows it off before the server has
    ///         ticked, then the server agrees and the bus goes down.
    /// </summary>
    [Test]
    public async Task SwitchingIsPredicted()
    {
        var rig = await BuildRig(withPlant: true);
        await AssertFedLights(rig, lit: true, "while the plant runs");

        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var mobUid = SEntMan.SpawnAtPosition(HumanPrototype, mapSystem.GridTileToLocal(rig.Grid.Owner, rig.Grid.Comp, new Vector2i(2, 0)));
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, mobUid);
        });

        await Pair.RunTicksSync(SettleTicks);
        await ClientActivate(rig.Injector);
        await Client.WaitRunTicks(ClientOnlyTicks);

        await Client.WaitAssertion(() =>
        {
            Assert.That(CComp<KsPowerSwitchComponent>(ToClientUid(rig.Injector)).On, Is.False, "the client should predict the switch going off");
        });

        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<KsPowerSwitchComponent>(rig.Injector).On, Is.True, "precondition: the server has not ticked since the click, so what the client shows is its own");
        });

        await Pair.RunTicksSync(SettleTicks);
        await AssertFedLights(rig, lit: false, "once the server has the switch off");
    }

    /// <summary>
    ///     A use of <paramref name="targetUid"/> by the player, through the client's input system as a click goes.
    /// </summary>
    private async Task ClientActivate(EntityUid targetUid)
    {
        var netCoordinates = SEntMan.GetNetCoordinates(SComp<TransformComponent>(targetUid).Coordinates);
        // Pressed and let go: a key still down takes no second press.
        foreach (var state in new[] { BoundKeyState.Down, BoundKeyState.Up })
        {
            await Client.WaitPost(() =>
            {
                var inputManager = Client.ResolveDependency<IInputManager>();
                var function = ContentKeyFunctions.ActivateItemInWorld;
                var message = new ClientFullInputCmdMessage(CGameTiming.CurTick, CGameTiming.TickFraction,
                    inputManager.NetworkBindMap.KeyFunctionID(function))
                {
                    State = state,
                    Coordinates = CEntMan.GetCoordinates(netCoordinates),
                    Uid = ToClientUid(targetUid),
                };

                CEntMan.System<InputSystem>().HandleInputCommand(Client.ResolveDependency<IPlayerManager>().LocalSession,
                    function, message);
            });
        }
    }
}
