#nullable enable
using System.Linq;
using Content.Server._KS14.Fluidmos;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Atmos.Piping.Unary.Components;
using Content.Server.Atmos.Portable;
using Content.Server.Fluids.EntitySystems;
using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Atmos.Piping.Binary.Components;
using Content.Shared.Atmos.Piping.Unary.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Destructible;
using Content.Shared.FixedPoint;
using Content.Shared.PneumaticCannon;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     The other half of <see cref="KsFluidmosDeviceConservationTests"/>: whatever lets a mixture out into the room puts its
///         liquid on the floor and its vapor in the air, and what draws the room in takes its puddle or smoke along. Nothing
///         is made or lost on the way.
/// </summary>
[TestOf(typeof(KsFluidmosTileSystem))]
public sealed class KsDeviceReleaseTests : KsFluidmosDeviceTestBase
{
    private static readonly EntProtoId GasTankPrototype = "OxygenTankFilled";
    private static readonly EntProtoId CannonPrototype = "WeaponImprovisedPneumaticCannon";
    private static readonly EntProtoId VolumePumpPrototype = "GasVolumePump";
    private static readonly EntProtoId VentPrototype = "GasVentPump";
    private static readonly EntProtoId VentScrubberPrototype = "GasVentScrubber";
    private static readonly EntProtoId PortableScrubberPrototype = "PortableScrubber";
    private static readonly EntProtoId SmokePrototype = "Smoke";

    // A solution stores 0.01 u steps, and a release can be split over a few of them.
    private const float Tolerance = 0.05f;

    /// <summary>
    ///     What a mixture was full of before something let it out, and where all of that may be now.
    /// </summary>
    private sealed record Contents(EntityUid DeviceUid, float Nitrogen, GasMixture[] Mixtures);

    /// <summary>
    ///     Fills <paramref name="source"/> with gas, liquid and vapor, and notes what there is of it and of the room's air.
    /// </summary>
    private Contents Fill(TestMapData testMap, EntityUid deviceUid, GasMixture source, params GasMixture[] others)
    {
        FreezeAir(testMap);
        source.Clear();
        FillWithFluid(source);
        GasMixture[] mixtures = [source, TileAir(testMap), .. others];
        return new Contents(deviceUid, mixtures.Sum(air => air.GetMoles(Gas.Nitrogen)), mixtures);
    }

    private void AssertReleasedWithoutLoss(TestMapData testMap, Contents contents)
    {
        var tile = TileAir(testMap);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(ReleasedWater(testMap, contents.DeviceUid), Is.GreaterThan(0f), "No liquid came out onto the floor.");
            Assert.That(EthanolVapor(tile), Is.GreaterThan(0f), "No vapor came out into the air.");
            Assert.That(tile.Fluid?.CondensedUnits ?? 0f, Is.Zero, "The room's air holds liquid.");
            Assert.That(ReleasedWater(testMap, contents.DeviceUid) + contents.Mixtures.Sum(air => Water(air) + EvaporatedWater(air)),
                Is.EqualTo(WaterUnits).Within(Tolerance), "Liquid was made or destroyed.");
            Assert.That(contents.Mixtures.Sum(EthanolVapor), Is.EqualTo(EthanolVaporUnits).Within(Tolerance), "Vapor was made or destroyed.");
            Assert.That(contents.Mixtures.Sum(air => air.GetMoles(Gas.Nitrogen)), Is.EqualTo(contents.Nitrogen).Within(0.1f).Percent,
                "Gas was made or destroyed.");
        }
    }

    /// <summary>
    ///     The two helpers anything may use to empty a mixture where it stands. A ruptured tank goes through the first.
    /// </summary>
    [Test]
    public async Task WhatIsMergedIntoTheRoomLeavesItsLiquidOnTheFloor([Values] bool containing)
    {
        var server = Pair.Server;
        var testMap = await CreateBreathableTestMap();

        await server.WaitAssertion(() =>
        {
            var deviceUid = server.EntMan.SpawnEntity(null, TileCentre(testMap));
            var mixture = new GasMixture(200f) { FluidCapable = true };
            var contents = Fill(testMap, deviceUid, mixture);

            if (containing)
                server.System<AtmosphereSystem>().MergeContainingMixture(deviceUid, mixture);
            else
                server.System<AtmosphereSystem>().MergeTileMixture(deviceUid, mixture);
            // Merging copies the gas and vapor, and leaves the caller to throw the mixture away.
            mixture.Clear();

            AssertReleasedWithoutLoss(testMap, contents);
        });
    }

    [Test]
    public async Task ALeakingTankLosesNothing()
    {
        var server = Pair.Server;
        var testMap = await CreateBreathableTestMap();
        var tankUid = await SpawnDevice(testMap, GasTankPrototype);

        await server.WaitAssertion(() =>
        {
            var tankComponent = server.EntMan.GetComponent<GasTankComponent>(tankUid);
            // Room for the vapor, which would condense in a tank its size.
            tankComponent.Air.Volume = 200f;
            var contents = Fill(testMap, tankUid, tankComponent.Air);
            tankComponent.ReleaseValveOpen = true;

            for (var i = 0; i < 3; i++)
                UpdateDevice(testMap, tankUid);

            AssertReleasedWithoutLoss(testMap, contents);
        });
    }

    [Test]
    public async Task APneumaticCannonsShotLosesNothingOfItsTank()
    {
        var server = Pair.Server;
        var testMap = await CreateBreathableTestMap();
        var cannonUid = await SpawnDevice(testMap, CannonPrototype);

        await server.WaitAssertion(() =>
        {
            var containerSystem = server.System<SharedContainerSystem>();
            var tankUid = server.EntMan.SpawnEntity(GasTankPrototype, TileCentre(testMap));
            Assert.That(containerSystem.TryGetContainer(cannonUid, PneumaticCannonComponent.TankSlotId, out var slot));
            Assert.That(containerSystem.Insert(tankUid, slot!), "precondition: the tank is in the cannon");
            var contents = Fill(testMap, cannonUid, server.EntMan.GetComponent<GasTankComponent>(tankUid).Air);

            var userUid = server.EntMan.SpawnEntity(null, TileCentre(testMap));
            var shotEvent = new GunShotEvent(userUid, [], TileCentre(testMap), TileCentre(testMap));
            server.EntMan.EventBus.RaiseLocalEvent(cannonUid, ref shotEvent);

            AssertReleasedWithoutLoss(testMap, contents);
        });
    }

    [Test]
    public async Task AnOverclockedPumpsLeakLosesNothing()
    {
        var server = Pair.Server;
        var testMap = await CreateBreathableTestMap();
        var pumpUid = await SpawnPowered(testMap, VolumePumpPrototype);

        await server.WaitAssertion(() =>
        {
            var pumpComponent = server.EntMan.GetComponent<GasVolumePumpComponent>(pumpUid);
            pumpComponent.Enabled = true;
            pumpComponent.Overclocked = true;
            var outlet = NodeAir(pumpUid, pumpComponent.OutletName);
            var contents = Fill(testMap, pumpUid, NodeAir(pumpUid, pumpComponent.InletName), outlet);

            UpdateDevice(testMap, pumpUid);

            Assert.That(Water(outlet), Is.GreaterThan(0f), "precondition: the pump moved liquid");
            AssertReleasedWithoutLoss(testMap, contents);
        });
    }

    [Test]
    public async Task AVentLosesNothing()
    {
        var server = Pair.Server;
        var testMap = await CreateBreathableTestMap();
        var ventUid = await SpawnPowered(testMap, VentPrototype);

        await server.WaitAssertion(() =>
        {
            var ventComponent = server.EntMan.GetComponent<GasVentPumpComponent>(ventUid);
            ventComponent.PumpDirection = VentPumpDirection.Releasing;
            ventComponent.PressureLockoutOverride = true;
            // It has nothing to do in a room already at its pressure.
            TileAir(testMap).Clear();
            TileAir(testMap).Temperature = Atmospherics.T20C;
            var contents = Fill(testMap, ventUid, NodeAir(ventUid, ventComponent.Inlet));

            for (var i = 0; i < 3; i++)
                UpdateDevice(testMap, ventUid);

            AssertReleasedWithoutLoss(testMap, contents);
        });
    }

    [Test]
    public async Task ABrokenPortableScrubberLosesNothing()
    {
        var server = Pair.Server;
        var testMap = await CreateBreathableTestMap();
        var scrubberUid = await SpawnDevice(testMap, PortableScrubberPrototype);

        await server.WaitAssertion(() =>
        {
            var contents = Fill(testMap, scrubberUid, server.EntMan.GetComponent<PortableScrubberComponent>(scrubberUid).Air);
            server.System<SharedDestructibleSystem>().DestroyEntity(scrubberUid);
            AssertReleasedWithoutLoss(testMap, contents);
        });
    }

    /// <summary>
    ///     A vent set to siphon drains the puddle it stands in into its pipe, at its rate.
    /// </summary>
    [Test]
    public async Task ASiphoningVentDrainsItsPuddle()
    {
        var server = Pair.Server;
        var testMap = await CreateBreathableTestMap();
        var ventUid = await SpawnPowered(testMap, VentPrototype);

        await server.WaitAssertion(() =>
        {
            const float deltaTime = 0.5f; // UpdateDevice's
            var ventComponent = server.EntMan.GetComponent<GasVentPumpComponent>(ventUid);
            ventComponent.PumpDirection = VentPumpDirection.Siphoning;
            ventComponent.PressureChecks = VentPressureBound.NoBound;
            server.System<PuddleSystem>().TrySpillAt(testMap.Tile, new Solution(WaterReagent, FixedPoint2.New(WaterUnits)), out _, sound: false);
            var spilled = PuddleWater(testMap);
            Assert.That(spilled, Is.GreaterThan(KsFluidmos.PuddleDrainRate * deltaTime), "precondition: more than one update's worth is on the floor");

            UpdateDevice(testMap, ventUid);

            var drained = Water(NodeAir(ventUid, ventComponent.Outlet));
            using (Assert.EnterMultipleScope())
            {
                Assert.That(drained, Is.EqualTo(KsFluidmos.PuddleDrainRate * deltaTime).Within(Tolerance), "The vent didn't drain its puddle at its rate.");
                Assert.That(PuddleWater(testMap) + drained, Is.EqualTo(spilled).Within(Tolerance), "The vent made or destroyed liquid.");
            }
        });
    }

    [Test]
    public async Task ScrubbersDrawInSmokeUnlessToldNotTo([Values] bool portable, [Values] bool scrubsAerosols)
    {
        var server = Pair.Server;
        var testMap = await CreateBreathableTestMap();
        var scrubberUid = await SpawnPowered(testMap, portable ? PortableScrubberPrototype : VentScrubberPrototype);
        EntityUid smokeUid = default;

        await server.WaitPost(() =>
        {
            FreezeAir(testMap);
#pragma warning disable RA0002 // Mappers set it in YAML.
            if (portable)
                server.EntMan.GetComponent<PortableScrubberComponent>(scrubberUid).KsScrubAerosols = scrubsAerosols;
            else
                server.EntMan.GetComponent<GasVentScrubberComponent>(scrubberUid).KsScrubAerosols = scrubsAerosols;
#pragma warning restore RA0002
            smokeUid = server.EntMan.SpawnEntity(SmokePrototype, TileCentre(testMap));
            server.System<SmokeSystem>().StartSmoke(smokeUid, new Solution(EthanolReagent, FixedPoint2.New(WaterUnits)), duration: 10f, spreadAmount: 1);
        });
        await server.WaitRunTicks(2);

        await server.WaitAssertion(() =>
        {
            Assert.That(server.System<SharedSolutionContainerSystem>().TryGetSolution(smokeUid, SmokeComponent.SolutionName, out _, out var smoke));
            var before = (float)smoke!.GetTotalPrototypeQuantity(EthanolReagent);
            Assert.That(before, Is.GreaterThan(0f), "precondition: there is smoke");

            UpdateDevice(testMap, scrubberUid);

            var air = portable ? server.EntMan.GetComponent<PortableScrubberComponent>(scrubberUid).Air : NodeAir(scrubberUid, "pipe");
            var drawn = air.Fluid != null && air.Fluid.TryGetAmount(EthanolKey, out var amount) ? amount.Liquid : 0f;
            using (Assert.EnterMultipleScope())
            {
                Assert.That(drawn, scrubsAerosols ? Is.GreaterThan(0f) : Is.Zero, "The scrubber doesn't go by KsScrubAerosols.");
                Assert.That((float)smoke.GetTotalPrototypeQuantity(EthanolReagent) + drawn, Is.EqualTo(before).Within(Tolerance), "The scrubber made or lost smoke.");
            }
        });
    }

    /// <summary>
    ///     Out of the box, a scrubber takes everything out of a room but the air people breathe, whatever gases there are.
    /// </summary>
    [Test]
    public async Task ScrubbersLeaveOnlyBreathableAir([Values] bool portable)
    {
        var server = Pair.Server;
        var testMap = await CreateBreathableTestMap();
        var scrubberUid = await SpawnPowered(testMap, portable ? PortableScrubberPrototype : VentScrubberPrototype);

        await server.WaitAssertion(() =>
        {
            var room = TileAir(testMap);
            room.Clear();
            room.Temperature = Atmospherics.T20C;
            foreach (var gas in Enum.GetValues<Gas>())
                room.SetMoles(gas, 1f);

            UpdateDevice(testMap, scrubberUid);

            var air = portable ? server.EntMan.GetComponent<PortableScrubberComponent>(scrubberUid).Air : NodeAir(scrubberUid, "pipe");
            using (Assert.EnterMultipleScope())
            {
                foreach (var gas in Enum.GetValues<Gas>())
                {
                    Assert.That(air.GetMoles(gas), gas is Gas.Oxygen or Gas.Nitrogen ? Is.Zero : Is.GreaterThan(0f),
                        $"A scrubber's default filter is wrong about {gas}.");
                }
            }
        });
    }
}
