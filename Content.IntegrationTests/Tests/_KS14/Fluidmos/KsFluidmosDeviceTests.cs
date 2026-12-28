#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Fluidmos;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Fluids.EntitySystems;
using Content.Server.NodeContainer.EntitySystems;
using Content.Server.NodeContainer.Nodes;
using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Destructible;
using Content.Shared.FixedPoint;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     Fluid meeting tiles through devices: liquid leaves as a puddle, without ever reaching a tile mixture (which the Debug
///         <c>Merge</c> assert would catch), and vapor goes into the tile's air; siphons and scrubbers draw puddles and smoke
///         back in. Run under Debug.
/// </summary>
[TestOf(typeof(KsFluidmosTileSystem))]
public sealed class KsFluidmosDeviceTests : KsFluidmosDeviceTestBase
{
    private static readonly EntProtoId OutletInjectorPrototype = "GasOutletInjector";
    private static readonly EntProtoId PassiveVentPrototype = "GasPassiveVent";
    private static readonly EntProtoId PipePrototype = "GasPipeStraight";
    private static readonly EntProtoId SmokePrototype = "Smoke";
    private static readonly EntProtoId OxygenTankPrototype = "OxygenTankFilled";
    private static readonly EntProtoId WaterCanisterPrototype = "KsFluidmosCanisterWater";
    private static readonly ProtoId<DamageTypePrototype> BluntDamage = "Blunt";

    [Test]
    public async Task OutletInjectorReleasesLiquidAsAPuddleAndVaporIntoTheAir()
    {
        await ReleasesThroughDevice(OutletInjectorPrototype);
    }

    [Test]
    public async Task PassiveVentReleasesLiquidAsAPuddleAndVaporIntoTheAir()
    {
        await ReleasesThroughDevice(PassiveVentPrototype);
    }

    /// <summary>
    ///     A passive vent lets liquid out only as its pipe's pressure pushes it, by the orifice law: with the pipe at the
    ///         room's pressure, none spills, however long the gas has been equalising. (Some still evaporates into the dry
    ///         room, and leaves as water vapor with the gas.)
    /// </summary>
    [Test]
    public async Task PassiveVentKeepsLiquidAtTheRoomsPressure()
    {
        var server = Pair.Server;
        var testMap = await CreateBreathableTestMap();
        var nodeContainerSystem = server.System<NodeContainerSystem>();
        var atmosphereSystem = server.System<AtmosphereSystem>();
        EntityUid ventUid = default;
        PipeNode pipe = null!;
        const float waterUnits = 20f;

        await server.WaitPost(() => ventUid = server.EntMan.SpawnEntity(PassiveVentPrototype, testMap.GridCoords));
        await server.WaitRunTicks(5);

        await server.WaitAssertion(() =>
        {
            Assert.That(nodeContainerSystem.TryGetNode(ventUid, "pipe", out PipeNode? ventPipe));
            pipe = ventPipe!;
            var room = atmosphereSystem.GetTileMixture(testMap.Grid.Owner, null, testMap.Tile.GridIndices)!;
            pipe.Air.Clear();
            pipe.Air.Temperature = room.Temperature;
            pipe.Air.Fluid = new KsFluidMixture();
            pipe.Air.Fluid.AddLiquid(WaterKey, waterUnits);
            // The room's pressure in what the liquid leaves of the pipe.
            pipe.Air.AdjustMoles(Gas.Nitrogen, room.Pressure * pipe.Air.FreeVolume / (Atmospherics.R * pipe.Air.Temperature));
        });

        await server.WaitRunTicks(150);

        await server.WaitAssertion(() =>
        {
            Assert.That(PuddleWater(testMap), Is.Zero, "The vent spilled its liquid with nothing pushing it.");
            Assert.That(pipe.Air.Fluid?.LiquidUnits ?? 0f, Is.GreaterThan(0f), "The pipe's liquid all went, so this proves nothing.");
        });
    }

    /// <summary>
    ///     A device releasing a little liquid every update, less than a solution's 0.01u steps each time, loses none of
    ///         it to rounding: what each release falls short by is carried into the next.
    /// </summary>
    [Test]
    public async Task SmallReleasesAreNotLostToRounding()
    {
        var server = Pair.Server;
        var testMap = await CreateBreathableTestMap();
        var tileSystem = server.System<KsFluidmosTileSystem>();
        const int releases = 100;
        const float unitsPerRelease = 0.015f;

        await server.WaitAssertion(() =>
        {
            var deviceUid = server.EntMan.SpawnEntity(null, TileCentre(testMap));
            for (var i = 0; i < releases; i++)
            {
                var released = new GasMixture(Atmospherics.CellVolume) { Temperature = Atmospherics.T20C, FluidCapable = true };
                released.Fluid = new KsFluidMixture();
                released.Fluid.AddLiquid(WaterKey, unitsPerRelease);
                tileSystem.ReleaseToTile(deviceUid, released);
            }

            // The device flushes what it buffered as it goes, on the next update; only a last remainder short of 0.01u
            //     is left behind.
            server.EntMan.RemoveComponent<KsFluidmosTileBufferComponent>(deviceUid);
        });
        await server.WaitRunTicks(2);

        await server.WaitAssertion(() =>
        {
            Assert.That(PuddleWater(testMap), Is.EqualTo(releases * unitsPerRelease).Within(0.02f), "Liquid released a little at a time was lost to rounding.");
        });
    }

    /// <summary>
    ///     A device holding less than a spill's worth in its buffer spills it when destroyed, and takes it along when
    ///         deleted outright, as anything deleted takes its contents.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task BufferSpillsOnlyWhenTheDeviceIsDestroyed(bool destroyed)
    {
        var server = Pair.Server;
        var testMap = await CreateBreathableTestMap();

        await server.WaitAssertion(() =>
        {
            var deviceUid = server.EntMan.SpawnEntity(null, TileCentre(testMap));
            var released = new GasMixture(Atmospherics.CellVolume) { Temperature = Atmospherics.T20C, FluidCapable = true };
            released.Fluid = new KsFluidMixture();
            released.Fluid.AddLiquid(WaterKey, KsFluidmos.SpillThresholdUnits * 0.5f);
            server.System<KsFluidmosTileSystem>().ReleaseToTile(deviceUid, released);
            Assert.That(PuddleHas(testMap, WaterReagent), Is.False, "Half a spill's worth spilled straight away, so this proves nothing.");

            if (destroyed)
                server.System<SharedDestructibleSystem>().DestroyEntity(deviceUid);
            else
                server.EntMan.DeleteEntity(deviceUid);
        });
        await server.WaitRunTicks(2);

        await server.WaitAssertion(() =>
        {
            if (destroyed)
                Assert.That(PuddleHas(testMap, WaterReagent), "A destroyed device's buffered liquid vanished instead of spilling.");
            else
                Assert.That(PuddleHas(testMap, WaterReagent), Is.False, "A deleted device spilled its buffered liquid.");
        });
    }

    private async Task ReleasesThroughDevice(EntProtoId devicePrototype)
    {
        var testMap = await CreateBreathableTestMap();
        var deviceUid = await SpawnDevice(testMap, devicePrototype);

        await Pair.Server.WaitAssertion(() =>
        {
            FreezeAir(testMap);
            var pipeAir = NodeAir(deviceUid, "pipe");
            FillWithFluid(pipeAir);
            for (var i = 0; i < 10; i++)
            {
                UpdateDevice(testMap, deviceUid);
            }

            var tileAir = TileAir(testMap);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(PuddleHas(testMap, WaterReagent), $"{devicePrototype} released no puddle of its liquid.");
                Assert.That(EthanolVapor(tileAir), Is.GreaterThan(0f), $"{devicePrototype} released none of its unlinked vapor.");
                Assert.That(EthanolVapor(tileAir) + EthanolVapor(pipeAir), Is.EqualTo(EthanolVaporUnits).Within(0.001f),
                    $"{devicePrototype} made or lost vapor.");
                Assert.That(tileAir.Fluid?.CondensedUnits ?? 0f, Is.Zero, "A tile mixture holds liquid or solid.");
            }
        });
    }

    [Test]
    public async Task SiphonDrainsThePuddleAndScrubbingDrawsInSmoke()
    {
        var server = Pair.Server;
        var testMap = await CreateBreathableTestMap();
        EntityUid deviceUid = default;

        await server.WaitPost(() =>
        {
            deviceUid = server.EntMan.SpawnEntity(null, testMap.GridCoords);
            var smokeUid = server.EntMan.SpawnEntity(SmokePrototype, TileCentre(testMap));
            server.System<SmokeSystem>().StartSmoke(smokeUid, new Solution(EthanolReagent, FixedPoint2.New(EthanolVaporUnits)), duration: 10f, spreadAmount: 1);
            server.System<PuddleSystem>().TrySpillAt(testMap.Tile, new Solution(WaterReagent, FixedPoint2.New(10)), out _, sound: false);
        });
        await server.WaitRunTicks(2);

        await server.WaitAssertion(() =>
        {
            var destination = new GasMixture(200f) { Temperature = Atmospherics.T20C, FluidCapable = true };
            const float drained = 4f;
            server.System<KsFluidmosTileSystem>().AbsorbFromTile(deviceUid, destination, fraction: 1f, smoke: true, puddleUnits: drained);

            Assert.That(destination.Fluid, Is.Not.Null, "Nothing was drawn in.");
            Assert.That(destination.Fluid!.TryGetAmount(WaterKey, out var water));
            Assert.That(destination.Fluid.TryGetAmount(EthanolKey, out var ethanol));

            using (Assert.EnterMultipleScope())
            {
                Assert.That(water.Liquid, Is.EqualTo(drained).Within(0.02f), "The siphon did not drain the puddle at its rate.");
                Assert.That(ethanol.Liquid, Is.GreaterThan(0f), "The scrubber drew in no smoke.");
            }
        });
    }

    /// <summary>
    ///     A pipe deleted outright, as an admin deletes one, takes its fluid with it, as it takes its gas: nothing spills.
    /// </summary>
    [Test]
    public async Task DeletedPipeSpillsNothing()
    {
        var server = Pair.Server;
        var testMap = await CreateBreathableTestMap();
        EntityUid pipeUid = default;

        await server.WaitPost(() => pipeUid = server.EntMan.SpawnEntity(PipePrototype, TileCentre(testMap)));
        await server.WaitRunTicks(5);

        await server.WaitPost(() =>
        {
            FreezeAir(testMap);
            FillWithFluid(PipeAir(pipeUid));
            server.EntMan.DeleteEntity(pipeUid);
        });
        await server.WaitRunTicks(5);

        await server.WaitAssertion(() =>
        {
            using (Assert.EnterMultipleScope())
            {
                Assert.That(PuddleHas(testMap, WaterReagent), Is.False, "A deleted pipe spilled its liquid.");
                Assert.That(EthanolVapor(TileAir(testMap)), Is.Zero, "A deleted pipe released its vapor.");
            }
        });
    }

    /// <summary>
    ///     A pipe broken or destroyed by damage spills its share of its net's liquid and vapor once, and its net keeps the rest:
    ///         nothing is spilled twice, made or lost.
    /// </summary>
    [TestCase(150f)] // breaks it
    [TestCase(300f)] // destroys it outright
    public async Task DamagedPipeSpillsItsShareOfTheNetOnce(float damage)
    {
        var server = Pair.Server;
        var testMap = await CreateBreathableTestMap();
        EntityUid damagedUid = default;
        EntityUid keptUid = default;
        var keptTile = testMap.Tile.GridIndices + new Robust.Shared.Maths.Vector2i(0, 1);

        await server.WaitPost(() =>
        {
            server.System<SharedMapSystem>().SetTile(testMap.Grid.Owner, testMap.Grid.Comp, keptTile, testMap.Tile.Tile);
            damagedUid = server.EntMan.SpawnEntity(PipePrototype, TileCentre(testMap));
            keptUid = server.EntMan.SpawnEntity(PipePrototype, new EntityCoordinates(testMap.Grid.Owner, keptTile.X + 0.5f, keptTile.Y + 0.5f));
        });
        await server.WaitRunTicks(5);

        var share = 0f;
        await server.WaitPost(() =>
        {
            var netAir = PipeAir(damagedUid);
            Assert.That(PipeAir(keptUid), Is.SameAs(netAir), "The two pipes aren't one net.");
            FreezeAir(testMap);
            FillWithFluid(netAir);
            share = PipeNode(damagedUid).Volume / netAir.Volume;

            var damageSpecifier = new DamageSpecifier(server.ProtoMan.Index(BluntDamage), FixedPoint2.New(damage));
            server.System<DamageableSystem>().TryChangeDamage(damagedUid, damageSpecifier, ignoreResistances: true);
        });
        await server.WaitRunTicks(5);

        await server.WaitAssertion(() =>
        {
            Assert.That(server.EntMan.Deleted(damagedUid), "The pipe wasn't broken.");
            var spilled = PuddleWater(testMap);
            var kept = PipeAir(keptUid).Fluid?.LiquidUnits ?? 0f;

            using (Assert.EnterMultipleScope())
            {
                Assert.That(spilled, Is.EqualTo(WaterUnits * share).Within(0.1f), "The damaged pipe didn't spill its share of the net's liquid, once.");
                Assert.That(spilled + kept, Is.EqualTo(WaterUnits).Within(0.1f), "Liquid was made or lost.");
                Assert.That(EthanolVapor(TileAir(testMap)), Is.EqualTo(EthanolVaporUnits * share).Within(0.001f), "The damaged pipe didn't let out its share of the net's vapor, once.");
                Assert.That(EthanolVapor(PipeAir(keptUid)), Is.EqualTo(EthanolVaporUnits * (1f - share)).Within(0.001f), "The net didn't keep the rest of its vapor.");
            }
        });
    }

    [TestCase(350f)]
    [TestCase(10000f)]
    public async Task BrokenCanisterSpillsItsLiquid(float damage)
    {
        var server = Pair.Server;
        var testMap = await CreateBreathableTestMap();
        EntityUid canisterUid = default;

        await server.WaitPost(() => canisterUid = server.EntMan.SpawnEntity(WaterCanisterPrototype, TileCentre(testMap)));
        await server.WaitRunTicks(5);

        await server.WaitPost(() =>
        {
            var damageSpecifier = new DamageSpecifier(server.ProtoMan.Index(BluntDamage), FixedPoint2.New(damage));
            server.System<DamageableSystem>().TryChangeDamage(canisterUid, damageSpecifier, ignoreResistances: true);
        });
        await server.WaitRunTicks(5);

        await server.WaitAssertion(() =>
        {
            Assert.That(server.EntMan.Deleted(canisterUid), "The canister didn't break.");
            Assert.That(PuddleHas(testMap, WaterReagent), "A broken canister's liquid vanished instead of spilling.");
        });
    }

    [Test]
    public async Task DestroyedGasTankSpillsItsFluid()
    {
        var server = Pair.Server;
        var testMap = await CreateBreathableTestMap();

        await server.WaitPost(() =>
        {
            var tankUid = server.EntMan.SpawnEntity(OxygenTankPrototype, TileCentre(testMap));
            FreezeAir(testMap);
            FillWithFluid(server.EntMan.GetComponent<GasTankComponent>(tankUid).Air);
            server.System<SharedDestructibleSystem>().DestroyEntity(tankUid);
        });
        await server.WaitRunTicks(2);

        await server.WaitAssertion(() =>
        {
            Assert.That(PuddleHas(testMap, WaterReagent), "A destroyed gas tank's liquid vanished instead of spilling.");
            Assert.That(EthanolVapor(TileAir(testMap)), Is.EqualTo(EthanolVaporUnits).Within(0.001f), "A destroyed gas tank's vapor did not all reach the air.");
        });
    }

    /// <summary>
    ///     A canister or gas tank deleted outright, as an admin deletes one, takes its fluid with it, as it takes its gas:
    ///         only breaking one spills.
    /// </summary>
    [Test]
    public async Task DeletedContainersSpillNothing()
    {
        var server = Pair.Server;
        var testMap = await CreateBreathableTestMap();

        await server.WaitPost(() =>
        {
            var canisterUid = server.EntMan.SpawnEntity(WaterCanisterPrototype, TileCentre(testMap));
            var tankUid = server.EntMan.SpawnEntity(OxygenTankPrototype, TileCentre(testMap));
            FreezeAir(testMap);
            FillWithFluid(server.EntMan.GetComponent<GasTankComponent>(tankUid).Air);
            server.EntMan.DeleteEntity(canisterUid);
            server.EntMan.DeleteEntity(tankUid);
        });
        await server.WaitRunTicks(5);

        await server.WaitAssertion(() =>
        {
            using (Assert.EnterMultipleScope())
            {
                Assert.That(PuddleHas(testMap, WaterReagent), Is.False, "A deleted container spilled its liquid.");
                Assert.That(EthanolVapor(TileAir(testMap)), Is.Zero, "A deleted container released its vapor.");
            }
        });
    }
}
