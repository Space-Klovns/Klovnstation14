#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Server._KS14.Fluidmos;
using Content.Server._KS14.Fluidmos.Vapor;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Atmos.Monitor.Components;
using Content.Server.Atmos.Monitor.Systems;
using Content.Server.Atmos.Piping.Unary.Components;
using Content.Server.Atmos.Portable;
using Content.Server.DeviceNetwork.Systems;
using Content.Server.NodeContainer.EntitySystems;
using Content.Server.NodeContainer.Nodes;
using Content.Server.Power.Components;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Atmos.Piping.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Damage.Components;
using Content.Shared.FixedPoint;
using Content.Shared.Fluids.Components;
using Content.Shared.Storage.Components;
using Content.Shared.Storage.EntitySystems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     Vapor let out into a room: none made or lost on the way, scrubbed out again, seen by analyzers and air alarms, felt
///         on the skin only when marked for it, and traces of it fading.
/// </summary>
[TestOf(typeof(KsFluidmosTileSystem))]
public sealed class KsTileVaporReleaseTests : KsTileVaporTestBase
{
    private static readonly EntProtoId InjectorPrototype = "GasOutletInjector";
    private static readonly EntProtoId VentScrubberPrototype = "GasVentScrubber";
    private static readonly EntProtoId PortableScrubberPrototype = "PortableScrubber";
    private static readonly EntProtoId AirAlarmPrototype = "AirAlarm";
    private static readonly EntProtoId AirSensorPrototype = "AirSensor";
    private static readonly ProtoId<ReagentPrototype>[] Acids = ["SulfuricAcid", "FluorosulfuricAcid", "PolytrinicAcid"];

    private static readonly Vector2i Middle = new(2, 2);
    private static readonly Vector2i Wall = new(-1, 2);
    private static readonly Vector2i Space = new(20, 20);

    [TestPrototypes]
    private const string Prototypes = @"
- type: reagent
  id: KsTestSkinVapor
  name: reagent-name-sulfuric-acid
  desc: reagent-desc-sulfuric-acid
  physicalDesc: reagent-physical-desc-oily
  fluidmos:
    vaporTouchRate: 0.25
  reactiveEffects:
    Acidic:
      methods: [ Touch ]
      effects:
      - !type:HealthChange
        damage:
          types:
            Caustic: 1

- type: entity
  id: KsTestSkin
  components:
  - type: MobState
    allowedStates:
    - Alive
  - type: Damageable
  - type: Injurable
    damageContainer: Biological
  - type: Reactive
    groups:
      Acidic: [ Touch ]
";

    private readonly EntProtoId _skinPrototype = "KsTestSkin";
    private readonly KsFluidReagentKey _skinVapor = new("KsTestSkinVapor", null);

    private EntityCoordinates At(EntityUid gridUid, Vector2i indices)
    {
        return new EntityCoordinates(gridUid, indices.X + 0.5f, indices.Y + 0.5f);
    }

    private float MolesPerUnit(KsFluidReagentKey key)
    {
        return Pair.Server.System<KsFluidmosPropertiesSystem>().GetMolesPerUnit(key.Prototype);
    }

    /// <summary>
    ///     Two devices letting out different vapors at once, while they spread and mix: what the pipes and the room hold
    ///         stays the same to the last.
    /// </summary>
    [Test]
    public async Task TwoReleasesAtOnceLoseNothing()
    {
        var server = Pair.Server;
        var room = await CreateRoom();
        (KsFluidReagentKey Key, EntityUid Uid)[] injectors = [];
        await server.WaitPost(() => injectors =
        [
            (Ethanol, server.EntMan.SpawnEntity(InjectorPrototype, At(room.Owner, new Vector2i(0, 0)))),
            (Benzene, server.EntMan.SpawnEntity(InjectorPrototype, At(room.Owner, new Vector2i(4, 4)))),
        ]);
        await server.WaitRunTicks(5);

        await server.WaitAssertion(() =>
        {
            const float moles = 3f;
            foreach (var (key, uid) in injectors)
            {
                var air = PipeAir(uid);
                air.Temperature = Atmospherics.T20C;
                air.AdjustMoles(Gas.Nitrogen, 20f);
                air.Fluid = new KsFluidMixture();
                air.Fluid.SetAmount(key, new KsFluidAmount(0f, 0f, moles));
            }

            for (var i = 0; i < 30; i++)
            {
                foreach (var (_, uid) in injectors)
                {
                    UpdateDevice(uid);
                }

                Cycle(room, 1);
            }

            using (Assert.EnterMultipleScope())
            {
                foreach (var (key, uid) in injectors)
                {
                    Assert.That(Total(room, key), Is.GreaterThan(moles * 0.1), $"Next to no {key.Prototype} was let out, so this shows nothing.");
                    Assert.That(Total(room, key) + Moles(PipeAir(uid), key), Is.EqualTo(moles).Within(0.01).Percent, $"Letting out {key.Prototype} made or lost some.");
                }
            }
        });

        void UpdateDevice(EntityUid uid)
        {
            var updateEvent = new AtmosDeviceUpdateEvent(0.5f, (room.Owner, room.Comp1, room.Comp2), null);
            server.EntMan.EventBus.RaiseLocalEvent(uid, ref updateEvent);
        }
    }

    /// <summary>
    ///     The same with atmos running by itself, which updates the device, the air and the vapor in its own order. Enough
    ///         vapor for some to condense in the cold pipe and come out as liquid, so every place it can end up is counted.
    /// </summary>
    [Test]
    public async Task ARunningAtmosphereLosesNoReleasedVapor()
    {
        const float moles = 3f;
        var server = Pair.Server;
        var room = await CreateRoom();
        EntityUid injectorUid = default;
        await server.WaitPost(() =>
        {
            injectorUid = server.EntMan.SpawnEntity(InjectorPrototype, At(room.Owner, Middle));
            Atmosphere.SetAtmosphereSimulation((room.Owner, room.Comp1), true);
        });
        await server.WaitRunTicks(5);
        await server.WaitPost(() =>
        {
            var air = PipeAir(injectorUid);
            air.Temperature = Atmospherics.T20C;
            air.AdjustMoles(Gas.Nitrogen, 20f);
            air.Fluid = new KsFluidMixture();
            air.Fluid.SetAmount(Ethanol, new KsFluidAmount(0f, 0f, moles));
        });

        // Until enough is out and some of it condensed, however fast injectors and condensation are tuned to be.
        var done = false;
        for (var i = 0; i < 30 && !done; i++)
        {
            await RunSeconds(2f);
            await server.WaitPost(() => done = Total(room, Ethanol) > moles * 0.1 && Condensed(injectorUid, Ethanol) > moles * 0.01);
        }

        await server.WaitAssertion(() =>
        {
            using (Assert.EnterMultipleScope())
            {
                Assert.That(Total(room, Ethanol), Is.GreaterThan(moles * 0.1), "Next to nothing was let out, so this shows nothing.");
                Assert.That(Condensed(injectorUid, Ethanol), Is.GreaterThan(moles * 0.01), "Nothing condensed, so this shows less than it could.");
                Assert.That(Total(room, Ethanol) + Moles(PipeAir(injectorUid), Ethanol) + Condensed(injectorUid, Ethanol), Is.EqualTo(moles).Within(0.01).Percent, "Vapor was made or lost.");
            }
        });
    }

    /// <summary>
    ///     Moles of a reagent that are liquid or solid: in a device's pipe, waiting in the device to be a puddle, and in puddles.
    /// </summary>
    private double Condensed(EntityUid deviceUid, KsFluidReagentKey key)
    {
        var entityManager = Pair.Server.EntMan;
        var units = CondensedUnits(PipeAir(deviceUid).Fluid);
        if (entityManager.TryGetComponent<KsFluidmosTileBufferComponent>(deviceUid, out var bufferComponent))
        {
#pragma warning disable RA0002
            units += (double)bufferComponent.Liquid.GetTotalPrototypeQuantity(key.Prototype) + CondensedUnits(bufferComponent.Remainder);
#pragma warning restore RA0002
        }

        var query = entityManager.AllEntityQueryEnumerator<PuddleComponent>();
        while (query.MoveNext(out var puddleUid, out var puddleComponent))
        {
            if (Pair.Server.System<SharedSolutionContainerSystem>().TryGetSolution(puddleUid, puddleComponent.SolutionName, out _, out var solution))
                units += (double)solution.GetTotalPrototypeQuantity(key.Prototype);
        }

        return units * MolesPerUnit(key);

        double CondensedUnits(KsFluidMixture? fluid)
        {
            return fluid != null && fluid.TryGetAmount(key, out var amount) ? amount.Liquid + amount.Solid : 0d;
        }
    }

    private GasMixture PipeAir(EntityUid uid)
    {
        Assert.That(Pair.Server.System<NodeContainerSystem>().TryGetNode(uid, "pipe", out PipeNode? pipe));
        return pipe!.Air;
    }

    /// <summary>
    ///     Vapor goes where gas let out on the spot would: into the tile's air with its heat, off into space, and nowhere
    ///         inside a wall.
    /// </summary>
    [Test]
    public async Task ReleasedVaporGoesWhereGasWould()
    {
        var room = await CreateRoom();
        await Pair.Server.WaitAssertion(() =>
        {
            var before = Atmosphere.GetThermalEnergy(Air(room, Middle));
            var packet = new GasMixture(1f) { Temperature = 600f, Fluid = MakeVapor() };
            var added = Atmosphere.GetThermalEnergy(packet);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(Vapor.ReleaseVapor(room.Owner, room.Comp4.MapUid, Middle, MakeVapor(), 600f));
                Assert.That(Atmosphere.GetThermalEnergy(Air(room, Middle)), Is.EqualTo(before + added).Within(0.01).Percent, "Hot vapor did not bring its heat.");
                Assert.That(Vapor.ReleaseVapor(room.Owner, room.Comp4.MapUid, Space, MakeVapor(), 600f), "Space took no vapor.");
                Assert.That(Vapor.ReleaseVapor(room.Owner, room.Comp4.MapUid, Wall, MakeVapor(), 600f), Is.False, "The inside of a wall took vapor.");
                Assert.That(Total(room, Ethanol), Is.EqualTo(1d).Within(Rounding));
            }
        });

        KsFluidMixture MakeVapor()
        {
            var vapor = new KsFluidMixture();
            vapor.SetAmount(Ethanol, new KsFluidAmount(0f, 0f, 1f));
            return vapor;
        }
    }

    [Test]
    public async Task ScrubbersTakeVaporOutOfTheAirUnlessToldNotTo([Values] bool portable, [Values] bool scrubsVapor)
    {
        var server = Pair.Server;
        var room = await CreateRoom();
        EntityUid scrubberUid = default;
        await server.WaitPost(() =>
        {
            scrubberUid = server.EntMan.SpawnEntity(portable ? PortableScrubberPrototype : VentScrubberPrototype, At(room.Owner, Middle));
            server.EntMan.GetComponent<ApcPowerReceiverComponent>(scrubberUid).NeedsPower = false;
        });
        await server.WaitRunTicks(5);

        await server.WaitAssertion(() =>
        {
#pragma warning disable RA0002
            if (portable)
                server.EntMan.GetComponent<PortableScrubberComponent>(scrubberUid).KsScrubAerosols = scrubsVapor;
            else
                server.EntMan.GetComponent<GasVentScrubberComponent>(scrubberUid).KsScrubAerosols = scrubsVapor;
#pragma warning restore RA0002

            Add(room, Middle, Ethanol, 5f);
            var updateEvent = new AtmosDeviceUpdateEvent(0.5f, (room.Owner, room.Comp1, room.Comp2), null);
            server.EntMan.EventBus.RaiseLocalEvent(scrubberUid, ref updateEvent);
            var scrubbed = Moles(ScrubbedAir(), Ethanol);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(scrubbed, scrubsVapor ? Is.GreaterThan(0.01f) : Is.Zero, "The scrubber doesn't go by KsScrubAerosols: "
                    + "AtmosphereSystem.Gases.cs ScrubInto lost KsMoveVaporTo, or a scrubber's Scrub no longer passes ksScrubVapor on.");
                Assert.That(Total(room, Ethanol) + scrubbed, Is.EqualTo(5d).Within(Rounding), "The scrubber made or lost vapor.");
            }
        });

        GasMixture ScrubbedAir()
        {
            if (portable)
                return server.EntMan.GetComponent<PortableScrubberComponent>(scrubberUid).Air;

            Assert.That(server.System<NodeContainerSystem>().TryGetNode(scrubberUid, "pipe", out PipeNode? pipe));
            return pipe!.Air;
        }
    }

    /// <summary>
    ///     A trace fades and its tile goes to sleep, but a leak of traces builds up, and what a solution could hold stays.
    /// </summary>
    [Test]
    public async Task TracesFadeAndLeaksOfThemBuildUp()
    {
        var traceSeconds = Pair.Server.CfgMan.GetCVar(KsCCVars.AtmosTileVaporTraceSeconds);
        var room = await CreateRoom();
        await Pair.Server.WaitAssertion(() =>
        {
            var trace = (float)FixedPoint2.Epsilon * MolesPerUnit(Ethanol);
            var cycles = (int)MathF.Ceiling(traceSeconds / Atmosphere.RealAtmosTime());

            Add(room, Middle, Ethanol, trace * 0.9f);
            Cycle(room, cycles / 4);
            Assert.That(Total(room, Ethanol), Is.InRange(trace * 0.5, trace * 0.8), "A trace doesn't fade at its pace.");
            Cycle(room, cycles);
            Assert.That(Total(room, Ethanol), Is.Zero, "A trace never faded.");
            Assert.That(Awake(room), Is.Zero, "A tile without vapor is still awake.");

            Add(room, Middle, Ethanol, trace * 1.5f);
            Cycle(room, cycles * 2);
            Assert.That(Total(room, Ethanol), Is.EqualTo(trace * 1.5).Within(1).Percent, "Vapor that a solution can hold faded.");
            Assert.That(Awake(room), Is.Zero, "A settled tile is still awake.");

            Air(room, Middle).Fluid = null;
            // Over the pace of the fading, but a twentieth of a trace.
            for (var i = 0; i < 100; i++)
            {
                Add(room, Middle, Ethanol, trace * 0.05f);
                Cycle(room, 1);
            }

            Assert.That(Total(room, Ethanol), Is.GreaterThan(trace * 3d), "A slow leak faded as fast as it leaked.");
        });
    }

    [Test]
    public async Task OnlyMarkedVaporTouchesSkinAndIsUsedUp()
    {
        var server = Pair.Server;
        var room = await CreateRoom();
        await server.WaitAssertion(() =>
        {
            var skinUid = server.EntMan.SpawnEntity(_skinPrototype, At(room.Owner, Middle));
            var damageableComponent = server.EntMan.GetComponent<DamageableComponent>(skinUid);
            Add(room, Middle, Ethanol, 1f);
            Add(room, Middle, _skinVapor, 1f);

            server.System<KsVaporTouchSystem>().Touch(skinUid, Air(room, Middle), 1f);
            var used = 1f - Moles(Air(room, Middle), _skinVapor);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(used, Is.EqualTo(0.25f).Within(0.001f), "Skin did not use up its share of the vapor.");
#pragma warning disable RA0002
                Assert.That((float)damageableComponent.Damage.DamageDict["Caustic"], Is.EqualTo(used / MolesPerUnit(_skinVapor)).Within(0.02f), "What the air lost isn't what touched the skin.");
#pragma warning restore RA0002
                Assert.That(Moles(Air(room, Middle), Ethanol), Is.EqualTo(1f), "Vapor that isn't marked for it touched skin.");
            }
        });
    }

    /// <summary>
    ///     A cloud that lay still flows back over whoever uses it up.
    /// </summary>
    [Test]
    public async Task ASettledCloudClosesOverWhoeverUsesItUp()
    {
        const float moles = 25f;
        var room = await CreateRoom();
        await Pair.Server.WaitAssertion(() =>
        {
            var skinUid = Pair.Server.EntMan.SpawnEntity(_skinPrototype, At(room.Owner, Middle));
            Add(room, Middle, _skinVapor, moles);
            Cycle(room, 400);
            Assert.That(Awake(room), Is.Zero, "The room never settled, so this shows nothing.");

            Pair.Server.System<KsVaporTouchSystem>().Touch(skinUid, Atmosphere.GetGridTileMixture(room.Owner, Middle)!, 1f);
            var left = Total(room, _skinVapor);
            Assert.That(left, Is.LessThan(moles - 0.1), "The touch used up next to nothing, so this shows nothing.");
            Cycle(room, 400);

            var mean = (float)left / (RoomSize * RoomSize);
            Assert.That(Moles(Atmosphere.GetGridTileMixture(room.Owner, Middle), _skinVapor), Is.EqualTo(mean).Within(SettledPercent(mean)).Percent,
                "The hole somebody's skin left in a settled cloud stayed open.");
        });
    }

    /// <summary>
    ///     The update that finds whoever stands in vapor.
    /// </summary>
    [Test]
    public async Task StandingInMarkedVaporTouchesSkin()
    {
        var server = Pair.Server;
        var room = await CreateRoom();
        await server.WaitPost(() =>
        {
            server.EntMan.SpawnEntity(_skinPrototype, At(room.Owner, Middle));
            Add(room, Middle, _skinVapor, 1f);
        });
        await RunSeconds(2.1f);
        await server.WaitAssertion(() =>
        {
            // Two or three touches.
            Assert.That(Moles(Air(room, Middle), _skinVapor), Is.InRange(MathF.Pow(0.75f, 3) - 0.01f, MathF.Pow(0.75f, 2) + 0.01f), "Vapor doesn't touch skin once a second.");
        });
    }

    /// <summary>
    ///     Somebody shut in with vapor, in a room without any.
    /// </summary>
    [Test]
    public async Task MarkedVaporInALockerTouchesWhoIsInIt()
    {
        var server = Pair.Server;
        var room = await CreateRoom();
        EntityStorageComponent? storageComponent = null;
        await server.WaitAssertion(() =>
        {
            var storageSystem = server.System<SharedEntityStorageSystem>();
            var lockerUid = server.EntMan.SpawnEntity(LockerPrototype, At(room.Owner, Middle));
            storageComponent = server.EntMan.GetComponent<EntityStorageComponent>(lockerUid);
            var skinUid = server.EntMan.SpawnEntity(_skinPrototype, At(room.Owner, Middle));
            Assert.That(storageSystem.Insert(skinUid, lockerUid, storageComponent), "The locker took nobody, so this shows nothing.");
            storageComponent.Air.Fluid = new KsFluidMixture();
            storageComponent.Air.Fluid.SetAmount(_skinVapor, new KsFluidAmount(0f, 0f, 1f));
        });
        await RunSeconds(2.1f);
        await server.WaitAssertion(() => Assert.That(Moles(storageComponent!.Air, _skinVapor), Is.LessThan(0.8f), "Vapor in a locker doesn't touch who is in it."));
    }

    [Test]
    public async Task AcidVaporEatsAtSkin()
    {
        await Pair.Server.WaitAssertion(() =>
        {
            foreach (var acid in Acids)
            {
                Assert.That(Pair.Server.System<KsFluidmosPropertiesSystem>().TryGetProperties(acid, out var properties));
                Assert.That(properties!.VaporTouchRate, Is.GreaterThan(0f), $"The vapor of {acid} does nothing to skin.");
            }
        });
    }

    [Test]
    public async Task AnAnalyzerNamesTheVaporInTheAir()
    {
        var room = await CreateRoom();
        await Pair.Server.WaitAssertion(() =>
        {
            Add(room, Middle, Ethanol, 1f);
            var entry = Pair.Server.System<GasAnalyzerSystem>().GenerateGasMixEntry("room", Air(room, Middle));
            Assert.That(entry.KsFluid?.Select(fluid => fluid.Reagent.Id), Is.EqualTo(new[] { Ethanol.Prototype.Id }),
                "The analyzer doesn't name what is in the air: GasAnalyzerSystem.cs GenerateGasMixEntry lost its call to GetEntries.");
        });
    }

    [Test]
    public async Task AnAirAlarmHearsOfFumes()
    {
        var server = Pair.Server;
        var room = await CreateRoom();
        EntityUid alarmUid = default;
        await server.WaitPost(() =>
        {
            alarmUid = server.EntMan.SpawnEntity(AirAlarmPrototype, At(room.Owner, new Vector2i(1, 1)));
            var sensorUid = server.EntMan.SpawnEntity(AirSensorPrototype, At(room.Owner, Middle));
            foreach (var uid in new List<EntityUid> { alarmUid, sensorUid })
            {
                server.EntMan.GetComponent<ApcPowerReceiverComponent>(uid).NeedsPower = false;
            }

            server.System<DeviceListSystem>().UpdateDeviceList(alarmUid, [sensorUid]);
            Add(room, Middle, Ethanol, 1f);
            Add(room, Middle, Benzene, 1f);
            // The sensor finds its air when it joins an atmosphere.
            server.EntMan.GetComponent<AtmosMonitorComponent>(sensorUid).TileGas = Air(room, Middle);
        });
        await server.WaitRunTicks(10);
        await server.WaitPost(() => server.System<AtmosDeviceNetworkSystem>().Sync(alarmUid, null));
        await server.WaitRunTicks(10);

        await server.WaitAssertion(() =>
        {
            var data = server.EntMan.GetComponent<AirAlarmComponent>(alarmUid).SensorData.Values.SingleOrDefault();
            Assert.That(data, Is.Not.Null, "The sensor never answered the alarm, so this shows nothing.");
            Assert.That(data!.KsVaporMoles, Is.EqualTo(2f).Within(Rounding),
                "The sensor doesn't tell of fumes: AtmosMonitoringSystem.cs OnPacketRecv lost KsVaporMoles.");
        });
    }
}
