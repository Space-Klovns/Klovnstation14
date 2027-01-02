#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Tests._KS14.Extraction.Hazards;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Population;
using Content.Server._KS14.Extraction.Population.Containers;
using Content.Shared._KS14.Extraction.Scoring;
using Content.Shared.Item;
using Robust.Shared.Containers;
using Content.Server._KS14.Extraction.Power;
using Content.Server._KS14.Extraction.Rule;
using Content.Server.Power.Components;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared._KS14.Extraction.Themes.Power;
using Content.Shared._KS14.Procedural;
using Content.Shared._KS14.Procedural.Footprints;
using Content.Shared.Doors.Components;
using Content.Shared.Maps;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Content: the generator's dressing, footprints, strays, door looks and door power are switched on in the module's
///         sectored themes. Full raids of each, from a few seeds: the outer corridors have catwalks on the walkway tile
///         of the theme's dungeon's corridor dressing; every tesla gate stands on its footprint's tile; a sector kind
///         with strays has some standing at the opening over the seeds; every airlock is its area's; the plant powers
///         exactly the <see cref="KsRaidDoorPower.Plant"/> doors while it runs, and the
///         <see cref="KsRaidDoorPower.Always"/> doors whatever it does; every wall mount faces a floor it can be used
///         from; and each raid is made within its theme's attempts.
///         Every number is the prototypes'. Without the module the test is ignored.
/// </summary>
[TestFixture]
public sealed partial class KsRaidLiveFeaturesTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    private readonly EntProtoId _moduleRule = "KsExtractionRule";

    private const float GenerationCapSeconds = 120f;
    private const int SettleCapTicks = 1200;

    // Fixed, so a failure is the same failure on every run.
    private static readonly int[] Seeds = [1000, 4100, 4200, 4300];

    /// <summary>
    ///     What is counted over every raid of the run, and judged once they are all made.
    /// </summary>
    private sealed class Tally
    {
        /// <summary>Strays standing at the opening, by zone.</summary>
        public readonly Dictionary<int, int> StraysOfZone = new();
        public readonly HashSet<int> StrayZones = new();

        /// <summary>By theme.</summary>
        public readonly Dictionary<string, (int Floor, int Container)> LootPlaces = new();

        /// <summary>Security fixtures by kind, and how many have a hazard light by them.</summary>
        public readonly Dictionary<string, (int Fixtures, int Marked)> MarkedFixtures = new();
        public readonly List<string> WallMountProblems = new();
        public int WallMounts;

        /// <summary>Raids, by theme, with a sector whose Plant doors died with its lead.</summary>
        public readonly Dictionary<string, int> LeadCuts = new();
    }

    /// <summary>
    ///     Generating a live raid takes far longer than looking at it, so every check of one is made on the same raids:
    ///         first what only looks, then the hazard lights, then the power, whose checks switch the plant and end by
    ///         cutting a lead.
    /// </summary>
    [Test]
    public async Task LiveSectoredRaidsCarryTheNewFeatures()
    {
        if (!SProtoMan.HasIndex(_moduleRule))
        {
            Assert.Ignore($"{_moduleRule} is module data and the module is not here.");
            return;
        }

        var ruleThemes = KsRaidTestHelpers.GetRuleThemes(Pair, _moduleRule);
        var themes = ruleThemes.FindAll(theme => theme.HasRingZones());
        Assert.That(themes, Is.Not.Empty, "the module has no sectored raid theme");
        Assert.That(themes.Exists(theme => theme.Power?.Grid != null), Is.True, "no live theme of the module sets power.grid");
        Assert.That(ruleThemes.FindAll(theme => theme.Power?.Grid != null && !theme.HasRingZones()), Is.Empty, "a theme with a power grid and no sectors is not covered here");

        var raidsToMake = themes.SelectMany(theme => Seeds.Select(seed => (theme, seed))).ToList();
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _moduleRule);
        await KsRaidTestHelpers.ReplaceRaids(Pair, ruleUid, raidsToMake);
        var ruleSystem = Server.System<KsExtractionRuleSystem>();

        var tally = new Tally();
        for (var raid = 0; raid < raidsToMake.Count; raid++)
        {
            var (theme, seed) = raidsToMake[raid];
            var label = $"{theme.ID} seed {seed}";
            await Server.WaitPost(() => ruleSystem.SkipIntermission((ruleUid, SComp<KsExtractionRuleComponent>(ruleUid))));
            await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);
            Assert.That(SComp<KsExtractionRuleComponent>(ruleUid).RaidIndex, Is.EqualTo(raid), $"{label}: the raid could not be made");

            var mapUid = SComp<KsExtractionRuleComponent>(ruleUid).RaidMapUid!.Value;
            await Server.WaitAssertion(() => CheckAtTheOpening(theme, mapUid, tally, label));
            await Pair.RunTicksSync(LightSettleTicks);
            await Server.WaitAssertion(() => CheckHazardLights(mapUid, label, tally.MarkedFixtures));

            var hasGrid = theme.Power?.Grid != null;
            if (hasGrid)
                await CheckStripsAndStart(theme, mapUid, label);

            // Leaves the plant on and the doors settled, as cutting a lead needs them: a dead district has nothing to lose.
            await CheckDoorPower(theme, mapUid, label);
            if (hasGrid && await CutALeadAndWatchItsDoorsDie(theme, mapUid, label))
                tally.LeadCuts[theme.ID] = tally.LeadCuts.GetValueOrDefault(theme.ID) + 1;

            await Server.WaitPost(() => ruleSystem.ForceEndRaid((ruleUid, SComp<KsExtractionRuleComponent>(ruleUid))));
            await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid,
                raid + 1 < raidsToMake.Count ? KsRaidPhase.Intermission : KsRaidPhase.Finished,
                (float) SComp<KsExtractionRuleComponent>(ruleUid).CollapseGrace.TotalSeconds * 2f + 5f);
        }

        CheckTally(tally, themes, raidsToMake.Count);
    }

    /// <summary>
    ///     What only looks at the raid, as it opens.
    /// </summary>
    private void CheckAtTheOpening(KsRaidThemePrototype theme, EntityUid mapUid, Tally tally, string label)
    {
        var raidMap = SComp<KsRaidMapComponent>(mapUid);
        Assert.That(raidMap.Attempts, Is.InRange(1, theme.GenerationAttempts), $"{label}: attempts");
        TestContext.Out.WriteLine($"{label}: made on attempt {raidMap.Attempts} of {theme.GenerationAttempts}");

        KsRaidTestHelpers.SleepNpcs(Pair, mapUid);
        CheckCatwalks(theme, (mapUid, raidMap), label);
        CheckGates(theme, (mapUid, raidMap), label);
        CheckAirlocks(theme, (mapUid, raidMap), label);
        CountStrays(theme, (mapUid, raidMap), tally.StraysOfZone, tally.StrayZones, label);
        CountLootPlaces(theme, mapUid, tally.LootPlaces, label);

        // Whatever placed it: a dungeon layer, a room template, the raid's own fixtures.
        var grid = new Entity<MapGridComponent>(raidMap.GridUid, SComp<MapGridComponent>(raidMap.GridUid));
        tally.WallMountProblems.AddRange(KsRaidWallMountFacing.FindProblems(SEntMan, grid, out var wallMounts, out _).Select(problem => $"{label}: {problem}"));
        TestContext.Out.WriteLine($"{label}: {wallMounts} wall mounts");
        Assert.That(wallMounts, Is.GreaterThan(0), $"{label}: no wall mounts");
        tally.WallMounts += wallMounts;
    }

    private void CheckTally(Tally tally, List<KsRaidThemePrototype> themes, int raids)
    {
        foreach (var zone in tally.StrayZones)
        {
            TestContext.Out.WriteLine($"zone {zone}: {tally.StraysOfZone.GetValueOrDefault(zone)} strays standing at the opening over {raids} raids");
        }

        Assert.That(tally.StrayZones, Is.Not.Empty, "no sector kind of the module's themes has strays");
        Assert.That(tally.StrayZones.Sum(zone => tally.StraysOfZone.GetValueOrDefault(zone)), Is.GreaterThan(0),
            "no stray stood in a sector of a kind with strays in any raid");

        foreach (var theme in themes)
        {
            var (floor, container) = tally.LootPlaces.GetValueOrDefault(theme.ID);
            TestContext.Out.WriteLine($"{theme.ID}: loot on the floor {floor}, in containers {container}, over {Seeds.Length} raids");
            Assert.That(container, Is.Positive, $"{theme.ID}: no loot went into a container over {Seeds.Length} raids");

            if (theme.Power?.Grid != null)
                Assert.That(tally.LeadCuts.GetValueOrDefault(theme.ID), Is.Positive, $"{theme.ID}: no seed of {Seeds.Length} had a sector with Plant doors to lose with its lead");
        }

        TestContext.Out.WriteLine($"{tally.WallMounts} wall mounts over {raids} raids, {tally.WallMountProblems.Count} facing no floor");
        Assert.That(tally.WallMountProblems, Is.Empty, "wall mounts face no floor");

        CheckMarkedFixtures(tally.MarkedFixtures, raids);
    }

    /// <summary>
    ///     Counts the raid's loot on the floor and in containers into <paramref name="places"/> by theme, in fit
    ///         containers only: what a room's template locked away is no part of the count.
    /// </summary>
    private void CountLootPlaces(
        KsRaidThemePrototype theme,
        EntityUid mapUid,
        Dictionary<string, (int Floor, int Container)> places,
        string label)
    {
        var containerSystem = Server.System<SharedContainerSystem>();
        var fitSystem = Server.System<KsRaidLootContainerSystem>();
        var (floor, inContainers) = places.GetValueOrDefault(theme.ID);
        var query = SEntMan.AllEntityQueryEnumerator<KsRaidLootComponent, TransformComponent>();
        while (query.MoveNext(out var lootUid, out _, out var transformComponent))
        {
            if (transformComponent.MapUid != mapUid)
                continue;

            if (!containerSystem.TryGetContainingContainer((lootUid, null, null), out var container))
            {
                floor++;
                continue;
            }

            // Loot in loot (a bag the table drops, with its contents) is not the population's doing.
            if (SEntMan.HasComponent<KsRaidLootComponent>(container.Owner) || SEntMan.HasComponent<ItemComponent>(container.Owner))
                continue;

            // What a room's template put in a locker it keeps shut is loot already, as it always was; only the fit
            // containers are the population's to fill, and the mechanism test checks that it fills no other.
            if (fitSystem.TryGetKind(container.Owner, out _))
                inContainers++;
        }

        places[theme.ID] = (floor, inContainers);
    }

    /// <summary>
    ///     The outer corridors have catwalks, each on the dressing's walkway tile, outside every room and the belt, and
    ///         none under a thing with a floor footprint (a gate in a row across the hallway, which lays its own tile).
    /// </summary>
    private void CheckCatwalks(KsRaidThemePrototype theme, Entity<KsRaidMapComponent> raidMap, string label)
    {
        var dressing = SProtoMan.Index(theme.Dungeon).Layers.OfType<KsCorridorDressingDunGen>().SingleOrDefault();
        Assert.That(dressing, Is.Not.Null, $"{label}: the dungeon {theme.Dungeon} has no corridor dressing");
        Assert.That(dressing!.Walkway, Is.Not.Null, $"{label}: the corridor dressing lays no walkway");

        var grid = (raidMap.Comp.GridUid, SComp<MapGridComponent>(raidMap.Comp.GridUid));
        var roomTiles = raidMap.Comp.Rooms.SelectMany(room => room.Tiles).ToHashSet();
        var footprintTiles = new HashSet<Vector2i>();
        var footprints = SEntMan.AllEntityQueryEnumerator<KsFloorFootprintComponent, TransformComponent>();
        while (footprints.MoveNext(out var footprintUid, out var footprintComponent, out var transformComponent))
        {
            if (transformComponent.MapUid == raidMap.Owner && transformComponent.Anchored && footprintComponent.Tile != null)
                footprintTiles.Add(TileOf(grid, footprintUid));
        }

        var catwalks = 0;
        foreach (var (uid, tile) in PlacedOf(grid, dressing.Walkway!.Value))
        {
            catwalks++;
            Assert.That(footprintTiles, Does.Not.Contain(tile), $"{label}: catwalk {uid} at {tile} is under a gate");
            Assert.That(TileIdAt(grid, tile), Is.EqualTo(dressing.WalkwayTile.Id), $"{label}: catwalk {uid} at {tile}");

            Assert.That(roomTiles, Does.Not.Contain(tile), $"{label}: catwalk {uid} at {tile} is in a room");
            if (raidMap.Comp.BeltBounds is { } belt)
                Assert.That(belt.Contains(tile), Is.False, $"{label}: catwalk {uid} at {tile} is in the belt or the core");
        }

        Assert.That(catwalks, Is.GreaterThan(0), $"{label}: no catwalk in the outer corridors");
        TestContext.Out.WriteLine($"{label}: {catwalks} catwalks");
    }

    /// <summary>
    ///     Every tesla gate the theme places stands on its footprint's tile, and there is at least one.
    /// </summary>
    private void CheckGates(KsRaidThemePrototype theme, Entity<KsRaidMapComponent> raidMap, string label)
    {
        var gatePrototypes = theme.Zones.Where(zone => zone.PassageSecurity != null).Select(zone => zone.PassageSecurity!.Gate).ToHashSet();
        if (theme.ConnectorSecurity is { } connectorSecurity)
            gatePrototypes.Add(connectorSecurity.Gate);

        var grid = (raidMap.Comp.GridUid, SComp<MapGridComponent>(raidMap.Comp.GridUid));
        var gates = 0;
        foreach (var gatePrototype in gatePrototypes)
        {
            Assert.That(SProtoMan.Index(gatePrototype).TryGetComponent<KsFloorFootprintComponent>(out var footprint, SEntMan.ComponentFactory), Is.True,
                $"{label}: the gate {gatePrototype} has no floor footprint");
            Assert.That(footprint!.Tile, Is.Not.Null, $"{label}: the gate {gatePrototype}'s footprint lays no tile");
            foreach (var (uid, tile) in PlacedOf(grid, gatePrototype))
            {
                gates++;
                var tileId = TileIdAt(grid, tile);
                Assert.That(tileId, Is.EqualTo(footprint.Tile!.Value.Id), $"{label}: gate {uid} at {tile}");
            }
        }

        Assert.That(gates, Is.GreaterThan(0), $"{label}: no tesla gate");
        TestContext.Out.WriteLine($"{label}: {gates} gates");
    }

    /// <summary>
    ///     Every airlock is its area's: the gate and connector rooms' doors the theme's gate airlock, the rest their
    ///         zone's. An area the theme leaves as the dungeon made it fails, as a look is set for every area.
    /// </summary>
    private void CheckAirlocks(KsRaidThemePrototype theme, Entity<KsRaidMapComponent> raidMap, string label)
    {
        var gateDoorTiles = raidMap.Comp.Gates.SelectMany(gate => new[] { gate.DoorA, gate.DoorB })
            .Concat(raidMap.Comp.Connectors.SelectMany(connector => new[] { connector.OuterDoor, connector.InnerDoor }))
            .ToHashSet();

        var grid = new Entity<MapGridComponent>(raidMap.Comp.GridUid, SComp<MapGridComponent>(raidMap.Comp.GridUid));
        var airlocks = Server.System<KsRaidTileSystem>().GetAirlocks(raidMap.Comp, grid);
        Assert.That(airlocks, Is.Not.Empty, $"{label}: no airlock");
        foreach (var airlock in airlocks)
        {
            // A door mapped inside a room template keeps its own prototype (the live atlases map none at the moment).
            if (!raidMap.Comp.DoorTiles.Contains(airlock.Tile) && !gateDoorTiles.Contains(airlock.Tile))
                continue;

            var wanted = gateDoorTiles.Contains(airlock.Tile) && theme.GateAirlock is { } gateAirlock
                ? gateAirlock
                : theme.Zones[airlock.Zone].Airlock;

            Assert.That(wanted, Is.Not.Null, $"{label}: the airlock at {airlock.Tile}, of zone {airlock.Zone}, has no look set for its area");
            Assert.That(SEntMan.GetComponent<MetaDataComponent>(airlock.Uid).EntityPrototype?.ID, Is.EqualTo(wanted!.Value.Id),
                $"{label}: the airlock at {airlock.Tile}, of zone {airlock.Zone}");
        }
    }

    /// <summary>
    ///     Counts the NPCs of each zone's strays standing in rooms of that zone.
    /// </summary>
    private void CountStrays(KsRaidThemePrototype theme, Entity<KsRaidMapComponent> raidMap, Dictionary<int, int> straysOfZone, HashSet<int> strayZones, string label)
    {
        var grid = (raidMap.Comp.GridUid, SComp<MapGridComponent>(raidMap.Comp.GridUid));
        for (var zone = 0; zone < theme.Zones.Count; zone++)
        {
            if (theme.Zones[zone].Strays is not { } strays)
                continue;

            strayZones.Add(zone);
            var zoneTiles = raidMap.Comp.Rooms.Where(room => room.Zone == zone).SelectMany(room => room.Tiles).ToHashSet();
            var ownNpcs = theme.Zones[zone].Npcs.Select(entry => entry.Entity).ToHashSet();
            var standing = strays.Npcs.Where(entry => !ownNpcs.Contains(entry.Entity))
                .Sum(entry => OnMapOf(raidMap.Owner, entry.Entity).Count(uid => zoneTiles.Contains(TileOf(grid, uid))));
            straysOfZone[zone] = straysOfZone.GetValueOrDefault(zone) + standing;

            // Planned: those standing and those still to arrive.
            var planned = SEntMan.TryGetComponent<KsRaidReinforcementStateComponent>(raidMap.Owner, out var reinforcementState)
                ? reinforcementState.Groups.Values.Where(group => group.Strays && group.Zone == zone).Sum(group => group.Target)
                : standing;
            var sectors = raidMap.Comp.Sectors.Count(sector => sector.Zone == zone);
            TestContext.Out.WriteLine($"{label}: zone {zone}: {sectors} sectors, {standing} strays standing of {planned} planned");
        }
    }

    /// <summary>
    ///     With the plant on, every <see cref="KsRaidDoorPower.Plant"/> airlock has power, and every
    ///         <see cref="KsRaidDoorPower.Always"/> one; with it off, only the latter; and back on. Writes what the generator gives
    ///         against what it can.
    /// </summary>
    private async Task CheckDoorPower(KsRaidThemePrototype theme, EntityUid mapUid, string label)
    {
        foreach (var on in new[] { true, false, true })
        {
            await Server.WaitPost(() => Server.System<KsRaidPowerSystem>().TrySwitchPower(mapUid, on));

            // The district grid's chain settles by batteries filling and draining, not in a fixed number of ticks.
            var settled = await WaitUntil(() => DoorPowerHolds(theme, mapUid, on, out _));
            TestContext.Out.WriteLine($"{label}: plant {(on ? "on" : "off")}, doors settled after {settled} ticks");
            await Server.WaitAssertion(() =>
            {
                var holds = DoorPowerHolds(theme, mapUid, on, out var problem);
                if (on)
                    WriteDraw(mapUid, label);

                Assert.That(holds, Is.True, $"{label}: {problem} (plant {(on ? "on" : "off")})");
            });
        }
    }

    /// <summary>
    ///     Whether the <see cref="KsRaidDoorPower.Plant"/> airlocks have power exactly when <paramref name="on"/> and the
    ///         <see cref="KsRaidDoorPower.Always"/> ones always; otherwise what is wrong.
    /// </summary>
    private bool DoorPowerHolds(KsRaidThemePrototype theme, EntityUid mapUid, bool on, out string problem)
    {
        var raidMap = SComp<KsRaidMapComponent>(mapUid);
        var grid = new Entity<MapGridComponent>(raidMap.GridUid, SComp<MapGridComponent>(raidMap.GridUid));
        var airlocks = Server.System<KsRaidTileSystem>().GetAirlocks(raidMap, grid);
        var plant = airlocks.Where(airlock => theme.Zones[airlock.Zone].DoorPower == KsRaidDoorPower.Plant).Select(airlock => airlock.Uid).ToList();
        var always = airlocks.Where(airlock => theme.Zones[airlock.Zone].DoorPower == KsRaidDoorPower.Always).Select(airlock => airlock.Uid).ToList();
        Assert.That(plant, Is.Not.Empty, "no airlock follows the plant");
        Assert.That(always, Is.Not.Empty, "no airlock is always powered");

        var wrongPlant = plant.Count(uid => SComp<AirlockComponent>(uid).Powered != on);
        var unpoweredAlways = always.Count(uid => !SComp<AirlockComponent>(uid).Powered);
        problem = $"of {plant.Count} Plant airlocks, {wrongPlant} do not have power exactly while the plant runs; of {always.Count} Always airlocks, {unpoweredAlways} have no power";
        return wrongPlant == 0 && unpoweredAlways == 0;
    }

    /// <summary>
    ///     Runs ticks until <paramref name="condition"/> (evaluated on the server) holds, up to <see cref="SettleCapTicks"/>;
    ///         the caller asserts afterwards, so a timeout reads as the assertion's own failure.
    /// </summary>
    private async Task<int> WaitUntil(Func<bool> condition)
    {
        for (var tick = 0; tick < SettleCapTicks; tick++)
        {
            var holds = false;
            await Server.WaitPost(() => holds = condition());
            if (holds)
                return tick;

            await Pair.RunTicksSync(1);
        }

        return SettleCapTicks;
    }

    /// <summary>
    ///     Writes what the plant gives against what it can, and what every enabled receiver on the map asks for.
    /// </summary>
    private void WriteDraw(EntityUid mapUid, string label)
    {
        if (SComp<KsRaidPowerComponent>(mapUid).Generator is not { } generatorUid)
            return;

        var asked = 0f;
        var receivers = SEntMan.AllEntityQueryEnumerator<ApcPowerReceiverComponent, TransformComponent>();
        while (receivers.MoveNext(out _, out var receiverComponent, out var transformComponent))
        {
            if (transformComponent.MapUid == mapUid && receiverComponent.NeedsPower && !receiverComponent.PowerDisabled)
                asked += receiverComponent.Load;
        }

        var supplier = SComp<PowerSupplierComponent>(generatorUid);
        TestContext.Out.WriteLine($"{label}: the plant gives {supplier.CurrentSupply:0} W of {supplier.MaxSupply:0} W; receivers on the map ask {asked:0} W");
    }

    private Vector2i TileOf((EntityUid Uid, MapGridComponent Grid) grid, EntityUid uid)
    {
        return Server.System<SharedMapSystem>().TileIndicesFor(grid.Uid, grid.Grid, SComp<TransformComponent>(uid).Coordinates);
    }

    private List<EntityUid> OnMapOf(EntityUid mapUid, EntProtoId prototype)
    {
        var found = new List<EntityUid>();
        var query = SEntMan.AllEntityQueryEnumerator<MetaDataComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var metaDataComponent, out var transformComponent))
        {
            if (transformComponent.MapUid == mapUid && metaDataComponent.EntityPrototype?.ID == prototype.Id)
                found.Add(uid);
        }

        return found;
    }

    private IEnumerable<(EntityUid Uid, Vector2i Tile)> PlacedOf((EntityUid Uid, MapGridComponent Grid) grid, EntProtoId prototype)
    {
        var mapUid = SComp<TransformComponent>(grid.Uid).MapUid!.Value;
        return OnMapOf(mapUid, prototype).Select(uid => (uid, TileOf(grid, uid)));
    }

    private string TileIdAt((EntityUid Uid, MapGridComponent Grid) grid, Vector2i tile)
    {
        var tileRef = Server.System<SharedMapSystem>().GetTileRef(grid.Uid, grid.Grid, tile);
        return ((ContentTileDefinition) Server.ResolveDependency<ITileDefinitionManager>()[tileRef.Tile.TypeId]).ID;
    }
}
