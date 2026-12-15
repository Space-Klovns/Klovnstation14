#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server._KS14.Atmos.ThresholdGate;
using Content.Server.NodeContainer.EntitySystems;
using Content.Server.NodeContainer.Nodes;
using Content.Server.Power.EntitySystems;
using Content.Shared._KS14.Atmos.ThresholdGate;
using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Construction.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Atmos;

/// <summary>
///     What the gate lets through. <see cref="KsThresholdGatePredictionTests"/> covers its controls.
/// </summary>
[TestOf(typeof(KsThresholdGateSystem))]
public sealed class KsThresholdGateTests : GameTest
{
    private static readonly EntProtoId GatePrototype = "KsThresholdGate";
    private static readonly ProtoId<ReagentPrototype> WaterReagent = "Water";

    private const float Target = 300f;

    private static readonly ProtoId<ReagentPrototype> EthanolReagent = "Ethanol";

    private async Task<EntityUid> SpawnGate(bool enabled, bool inverted = false, bool powered = true)
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();
        EntityUid gateUid = default;
        await server.WaitPost(() =>
        {
            gateUid = server.EntMan.SpawnEntity(GatePrototype, testMap.GridCoords);
            server.System<PowerReceiverSystem>().SetNeedsPower(gateUid, !powered);
            var gate = server.EntMan.GetComponent<KsThresholdGateComponent>(gateUid);
            var gateSystem = server.System<KsThresholdGateSystem>();
            gateSystem.SetTarget((gateUid, gate), Target);
            gateSystem.SetEnabled((gateUid, gate), enabled);
            gateSystem.SetTemperatureInverted((gateUid, gate), inverted);
        });
        await server.WaitRunTicks(5);
        return gateUid;
    }

    private (GasMixture Inlet, GasMixture Outlet) ResetAir(EntityUid gateUid, float inletTemperature)
    {
        var nodeSystem = Pair.Server.System<NodeContainerSystem>();
        Assert.That(nodeSystem.TryGetNodes(gateUid, "inlet", "outlet", out PipeNode? inlet, out PipeNode? outlet));
        inlet!.Air.Clear();
        outlet!.Air.Clear();
        inlet.Air.Temperature = inletTemperature;
        outlet.Air.Temperature = Atmospherics.T20C;
        inlet.Air.AdjustMoles(Gas.Nitrogen, 50f);
        return (inlet.Air, outlet.Air);
    }

    private static void Update(IEntityManager entityManager, EntityUid gateUid)
    {
        var ev = new AtmosDeviceUpdateEvent(0.5f, null, null);
        entityManager.EventBus.RaiseLocalEvent(gateUid, ref ev);
    }

    private async Task<(float Moved, bool Flowing)> Run(EntityUid gateUid, float inletTemperature)
    {
        var server = Pair.Server;
        var moved = 0f;
        var flowing = false;
        await server.WaitAssertion(() =>
        {
            var (_, outlet) = ResetAir(gateUid, inletTemperature);
            Update(server.EntMan, gateUid);
            moved = outlet.TotalMoles;
            flowing = server.EntMan.GetComponent<KsThresholdGateComponent>(gateUid).Flowing;
        });
        return (moved, flowing);
    }

    /// <summary>
    ///     Steps the inlet through temperatures on one gate.
    /// </summary>
    private async Task AssertPasses(EntityUid gateUid, params (float Temperature, bool Passes)[] steps)
    {
        foreach (var (temperature, passes) in steps)
        {
            var (moved, flowing) = await Run(gateUid, temperature);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(moved > 0f, Is.EqualTo(passes), $"At {temperature} K.");
                Assert.That(flowing, Is.EqualTo(passes), $"Its flow isn't what it shows at {temperature} K.");
            }
        }
    }

    private async Task Configure(EntityUid gateUid, Action<KsThresholdGateSystem, Entity<KsThresholdGateComponent>> configure)
    {
        var server = Pair.Server;
        await server.WaitPost(() => configure(server.System<KsThresholdGateSystem>(), (gateUid, server.EntMan.GetComponent<KsThresholdGateComponent>(gateUid))));
    }

    /// <summary>
    ///     Both modes set the same band, around <see cref="Target"/>, so they have to agree.
    /// </summary>
    [TestCase(KsThresholdGateTemperatureMode.Tolerance, false)]
    [TestCase(KsThresholdGateTemperatureMode.Tolerance, true)]
    [TestCase(KsThresholdGateTemperatureMode.Range, false)]
    [TestCase(KsThresholdGateTemperatureMode.Range, true)]
    public async Task OpenInsideItsBandOrOutsideWhenInverted(KsThresholdGateTemperatureMode mode, bool inverted)
    {
        const float halfWidth = 10f;
        var gateUid = await SpawnGate(enabled: true, inverted: inverted);
        await Configure(gateUid, (gateSystem, gate) =>
        {
            gateSystem.SetTemperatureMode(gate, mode);
            gateSystem.SetTolerance(gate, halfWidth);
            gateSystem.SetRange(gate, Target - halfWidth, Target + halfWidth);
        });

        await AssertPasses(gateUid,
            (Target - halfWidth - 1f, inverted),
            (Target - halfWidth + 1f, !inverted),
            (Target + halfWidth - 1f, !inverted),
            (Target + halfWidth + 1f, inverted));
    }

    [TestCase(false, true)]
    [TestCase(true, false)]
    public async Task StaysShutUnlessOnAndPowered(bool enabled, bool powered)
    {
        var gateUid = await SpawnGate(enabled, powered: powered);
        var (moved, _) = await Run(gateUid, Target);
        Assert.That(moved, Is.Zero);
    }

    [Test]
    public async Task OnlyFlowsOneWay()
    {
        var server = Pair.Server;
        var gateUid = await SpawnGate(enabled: true);

        await server.WaitAssertion(() =>
        {
            const float inletMoles = 1f;
            var (inlet, outlet) = ResetAir(gateUid, Target);
            inlet.Clear();
            inlet.Temperature = Target;
            inlet.SetMoles(Gas.Nitrogen, inletMoles);
            outlet.Clear();
            outlet.Temperature = Target;
            outlet.SetMoles(Gas.Nitrogen, 50f);

            // Shut by direction alone: the criteria would let this inlet through.
            Assert.That(KsSharedThresholdGateSystem.Passes(server.EntMan.GetComponent<KsThresholdGateComponent>(gateUid), Target, inlet.Pressure),
                "The gate is shut for another reason, so this proves nothing about direction.");

            Update(server.EntMan, gateUid);

            Assert.That(inlet.TotalMoles, Is.EqualTo(inletMoles), "Gas crossed the gate uphill.");
        });
    }

    /// <summary>
    ///     Vapor counts towards pressure but not towards gas moles, so an inlet holding only that used to give no valid
    ///         fraction, and lost it all.
    /// </summary>
    [Test]
    public async Task CarriesVaporWithNoGasAndLosesNone()
    {
        var server = Pair.Server;
        var gateUid = await SpawnGate(enabled: true);

        await server.WaitAssertion(() =>
        {
            const float vapor = 5f;
            var (inlet, outlet) = ResetAir(gateUid, Target);
            inlet.Clear();
            outlet.Clear();
            inlet.Temperature = Target;
            outlet.Temperature = Target;
            inlet.FluidCapable = true;
            outlet.FluidCapable = true;
            var key = new KsFluidReagentKey(EthanolReagent, null);
            inlet.Fluid = new KsFluidMixture();
            inlet.Fluid.SetAmount(key, new KsFluidAmount { Vapor = vapor });

            Update(server.EntMan, gateUid);

            float Vapor(GasMixture air) => air.Fluid != null && air.Fluid.TryGetAmount(key, out var amount) ? amount.Vapor : 0f;
            using (Assert.EnterMultipleScope())
            {
                Assert.That(Vapor(outlet), Is.GreaterThan(0f), "Vapor didn't cross the gate.");
                Assert.That(Vapor(inlet) + Vapor(outlet), Is.EqualTo(vapor).Within(0.001f), "Vapor was lost crossing the gate.");
            }
        });
    }

    [Test]
    public async Task IgnoresAModeThatDoesNotExist()
    {
        var server = Pair.Server;
        var gateUid = await SpawnGate(enabled: true);
        await Configure(gateUid, (gateSystem, gate) => gateSystem.SetTemperatureMode(gate, KsThresholdGateTemperatureMode.Range));
        await Configure(gateUid, (gateSystem, gate) => gateSystem.SetTemperatureMode(gate, (KsThresholdGateTemperatureMode)200));

        await server.WaitAssertion(() =>
        {
            Assert.That(server.EntMan.GetComponent<KsThresholdGateComponent>(gateUid).TemperatureMode, Is.EqualTo(KsThresholdGateTemperatureMode.Range), "An undefined mode replaced the one the gate had.");
        });
    }

    [Test]
    public async Task CannotBeTurnedOnOffItsPipes()
    {
        var server = Pair.Server;
        var gateUid = await SpawnGate(enabled: false);
        await server.WaitPost(() => server.System<SharedTransformSystem>().Unanchor(gateUid));
        await Configure(gateUid, (gateSystem, gate) => gateSystem.SetEnabled(gate, true));

        await server.WaitAssertion(() =>
        {
            Assert.That(server.EntMan.GetComponent<KsThresholdGateComponent>(gateUid).Enabled, Is.False);
        });
    }

    /// <summary>
    ///     These are read-only to VV, so <c>vvwrite</c> only lands through a registered path, which goes through the setter
    ///         and so gets clamped or refused. Each row is a path and a value its setter must not take as it is.
    /// </summary>
    [TestCase(nameof(KsThresholdGateComponent.Tolerance), "-5")]
    [TestCase(nameof(KsThresholdGateComponent.TargetTemperature), "9999999")]
    [TestCase(nameof(KsThresholdGateComponent.PressureThreshold), "Infinity")]
    [TestCase(nameof(KsThresholdGateComponent.RangeMinimum), "9999999")]
    [TestCase(nameof(KsThresholdGateComponent.RangeMaximum), "-5")]
    [TestCase(nameof(KsThresholdGateComponent.Criteria), "0")]
    [TestCase(nameof(KsThresholdGateComponent.TemperatureMode), "200")]
    public async Task VvWritesGoThroughTheSetters(string path, string written)
    {
        var server = Pair.Server;
        var gateUid = await SpawnGate(enabled: true);
        var consoleHost = server.ResolveDependency<Robust.Shared.Console.IConsoleHost>();
        var name = nameof(KsThresholdGateComponent).Replace("Component", string.Empty);

        await server.WaitPost(() => consoleHost.ExecuteCommand($"vvwrite /entity/{gateUid.Id}/{name}/{path} {written}"));

        await server.WaitAssertion(() =>
        {
            var gate = server.EntMan.GetComponent<KsThresholdGateComponent>(gateUid);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(gate.TargetTemperature, Is.InRange(gate.MinTemperature, gate.MaxTemperature), "vvwrite left the target out of bounds.");
                Assert.That(gate.Tolerance, Is.InRange(0f, gate.MaxTemperature), "vvwrite left the tolerance out of bounds.");
                Assert.That(gate.PressureThreshold, Is.InRange(gate.MinPressure, gate.MaxPressure), "vvwrite left the pressure out of bounds.");
                Assert.That(gate.RangeMinimum, Is.LessThanOrEqualTo(gate.RangeMaximum), "vvwrite left the range upside down.");
                Assert.That(gate.RangeMinimum, Is.InRange(gate.MinTemperature, gate.MaxTemperature));
                Assert.That(gate.RangeMaximum, Is.InRange(gate.MinTemperature, gate.MaxTemperature));
                Assert.That(KsSharedThresholdGateSystem.IsAllowed(gate, gate.Criteria), "vvwrite left criteria the gate doesn't allow.");
                Assert.That(Enum.IsDefined(gate.TemperatureMode), "vvwrite left an undefined mode.");
            }
        });
    }

    /// <summary>
    ///     A gate that is shut, however it is shut, holds its liquid back too.
    /// </summary>
    [TestCase(false, true, 0f)]
    [TestCase(true, false, 0f)]
    [TestCase(true, true, 500f)]
    public async Task ShutGateHoldsLiquidBack(bool enabled, bool powered, float inletTemperatureOffset)
    {
        var server = Pair.Server;
        var gateUid = await SpawnGate(enabled, powered: powered);

        await server.WaitAssertion(() =>
        {
            var (inlet, outlet) = ResetAir(gateUid, Target + inletTemperatureOffset);
            inlet.FluidCapable = true;
            outlet.FluidCapable = true;
            inlet.Fluid = new KsFluidMixture();
            inlet.Fluid.AddLiquid(new KsFluidReagentKey(WaterReagent, null), 500f);

            Update(server.EntMan, gateUid);

            Assert.That(outlet.Fluid?.LiquidUnits ?? 0f, Is.Zero, "Liquid crossed a gate that is shut.");
        });
    }

    /// <summary>
    ///     A single-purpose gate keeps the settings of the criterion it doesn't have, so a client can't change them.
    /// </summary>
    [Test]
    public async Task APressureGateTakesNoTemperatureSettingsAndTheOtherWayAround()
    {
        var server = Pair.Server;
        var pressureGate = await SpawnGateOf(PressureOnly);
        var temperatureGate = await SpawnGateOf(TemperatureOnly);
        var before = (Target: 0f, Tolerance: 0f, Pressure: 0f);
        await server.WaitAssertion(() =>
        {
            var pressureOnly = server.EntMan.GetComponent<KsThresholdGateComponent>(pressureGate);
            before = (pressureOnly.TargetTemperature, pressureOnly.Tolerance,
                server.EntMan.GetComponent<KsThresholdGateComponent>(temperatureGate).PressureThreshold);
        });

        await Configure(pressureGate, (gateSystem, gate) =>
        {
            gateSystem.SetTarget(gate, before.Target + 100f);
            gateSystem.SetTolerance(gate, before.Tolerance + 99f);
            gateSystem.SetRange(gate, 10f, 20f);
            gateSystem.SetTemperatureMode(gate, KsThresholdGateTemperatureMode.Range);
            gateSystem.SetTemperatureInverted(gate, true);
        });
        await Configure(temperatureGate, (gateSystem, gate) =>
        {
            gateSystem.SetPressure(gate, before.Pressure + 100f);
            gateSystem.SetPressureInverted(gate, true);
        });

        await server.WaitAssertion(() =>
        {
            var pressureOnly = server.EntMan.GetComponent<KsThresholdGateComponent>(pressureGate);
            var temperatureOnly = server.EntMan.GetComponent<KsThresholdGateComponent>(temperatureGate);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(pressureOnly.TargetTemperature, Is.EqualTo(before.Target), "A pressure gate took a temperature target.");
                Assert.That(pressureOnly.Tolerance, Is.EqualTo(before.Tolerance));
                Assert.That(pressureOnly.TemperatureMode, Is.EqualTo(KsThresholdGateTemperatureMode.Tolerance));
                Assert.That(pressureOnly.TemperatureInverted, Is.False);
                Assert.That(temperatureOnly.PressureThreshold, Is.EqualTo(before.Pressure), "A temperature gate took a pressure threshold.");
                Assert.That(temperatureOnly.PressureInverted, Is.False);
            }
        });
    }

    private const float PressureThreshold = 200f;

    /// <summary>
    ///     Steps the inlet through pressures, at a temperature that is inside the gate's band.
    /// </summary>
    private async Task<bool> OpensAt(EntityUid gateUid, float temperature, float pressure)
    {
        var server = Pair.Server;
        var moved = false;
        await server.WaitAssertion(() =>
        {
            var (inlet, outlet) = ResetAir(gateUid, temperature);
            // Moles for the pressure at this temperature, in the inlet's own volume.
            inlet.Clear();
            inlet.Temperature = temperature;
            inlet.AdjustMoles(Gas.Nitrogen, pressure * inlet.Volume / (Atmospherics.R * temperature));
            outlet.Clear();
            outlet.Temperature = temperature;
            Update(server.EntMan, gateUid);
            moved = outlet.TotalMoles > 0f;
        });
        return moved;
    }

    private async Task<EntityUid> SpawnGateOf(EntProtoId prototype)
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();
        EntityUid gateUid = default;
        await server.WaitPost(() =>
        {
            gateUid = server.EntMan.SpawnEntity(prototype, testMap.GridCoords);
            server.System<PowerReceiverSystem>().SetNeedsPower(gateUid, false);
            var gate = server.EntMan.GetComponent<KsThresholdGateComponent>(gateUid);
            var gateSystem = server.System<KsThresholdGateSystem>();
            gateSystem.SetTarget((gateUid, gate), Target);
            gateSystem.SetTolerance((gateUid, gate), 10f);
            gateSystem.SetPressure((gateUid, gate), PressureThreshold);
            gateSystem.SetEnabled((gateUid, gate), true);
        });
        await server.WaitRunTicks(5);
        return gateUid;
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task PressureModeOpensAtOrAboveItsThresholdOrBelowWhenInverted(bool inverted)
    {
        var gateUid = await SpawnGateOf(GatePrototype);
        // Far outside the temperature band: only the pressure may decide.
        await Configure(gateUid, (gateSystem, gate) =>
        {
            gateSystem.SetCriteria(gate, KsThresholdGateCriteria.Pressure);
            gateSystem.SetPressureInverted(gate, inverted);
        });

        const float hot = Target + 500f;
        Assert.That(await OpensAt(gateUid, hot, PressureThreshold + 20f), Is.EqualTo(!inverted), "Above the threshold.");
        Assert.That(await OpensAt(gateUid, hot, PressureThreshold - 20f), Is.EqualTo(inverted), "Below the threshold.");
    }

    [Test]
    public async Task BothOpensOnlyWhenBothPassAndEachCriterionInvertsOnItsOwn()
    {
        var gateUid = await SpawnGateOf(GatePrototype);
        await Configure(gateUid, (gateSystem, gate) => gateSystem.SetCriteria(gate, KsThresholdGateCriteria.Both));

        const float outside = Target + 500f;
        var inside = Target;
        var high = PressureThreshold + 20f;
        var low = PressureThreshold - 20f;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await OpensAt(gateUid, inside, high), Is.True, "Both pass.");
            Assert.That(await OpensAt(gateUid, outside, high), Is.False, "Temperature fails.");
            Assert.That(await OpensAt(gateUid, inside, low), Is.False, "Pressure fails.");
        }

        // Only the temperature flips: it now wants to be outside its band.
        await Configure(gateUid, (gateSystem, gate) => gateSystem.SetTemperatureInverted(gate, true));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(await OpensAt(gateUid, outside, high), Is.True, "Inverted temperature and high pressure.");
            Assert.That(await OpensAt(gateUid, inside, high), Is.False, "Inverted temperature, but inside its band.");
            Assert.That(await OpensAt(gateUid, outside, low), Is.False, "Pressure was not flipped.");
        }

        await Configure(gateUid, (gateSystem, gate) => gateSystem.SetPressureInverted(gate, true));
        Assert.That(await OpensAt(gateUid, outside, low), Is.True, "Both flipped.");
    }

    [Test]
    public async Task TemperatureModeIgnoresPressure()
    {
        var gateUid = await SpawnGateOf(GatePrototype);
        await Configure(gateUid, (gateSystem, gate) => gateSystem.SetPressureInverted(gate, true));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await OpensAt(gateUid, Target, PressureThreshold + 20f), Is.True);
            Assert.That(await OpensAt(gateUid, Target, PressureThreshold - 20f), Is.True);
        }
    }

    private static readonly EntProtoId TemperatureOnly = "KsThresholdGateTemperature";
    private static readonly EntProtoId TemperatureOnlyAlt1 = "KsThresholdGateTemperatureAlt1";
    private static readonly EntProtoId PressureOnly = "KsThresholdGatePressure";
    private static readonly EntProtoId PressureOnlyAlt2 = "KsThresholdGatePressureAlt2";

    private static IEnumerable<object[]> RefusedCriteria()
    {
        yield return [TemperatureOnly, KsThresholdGateCriteria.Pressure];
        yield return [TemperatureOnly, KsThresholdGateCriteria.Both];
        yield return [PressureOnly, KsThresholdGateCriteria.Temperature];
        yield return [PressureOnly, KsThresholdGateCriteria.Both];
        yield return [TemperatureOnlyAlt1, KsThresholdGateCriteria.Pressure];
        yield return [PressureOnlyAlt2, KsThresholdGateCriteria.Both];
    }

    [TestCaseSource(nameof(RefusedCriteria))]
    public async Task ARestrictedGateRefusesADisallowedCriteria(EntProtoId prototype, KsThresholdGateCriteria refused)
    {
        var server = Pair.Server;
        var gateUid = await SpawnGateOf(prototype);
        KsThresholdGateCriteria before = default;
        await server.WaitPost(() => before = server.EntMan.GetComponent<KsThresholdGateComponent>(gateUid).Criteria);
        await Configure(gateUid, (gateSystem, gate) => gateSystem.SetCriteria(gate, refused));

        await server.WaitAssertion(() =>
        {
            var gate = server.EntMan.GetComponent<KsThresholdGateComponent>(gateUid);
            Assert.That(gate.Criteria, Is.EqualTo(before), "The gate took a criterion it doesn't allow.");
            Assert.That(KsSharedThresholdGateSystem.IsAllowed(gate, gate.Criteria), "The gate starts on a criterion it doesn't allow.");
        });
    }

    [Test]
    public async Task AFullGateAllowsEveryCriteria()
    {
        var server = Pair.Server;
        var gateUid = await SpawnGateOf(GatePrototype);
        foreach (var criteria in Enum.GetValues<KsThresholdGateCriteria>())
        {
            await Configure(gateUid, (gateSystem, gate) => gateSystem.SetCriteria(gate, criteria));
            await server.WaitAssertion(() =>
                Assert.That(server.EntMan.GetComponent<KsThresholdGateComponent>(gateUid).Criteria, Is.EqualTo(criteria)));
        }
    }

    [Test]
    public async Task AnUndefinedCriteriaIsIgnored()
    {
        var server = Pair.Server;
        var gateUid = await SpawnGateOf(GatePrototype);
        await Configure(gateUid, (gateSystem, gate) => gateSystem.SetCriteria(gate, KsThresholdGateCriteria.Both));
        await Configure(gateUid, (gateSystem, gate) => gateSystem.SetCriteria(gate, (KsThresholdGateCriteria)200));
        await server.WaitAssertion(() =>
            Assert.That(server.EntMan.GetComponent<KsThresholdGateComponent>(gateUid).Criteria, Is.EqualTo(KsThresholdGateCriteria.Both), "An undefined criteria replaced the one the gate had."));
    }

    [Test]
    public async Task PressureThresholdIsClamped()
    {
        var server = Pair.Server;
        var gateUid = await SpawnGateOf(GatePrototype);
        await Configure(gateUid, (gateSystem, gate) => gateSystem.SetPressure(gate, float.MaxValue));
        await server.WaitAssertion(() =>
        {
            var gate = server.EntMan.GetComponent<KsThresholdGateComponent>(gateUid);
            Assert.That(gate.PressureThreshold, Is.EqualTo(gate.MaxPressure));
            Assert.That(gate.MinPressure, Is.EqualTo(0f), "Pressures start at nothing.");
        });

        foreach (var bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        {
            await Configure(gateUid, (gateSystem, gate) => gateSystem.SetPressure(gate, bad));
            await server.WaitAssertion(() =>
                Assert.That(server.EntMan.GetComponent<KsThresholdGateComponent>(gateUid).PressureThreshold, Is.EqualTo(server.EntMan.GetComponent<KsThresholdGateComponent>(gateUid).MaxPressure), $"{bad} was taken as a pressure."));
        }
    }

    /// <summary>
    ///     Maps still name the gate as it was called, and have to find it under its new name.
    /// </summary>
    [TestCase("KsTemperatureGate", "KsThresholdGate")]
    [TestCase("KsTemperatureGateAlt1", "KsThresholdGateAlt1")]
    [TestCase("KsTemperatureGateAlt2", "KsThresholdGateAlt2")]
    public async Task OldPrototypeIdsMigrate(string oldId, string newId)
    {
        var server = Pair.Server;
        await server.WaitAssertion(() =>
        {
            var ev = new Robust.Shared.Map.Events.BeforeEntityReadEvent();
            server.EntMan.EventBus.RaiseEvent(Robust.Shared.GameObjects.EventSource.Local, ev);

            ev.RenamedPrototypes.TryGetValue(oldId, out var renamed);
            Assert.That(renamed, Is.EqualTo(newId), "A map's old gate isn't renamed.");
            Assert.That(server.ProtoMan.HasIndex<EntityPrototype>(newId), "The migration points at nothing.");
            Assert.That(server.ProtoMan.HasIndex<EntityPrototype>(oldId), Is.False, "The old gate still exists beside the new one.");
        });
    }

    /// <summary>
    ///     Saved maps may still carry the old gate's component. It is ignored, so loading them neither errors nor
    ///         needs a stub; its settings are lost.
    /// </summary>
    [Test]
    public async Task TheOldGateComponentIsIgnored()
    {
        var server = Pair.Server;
        await server.WaitAssertion(() =>
        {
            var factory = server.EntMan.ComponentFactory;
            Assert.That(factory.IsIgnored("KsTemperatureGate"), "A saved old gate would fail to load.");
            Assert.That(factory.TryGetRegistration("KsTemperatureGate", out _), Is.False, "A stub of the old component exists.");
        });
    }

    [Test]
    public async Task LetsLiquidThroughAsAPassiveGateDoes()
    {
        var server = Pair.Server;
        var gateUid = await SpawnGate(enabled: true);

        await server.WaitAssertion(() =>
        {
            var (inlet, outlet) = ResetAir(gateUid, Target);
            inlet.FluidCapable = true;
            outlet.FluidCapable = true;
            inlet.Fluid = new KsFluidMixture();
            var key = new KsFluidReagentKey(WaterReagent, null);
            inlet.Fluid.AddLiquid(key, 500f);

            Update(server.EntMan, gateUid);

            Assert.That(outlet.Fluid, Is.Not.Null, "No liquid crossed the gate.");
            Assert.That(outlet.Fluid!.LiquidUnits, Is.GreaterThan(0f), "No liquid crossed the gate.");
        });
    }
}

/// <summary>
///     The gate's controls, from a client. Each is checked before the server has seen it, or after, as stated.
/// </summary>
[TestOf(typeof(KsSharedThresholdGateSystem))]
public sealed class KsThresholdGatePredictionTests : InteractionTest
{
    private static readonly EntProtoId GatePrototype = "KsThresholdGate";
    private static readonly EntProtoId TemperatureGatePrototype = "KsThresholdGateTemperature";

    private async Task OpenGate(EntProtoId? prototype = null)
    {
        await SpawnTarget(prototype ?? GatePrototype);
        await Server.WaitPost(() => SEntMan.System<PowerReceiverSystem>().SetNeedsPower(STarget!.Value, false));
        await RunTicks(5);
        await Activate();
        await RunTicks(5);
    }

    [Test]
    public async Task TogglingAndSettingThroughTheWindowArePredicted()
    {
        await OpenGate();
        var clientGateUid = CTarget!.Value;
        var clientGate = CEntMan.GetComponent<KsThresholdGateComponent>(clientGateUid);

        Assert.That(clientGate.Enabled, Is.False);
        await Client.WaitPost(() =>
        {
            Assert.That(CEntMan.System<SharedUserInterfaceSystem>().TryGetOpenUi(clientGateUid, KsThresholdGateUiKey.Key, out var boundUserInterface),
                "The gate's window didn't open.");
            boundUserInterface!.SendPredictedMessage(new KsThresholdGateToggleStatusMessage(true));
            boundUserInterface.SendPredictedMessage(new KsThresholdGateChangeTargetAndToleranceMessage(1000f, 25f));
        });

        // Only the client has run, so this can't be the server's state.
        await Client.WaitRunTicks(2);
        await Client.WaitAssertion(() =>
        {
            using (Assert.EnterMultipleScope())
            {
                Assert.That(clientGate.Enabled, "Turning the gate on wasn't predicted.");
                Assert.That(clientGate.TargetTemperature, Is.EqualTo(1000f), "Setting the target wasn't predicted.");
            }
        });

        await RunTicks(15);
        var serverGate = SEntMan.GetComponent<KsThresholdGateComponent>(STarget!.Value);
        await Server.WaitAssertion(() =>
        {
            using (Assert.EnterMultipleScope())
            {
                Assert.That(serverGate.Enabled, "The server never got the gate turned on.");
                Assert.That(serverGate.TargetTemperature, Is.EqualTo(1000f));
                Assert.That(serverGate.Tolerance, Is.EqualTo(25f));
            }
        });
        await Client.WaitAssertion(() => Assert.That(clientGate.Enabled, "The server's state took the prediction back."));
    }

    [Test]
    public async Task TargetIsClampedAtBothEnds()
    {
        await OpenGate();
        var serverGate = SEntMan.GetComponent<KsThresholdGateComponent>(STarget!.Value);

        await SendBui(KsThresholdGateUiKey.Key, new KsThresholdGateChangeTargetAndToleranceMessage(float.MaxValue, 10f));
        Assert.That(serverGate.TargetTemperature, Is.EqualTo(serverGate.MaxTemperature));

        await SendBui(KsThresholdGateUiKey.Key, new KsThresholdGateChangeTargetAndToleranceMessage(-float.MaxValue, 10f));
        Assert.That(serverGate.TargetTemperature, Is.EqualTo(serverGate.MinTemperature));
        Assert.That(serverGate.MinTemperature, Is.EqualTo(0f), "Temperatures start at nothing.");

        var kept = serverGate.TargetTemperature;
        foreach (var bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        {
            await SendBui(KsThresholdGateUiKey.Key, new KsThresholdGateChangeTargetAndToleranceMessage(bad, 10f));
            Assert.That(serverGate.TargetTemperature, Is.EqualTo(kept), $"{bad} was taken as a target.");
        }
    }

    [Test]
    public async Task ModeAndRangeChangesArePredictedAndRangeCannotInvert()
    {
        await OpenGate();
        var clientGate = CEntMan.GetComponent<KsThresholdGateComponent>(CTarget!.Value);

        await Client.WaitPost(() =>
        {
            Assert.That(CEntMan.System<SharedUserInterfaceSystem>().TryGetOpenUi(CTarget!.Value, KsThresholdGateUiKey.Key, out var boundUserInterface));
            boundUserInterface!.SendPredictedMessage(new KsThresholdGateChangeTemperatureModeMessage(KsThresholdGateTemperatureMode.Range));
            boundUserInterface.SendPredictedMessage(new KsThresholdGateChangeRangeMessage(500f, 200f));
        });

        await Client.WaitRunTicks(2);
        await Client.WaitAssertion(() =>
        {
            using (Assert.EnterMultipleScope())
            {
                Assert.That(clientGate.TemperatureMode, Is.EqualTo(KsThresholdGateTemperatureMode.Range), "Changing mode wasn't predicted.");
                Assert.That(clientGate.RangeMinimum, Is.EqualTo(200f), "Setting the range wasn't predicted, or its ends stayed swapped.");
                Assert.That(clientGate.RangeMaximum, Is.EqualTo(500f));
            }
        });

        await RunTicks(15);
        await Server.WaitAssertion(() =>
        {
            var serverGate = SEntMan.GetComponent<KsThresholdGateComponent>(STarget!.Value);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(serverGate.TemperatureMode, Is.EqualTo(KsThresholdGateTemperatureMode.Range));
                Assert.That(serverGate.RangeMinimum, Is.EqualTo(200f), "The server's range ends stayed swapped.");
                Assert.That(serverGate.RangeMaximum, Is.EqualTo(500f));
            }
        });
    }

    [Test]
    public async Task CriteriaAndInversionsArePredicted()
    {
        await OpenGate();
        var clientGate = CEntMan.GetComponent<KsThresholdGateComponent>(CTarget!.Value);

        await Client.WaitPost(() =>
        {
            Assert.That(CEntMan.System<SharedUserInterfaceSystem>().TryGetOpenUi(CTarget!.Value, KsThresholdGateUiKey.Key, out var boundUserInterface));
            boundUserInterface!.SendPredictedMessage(new KsThresholdGateChangeCriteriaMessage(KsThresholdGateCriteria.Both));
            boundUserInterface.SendPredictedMessage(new KsThresholdGateChangePressureMessage(250f));
            boundUserInterface.SendPredictedMessage(new KsThresholdGateSetTemperatureInvertedMessage(true));
            boundUserInterface.SendPredictedMessage(new KsThresholdGateSetPressureInvertedMessage(true));
        });

        await Client.WaitRunTicks(2);
        await Client.WaitAssertion(() =>
        {
            using (Assert.EnterMultipleScope())
            {
                Assert.That(clientGate.Criteria, Is.EqualTo(KsThresholdGateCriteria.Both), "The criteria change wasn't predicted.");
                Assert.That(clientGate.PressureThreshold, Is.EqualTo(250f));
                Assert.That(clientGate.TemperatureInverted);
                Assert.That(clientGate.PressureInverted);
            }
        });

        await RunTicks(15);
        await Server.WaitAssertion(() =>
        {
            var serverGate = SEntMan.GetComponent<KsThresholdGateComponent>(STarget!.Value);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(serverGate.Criteria, Is.EqualTo(KsThresholdGateCriteria.Both));
                Assert.That(serverGate.PressureThreshold, Is.EqualTo(250f));
                Assert.That(serverGate.TemperatureInverted);
                Assert.That(serverGate.PressureInverted);
            }
        });
    }

    /// <summary>
    ///     A modified client can send what its window doesn't offer, and the server has to refuse it.
    /// </summary>
    [Test]
    public async Task TheServerRefusesACriteriaTheGateDoesNotAllow()
    {
        await OpenGate(TemperatureGatePrototype);

        await SendBui(KsThresholdGateUiKey.Key, new KsThresholdGateChangeCriteriaMessage(KsThresholdGateCriteria.Pressure));
        await SendBui(KsThresholdGateUiKey.Key, new KsThresholdGateChangeCriteriaMessage(KsThresholdGateCriteria.Both));

        Assert.That(SEntMan.GetComponent<KsThresholdGateComponent>(STarget!.Value).Criteria, Is.EqualTo(KsThresholdGateCriteria.Temperature));
    }

    [Test]
    public async Task CannotBeUnanchoredWhileRunning()
    {
        await OpenGate();
        await SendBui(KsThresholdGateUiKey.Key, new KsThresholdGateToggleStatusMessage(true));

        await InteractUsing(Wrench);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.GetComponent<TransformComponent>(STarget!.Value).Anchored, "A running gate could be unwrenched."));

        await SendBui(KsThresholdGateUiKey.Key, new KsThresholdGateToggleStatusMessage(false));

        await InteractUsing(Wrench);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.GetComponent<TransformComponent>(STarget!.Value).Anchored, Is.False, "A gate that is off couldn't be unwrenched."));
    }
}
