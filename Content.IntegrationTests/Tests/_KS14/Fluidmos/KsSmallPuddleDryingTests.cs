#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Fluids.EntitySystems;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Fluidmos;
using Content.Shared._KS14.Fluidmos.Ice;
using Content.Shared._KS14.TileEffects;
using Content.Shared._KS14.TileEffects.Effects;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;
using Content.Shared.Fluids.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     A puddle that evaporates less than the 0.01u a solution stores in one step still dries at the rate the law gives:
///         what each step falls short by is carried to the next (<see cref="KsTileEffectCarryComponent"/>).
/// </summary>
[TestOf(typeof(BoilTileEffect))]
public sealed class KsSmallPuddleDryingTests : GameTest
{
    private static readonly ProtoId<ReagentPrototype> WaterReagent = "Water";
    private static readonly ReagentId WaterId = new(WaterReagent.Id, null);

    // Far more steps than any puddle here needs.
    private const int MaxSteps = 20000;

    private TestMapData _testMap = default!;
    private KsFluidReagentProperties _water = default!;
    private float _stepSeconds;

    /// <summary>
    ///     A puddle too small to lose 0.01u in a step dries, taking as long as its shrinking coverage of the tile gives, and
    ///         all of it becomes vapor, whose latent heat comes out of the puddle and the air.
    /// </summary>
    [Test]
    public async Task SmallPuddleDriesInTheTimeTheRateGives()
    {
        await SetUpDryRoom();
        await Pair.Server.WaitAssertion(() =>
        {
            const float volume = 0.2f;
            var (puddleUid, solution) = SpillWater(volume, Atmospherics.T20C);
            Assert.That(Rate(volume, Atmospherics.T20C) * _stepSeconds, Is.LessThan(FixedPoint2.Epsilon.Float()), "The puddle isn't small enough to be stuck.");

            var expectedSeconds = DryingSeconds(solution.Volume);
            var (steps, vapor, heatLost) = DryOut(puddleUid, solution, Atmospherics.T20C);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(solution.Volume, Is.EqualTo(FixedPoint2.Zero), "The puddle never dried.");
                Assert.That(steps * _stepSeconds, Is.EqualTo(expectedSeconds).Within(2f).Percent, "The puddle didn't dry in the time the rate gives.");
                Assert.That(vapor, Is.EqualTo(volume * _water.MolesPerUnit).Within(0.1f).Percent, "The water didn't all become vapor.");
                Assert.That(heatLost, Is.EqualTo(volume * _water.LatentHeat).Within(5f).Percent, "The latent heat wasn't paid once.");
            }
        });
    }

    /// <summary>
    ///     A puddle that covers its tile loses more than 0.01u a step, and dries at the same rate as the law too.
    /// </summary>
    [Test]
    public async Task LargePuddleKeepsItsRate()
    {
        await SetUpDryRoom();
        await Pair.Server.WaitAssertion(() =>
        {
            var volume = KsFluidmos.PuddleReferenceVolume * 2f;
            var (puddleUid, solution) = SpillWater(volume, Atmospherics.T20C);
            const int steps = 40;
            for (var i = 0; i < steps; i++)
                Step(puddleUid, solution, Atmospherics.T20C);

            Assert.That(volume - (float)solution.Volume, Is.EqualTo(Rate(volume, Atmospherics.T20C) * _stepSeconds * steps).Within(0.5f).Percent,
                "A tile-covering puddle doesn't dry at the rate the law gives.");
        });
    }

    /// <summary>
    ///     Above its boiling point, a small puddle has too little excess heat to boil off 0.01u. It evaporates instead.
    /// </summary>
    [Test]
    public async Task SmallPuddleAboveItsBoilingPointDries()
    {
        await SetUpDryRoom();
        await Pair.Server.WaitAssertion(() =>
        {
            const float volume = 0.1f;
            var temperature = _water.BoilingPoint + 5f;
            var (puddleUid, solution) = SpillWater(volume, temperature);
            var (_, vapor, _) = DryOut(puddleUid, solution, temperature);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(solution.Volume, Is.EqualTo(FixedPoint2.Zero), "The puddle never dried.");
                Assert.That(vapor, Is.EqualTo(volume * _water.MolesPerUnit).Within(0.1f).Percent, "The water didn't all become vapor.");
            }
        });
    }

    public enum Stop
    {
        SaturatedAir,
        ColdPuddle,
        AllMoppedUp,
        SomeMoppedUp,
    }

    /// <summary>
    ///     What is carried is dropped once the puddle stops evaporating or the reagent is gone, and otherwise kept.
    /// </summary>
    [TestCase(Stop.SaturatedAir, false)]
    [TestCase(Stop.ColdPuddle, false)]
    [TestCase(Stop.AllMoppedUp, false)]
    [TestCase(Stop.SomeMoppedUp, true)]
    public async Task CarryIsDroppedWhenEvaporationStops(Stop stop, bool kept)
    {
        await SetUpDryRoom();
        await Pair.Server.WaitAssertion(() =>
        {
            var tileEffectSystem = Pair.Server.System<KsTileEffectSystem>();
            var (puddleUid, solution) = SpillWater(0.2f, Atmospherics.T20C);
            Step(puddleUid, solution, Atmospherics.T20C);
            var carryComponent = Pair.Server.EntMan.GetComponent<KsTileEffectCarryComponent>(puddleUid);
            Assert.That(carryComponent.CarriedUnits.GetValueOrDefault(WaterId), Is.GreaterThan(0f), "Nothing was carried, so this proves nothing.");

            // Just over the vapor pressure of the puddle at the air's temperature, or at the freezing point for a cold one.
            var saturatedAt = stop == Stop.ColdPuddle ? _water.MeltingPoint : Atmospherics.T20C;
            if (stop is Stop.SaturatedAir or Stop.ColdPuddle)
            {
                var air = TileAir();
                var saturationPressure = KsPhaseMath.SaturationPressure(_water.VaporizationEntropy, _water.BoilingPoint, saturatedAt);
                air.SetMoles(Gas.WaterVapor, 1.01f * saturationPressure * air.Volume / (Atmospherics.R * air.Temperature));
                solution.Temperature = saturatedAt;
            }
            else
            {
                solution.RemoveReagent(WaterId, stop == Stop.AllMoppedUp ? solution.Volume : solution.Volume / 2);
            }

            tileEffectSystem.TryUpdateTileEffects(puddleUid, _testMap.Tile, solution, scale: _stepSeconds);
            Assert.That(carryComponent.CarriedUnits.ContainsKey(WaterId), Is.EqualTo(kept));
        });
    }

    /// <summary>
    ///     Left alone in a room, a small puddle dries and is gone, without its evaporation freezing it.
    /// </summary>
    [Test]
    public async Task SmallPuddleLeftInARoomIsGone()
    {
        await SetUpDryRoom();
        var puddleUid = EntityUid.Invalid;
        var limitSeconds = 0f;
        await Pair.Server.WaitAssertion(() =>
        {
            (puddleUid, var solution) = SpillWater(0.2f, Atmospherics.T20C);
            // Longer than in always dry air: its own vapor and the cooling slow it.
            limitSeconds = 2f * DryingSeconds(solution.Volume);
        });

        var frozen = false;
        for (var seconds = 0f; seconds < limitSeconds && !Pair.Server.EntMan.Deleted(puddleUid); seconds += 1f)
        {
            await Pair.Server.WaitRunTicks(Pair.Server.Timing.TickRate);
            await Pair.Server.WaitPost(() => frozen |= Pair.Server.EntMan.AllComponents<KsIceSheetComponent>().Any());
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Pair.Server.EntMan.Deleted(puddleUid), "The puddle never dried.");
            Assert.That(frozen, Is.False, "The puddle froze itself by evaporating.");
        }
    }

    private async Task SetUpDryRoom()
    {
        var server = Pair.Server;
        _testMap = await Pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var mixture = new GasMixture(Atmospherics.CellVolume) { Temperature = Atmospherics.T20C };
            mixture.SetMoles(Gas.Oxygen, Atmospherics.OxygenMolesStandard);
            mixture.SetMoles(Gas.Nitrogen, Atmospherics.NitrogenMolesStandard);
            server.System<AtmosphereSystem>().SetMapAtmosphere(_testMap.MapUid, space: false, mixture);
            server.EntMan.EnsureComponent<GridAtmosphereComponent>(_testMap.Grid.Owner);

            Assert.That(server.System<KsFluidmosPropertiesSystem>().TryGetProperties(WaterReagent, out var water));
            _water = water!;
            _stepSeconds = (float)server.CfgMan.GetCVar(KsCCVars.AtmosPuddleTileEffectInterval);
        });
        await server.WaitRunTicks(30);
    }

    /// <summary>
    ///     Units a second a puddle this big loses into dry air.
    /// </summary>
    private float Rate(float volume, float temperature)
    {
        var saturationPressure = KsPhaseMath.SaturationPressure(_water.VaporizationEntropy, _water.BoilingPoint, temperature);
        var flux = KsPhaseMath.HertzKnudsenFlux(KsFluidmos.PuddleHertzKnudsenAlpha, saturationPressure, _water.InverseSqrtTwoPiMR, temperature);
        return flux * MathF.Min(1f, volume / KsFluidmos.PuddleReferenceVolume) / _water.MolesPerUnit;
    }

    /// <summary>
    ///     How long a room-temperature puddle takes to dry: it loses the least a solution can at a time, each at the rate for
    ///         what is left.
    /// </summary>
    private float DryingSeconds(FixedPoint2 volume)
    {
        var seconds = 0f;
        for (var left = volume; left > FixedPoint2.Zero; left -= FixedPoint2.Epsilon)
            seconds += FixedPoint2.Epsilon.Float() / Rate((float)left, Atmospherics.T20C);

        return seconds;
    }

    private GasMixture TileAir()
        => Pair.Server.System<AtmosphereSystem>().GetTileMixture(_testMap.Grid.Owner, null, _testMap.Tile.GridIndices, excite: true)!;

    private (EntityUid PuddleUid, Solution Solution) SpillWater(float volume, float temperature)
    {
        var entityManager = Pair.Server.EntMan;
        var spilled = new Solution(WaterReagent.Id, FixedPoint2.New(volume)) { Temperature = temperature };
        Assert.That(entityManager.System<PuddleSystem>().TrySpillAt(_testMap.Tile, spilled, out var puddleUid, sound: false, tileReact: false), "Puddle failed to spill.");

        var puddleComponent = entityManager.GetComponent<PuddleComponent>(puddleUid);
        Assert.That(entityManager.System<SharedSolutionContainerSystem>()
            .ResolveSolution(puddleUid, puddleComponent.SolutionName, ref puddleComponent.Solution, out var solution));
        return (puddleUid, solution!);
    }

    /// <summary>
    ///     Steps until the puddle is dry, adding up the vapor it gave off and the heat it and the air lost.
    /// </summary>
    private (int Steps, float Vapor, float HeatLost) DryOut(EntityUid puddleUid, Solution solution, float temperature)
    {
        var steps = 0;
        var vapor = 0f;
        var heatLost = 0f;
        while (solution.Volume > FixedPoint2.Zero && steps < MaxSteps)
        {
            var (stepVapor, stepHeatLost) = Step(puddleUid, solution, temperature);
            vapor += stepVapor;
            heatLost += stepHeatLost;
            steps++;
        }

        return (steps, vapor, heatLost);
    }

    /// <summary>
    ///     One step from dry room air and a puddle at <paramref name="temperature"/>, as if both had recovered since the last.
    /// </summary>
    private (float Vapor, float HeatLost) Step(EntityUid puddleUid, Solution solution, float temperature)
    {
        var air = TileAir();
        air.SetMoles(Gas.WaterVapor, 0f);
        air.Temperature = Atmospherics.T20C;
        solution.Temperature = temperature;

        var volumeBefore = solution.Volume;
        var heatBefore = Heat(air, solution);
        Pair.Server.System<KsTileEffectSystem>().TryUpdateTileEffects(puddleUid, _testMap.Tile, solution, scale: _stepSeconds);

        Assert.That(float.IsFinite(solution.Temperature) && solution.Temperature > 0f, $"The puddle's temperature became {solution.Temperature}.");
        if (solution.Volume == volumeBefore)
        {
            Assert.That(air.GetMoles(Gas.WaterVapor), Is.Zero, "What was carried gave off vapor before it was spent.");
            Assert.That(solution.Temperature, Is.EqualTo(temperature), "What was carried took heat before it was spent.");
            return (0f, 0f);
        }

        return (air.GetMoles(Gas.WaterVapor), heatBefore - Heat(air, solution));
    }

    private float Heat(GasMixture air, Solution solution)
    {
        return Pair.Server.System<AtmosphereSystem>().GetHeatCapacity(air, applyScaling: true) * air.Temperature +
               solution.GetHeatCapacity(Pair.Server.ProtoMan) * solution.Temperature;
    }
}
