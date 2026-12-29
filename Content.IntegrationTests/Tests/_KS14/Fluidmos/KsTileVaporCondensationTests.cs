#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Fluidmos;
using Content.Server._KS14.Fluidmos.Vapor;
using Content.Server.Fluids.EntitySystems;
using Content.Server.Atmos.Reactions;
using Content.Shared._KS14.CCVar;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Reactions;
using Content.Shared.Chemistry.Components;
using Content.Shared.FixedPoint;
using Content.Shared.Maps;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using GridEntity = Robust.Shared.GameObjects.Entity<Content.Shared.Atmos.Components.GridAtmosphereComponent, Content.Shared.Atmos.Components.GasTileOverlayComponent, Robust.Shared.Map.Components.MapGridComponent, Robust.Shared.GameObjects.TransformComponent>;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     Vapor past saturation leaves tile air for the tile's puddle: when and where it does, and when it stops.
/// </summary>
[TestOf(typeof(KsTileVaporCondensationSystem))]
public sealed class KsTileVaporCondensationTests : KsTileVaporCondensationTestBase
{
    private static readonly ProtoId<ContentTileDefinition> Lattice = "Lattice";
    // Not static: the YAML linter looks those up on the client too, which has no gas reactions.
    private readonly ProtoId<GasReactionPrototype> _waterCondensation = "KsCondensationWaterVapor";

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
                AddUnits(room, indices, Oil, 1f);
                AddUnits(room, indices, BloodyOil, 1f);
            }
        });

        await CycleAndSpill(room, 1500);
        await Pair.Server.WaitAssertion(() =>
        {
            const float added = RoomSize * RoomSize;
            using (Assert.EnterMultipleScope())
            {
                foreach (var key in new[] { Oil, BloodyOil })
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
                AddUnits(room, indices, Oil, 100f);
            }

            const float added = 100f * RoomSize * RoomSize;
            var perUnit = 1d / Properties(Oil).MolesPerUnit;
            Cycle(room, 1);
            var expected = Inside().Sum(indices => KsTileCondensation.GetCondensingMoles(Properties(Oil), Air(room, indices), Moles(Air(room, indices), Oil), 4f * Atmosphere.RealAtmosTime()));
            Cycle(room, 3);
            Assert.That(Total(room, Oil) * perUnit, Is.EqualTo(added).Within(0.01), "What waits to condense left the air already.");

            var puddles = 0;
            for (var i = 0; puddles < RoomSize * RoomSize && i < 100; i++)
            {
                CondenseWaiting(ticks: 1);
                Assert.That(Puddles(room), Has.Length.InRange(puddles + 1, puddles + perTick), "A tick made too many puddles, or none.");
                puddles = Puddles(room).Length;
                Assert.That(Total(room, Oil) * perUnit + PuddleUnits(room, Oil), Is.EqualTo(added).Within(0.01), "Condensing made or lost some.");
            }

            Assert.That(puddles, Is.EqualTo(RoomSize * RoomSize));
            Assert.That(PuddleUnits(room, Oil) / perUnit, Is.EqualTo(expected).Within(10).Percent, "Tiles that waited didn't condense for the time they did.");

            // Neither a tile nor a grid that goes in the meantime may break it.
            Cycle(room, 1);
            Maps.SetTile((room.Owner, room.Comp3), Corner, Tile.Empty);
            CondenseWaiting();
            Cycle(room, 1);
            server.EntMan.DeleteEntity(room.Owner);
            CondenseWaiting();
        });
    }

    /// <summary>
    ///     As fixgridatmos does. The old tiles still have their air, which nothing drains anymore.
    /// </summary>
    [Test]
    public async Task TilesThatAtmosReplacedAreLetGo()
    {
        var room = await CreateRoom();
        await Pair.Server.WaitAssertion(() =>
        {
            foreach (var indices in Inside())
            {
                AddUnits(room, indices, Oil, 100f);
            }

            Cycle(room, 1);
            Assert.That(Awake(room), Is.GreaterThan(0), "precondition: the cloud is awake");
            Atmosphere.RebuildGridAtmosphere((room.Owner, room.Comp1, room.Comp3));
            Assert.That(Total(room, Oil), Is.Zero, "precondition: the new tiles have fresh air");
            CycleAndCondense(room, 60);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(Awake(room), Is.Zero, "Tiles that are gone stay awake.");
                Assert.That(Puddles(room), Is.Empty, "The air of tiles that are gone condensed.");
            }
        });
    }

    [Test]
    public async Task SwitchedOffVaporStopsCondensing()
    {
        var server = Pair.Server;
        // Put back to what it was after the test, which switches it itself: ticks in between would let the tiles condense.
        await OverrideCVar(Side.Server, KsCCVars.AtmosTileVapor, true);
        var room = await CreateRoom();
        await server.WaitAssertion(() =>
        {
            foreach (var indices in Inside())
            {
                AddUnits(room, indices, Oil, 100f);
            }

            Cycle(room, 20);
            server.CfgMan.SetCVar(KsCCVars.AtmosTileVapor, false);
            var before = Total(room, Oil);
            CondenseWaiting();
            Assert.That(Total(room, Oil), Is.EqualTo(before), "Vapor that waited condensed after it was switched off.");
        });
    }

    [Test]
    public async Task VaporWakesAgainAfterItsComponentIsRemoved()
    {
        var entityManager = Pair.Server.EntMan;
        var room = await CreateRoom();
        await Pair.Server.WaitAssertion(() =>
        {
            AddUnits(room, Corner, Oil, 100f);
            Cycle(room, 1);
            Assert.That(entityManager.RemoveComponent<KsTileVaporComponent>(room.Owner), "precondition: the grid keeps track of its vapor");
            Atmosphere.KsWakeAllTileVapor();
            Assert.That(Awake(room), Is.GreaterThan(0), "The vapor is frozen for good.");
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
                AddUnits(room, indices, Oil, minimumUnits * 0.8f);
            }
        });

        await CycleAndSpill(room, 50);
        await server.WaitAssertion(() =>
        {
            Assert.That(Puddles(room), Is.Empty, "A cloud too thin to see left puddles.");
            Assert.That(Awake(room), Is.Zero, "The thin cloud keeps its tiles awake.");
            var spilled = new Solution(Solvent.Prototype, FixedPoint2.New(5f)) { Temperature = Air(room, Corner).Temperature };
            Assert.That(server.System<PuddleSystem>().TrySpillAt(new EntityCoordinates(room.Owner, 0.5f, 0.5f), spilled, out _, sound: false));
        });

        await CycleAndSpill(room, 1500);
        await server.WaitAssertion(() =>
        {
            Assert.That(Puddles(room), Has.Length.EqualTo(1), "A cloud too thin to see left puddles.");
            // More than its own tile ever held.
            Assert.That(PuddleUnits(room, Oil), Is.GreaterThan(minimumUnits), "The puddle drew in no vapor from around it.");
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
                Add(room, indices, Solvent, 0.9f * SaturationMoles(Solvent, Air(room, indices).Temperature));
            }

            Cycle(room, 60);
            Assert.That(Awake(room) + room.Comp1.ActiveTilesCount, Is.Zero, "The cloud never settled, so this shows nothing.");
            var before = Total(room, Solvent);
            CycleAndCondense(room, 20);
            Assert.That(Total(room, Solvent), Is.EqualTo(before), "Air short of saturation condensed.");

            foreach (var indices in Inside())
            {
                Atmosphere.GetGridTileMixture(room.Owner, indices, excite: false)!.Temperature -= 20f;
            }

            RunPassAlone(room, 20, wake: false);
            CondenseWaiting();
            Assert.That(Total(room, Solvent), Is.LessThan(before), "A settled cloud whose air cooled never condensed.");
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
                Add(room, indices, Solvent, 0.9f * SaturationMoles(Solvent, Air(room, indices).Temperature));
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
            Air(room, Corner).Multiply(0.02f);

            var spilled = new Solution(Solvent.Prototype, FixedPoint2.New(added)) { Temperature = 440f };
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
                    Air(room, Corner).Temperature -= 60f;

                before = Total(room, Solvent);
                CycleAndCondense(room, 1);
                condensed |= Total(room, Solvent) < before - 0.0001d;
            });
            await Pair.RunTicksSync((int)MathF.Ceiling(Atmosphere.RealAtmosTime() / (float)server.Timing.TickPeriod.TotalSeconds));
        }

        await server.WaitAssertion(() =>
        {
            Assert.That(condensed, "Nothing condensed, so this shows nothing.");
            var vapor = Total(room, Solvent);
            Assert.That(vapor, Is.GreaterThan(0d), "Nothing boiled, so this shows nothing.");
            Assert.That(vapor / Properties(Solvent).MolesPerUnit + PuddleUnits(room, Solvent), Is.EqualTo(added).Within(0.1d), "Boiling and condensing made or lost some.");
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
            var tile = room.Comp1.Tiles[Corner];
            var air = tile.Air!;
            // The one atmos uses: a copy from a prototype reload has no dependencies.
            var reaction = Atmosphere.GasReactions.Single(prototype => prototype.ID == _waterCondensation);
            AddUnits(room, Corner, Oil, 100f);
            air.AdjustMoles(Gas.WaterVapor, 100f);
            Assert.That(Condensation.TryQueue(room.Owner, Corner, air, 5), "The same air doesn't condense over a floor either, so this shows nothing.");
            Assert.That(reaction.React(air, tile, Atmosphere, heatScale: 1f), Is.EqualTo(ReactionResult.Reacting), "Nor does steam.");

            // Taken away while they wait, too.
            var other = lattice ? new Tile(server.ProtoMan.Index(Lattice).TileId) : Tile.Empty;
            Maps.SetTile((room.Owner, room.Comp3), Corner, other);
            var before = Moles(air, Oil);
            CondenseWaiting();
            using (Assert.EnterMultipleScope())
            {
                Assert.That(Moles(air, Oil), Is.EqualTo(before), "Vapor condensed over space, which would lose it.");
                Assert.That(air.GetMoles(Gas.WaterVapor), Is.EqualTo(100f), "Steam condensed over space, which would lose it.");
                Assert.That(Condensation.TryQueue(room.Owner, Corner, air, 5), Is.False);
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
            var air = Air(room, Corner);
            Add(room, Corner, Solvent, 0.9f * SaturationMoles(Solvent, air.Temperature));
            AddUnits(room, Corner, Oil, 100f);
            var solvent = Moles(air, Solvent);
            var oil = Moles(air, Oil);
            CycleAndCondense(room, 20);
            Assert.That(Moles(air, Oil), Is.LessThan(oil));
            Assert.That(Moles(air, Solvent), Is.EqualTo(solvent), "A solvent condensed short of its saturation.");
        });
    }
}
