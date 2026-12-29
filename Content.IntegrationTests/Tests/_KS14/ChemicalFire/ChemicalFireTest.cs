using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.IntegrationTests.Tests.Helpers;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Decals;
using Content.Server.Fluids.EntitySystems;
using Content.Shared._KS14.Atmos.ChemicalFire;
using Content.Shared._KS14.Decals;
using Content.Shared._KS14.Sparks;
using Content.Shared._KS14.TileEffects.Effects;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Decals;
using Content.Shared.FixedPoint;
using Content.Shared.Fluids;
using Robust.Shared;
using Content.Shared.Fluids.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._KS14.ChemicalFire;

/// <summary>
///     Behaviour of chemfires: how long they last, how they share a tile, what they do to whatever is
///         standing in them, and how they answer an extinguisher.
/// </summary>
/// <remarks>
///     Everything here runs on prototypes defined by the fixture rather than the shipped ones, so tuning a
///         real chemfire cannot quietly change what these tests mean. The test fires deliberately carry no
///         gas consumer, no ignition effects and <c>heatPower: 0</c>, leaving the tile events as the only
///         thing that could set the flammable in <see cref="TestChemicalFireIgnitesFlammableOnItsTile"/>
///         alight.
/// </remarks>
[TestFixture]
[TestOf(typeof(SharedChemicalFireSystem))]
public sealed class ChemicalFireTest : GameTest
{
    // These tests reload prototypes and spawn test maps, so clean the pooled pair before it can be reused.
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
# Burns as thermite does: a chemfire on its puddle, refreshed by every tile effect update, at the default duration.
- type: reagent
  id: KsTestChemicalFireFuel
  name: reagent-name-water
  desc: reagent-desc-water
  physicalDesc: reagent-physical-desc-translucent
  tileEffects:
  - !type:ChemicalFireTileEffect
    id: KsTestChemicalFire
    removed: 0.1

# Has no tile effects, so a puddle of it has no tile effect updates.
- type: reagent
  id: KsTestChemicalFireInert
  name: reagent-name-water
  desc: reagent-desc-water
  physicalDesc: reagent-physical-desc-translucent

- type: entity
  parent: BaseChemicalFire
  id: KsTestChemicalFire
  components:
  - type: ChemicalFire
    color: '#FF9030'
    duration: 10
    temperature: 1500
    exposedVolume: 50
    heatPower: 0

# Same connection key rules as its parent, just short enough to watch expire.
- type: entity
  parent: KsTestChemicalFire
  id: KsTestChemicalFireBrief
  components:
  - type: ChemicalFire
    duration: 1

# A distinct prototype id, so it takes a distinct connection key and stacks.
- type: entity
  parent: KsTestChemicalFire
  id: KsTestChemicalFireStacking
  components:
  - type: ChemicalFire
    color: '#50D0FF'

# A distinct prototype that deliberately claims the base fire's key, so it must replace rather than stack.
- type: entity
  parent: KsTestChemicalFire
  id: KsTestChemicalFireSharedKey
  components:
  - type: ChemicalFire
    color: '#B040FF'
    connectionKey: KsTestChemicalFire

- type: entity
  parent: KsTestChemicalFire
  id: KsTestChemicalFireGasFed
  components:
  - type: ChemicalFire
    color: '#B040FF'
  - type: ChemicalFireGasConsumer
    gases:
      Plasma: 0.5

# Combines the gas requirement above with thermite's own spawn-on-init spark, so a sustain check against it
#     exercises the exact hazard the template singleton's construction has to avoid.
- type: entity
  parent: KsTestChemicalFireGasFed
  id: KsTestChemicalFireGasFedSparking
  components:
  - type: SparkOnTrigger
  - type: TriggerOnSpawn

- type: entity
  id: KsTestFlammable
  name: test flammable
  components:
  - type: Physics
    bodyType: Dynamic
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeCircle
          radius: 0.25
        hard: false
        layer:
        - MidImpassable
        mask:
        - MidImpassable
  # FlammableSystem pushes fire state onto the appearance whenever fire stacks change.
  - type: Appearance
  - type: Flammable
    fireSpread: false
    canResistFire: false
    damage:
      types:
        Heat: 1
";

    private const string FireProto = "KsTestChemicalFire";
    private const string BriefFireProto = "KsTestChemicalFireBrief";
    private const string StackingFireProto = "KsTestChemicalFireStacking";
    private const string SharedKeyFireProto = "KsTestChemicalFireSharedKey";
    private const string GasFedFireProto = "KsTestChemicalFireGasFed";
    private const string GasFedSparkingFireProto = "KsTestChemicalFireGasFedSparking";
    private const string FlammableProto = "KsTestFlammable";

    private const string WaterReagent = "Water";

    private static readonly Vector2i FireTile = Vector2i.Zero;

    // Deliberately NOT static: it only exists in the test YAML above, and the YAML linter validates static ids.
    private readonly ProtoId<ReagentPrototype> _fuelReagent = "KsTestChemicalFireFuel";
    private readonly ProtoId<ReagentPrototype> _inertReagent = "KsTestChemicalFireInert";

    /// <summary>One second of simulation, which every duration here is a whole multiple of.</summary>
    private const int TicksPerSecond = 30;

    #region Duration

    /// <summary>
    ///     A puddle's chemfire is the same fire for as long as the puddle keeps it lit: it never runs out between the
    ///         updates that refresh it, and so never goes out and relights.
    /// </summary>
    /// <param name="ticksIntoSchedule">
    ///     Ticks waited before spilling. Puddles update on a half-second schedule shared by all of them, so this moves
    ///         the spill to every point in it. Spilled just before an update, the puddle's first update came early,
    ///         and the fire it lit ran out on the tick the next one was due.
    /// </param>
    [Test]
    public async Task TestPuddleKeepsOneFireLit([Range(0, TicksPerSecond / 2 - 1)] int ticksIntoSchedule)
    {
        var server = Pair.Server;
        var entityManager = server.EntMan;
        var chemicalFireSystem = entityManager.System<SharedChemicalFireSystem>();
        var testMap = await Pair.CreateTestMap();
        var gridUid = testMap.Grid.Owner;

        await server.WaitRunTicks(ticksIntoSchedule);

        await server.WaitAssertion(() =>
        {
            var fuel = new Solution(_fuelReagent.Id, FixedPoint2.New(20));
            Assert.That(entityManager.System<PuddleSystem>().TrySpillAt(testMap.Tile, fuel, out _, sound: false, tileReact: false));
        });

        await server.WaitRunTicks(TicksPerSecond);

        EntityUid fireUid = default;
        await server.WaitAssertion(() =>
        {
            Assert.That(chemicalFireSystem.TryGetChemicalFire((gridUid, null), FireTile, FireProto, out var fire), "The puddle did not light.");
            fireUid = fire.Owner;
        });

        var changedOnTick = -1;
        for (var tick = 0; tick < TicksPerSecond * 4 && changedOnTick < 0; tick++)
        {
            await server.WaitRunTicks(1);

            var currentTick = tick;
            await server.WaitPost(() =>
            {
                if (!chemicalFireSystem.TryGetChemicalFire((gridUid, null), FireTile, FireProto, out var fire) ||
                    fire.Owner != fireUid ||
                    entityManager.IsQueuedForDeletion(fire.Owner))
                    changedOnTick = currentTick;
            });
        }

        Assert.That(changedOnTick, Is.EqualTo(-1), $"The puddle's fire went out, or was replaced, {changedOnTick} ticks in.");
    }

    /// <summary>
    ///     Fuel poured into a puddle that has lain there without any burns from then on, not for the time the puddle lay
    ///         there before it.
    /// </summary>
    [Test]
    public async Task TestFuelPouredIntoAnOldPuddleBurnsFromThenOn()
    {
        const int secondsBefore = 20;
        const int secondsAfter = 2;

        var server = Pair.Server;
        var entityManager = server.EntMan;
        var puddleSystem = entityManager.System<PuddleSystem>();
        var testMap = await Pair.CreateTestMap();

        // Little enough for the puddle not to spread.
        var fuelPoured = FixedPoint2.New(5);
        var puddleUid = EntityUid.Invalid;
        await server.WaitAssertion(() =>
        {
            var inert = new Solution(_inertReagent.Id, FixedPoint2.New(5));
            Assert.That(puddleSystem.TrySpillAt(testMap.Tile, inert, out puddleUid, sound: false, tileReact: false));
        });

        await server.WaitRunTicks(TicksPerSecond * secondsBefore);

        await server.WaitAssertion(() =>
        {
            var fuel = new Solution(_fuelReagent.Id, fuelPoured);
            Assert.That(puddleSystem.TrySpillAt(testMap.Tile, fuel, out var filledUid, sound: false, tileReact: false));
            Assert.That(filledUid, Is.EqualTo(puddleUid), "The fuel did not go into the puddle that was there.");
        });

        await server.WaitRunTicks(TicksPerSecond * secondsAfter);

        await server.WaitAssertion(() =>
        {
            var burnRate = server.ProtoMan.Index(_fuelReagent).KsTileEffects.OfType<ChemicalFireTileEffect>().Single().Removed;
            var solution = entityManager.GetComponent<PuddleComponent>(puddleUid).Solution!.Value.Comp.Solution;
            var burnt = (float)(fuelPoured - solution.GetTotalPrototypeQuantity(_fuelReagent));

            Assert.That(burnt, Is.GreaterThan(0f), "The fuel did not burn at all.");
            Assert.That(burnt, Is.LessThanOrEqualTo(burnRate * secondsAfter + 0.01f), "The fuel burnt for the puddle's past too.");
        });
    }

    [Test]
    public async Task TestChemicalFireRespectsItsPrototypeDuration()
    {
        var pair = Pair;
        var server = pair.Server;

        var entityManager = server.EntMan;
        var chemicalFireSystem = entityManager.System<SharedChemicalFireSystem>();

        var testMap = await pair.CreateTestMap();
        var gridUid = testMap.Grid.Owner;

        Entity<ChemicalFireComponent>? briefFire = null;
        Entity<ChemicalFireComponent>? longFire = null;

        await server.WaitAssertion(() =>
        {
            // Stacks rather than replaces, so the long fire is a control for the brief one expiring.
            briefFire = chemicalFireSystem.SpawnChemicalFire(BriefFireProto, (gridUid, null), FireTile);
            longFire = chemicalFireSystem.SpawnChemicalFire(StackingFireProto, (gridUid, null), FireTile);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(briefFire, Is.Not.Null, "One-second chemfire failed to spawn.");
                Assert.That(longFire, Is.Not.Null, "Ten-second chemfire failed to spawn.");
            }
        });

        await server.WaitRunTicks(TicksPerSecond / 2);

        await server.WaitAssertion(() =>
        {
            Assert.That(entityManager.EntityExists(briefFire!.Value.Owner),
                "One-second chemfire died within half a second.");
        });

        await server.WaitRunTicks(TicksPerSecond);

        await server.WaitAssertion(() =>
        {
            using (Assert.EnterMultipleScope())
            {
                Assert.That(entityManager.EntityExists(briefFire!.Value.Owner), Is.False,
                    "One-second chemfire was still alive after a second and a half.");

                Assert.That(entityManager.EntityExists(longFire!.Value.Owner),
                    "Ten-second chemfire expired early.");
            }
        });
    }

    /// <summary>
    ///     The client runs ahead of the last server state, so it can reach a fire's EndTime before the server's refresh of
    ///         it arrives. It leaves ending a networked fire to the server rather than hiding it until the next state, which
    ///         made burning puddles blink.
    /// </summary>
    [Test]
    public async Task TestClientLeavesEndingAServerFireToTheServer()
    {
        const int predictedAheadTicks = 6;
        const int refreshMarginTicks = 2;

        var server = Pair.Server;
        var client = Pair.Client;
        var testMap = await Pair.CreateTestMap();
        var gridUid = testMap.Grid.Owner;
        var serverTiming = server.ResolveDependency<IGameTiming>();
        EntityUid serverFire = default;

        // The client well ahead of the server, past the margin the server refreshes the fire by.
        await OverrideCVar(Side.Client, CVars.NetPredictTickBias, predictedAheadTicks);

        await server.WaitPost(() =>
        {
            serverFire = server.EntMan.System<SharedChemicalFireSystem>().SpawnChemicalFire(FireProto, (gridUid, null), FireTile)!.Value.Owner;
        });
        await Pair.RunTicksSync(5);
        var clientFire = ToClientUid(serverFire);

        // Kept alive the way a burning puddle keeps its fire: pushed a little past now every tick.
        var hiddenTicks = 0;
        for (var i = 0; i < 40; i++)
        {
            await server.WaitPost(() =>
            {
                var fire = server.EntMan.GetComponent<ChemicalFireComponent>(serverFire);
                fire.EndTime = serverTiming.CurTime + serverTiming.TickPeriod * refreshMarginTicks;
                server.EntMan.Dirty(serverFire, fire);
            });
            await Pair.RunTicksSync(1);
            await client.WaitPost(() =>
            {
                if (client.EntMan.GetComponent<TransformComponent>(clientFire).MapID == MapId.Nullspace)
                    hiddenTicks++;
            });
        }

        Assert.That(hiddenTicks, Is.Zero, "The client hid a fire the server kept burning.");
        await server.WaitAssertion(() => Assert.That(server.EntMan.EntityExists(serverFire), "The server let the fire go out."));
    }

    [Test]
    public async Task TestChemicalFireDurationCanBeOverridden()
    {
        var pair = Pair;
        var server = pair.Server;

        var entityManager = server.EntMan;
        var chemicalFireSystem = entityManager.System<SharedChemicalFireSystem>();

        var testMap = await pair.CreateTestMap();
        var gridUid = testMap.Grid.Owner;

        Entity<ChemicalFireComponent>? fire = null;

        await server.WaitAssertion(() =>
        {
            // The prototype says ten seconds; the caller says one.
            fire = chemicalFireSystem.SpawnChemicalFire(FireProto, (gridUid, null), FireTile, TimeSpan.FromSeconds(1));

            Assert.That(fire, Is.Not.Null, "Chemfire failed to spawn.");
            Assert.That(fire!.Value.Comp.Duration, Is.EqualTo(TimeSpan.FromSeconds(1)),
                "Duration override did not reach the chemfire.");
        });

        await server.WaitRunTicks(TicksPerSecond / 2);

        await server.WaitAssertion(() =>
        {
            Assert.That(entityManager.EntityExists(fire!.Value.Owner),
                "Chemfire died before its overridden duration was up.");
        });

        await server.WaitRunTicks(TicksPerSecond);

        await server.WaitAssertion(() =>
        {
            Assert.That(entityManager.EntityExists(fire!.Value.Owner), Is.False,
                "Chemfire outlived its overridden duration, so the prototype's ten seconds won.");
        });
    }

    /// <summary>
    ///     Re-applying a chemfire restarts it rather than adding a second one, which is the whole reason
    ///         placing one is an "ensure" rather than a spawn.
    /// </summary>
    [Test]
    public async Task TestReapplyingChemicalFireRefreshesItInPlace()
    {
        var pair = Pair;
        var server = pair.Server;

        var entityManager = server.EntMan;
        var chemicalFireSystem = entityManager.System<SharedChemicalFireSystem>();

        var testMap = await pair.CreateTestMap();
        var gridUid = testMap.Grid.Owner;

        Entity<ChemicalFireComponent>? fire = null;
        var endTimeBefore = TimeSpan.Zero;

        await server.WaitAssertion(() =>
        {
            fire = chemicalFireSystem.SpawnChemicalFire(FireProto, (gridUid, null), FireTile);
            Assert.That(fire, Is.Not.Null, "Chemfire failed to spawn.");

            endTimeBefore = fire!.Value.Comp.EndTime;
        });

        await server.WaitRunTicks(TicksPerSecond);

        await server.WaitAssertion(() =>
        {
            var refreshedFire = chemicalFireSystem.SpawnChemicalFire(FireProto, (gridUid, null), FireTile);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(refreshedFire?.Owner, Is.EqualTo(fire!.Value.Owner),
                    "Re-applying the same chemfire made a second entity instead of refreshing the first.");

                Assert.That(fire!.Value.Comp.EndTime, Is.GreaterThan(endTimeBefore),
                    "Re-applying the same chemfire did not restart its lifetime.");

                Assert.That(GetTileFireCount(chemicalFireSystem, gridUid), Is.EqualTo(1),
                    "Tile holds more than one chemfire after the same one was applied twice.");
            }
        });
    }

    /// <summary>
    ///     A chemfire put out this tick is on its way out, though it still holds the tile: lighting the tile again lights
    ///         a new one, rather than the one that is going.
    /// </summary>
    [Test]
    public async Task TestFireLitOnTheTickAnotherWentOutStays()
    {
        var server = Pair.Server;
        var chemicalFireSystem = server.EntMan.System<SharedChemicalFireSystem>();
        var testMap = await Pair.CreateTestMap();
        var gridUid = testMap.Grid.Owner;

        await server.WaitAssertion(() =>
        {
            var fire = chemicalFireSystem.SpawnChemicalFire(FireProto, (gridUid, null), FireTile);
            Assert.That(fire, Is.Not.Null, "Chemfire failed to spawn.");

            chemicalFireSystem.ExtinguishChemicalFire(fire!.Value);
            Assert.That(chemicalFireSystem.SpawnChemicalFire(FireProto, (gridUid, null), FireTile), Is.Not.Null, "Second chemfire failed to spawn.");
        });

        await server.WaitRunTicks(2);

        await server.WaitAssertion(() => Assert.That(GetTileFireCount(chemicalFireSystem, gridUid), Is.EqualTo(1),
            "The chemfire lit as another went out went out with it."));
    }

    #endregion

    #region Stacking

    [Test]
    public async Task TestChemicalFiresWithDifferentKeysStack()
    {
        var pair = Pair;
        var server = pair.Server;

        var entityManager = server.EntMan;
        var chemicalFireSystem = entityManager.System<SharedChemicalFireSystem>();

        var testMap = await pair.CreateTestMap();
        var gridUid = testMap.Grid.Owner;

        await server.WaitAssertion(() =>
        {
            var firstFire = chemicalFireSystem.SpawnChemicalFire(FireProto, (gridUid, null), FireTile);
            var secondFire = chemicalFireSystem.SpawnChemicalFire(StackingFireProto, (gridUid, null), FireTile);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(firstFire, Is.Not.Null, "First chemfire failed to spawn.");
                Assert.That(secondFire, Is.Not.Null, "Second chemfire failed to spawn.");
                Assert.That(secondFire?.Owner, Is.Not.EqualTo(firstFire?.Owner),
                    "Two chemfires with different connection keys collapsed into one entity.");

                Assert.That(GetTileFireCount(chemicalFireSystem, gridUid), Is.EqualTo(2),
                    "Tile did not end up holding both chemfires.");

                Assert.That(entityManager.EntityExists(firstFire!.Value.Owner),
                    "First chemfire was removed by the second one stacking on it.");
            }
        });
    }

    [Test]
    public async Task TestChemicalFireReplacesOneSharingItsKey()
    {
        var pair = Pair;
        var server = pair.Server;

        var entityManager = server.EntMan;
        var chemicalFireSystem = entityManager.System<SharedChemicalFireSystem>();

        var testMap = await pair.CreateTestMap();
        var gridUid = testMap.Grid.Owner;

        await server.WaitAssertion(() =>
        {
            var replacedFire = chemicalFireSystem.SpawnChemicalFire(FireProto, (gridUid, null), FireTile);
            var replacementFire = chemicalFireSystem.SpawnChemicalFire(SharedKeyFireProto, (gridUid, null), FireTile);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(replacedFire, Is.Not.Null, "Chemfire failed to spawn.");
                Assert.That(replacementFire, Is.Not.Null, "Replacement chemfire failed to spawn.");

                Assert.That(entityManager.EntityExists(replacedFire!.Value.Owner), Is.False,
                    "A different prototype claiming the same connection key did not evict the incumbent.");

                Assert.That(GetTileFireCount(chemicalFireSystem, gridUid), Is.EqualTo(1),
                    "Tile holds both chemfires despite them sharing a connection key.");
            }
        });
    }

    /// <summary>
    ///     Chemfires subscribe <c>TileExtinguishEvent</c> so extinguishers can put them out, and raise it on
    ///         their tile when they end. Without excluding chemfires from that raise, one expiring would take
    ///         every chemfire sharing its tile with it.
    /// </summary>
    [Test]
    public async Task TestExpiringChemicalFireDoesNotExtinguishItsTileMates()
    {
        var pair = Pair;
        var server = pair.Server;

        var entityManager = server.EntMan;
        var chemicalFireSystem = entityManager.System<SharedChemicalFireSystem>();

        var testMap = await pair.CreateTestMap();
        var gridUid = testMap.Grid.Owner;

        Entity<ChemicalFireComponent>? expiringFire = null;
        Entity<ChemicalFireComponent>? survivingFire = null;

        await server.WaitAssertion(() =>
        {
            entityManager.EnsureComponent<GridAtmosphereComponent>(gridUid);

            expiringFire = chemicalFireSystem.SpawnChemicalFire(BriefFireProto, (gridUid, null), FireTile);
            survivingFire = chemicalFireSystem.SpawnChemicalFire(StackingFireProto, (gridUid, null), FireTile);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(expiringFire, Is.Not.Null, "Chemfire failed to spawn.");
                Assert.That(survivingFire, Is.Not.Null, "Second chemfire failed to stack on the tile.");
            }
        });

        await server.WaitRunTicks(TicksPerSecond * 2);

        await server.WaitAssertion(() =>
        {
            using (Assert.EnterMultipleScope())
            {
                Assert.That(entityManager.EntityExists(expiringFire!.Value.Owner), Is.False,
                    "Chemfire did not expire.");

                Assert.That(entityManager.EntityExists(survivingFire!.Value.Owner),
                    "Chemfire expiring put out the other chemfire sharing its tile.");
            }
        });
    }

    #endregion

    #region Tile effects

    /// <summary>
    ///     Standing in a chemfire has to read the same as standing in a gas fire, which means the chemfire
    ///         raising the tile fire events a hotspot would have raised.
    /// </summary>
    [Test]
    public async Task TestChemicalFireIgnitesFlammableOnItsTile()
    {
        var pair = Pair;
        var server = pair.Server;

        var entityManager = server.EntMan;
        var chemicalFireSystem = entityManager.System<SharedChemicalFireSystem>();

        var testMap = await pair.CreateTestMap();
        var gridUid = testMap.Grid.Owner;

        var flammableUid = EntityUid.Invalid;

        await server.WaitAssertion(() =>
        {
            entityManager.EnsureComponent<GridAtmosphereComponent>(gridUid);

            flammableUid = entityManager.SpawnEntity(FlammableProto, new EntityCoordinates(gridUid, 0.5f, 0.5f));

            Assert.That(entityManager.GetComponent<FlammableComponent>(flammableUid).OnFire, Is.False,
                "Test flammable spawned already alight.");

            Assert.That(chemicalFireSystem.SpawnChemicalFire(FireProto, (gridUid, null), FireTile), Is.Not.Null,
                "Chemfire failed to spawn.");
        });

        await server.WaitRunTicks(TicksPerSecond);

        await server.WaitAssertion(() =>
        {
            Assert.That(entityManager.GetComponent<FlammableComponent>(flammableUid).OnFire,
                "A chemfire spawning on top of a flammable did not set it alight.");
        });
    }

    /// <summary>
    ///     A chemfire refreshed more often than it heats, as a burning puddle refreshes its fire on every update, still
    ///         heats on schedule: refreshing it never puts its next heat back.
    /// </summary>
    [Test]
    public async Task TestChemicalFireRefreshedOftenStillHeats()
    {
        var pair = Pair;
        var server = pair.Server;

        var entityManager = server.EntMan;
        var chemicalFireSystem = entityManager.System<SharedChemicalFireSystem>();

        var testMap = await pair.CreateTestMap();
        var gridUid = testMap.Grid.Owner;

        var flammableUid = EntityUid.Invalid;
        await server.WaitAssertion(() =>
        {
            entityManager.EnsureComponent<GridAtmosphereComponent>(gridUid);
            flammableUid = entityManager.SpawnEntity(FlammableProto, new EntityCoordinates(gridUid, 0.5f, 0.5f));
        });

        // Every few ticks for two seconds: far more often than the fire's heat interval
        for (var tick = 0; tick < TicksPerSecond * 2; tick += 5)
        {
            await server.WaitPost(() => Assert.That(chemicalFireSystem.SpawnChemicalFire(FireProto, (gridUid, null), FireTile), Is.Not.Null,
                "Chemfire failed to spawn or refresh."));
            await server.WaitRunTicks(5);
        }

        await server.WaitAssertion(() =>
            Assert.That(entityManager.GetComponent<FlammableComponent>(flammableUid).OnFire,
                "A chemfire refreshed more often than it heats never heated its tile, so never set the flammable alight."));
    }

    /// <summary>
    ///     A chemfire keeps announcing itself for as long as it burns, so walking into one that is already
    ///         going has to set you alight just as being caught by a fresh one does.
    /// </summary>
    [Test]
    public async Task TestChemicalFireIgnitesFlammableArrivingOnItsTile()
    {
        var pair = Pair;
        var server = pair.Server;

        var entityManager = server.EntMan;
        var chemicalFireSystem = entityManager.System<SharedChemicalFireSystem>();

        var testMap = await pair.CreateTestMap();
        var gridUid = testMap.Grid.Owner;

        await server.WaitAssertion(() =>
        {
            entityManager.EnsureComponent<GridAtmosphereComponent>(gridUid);

            Assert.That(chemicalFireSystem.SpawnChemicalFire(FireProto, (gridUid, null), FireTile), Is.Not.Null,
                "Chemfire failed to spawn.");
        });

        // Long enough that the chemfire's own startup announcement is well in the past.
        await server.WaitRunTicks(TicksPerSecond);

        var flammableUid = EntityUid.Invalid;

        await server.WaitAssertion(() =>
        {
            flammableUid = entityManager.SpawnEntity(FlammableProto, new EntityCoordinates(gridUid, 0.5f, 0.5f));

            Assert.That(entityManager.GetComponent<FlammableComponent>(flammableUid).OnFire, Is.False,
                "Test flammable spawned already alight.");
        });

        await server.WaitRunTicks(TicksPerSecond);

        await server.WaitAssertion(() =>
        {
            Assert.That(entityManager.GetComponent<FlammableComponent>(flammableUid).OnFire,
                "A flammable arriving on a tile a chemfire was already burning was never set alight.");
        });
    }

    /// <summary>
    ///     The other half of <see cref="TestChemicalFireIgnitesFlammableOnItsTile"/>: a chemfire burning out has
    ///         to tell its tile that the fire is over.
    /// </summary>
    /// <remarks>
    ///     Deleting an entity detaches it to nullspace before shutting its components down, so a chemfire loses
    ///         the tile it was registered on partway through dying. The shutdown hook has to still know where it
    ///         was burning, or the extinguish is silently dropped.
    /// </remarks>
    [Test]
    public async Task TestExpiringChemicalFireExtinguishesItsTile()
    {
        var pair = Pair;
        var server = pair.Server;

        var entityManager = server.EntMan;
        var chemicalFireSystem = entityManager.System<SharedChemicalFireSystem>();
        var listenerSystem = entityManager.System<ChemicalFireEventListenerSystem>();

        var testMap = await pair.CreateTestMap();
        var gridUid = testMap.Grid.Owner;

        var flammableUid = EntityUid.Invalid;
        Entity<ChemicalFireComponent>? fire = null;

        await server.WaitAssertion(() =>
        {
            listenerSystem.Clear();

            entityManager.EnsureComponent<GridAtmosphereComponent>(gridUid);

            flammableUid = entityManager.SpawnEntity(FlammableProto, new EntityCoordinates(gridUid, 0.5f, 0.5f));
            entityManager.EnsureComponent<TestListenerComponent>(flammableUid);

            fire = chemicalFireSystem.SpawnChemicalFire(BriefFireProto, (gridUid, null), FireTile);
            Assert.That(fire, Is.Not.Null, "Chemfire failed to spawn.");
        });

        await server.WaitRunTicks(1);

        await server.WaitAssertion(() =>
        {
            using (Assert.EnterMultipleScope())
            {
                Assert.That(listenerSystem.GetTileFireEventCount(flammableUid), Is.EqualTo(1),
                    "Chemfire did not announce itself to the tile exactly once.");

                Assert.That(listenerSystem.GetTileExtinguishEventCount(flammableUid), Is.Zero,
                    "Chemfire announced its tile as extinguished while still burning.");
            }
        });

        await server.WaitRunTicks(TicksPerSecond * 2);

        await server.WaitAssertion(() =>
        {
            using (Assert.EnterMultipleScope())
            {
                Assert.That(entityManager.EntityExists(fire!.Value.Owner), Is.False,
                    "Chemfire did not expire.");

                Assert.That(listenerSystem.GetTileExtinguishEventCount(flammableUid), Is.EqualTo(1),
                    "Chemfire expiring did not extinguish its tile exactly once.");
            }
        });
    }

    #endregion

    #region Burn marks

    /// <summary>
    ///     A chemfire leaves a scorch mark on its tile as it starts, as a hotspot does, and no more than
    ///         <see cref="KsDecalTags.DefaultMaxDecals"/> of them build up however often the tile catches.
    /// </summary>
    [Test]
    public async Task TestChemicalFireLeavesBurnMarksUpToTheLimit()
    {
        var pair = Pair;
        var server = pair.Server;

        var entityManager = server.EntMan;
        var chemicalFireSystem = entityManager.System<SharedChemicalFireSystem>();
        var decalSystem = entityManager.System<DecalSystem>();

        var testMap = await pair.CreateTestMap();
        var gridUid = testMap.Grid.Owner;

        int CountBurnMarks()
        {
            var count = 0;
            foreach (var (_, decal) in decalSystem.GetDecalsInRange(gridUid, FireTile))
            {
                if (server.ProtoMan.Index<DecalPrototype>(decal.Id).Tags.Contains(KsDecalTags.Burnt))
                    count++;
            }

            return count;
        }

        await server.WaitAssertion(() =>
        {
            Assert.That(CountBurnMarks(), Is.Zero, "The test tile was scorched before any fire.");

            var fire = chemicalFireSystem.SpawnChemicalFire(FireProto, (gridUid, null), FireTile);
            Assert.That(fire, Is.Not.Null, "Chemfire failed to spawn.");
            Assert.That(CountBurnMarks(), Is.EqualTo(1), "The chemfire left no scorch mark.");

            // A new fire each time, as the tile catching again would start.
            for (var i = 0; i < KsDecalTags.DefaultMaxDecals * 2; i++)
            {
                entityManager.DeleteEntity(fire!.Value.Owner);
                fire = chemicalFireSystem.SpawnChemicalFire(FireProto, (gridUid, null), FireTile);
                Assert.That(fire, Is.Not.Null, "Chemfire failed to spawn again.");
            }

            Assert.That(CountBurnMarks(), Is.EqualTo(KsDecalTags.DefaultMaxDecals),
                "Scorch marks built up past the limit, or stopped short of it.");
        });
    }

    #endregion


    #region Arbitration

    /// <summary>
    ///     A hotspot and a chemfire on one tile both burn what is standing on it: neither of them stops
    ///         announcing itself just because the other is there.
    /// </summary>
    [Test]
    public async Task TestHotspotAndChemicalFireBothBurnTheirTile()
    {
        var pair = Pair;
        var server = pair.Server;

        var entityManager = server.EntMan;
        var atmosphereSystem = entityManager.System<AtmosphereSystem>();
        var chemicalFireSystem = entityManager.System<SharedChemicalFireSystem>();
        var listenerSystem = entityManager.System<ChemicalFireEventListenerSystem>();

        var testMap = await pair.CreateTestMap();
        var gridUid = testMap.Grid.Owner;

        var bystanderUid = EntityUid.Invalid;
        var hotspotFireEventCount = 0;
        var chemicalFireEventCount = 0;

        await server.WaitAssertion(() =>
        {
            listenerSystem.Clear();

            // The test map's single tile is open to space, so its air has to be replaced with something that
            //     will actually hold a fire.
            atmosphereSystem.SetMapAtmosphere(testMap.MapUid, space: false, BurnableMixture());
            entityManager.EnsureComponent<GridAtmosphereComponent>(gridUid);

            bystanderUid = entityManager.SpawnEntity(FlammableProto, new EntityCoordinates(gridUid, 0.5f, 0.5f));
            entityManager.EnsureComponent<TestListenerComponent>(bystanderUid);
        });

        await server.WaitRunTicks(TicksPerSecond);

        await server.WaitAssertion(() =>
        {
            atmosphereSystem.HotspotExpose(gridUid, FireTile, 5000f, 50f, soh: true);
        });

        await server.WaitRunTicks(TicksPerSecond);

        await server.WaitAssertion(() =>
        {
            hotspotFireEventCount = listenerSystem.GetTileFireEventCount(bystanderUid);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(atmosphereSystem.HasGasHotspot((gridUid, null), FireTile),
                    "Test tile failed to catch fire.");

                Assert.That(hotspotFireEventCount, Is.GreaterThan(0),
                    "A burning tile announced no fire at all.");
            }

            Assert.That(chemicalFireSystem.SpawnChemicalFire(FireProto, (gridUid, null), FireTile), Is.Not.Null,
                "Chemfire failed to spawn.");

            chemicalFireEventCount = listenerSystem.GetTileFireEventCount(bystanderUid);

            Assert.That(chemicalFireEventCount, Is.GreaterThan(hotspotFireEventCount),
                "Chemfire did not announce itself on a tile that was already burning.");
        });

        await server.WaitRunTicks(TicksPerSecond);

        await server.WaitAssertion(() =>
        {
            using (Assert.EnterMultipleScope())
            {
                Assert.That(atmosphereSystem.HasGasHotspot((gridUid, null), FireTile),
                    "Test tile stopped burning, so there was only ever one fire on it.");

                Assert.That(listenerSystem.GetTileFireEventCount(bystanderUid), Is.GreaterThan(chemicalFireEventCount),
                    "The hotspot went quiet once a chemfire joined it on the tile.");
            }
        });
    }

    /// <summary>
    ///     The same arbitration on the way out: a chemfire burning out on a tile that is still alight must not
    ///         report the fire as over, or the hotspot going out later would report it a second time.
    /// </summary>
    [Test]
    public async Task TestChemicalFireExpiringOverAHotspotStaysQuiet()
    {
        var pair = Pair;
        var server = pair.Server;

        var entityManager = server.EntMan;
        var atmosphereSystem = entityManager.System<AtmosphereSystem>();
        var chemicalFireSystem = entityManager.System<SharedChemicalFireSystem>();
        var listenerSystem = entityManager.System<ChemicalFireEventListenerSystem>();

        var testMap = await pair.CreateTestMap();
        var gridUid = testMap.Grid.Owner;

        var bystanderUid = EntityUid.Invalid;
        Entity<ChemicalFireComponent>? fire = null;

        await server.WaitAssertion(() =>
        {
            listenerSystem.Clear();

            atmosphereSystem.SetMapAtmosphere(testMap.MapUid, space: false, BurnableMixture());
            entityManager.EnsureComponent<GridAtmosphereComponent>(gridUid);

            bystanderUid = entityManager.SpawnEntity(FlammableProto, new EntityCoordinates(gridUid, 0.5f, 0.5f));
            entityManager.EnsureComponent<TestListenerComponent>(bystanderUid);
        });

        await server.WaitRunTicks(TicksPerSecond);

        await server.WaitAssertion(() =>
        {
            atmosphereSystem.HotspotExpose(gridUid, FireTile, 5000f, 50f, soh: true);

            fire = chemicalFireSystem.SpawnChemicalFire(BriefFireProto, (gridUid, null), FireTile);
            Assert.That(fire, Is.Not.Null, "Chemfire failed to spawn.");
        });

        await server.WaitRunTicks(TicksPerSecond * 2);

        await server.WaitAssertion(() =>
        {
            using (Assert.EnterMultipleScope())
            {
                Assert.That(entityManager.EntityExists(fire!.Value.Owner), Is.False,
                    "Chemfire did not expire.");

                Assert.That(atmosphereSystem.HasGasHotspot((gridUid, null), FireTile),
                    "Test tile stopped burning, so the chemfire had nothing to defer to.");

                Assert.That(listenerSystem.GetTileExtinguishEventCount(bystanderUid), Is.Zero,
                    "Chemfire reported its tile as out while the tile was still on fire.");
            }
        });
    }

    #endregion

    #region Extinguishing

    /// <summary>
    ///     A fire extinguisher sprays water, water carries an <c>ExtinguishTileReaction</c>, that reaction
    ///         gates on <see cref="AtmosphereSystem.IsHotspotActive"/> and then calls
    ///         <see cref="AtmosphereSystem.HotspotExtinguish"/>. Chemfires answer both ends of that.
    /// </summary>
    [Test]
    public async Task TestExtinguisherPutsOutChemicalFire()
    {
        var pair = Pair;
        var server = pair.Server;

        var entityManager = server.EntMan;
        var atmosphereSystem = entityManager.System<AtmosphereSystem>();
        var chemicalFireSystem = entityManager.System<SharedChemicalFireSystem>();
        var puddleSystem = entityManager.System<SharedPuddleSystem>();

        var testMap = await pair.CreateTestMap();
        var gridUid = testMap.Grid.Owner;

        Entity<ChemicalFireComponent>? fire = null;

        await server.WaitAssertion(() =>
        {
            // HotspotExtinguish only reaches the tile's entities through a grid atmosphere.
            entityManager.EnsureComponent<GridAtmosphereComponent>(gridUid);

            Assert.That(atmosphereSystem.IsHotspotActive(gridUid, FireTile), Is.False,
                "Test tile is somehow already on fire.");

            fire = chemicalFireSystem.SpawnChemicalFire(FireProto, (gridUid, null), FireTile);
            Assert.That(fire, Is.Not.Null, "Chemfire failed to spawn.");
        });

        await server.WaitRunTicks(5);

        await server.WaitAssertion(() =>
        {
            // Note there is nothing burnable in the air - the chemfire alone has to make this true, or the
            //     water's tile reaction bails out before it can extinguish anything.
            Assert.That(atmosphereSystem.IsHotspotActive(gridUid, FireTile),
                "Chemfire did not report its tile as burning.");

            var water = new Solution(WaterReagent, FixedPoint2.New(100));
            puddleSystem.DoTileReactions(testMap.Tile, water);
        });

        await server.WaitRunTicks(5);

        await server.WaitAssertion(() =>
        {
            using (Assert.EnterMultipleScope())
            {
                Assert.That(entityManager.EntityExists(fire!.Value.Owner), Is.False,
                    "Chemfire survived being sprayed with water.");

                Assert.That(atmosphereSystem.IsHotspotActive(gridUid, FireTile), Is.False,
                    "Tile still reports as burning after its only chemfire was extinguished.");
            }
        });
    }

    /// <summary>
    ///     The <see cref="ChemicalFireComponent.Extinguishable"/> opt-out, for chemfires that are meant to
    ///         burn through a dousing.
    /// </summary>
    [Test]
    public async Task TestInextinguishableChemicalFireSurvives()
    {
        var pair = Pair;
        var server = pair.Server;

        var entityManager = server.EntMan;
        var chemicalFireSystem = entityManager.System<SharedChemicalFireSystem>();
        var puddleSystem = entityManager.System<SharedPuddleSystem>();

        var testMap = await pair.CreateTestMap();
        var gridUid = testMap.Grid.Owner;

        Entity<ChemicalFireComponent>? fire = null;

        await server.WaitAssertion(() =>
        {
            entityManager.EnsureComponent<GridAtmosphereComponent>(gridUid);

            fire = chemicalFireSystem.SpawnChemicalFire(FireProto, (gridUid, null), FireTile);
            Assert.That(fire, Is.Not.Null, "Chemfire failed to spawn.");

            fire!.Value.Comp.Extinguishable = false;
        });

        await server.WaitRunTicks(5);

        await server.WaitAssertion(() =>
        {
            var water = new Solution(WaterReagent, FixedPoint2.New(100));
            puddleSystem.DoTileReactions(testMap.Tile, water);
        });

        await server.WaitRunTicks(5);

        await server.WaitAssertion(() =>
        {
            Assert.That(entityManager.EntityExists(fire!.Value.Owner),
                "Inextinguishable chemfire was put out anyway.");
        });
    }

    #endregion

    #region Sustainability

    /// <summary>
    ///     A chemfire with a <see cref="ChemicalFireGasConsumerComponent"/> requirement must not spawn onto a
    ///         tile with none of its gas - it would just self-extinguish on its first heat tick anyway.
    /// </summary>
    [Test]
    public async Task TestChemicalFireWithGasConsumerRefusesToSpawnWithoutItsGas()
    {
        var pair = Pair;
        var server = pair.Server;

        var entityManager = server.EntMan;
        var chemicalFireSystem = entityManager.System<SharedChemicalFireSystem>();

        var testMap = await pair.CreateTestMap();
        var gridUid = testMap.Grid.Owner;

        await server.WaitAssertion(() =>
        {
            // A real (if empty) atmosphere, so the sustain check sees "no plasma" rather than "no atmosphere".
            entityManager.EnsureComponent<GridAtmosphereComponent>(gridUid);

            Assert.That(chemicalFireSystem.SpawnChemicalFire(GasFedFireProto, (gridUid, null), FireTile), Is.Null,
                "Gas-fed chemfire spawned onto a tile with none of its gas.");

            Assert.That(GetTileFireCount(chemicalFireSystem, gridUid), Is.Zero,
                "A refused chemfire still ended up registered on the tile.");
        });
    }

    [Test]
    public async Task TestChemicalFireWithGasConsumerSpawnsWithItsGasPresent()
    {
        var pair = Pair;
        var server = pair.Server;

        var entityManager = server.EntMan;
        var atmosphereSystem = entityManager.System<AtmosphereSystem>();
        var chemicalFireSystem = entityManager.System<SharedChemicalFireSystem>();

        var testMap = await pair.CreateTestMap();
        var gridUid = testMap.Grid.Owner;

        await server.WaitAssertion(() =>
        {
            atmosphereSystem.SetMapAtmosphere(testMap.MapUid, space: false, BurnableMixture());
            entityManager.EnsureComponent<GridAtmosphereComponent>(gridUid);
        });

        // Lets atmos build the grid's own per-tile air from the map atmosphere before the sustain check reads it.
        await server.WaitRunTicks(TicksPerSecond);

        await server.WaitAssertion(() =>
        {
            Assert.That(chemicalFireSystem.SpawnChemicalFire(GasFedFireProto, (gridUid, null), FireTile), Is.Not.Null,
                "Gas-fed chemfire failed to spawn despite its gas being present.");
        });
    }

    [Test]
    public async Task TestChemicalFireWithoutGasConsumerIgnoresAtmosphere()
    {
        var pair = Pair;
        var server = pair.Server;

        var entityManager = server.EntMan;
        var chemicalFireSystem = entityManager.System<SharedChemicalFireSystem>();

        var testMap = await pair.CreateTestMap();
        var gridUid = testMap.Grid.Owner;

        await server.WaitAssertion(() =>
        {
            // Deliberately no GridAtmosphereComponent at all - FireProto has no gas consumer, so it must not care.
            Assert.That(chemicalFireSystem.SpawnChemicalFire(FireProto, (gridUid, null), FireTile), Is.Not.Null,
                "A chemfire with no gas requirement was refused on a tile with no atmosphere at all.");
        });
    }

    /// <summary>
    ///     The sustain check's paused, nullspace "template" singleton must never behave like a real chemfire:
    ///         never map-inited (guarded separately by
    ///         <see cref="TestSustainCheckNeverTriggersSpawnEffects"/>), never registered onto a grid, and
    ///         immune to <see cref="SharedChemicalFireSystem.Update"/> reaping it via its own very real
    ///         <see cref="ChemicalFireComponent.Duration"/>.
    /// </summary>
    [Test]
    public async Task TestSustainCheckTemplateSingletonIsInert()
    {
        var pair = Pair;
        var server = pair.Server;

        var entityManager = server.EntMan;
        var chemicalFireSystem = entityManager.System<SharedChemicalFireSystem>();

        var testMap = await pair.CreateTestMap();
        var gridUid = testMap.Grid.Owner;

        var templateUid = EntityUid.Invalid;

        await server.WaitAssertion(() =>
        {
            entityManager.EnsureComponent<GridAtmosphereComponent>(gridUid);

            Assert.That(chemicalFireSystem.SpawnChemicalFire(GasFedFireProto, (gridUid, null), FireTile), Is.Null,
                "Gas-fed chemfire spawned onto a tile with none of its gas.");

            templateUid = FindTemplateFire(entityManager, GasFedFireProto);
            Assert.That(templateUid, Is.Not.EqualTo(EntityUid.Invalid),
                "Sustain check did not create its template singleton.");

            var metaDataComponent = entityManager.GetComponent<MetaDataComponent>(templateUid);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(metaDataComponent.EntityLifeStage, Is.EqualTo(EntityLifeStage.Initialized),
                    "Template singleton was map-inited, risking spawn-on-init side effects.");

                Assert.That(metaDataComponent.EntityPaused,
                    "Template singleton was not paused.");

                Assert.That(entityManager.GetComponent<TransformComponent>(templateUid).GridUid, Is.Null,
                    "Template singleton ended up attached to a real grid.");
            }

            Assert.That(chemicalFireSystem.GetTileChemicalFires((gridUid, null), FireTile), Is.Null,
                "Template singleton leaked into the real tile's chemfire cache.");
        });

        await server.WaitRunTicks(TicksPerSecond * 2);

        await server.WaitAssertion(() =>
        {
            Assert.That(entityManager.EntityExists(templateUid),
                "Template singleton was reaped by SharedChemicalFireSystem.Update despite being paused.");
        });
    }

    /// <summary>
    ///     The specific hazard the template singleton's construction guards against: a prototype carrying
    ///         <c>TriggerOnSpawn</c> (thermite's own spark, in production) must not fire its spawn-on-init
    ///         effects just because a sustain check lazily created a template instance of it.
    /// </summary>
    [Test]
    public async Task TestSustainCheckNeverTriggersSpawnEffects()
    {
        var pair = Pair;
        var server = pair.Server;

        var entityManager = server.EntMan;
        var chemicalFireSystem = entityManager.System<SharedChemicalFireSystem>();

        var testMap = await pair.CreateTestMap();
        var gridUid = testMap.Grid.Owner;

        await server.WaitAssertion(() =>
        {
            entityManager.EnsureComponent<GridAtmosphereComponent>(gridUid);

            Assert.That(chemicalFireSystem.SpawnChemicalFire(GasFedSparkingFireProto, (gridUid, null), FireTile), Is.Null,
                "Sparking gas-fed chemfire spawned onto a tile with none of its gas.");

            Assert.That(FindTemplateFire(entityManager, GasFedSparkingFireProto), Is.Not.EqualTo(EntityUid.Invalid),
                "Sustain check did not create its template singleton.");
        });

        // Sparks fly outward and only despawn later, so give any that spawned a moment to exist.
        await server.WaitRunTicks(5);

        await server.WaitAssertion(() =>
        {
            Assert.That(AnyEntityOfPrototype(entityManager, SharedSparksSystem.DefaultSparkPrototype), Is.False,
                "A sustain check against a TriggerOnSpawn/SparkOnTrigger prototype spawned a real spark.");
        });
    }

    /// <summary>
    ///     Reloading prototypes must drop every cached template singleton, so a later sustain check rebuilds
    ///         against fresh data rather than reusing a stale entity.
    /// </summary>
    [Test]
    public async Task TestPrototypeReloadClearsTemplateSingletons()
    {
        var pair = Pair;
        var server = pair.Server;

        var entityManager = server.EntMan;
        var chemicalFireSystem = entityManager.System<SharedChemicalFireSystem>();
        var prototypeManager = server.ResolveDependency<IPrototypeManager>();

        var testMap = await pair.CreateTestMap();
        var gridUid = testMap.Grid.Owner;

        var firstTemplateUid = EntityUid.Invalid;

        await server.WaitAssertion(() =>
        {
            entityManager.EnsureComponent<GridAtmosphereComponent>(gridUid);

            Assert.That(chemicalFireSystem.SpawnChemicalFire(GasFedFireProto, (gridUid, null), FireTile), Is.Null,
                "Gas-fed chemfire spawned onto a tile with none of its gas.");

            firstTemplateUid = FindTemplateFire(entityManager, GasFedFireProto);
            Assert.That(firstTemplateUid, Is.Not.EqualTo(EntityUid.Invalid),
                "Sustain check did not create its template singleton.");
        });

        await server.WaitAssertion(() =>
        {
            var modified = new Dictionary<Type, HashSet<string>> { [typeof(EntityPrototype)] = [GasFedFireProto] };
            prototypeManager.ReloadPrototypes(modified);
        });

        await server.WaitAssertion(() =>
        {
            Assert.That(entityManager.EntityExists(firstTemplateUid), Is.False,
                "Prototype reload did not delete the cached template singleton.");

            Assert.That(chemicalFireSystem.SpawnChemicalFire(GasFedFireProto, (gridUid, null), FireTile), Is.Null,
                "Gas-fed chemfire spawned onto a tile with none of its gas, after a prototype reload.");

            var secondTemplateUid = FindTemplateFire(entityManager, GasFedFireProto);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(secondTemplateUid, Is.Not.EqualTo(EntityUid.Invalid),
                    "Sustain check did not rebuild its template singleton after a prototype reload.");

                Assert.That(secondTemplateUid, Is.Not.EqualTo(firstTemplateUid),
                    "Sustain check reused the stale template singleton's entity after a prototype reload.");
            }
        });
    }

    #endregion

    /// <summary>Plasma and oxygen, hot enough to keep a hotspot going for the length of a test.</summary>
    private static GasMixture BurnableMixture()
    {
        var mixture = new GasMixture(Atmospherics.CellVolume) { Temperature = Atmospherics.T20C };

        mixture.SetMoles(Gas.Oxygen, 500f);
        mixture.SetMoles(Gas.Plasma, 500f);

        return mixture;
    }

    private static int GetTileFireCount(SharedChemicalFireSystem chemicalFireSystem, EntityUid gridUid)
        => chemicalFireSystem.GetTileChemicalFires((gridUid, null), FireTile)?.Fires.Count ?? 0;

    /// <summary>
    ///     Finds a sustain check's template singleton by prototype id - the only entity anywhere carrying a
    ///         <see cref="ChemicalFireComponent"/> for a prototype whose spawn was refused, since a refused
    ///         spawn never creates a real one.
    /// </summary>
    private static EntityUid FindTemplateFire(IEntityManager entityManager, string prototypeId)
    {
        var enumerator = entityManager.AllEntityQueryEnumerator<ChemicalFireComponent>();
        while (enumerator.MoveNext(out var uid, out _))
        {
            if (entityManager.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID == prototypeId)
                return uid;
        }

        return EntityUid.Invalid;
    }

    private static bool AnyEntityOfPrototype(IEntityManager entityManager, string prototypeId)
    {
        foreach (var uid in entityManager.GetEntities())
        {
            if (entityManager.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID == prototypeId)
                return true;
        }

        return false;
    }
}
