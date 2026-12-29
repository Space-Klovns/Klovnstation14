#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Fluidmos;
using Content.Server._KS14.Fluidmos.Vapor;
using Content.Server.Fluids.EntitySystems;
using Content.Server.Atmos.Reactions;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Atmos.Reactions;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;
using Content.Shared.Fluids.Components;
using Content.Shared.Maps;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using GridEntity = Robust.Shared.GameObjects.Entity<Content.Shared.Atmos.Components.GridAtmosphereComponent, Content.Shared.Atmos.Components.GasTileOverlayComponent, Robust.Shared.Map.Components.MapGridComponent, Robust.Shared.GameObjects.TransformComponent>;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     Vapor past saturation leaves tile air for the tile's puddle: how fast, how much, with what heat, and when it stops.
/// </summary>
[TestOf(typeof(KsTileVaporCondensationSystem))]
public sealed class KsTileVaporCondensationTests : KsTileVaporTestBase
{
    [TestPrototypes]
    private const string Reagents = @"
# Nearly all of it condenses at room temperature.
- type: reagent
  id: KsTestCondensingOil
  name: reagent-name-water
  desc: reagent-desc-water
  physicalDesc: reagent-physical-desc-nondescript
  boilingPoint: 650
  fluidmos:
    molarMass: 100
    latentHeat: 200

- type: reagent
  id: KsTestCondensingOtherOil
  parent: KsTestCondensingOil

# Its puddles dry up.
- type: reagent
  id: KsTestCondensingDryingOil
  parent: KsTestCondensingOil
  evaporationSpeed: 0.1

# Air at room temperature holds some of it, and a puddle of it boils when hot.
- type: reagent
  id: KsTestCondensingSolvent
  name: reagent-name-water
  desc: reagent-desc-water
  physicalDesc: reagent-physical-desc-nondescript
  boilingPoint: 450
  fluidmos:
    molarMass: 50
    latentHeat: 300
  tileEffects:
  - !type:BoilTileEffect
    vapor: true
";

    private readonly KsFluidReagentKey _oil = new("KsTestCondensingOil", null);
    private readonly KsFluidReagentKey _solvent = new("KsTestCondensingSolvent", null);
    private readonly KsFluidReagentKey _otherOil = new("KsTestCondensingOtherOil", null);
    private readonly KsFluidReagentKey _dryingOil = new("KsTestCondensingDryingOil", null);
    private readonly KsFluidReagentKey _bloodyOil = KsFluidReagentKey.From(new ReagentId("KsTestCondensingOil", [new DnaData { DNA = "ACGT" }]));
    private readonly Vector2i _corner = new(0, 0);

    private static readonly ProtoId<ContentTileDefinition> Lattice = "Lattice";
    private static readonly ProtoId<GasReactionPrototype> WaterCondensation = "KsCondensationWaterVapor";

    private KsTileVaporCondensationSystem Condensation => Pair.Server.System<KsTileVaporCondensationSystem>();

    private KsFluidReagentProperties Properties(KsFluidReagentKey key)
    {
        Assert.That(Pair.Server.System<KsFluidmosPropertiesSystem>().TryGetProperties(key.Prototype, out var properties));
        return properties!;
    }

    private float Units(GasMixture? air, KsFluidReagentKey key)
    {
        return Moles(air, key) / Properties(key).MolesPerUnit;
    }

    private float SaturationMoles(KsFluidReagentKey key, float temperature)
    {
        var properties = Properties(key);
        return KsPhaseMath.SaturationPressure(properties.VaporizationEntropy, properties.BoilingPoint, temperature) *
               Atmospherics.CellVolume / (Atmospherics.R * temperature);
    }

    private Entity<PuddleComponent>[] Puddles(GridEntity room)
    {
        return Pair.Server.System<PuddleSystem>().TryGetCachedGridPuddles(room.Owner, out var puddles) ? puddles.Values.ToArray() : [];
    }

    private double PuddleUnits(GridEntity room, KsFluidReagentKey key)
    {
        return Puddles(room).Sum(puddle => puddle.Comp.Solution is { } solution ? (double)(float)solution.Comp.Solution.GetReagentQuantity(key.ToReagentId()) : 0d);
    }

    /// <summary>
    ///     Runs atmos and lets what condensed spill in between.
    /// </summary>
    private async Task CycleAndSpill(GridEntity room, int cycles)
    {
        for (var i = 0; i < cycles; i += 5)
        {
            await Pair.Server.WaitPost(() => Cycle(room, 5));
            await Pair.RunTicksSync(1);
        }
    }

    /// <summary>
    ///     <see cref="KsTileVaporTestBase.Cycle"/>, with what is to condense doing so right after each.
    /// </summary>
    private void CycleAndCondense(GridEntity room, int cycles)
    {
        for (var i = 0; i < cycles; i++)
        {
            Cycle(room, 1);
            CondenseWaiting();
        }
    }

    /// <summary>
    ///     A tick of condensing, or enough of them for every tile of a room.
    /// </summary>
    private void CondenseWaiting(int ticks = RoomSize * RoomSize)
    {
        for (var i = 0; i < ticks; i++)
        {
            Pair.Server.System<KsTileCondensationSystem>().Update(0f);
        }
    }

    private void AddUnits(GridEntity room, Vector2i indices, KsFluidReagentKey key, float units)
    {
        Add(room, indices, key, units * Properties(key).MolesPerUnit);
    }

    /// <summary>
    ///     Less than the flux takes 0.01u of in one turn: rounded down each time, it would hang in the air for good.
    /// </summary>
    [Test]
    public async Task OilRainsOutToTheLastDropAndKeepsItsData()
    {
        // Nothing may fade away here.
        await OverrideCVar(Side.Server, KsCCVars.AtmosTileVaporTraceSeconds, 0f);
        var room = await CreateRoom();
        await Pair.Server.WaitPost(() =>
        {
            foreach (var indices in Inside())
            {
                AddUnits(room, indices, _oil, 1f);
                AddUnits(room, indices, _bloodyOil, 1f);
            }
        });

        await CycleAndSpill(room, 1500);
        await Pair.Server.WaitAssertion(() =>
        {
            const float added = RoomSize * RoomSize;
            using (Assert.EnterMultipleScope())
            {
                foreach (var key in new[] { _oil, _bloodyOil })
                {
                    var airUnits = Total(room, key) / Properties(key).MolesPerUnit;
                    Assert.That(airUnits + PuddleUnits(room, key), Is.EqualTo(added).Within(0.01d), $"Condensing made or lost some of {key}.");
                    Assert.That(airUnits / added, Is.LessThan(0.1d), $"Most of {key} is still in the air.");
                }

                Assert.That(Puddles(room), Has.Length.EqualTo(RoomSize * RoomSize), "Not every tile got one puddle.");
                Assert.That(Awake(room), Is.Zero, "The tiles stay awake with nothing left to condense.");
            }
        });
    }

    /// <summary>
    ///     A little of it too, where a turn comes to about the least a puddle can take.
    /// </summary>
    [Test]
    public async Task VaporCondensesAtTheRateOfLinkedGasWhateverTheInterval([Values(0f, 6f)] float interval, [Values(100f, 4f)] float units)
    {
        await OverrideCVar(Side.Server, KsCCVars.AtmosTileVaporCondenseInterval, interval);
        var room = await CreateRoom(size: 1);
        await Pair.Server.WaitAssertion(() =>
        {
            // Hundredths of a unit are rounded at random.
            Pair.Server.ResolveDependency<IRobustRandom>().SetSeed(1);
            AddUnits(room, _corner, _oil, units);
            var air = Air(room, _corner);
            var expectedMoles = 0f;
            var before = Moles(air, _oil);
            const int cycles = 400;
            for (var i = 0; i < cycles; i++)
            {
                expectedMoles += KsTileCondensation.GetCondensingMoles(Properties(_oil), air, Moles(air, _oil), Atmosphere.RealAtmosTime());
                CycleAndCondense(room, 1);
            }

            // At worst each cycle is off by half a hundredth, either way. That adds up as its root.
            var rounding = 3f * 0.005f * MathF.Sqrt(cycles) * Properties(_oil).MolesPerUnit;
            Assert.That(before - Moles(air, _oil), Is.EqualTo(expectedMoles).Within(expectedMoles * 0.05f + rounding), "Vapor doesn't condense at the stated rate.");
        });
    }

    [Test]
    public async Task CondensingWarmsTheAirByItsLatentHeatAndNoFurtherThanTheDewPoint()
    {
        var room = await CreateRoom(size: 1);
        await Pair.Server.WaitAssertion(() =>
        {
            var properties = Properties(_oil);
            AddUnits(room, _corner, _oil, 100f);
            var air = Air(room, _corner);
            var temperature = air.Temperature;
            var units = Units(air, _oil);
            Assert.That(Condensation.Condense(air, seconds: 3f), Is.Not.Null);
            Assert.That(Atmosphere.GetHeatCapacity(air, applyScaling: true) * (air.Temperature - temperature),
                Is.EqualTo((units - Units(air, _oil)) * properties.LatentHeat).Within(1).Percent, "The air didn't warm by the latent heat.");
        });
    }

    /// <summary>
    ///     Air of only vapor has little to take up heat with, and a turn this long would condense a lot of it. Two reagents
    ///         warm the same air.
    /// </summary>
    [Test]
    public async Task CondensingWarmsTheAirNoFurtherThanTheDewPoint([Values] bool two)
    {
        var room = await CreateRoom(size: 1);
        await Pair.Server.WaitAssertion(() =>
        {
            var properties = Properties(_oil);
            var air = Air(room, _corner);
            air.Clear();
            air.Temperature = 285f;
            AddUnits(room, _corner, _oil, 100f);
            var dewPoint = KsPhaseMath.BoilingPointAt(properties.VaporizationEntropy, properties.BoilingPoint, air.Pressure);
            if (two)
                AddUnits(room, _corner, _otherOil, 100f);

            Assert.That(Condensation.Condense(air, seconds: 60f), Is.Not.Null);
            Assert.That(air.Temperature, Is.GreaterThan(285f).And.LessThanOrEqualTo(dewPoint + 0.1f), "Condensing heated the air past where it can condense.");
        });
    }

    [Test]
    public async Task WhatLeavesTheAirIsWhatThePuddleGets()
    {
        var room = await CreateRoom(size: 1);
        await Pair.Server.WaitAssertion(() =>
        {
            var air = Air(room, _corner);
            AddUnits(room, _corner, _oil, 100f);
            for (var seconds = 1f; seconds < 30f; seconds += 0.5f)
            {
                var before = Units(air, _oil);
                var liquid = Condensation.Condense(air, seconds);
                Assert.That((float)(liquid?.Volume ?? FixedPoint2.Zero), Is.EqualTo(before - Units(air, _oil)).Within(0.001f), "Rounding made or lost some.");
            }
        });
    }

    /// <summary>
    ///     Two people's blood is one reagent to the air, though it is kept apart.
    /// </summary>
    [Test]
    public async Task ReagentsThatDifferOnlyInDataCondenseByAllThereIsOfThem()
    {
        var room = await CreateRoom(size: 1);
        await Pair.Server.WaitAssertion(() =>
        {
            var air = Air(room, _corner);
            Atmosphere.GetGridTileMixture(room.Owner, _corner, excite: false)!.Temperature = 420f;
            var saturation = SaturationMoles(_oil, air.Temperature);
            Add(room, _corner, _oil, saturation * 0.8f);
            Assert.That(Condensation.Condense(air, seconds: 30f), Is.Null, "It is past saturation alone, so this shows nothing.");
            Add(room, _corner, _bloodyOil, saturation * 0.8f);
            var liquid = Condensation.Condense(air, seconds: 30f);
            Assert.That(liquid, Is.Not.Null, "Each data was held to a saturation of its own.");
            Assert.That(liquid!.Contents, Has.Count.EqualTo(2), "Only one of the two condensed.");
        });
    }

    /// <summary>
    ///     A puddle that dries does so at a fixed rate, and what dries is gone. Drops that can't keep up with that would use the
    ///         vapor up one by one.
    /// </summary>
    [Test]
    public async Task ThinFumesOfWhatDriesFasterThanItCondensesStayInTheAir()
    {
        var server = Pair.Server;
        await OverrideCVar(Side.Server, KsCCVars.AtmosTileVaporTraceSeconds, 0f);
        var room = await CreateRoom(size: 1);
        var before = 0d;
        await server.WaitPost(() =>
        {
            // As much as condenses exactly as fast as it dries.
            var properties = Properties(_dryingOil);
            var dryingMoles = (float)server.ProtoMan.Index(_dryingOil.Prototype).EvaporationSpeed * properties.MolesPerUnit;
            var perUnit = KsTileCondensation.GetCondensingMoles(properties, Air(room, _corner), properties.MolesPerUnit, seconds: 1f);
            AddUnits(room, _corner, _dryingOil, dryingMoles / perUnit);
            before = Total(room, _dryingOil);
        });

        // A second at a time, as puddles dry.
        for (var i = 0; i < 40; i++)
        {
            await server.WaitPost(() => Cycle(room, (int)MathF.Ceiling(1f / Atmosphere.RealAtmosTime())));
            await Pair.RunTicksSync(server.Timing.TickRate);
        }

        await server.WaitAssertion(() =>
        {
            Assert.That(Puddles(room), Is.Empty, "Drops come and dry up again.");
            Assert.That(Total(room, _dryingOil), Is.EqualTo(before).Within(0.1).Percent, "Fumes are used up by drops that dry.");
            AddUnits(room, _corner, _dryingOil, 1000f);
            Assert.That(Condensation.TryQueue(room.Owner, _corner, Air(room, _corner), 5), "Not even a thick cloud of it condenses, so this shows nothing.");
        });
    }

    /// <summary>
    ///     Making puddles is slow, so only a few a tick. The others wait, and what they have to condense is in their air until
    ///         then: a save, a split or a deletion in between finds it there.
    /// </summary>
    [Test]
    public async Task ABigCloudCondensesAFewTilesATickAndLosesNothing()
    {
        const int perTick = 4;
        var server = Pair.Server;
        await OverrideCVar(Side.Server, KsCCVars.AtmosTileCondensationTilesPerTick, perTick);
        await OverrideCVar(Side.Server, KsCCVars.AtmosTileVaporCondenseInterval, 0f);
        var room = await CreateRoom();
        await server.WaitAssertion(() =>
        {
            foreach (var indices in Inside())
            {
                AddUnits(room, indices, _oil, 100f);
            }

            const float added = 100f * RoomSize * RoomSize;
            var perUnit = 1d / Properties(_oil).MolesPerUnit;
            Cycle(room, 1);
            var expected = Inside().Sum(indices => KsTileCondensation.GetCondensingMoles(Properties(_oil), Air(room, indices), Moles(Air(room, indices), _oil), 4f * Atmosphere.RealAtmosTime()));
            Cycle(room, 3);
            Assert.That(Total(room, _oil) * perUnit, Is.EqualTo(added).Within(0.01), "What waits to condense left the air already.");

            var puddles = 0;
            for (var i = 0; puddles < RoomSize * RoomSize && i < 100; i++)
            {
                CondenseWaiting(ticks: 1);
                Assert.That(Puddles(room), Has.Length.InRange(puddles + 1, puddles + perTick), "A tick made too many puddles, or none.");
                puddles = Puddles(room).Length;
                Assert.That(Total(room, _oil) * perUnit + PuddleUnits(room, _oil), Is.EqualTo(added).Within(0.01), "Condensing made or lost some.");
            }

            Assert.That(puddles, Is.EqualTo(RoomSize * RoomSize));
            Assert.That(PuddleUnits(room, _oil) / perUnit, Is.EqualTo(expected).Within(10).Percent, "Tiles that waited didn't condense for the time they did.");

            // Neither a tile nor a grid that goes in the meantime may break it.
            Cycle(room, 1);
            Maps.SetTile((room.Owner, room.Comp3), _corner, Tile.Empty);
            CondenseWaiting();
            Cycle(room, 1);
            server.EntMan.DeleteEntity(room.Owner);
            CondenseWaiting();
        });
    }

    /// <summary>
    ///     A cloud too thin for puddles of its own on every tile. It gathers where there is one.
    /// </summary>
    [Test]
    public async Task AThinCloudOnlyCondensesIntoAPuddleThatIsThere()
    {
        var server = Pair.Server;
        var minimumUnits = server.CfgMan.GetCVar(KsCCVars.AtmosTileVaporCondenseMinimumUnits);
        var room = await CreateRoom();
        await server.WaitPost(() =>
        {
            foreach (var indices in Inside())
            {
                AddUnits(room, indices, _oil, minimumUnits * 0.8f);
            }
        });

        await CycleAndSpill(room, 50);
        await server.WaitAssertion(() =>
        {
            Assert.That(Puddles(room), Is.Empty, "A cloud too thin to see left puddles.");
            Assert.That(Awake(room), Is.Zero, "The thin cloud keeps its tiles awake.");
            var spilled = new Solution(_solvent.Prototype, FixedPoint2.New(5f)) { Temperature = Air(room, _corner).Temperature };
            Assert.That(server.System<PuddleSystem>().TrySpillAt(new EntityCoordinates(room.Owner, 0.5f, 0.5f), spilled, out _, sound: false));
        });

        await CycleAndSpill(room, 1500);
        await server.WaitAssertion(() =>
        {
            Assert.That(Puddles(room), Has.Length.EqualTo(1), "A cloud too thin to see left puddles.");
            // More than its own tile ever held.
            Assert.That(PuddleUnits(room, _oil), Is.GreaterThan(minimumUnits), "The puddle drew in no vapor from around it.");
        });
    }

    /// <summary>
    ///     A puddle, a radiator or a planet's night may cool air without atmos noticing.
    /// </summary>
    [Test]
    public async Task ASettledCloudCondensesOnceItsAirCools()
    {
        var room = await CreateRoom();
        await Pair.Server.WaitAssertion(() =>
        {
            foreach (var indices in Inside())
            {
                Add(room, indices, _solvent, 0.9f * SaturationMoles(_solvent, Air(room, indices).Temperature));
            }

            Cycle(room, 60);
            Assert.That(Awake(room) + room.Comp1.ActiveTilesCount, Is.Zero, "The cloud never settled, so this shows nothing.");
            var before = Total(room, _solvent);
            CycleAndCondense(room, 20);
            Assert.That(Total(room, _solvent), Is.EqualTo(before), "Air short of saturation condensed.");

            foreach (var indices in Inside())
            {
                Atmosphere.GetGridTileMixture(room.Owner, indices, excite: false)!.Temperature -= 20f;
            }

            RunPassAlone(room, 20, wake: false);
            CondenseWaiting();
            Assert.That(Total(room, _solvent), Is.LessThan(before), "A settled cloud whose air cooled never condensed.");
            Assert.That(room.Comp1.ActiveTilesCount, Is.GreaterThan(0), "Condensing warmed the air without atmos noticing.");
        });
    }

    [Test]
    public async Task ASettledCloudCostsNoMemory()
    {
        var room = await CreateRoom();
        await Pair.Server.WaitAssertion(() =>
        {
            foreach (var indices in Inside())
            {
                Add(room, indices, _solvent, 0.9f * SaturationMoles(_solvent, Air(room, indices).Temperature));
            }

            Cycle(room, 60);
            Assert.That(Awake(room), Is.Zero);
            RunPassAlone(room, 20, wake: false);
            var start = GC.GetAllocatedBytesForCurrentThread();
            RunPassAlone(room, 100, wake: false);
            Assert.That(GC.GetAllocatedBytesForCurrentThread() - start, Is.Zero, "Checking a settled cloud allocates.");
        });
    }

    /// <summary>
    ///     A puddle boils until its air is full, and then that air cools, but not the puddle. The heat has to end up even, and the
    ///         two to leave each other alone then.
    /// </summary>
    [Test]
    public async Task ABoilingPuddleAndItsVaporSettle()
    {
        var server = Pair.Server;
        await OverrideCVar(Side.Server, KsCCVars.AtmosTileVaporTraceSeconds, 0f);
        // Every cycle, or the puddle would have warmed the air again first.
        await OverrideCVar(Side.Server, KsCCVars.AtmosTileVaporCondenseInterval, 0f);
        var room = await CreateRoom(size: 1);
        const float added = 60f;
        await server.WaitPost(() =>
        {
            // Thin air, in which it boils far below its boiling point.
            Air(room, _corner).Multiply(0.02f);

            var spilled = new Solution(_solvent.Prototype, FixedPoint2.New(added)) { Temperature = 440f };
            Assert.That(server.System<PuddleSystem>().TrySpillAt(new EntityCoordinates(room.Owner, 0.5f, 0.5f), spilled, out _, sound: false));
        });

        // Ticks enough for the puddle to go through many of its own updates.
        var condensed = false;
        const int cycles = 400;
        for (var i = 0; i < cycles; i++)
        {
            var before = 0d;
            await server.WaitPost(() =>
            {
                if (i == cycles / 2)
                    Air(room, _corner).Temperature -= 60f;

                before = Total(room, _solvent);
                CycleAndCondense(room, 1);
                condensed |= Total(room, _solvent) < before - 0.0001d;
            });
            await Pair.RunTicksSync((int)MathF.Ceiling(Atmosphere.RealAtmosTime() / (float)server.Timing.TickPeriod.TotalSeconds));
        }

        await server.WaitAssertion(() =>
        {
            Assert.That(condensed, "Nothing condensed, so this shows nothing.");
            var vapor = Total(room, _solvent);
            Assert.That(vapor, Is.GreaterThan(0d), "Nothing boiled, so this shows nothing.");
            Assert.That(vapor / Properties(_solvent).MolesPerUnit + PuddleUnits(room, _solvent), Is.EqualTo(added).Within(0.1d), "Boiling and condensing made or lost some.");
            Assert.That(Awake(room), Is.Zero, "The puddle and the air keep trading vapor.");
        });
    }

    /// <summary>
    ///     Neither unlinked vapor nor linked gas. A spill falls through a lattice.
    /// </summary>
    [Test]
    public async Task NothingCondensesWhereNoPuddleCanLie([Values] bool lattice)
    {
        var server = Pair.Server;
        var room = await CreateRoom();
        await server.WaitAssertion(() =>
        {
            var tile = room.Comp1.Tiles[_corner];
            var air = tile.Air!;
            var reaction = server.ProtoMan.Index(WaterCondensation);
            AddUnits(room, _corner, _oil, 100f);
            air.AdjustMoles(Gas.WaterVapor, 100f);
            Assert.That(Condensation.TryQueue(room.Owner, _corner, air, 5), "The same air doesn't condense over a floor either, so this shows nothing.");
            Assert.That(reaction.React(air, tile, Atmosphere, heatScale: 1f), Is.EqualTo(ReactionResult.Reacting), "Nor does steam.");

            // Taken away while they wait, too.
            var other = lattice ? new Tile(server.ProtoMan.Index(Lattice).TileId) : Tile.Empty;
            Maps.SetTile((room.Owner, room.Comp3), _corner, other);
            var before = Moles(air, _oil);
            CondenseWaiting();
            using (Assert.EnterMultipleScope())
            {
                Assert.That(Moles(air, _oil), Is.EqualTo(before), "Vapor condensed over space, which would lose it.");
                Assert.That(air.GetMoles(Gas.WaterVapor), Is.EqualTo(100f), "Steam condensed over space, which would lose it.");
                Assert.That(Condensation.TryQueue(room.Owner, _corner, air, 5), Is.False);
                Assert.That(reaction.React(air, tile, Atmosphere, heatScale: 1f), Is.EqualTo(ReactionResult.NoReaction));
            }
        });
    }

    /// <summary>
    ///     Puddles boil each reagent by its own curve, so air has to condense each by its own too.
    /// </summary>
    [Test]
    public async Task ASolventShortOfSaturationStaysInTheAirWhateverRainsOutBesideIt()
    {
        var room = await CreateRoom(size: 1);
        await Pair.Server.WaitAssertion(() =>
        {
            var air = Air(room, _corner);
            Add(room, _corner, _solvent, 0.9f * SaturationMoles(_solvent, air.Temperature));
            AddUnits(room, _corner, _oil, 100f);
            var solvent = Moles(air, _solvent);
            var oil = Moles(air, _oil);
            CycleAndCondense(room, 20);
            Assert.That(Moles(air, _oil), Is.LessThan(oil));
            Assert.That(Moles(air, _solvent), Is.EqualTo(solvent), "A solvent condensed short of its saturation.");
        });
    }
}
