#nullable enable
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Tests._KS14.Extraction.Golden;
using Content.Server._KS14.Extraction.Generation;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Themes;
using NUnit.Framework;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The same seed must make the same raid, tile for tile and entity for entity, after any change to how it is
///         made. Each case here generates a theme's dungeon alone, and a whole raid through the real
///         <see cref="KsRaidGenerationJob"/>, from a fixed seed, and compares a digest of the result (see
///         <see cref="KsRaidGoldenSnapshot"/>) with the one recorded in <see cref="Expected"/>. Themes are this
///         fixture's own, so tuning the live module's raids cannot move a golden.
/// </summary>
/// <remarks>
///     <para>
///         Re-recording is legitimate only when what a seed generates is changed on purpose: a new stage, a different
///             draw, a new room pack in the test data. A refactor, a rename or a move must NOT re-record: if this
///             test fails after one, the refactor changed the generated raid (usually the order or number of random
///             draws) and the refactor is what to fix. To re-record, run the test: its failure prints every
///             changed or missing line as <c>["case"] = "digest",</c>, ready to paste into <see cref="Expected"/>.
///     </para>
///     <para>
///         Finding where a raid diverged: set <c>KS_RAID_GOLDEN_DIR</c> to a folder before running on the code that
///             still makes the old raid. Every case's full canonical dump is written there when its file is not
///             there yet. Run again with the same variable on the changed code and the failure names the first
///             line, tile or entity, that differs. Delete the folder to take a new baseline.
///     </para>
/// </remarks>
[TestFixture]
[TestOf(typeof(KsRaidGenerationJob))]
public sealed class KsRaidGoldenLayoutTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    private const string DumpDirectoryVariable = "KS_RAID_GOLDEN_DIR";

    private static readonly int[] Seeds = [1, 2, 3, 4];

    private readonly EntProtoId _extractionPoint = "KsTestGoldenBeacon";

    // Stages are told apart on the map by these: each config lists what its theme turns on, and a seed set that
    // places none of one would leave that stage's draws unguarded.
    private static readonly string[] FacilityStages =
    [
        "KsTestBusGenerator", "KsTestGoldenGate", "KsTestGoldenShieldGen", "KsTestRaidNpcA", "KsTestGoldenLoot",
        "KsTestGoldenTripwireShort", "KsTestGoldenTurret", "KsTestGoldenHotSource", "KsTestGoldenBreachEdge",
        "KsTestRaidBusLight", "KsTestRaidWorkLight", "KsTestGoldenBeacon",
    ];

    private static readonly string[] SectoredStages =
    [
        "KsTestBusGenerator", "KsTestRaidNpcA", "KsTestRaidNpcB", "KsTestGoldenLoot", "KsTestGoldenTripwire",
        "KsTestGoldenTurret", "KsTestGoldenBeacon",
    ];

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestGoldenBeacon
  components:
  - type: Transform
    anchored: true

- type: entity
  id: KsTestGoldenGate
  components:
  - type: Transform
    anchored: true

- type: entity
  id: KsTestGoldenShieldGen
  components:
  - type: Transform
    anchored: true
  - type: KsFieldGenerator
    range: 4
    fieldProto: KsTestGoldenGate

- type: entity
  id: KsTestGoldenTripwire
  components:
  - type: Transform
    anchored: true
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      beam:
        hard: false
        shape:
          !type:PhysShapeAabb
          bounds: ""-0.08,-2.5,0.08,0.5""
        mask:
        - MobImpassable
  - type: KsTripwire
    length: 3

- type: entity
  id: KsTestGoldenTripwireShort
  components:
  - type: Transform
    anchored: true
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      beam:
        hard: false
        shape:
          !type:PhysShapeAabb
          bounds: ""-0.08,-0.5,0.08,0.5""
        mask:
        - MobImpassable
  - type: KsTripwire
    length: 1

- type: entity
  id: KsTestGoldenTurret
  components:
  - type: Transform
    anchored: true

- type: entity
  id: KsTestGoldenConsole
  parent: KsRaidTurretConsole

- type: entity
  id: KsTestGoldenSign
  components:
  - type: WallMount
  - type: Transform

- type: entity
  id: KsTestGoldenHotSource
  components:
  - type: Transform
    anchored: true
  - type: NpcTileDanger
    dangers: Radiation

- type: entity
  id: KsTestGoldenBreachEdge
  components:
  - type: Transform
    anchored: true
  - type: NpcTileDanger
    dangers: Void

- type: entity
  id: KsTestGoldenLoot
  components:
  - type: Transform

- type: entityTable
  id: KsTestGoldenLootTable
  table: !type:AllSelector
    children:
    - id: KsTestGoldenLoot

# Every stage on, on the powered core dungeon with one-tile corridors: power, a guarded core, and in the middle zone
# NPCs, loot, gates in the passages, tripwires, turrets with their control room and hot rooms; breaches and work
# lights in the outer one; corridor lights in the middle.
- type: ksRaidTheme
  id: KsTestRaidThemeGoldenFacility
  dungeon: KsTestRaidConfigNarrow
  requireCore: true
  insertionCount: 2
  extractionCount: 2
  minExtractionDistance: 2
  minReachableRooms: 3
  npcSafeDistance: 3
  power:
    generator: KsTestBusGenerator
    injector: KsTestBusInjector
    cable: CableApcExtension
  connectorSecurity:
    gate: KsTestGoldenGate
    shieldGenerator: KsTestGoldenShieldGen
  turretControl:
    console: KsTestGoldenConsole
    warningSign: KsTestGoldenSign
    directionSign: KsTestGoldenSign
    roomSign: KsTestGoldenSign
  zones:
  - maxDistanceFraction: 0.5
    lights: KsTestRaidWorkLights
    lightRollsPerRoom: 1
    breaches:
      minPerGroup: 2
      maxPerGroup: 3
      width: 2
      islandLoot: KsTestGoldenLootTable
      doorSign: KsTestGoldenSign
      edgeMarker: KsTestGoldenBreachEdge
      minDetour: 8
  - powered: true
    npcBudgetPerRoom: 3
    npcs:
    - entity: KsTestRaidNpcA
    - entity: KsTestRaidNpcA
      count: 2
      cost: 2
    loot: KsTestGoldenLootTable
    lootRollsPerRoom: 2
    corridorLights: KsTestRaidBusLights
    corridorLightSpacing: 6
    passageSecurity:
      gate: KsTestGoldenGate
      chance: 1
      maxPerZone: 5
      minSpacing: 3
      safeDistance: 3
    tripwires:
      tripwire: KsTestGoldenTripwireShort
      minPerGroup: 2
      maxPerGroup: 3
      minSpacing: 4
      safeDistance: 4
    turrets:
      turret: KsTestGoldenTurret
      minPerGroup: 3
      maxPerGroup: 4
      minSpacing: 4
      clearance: 5
    hotRooms:
      source: KsTestGoldenHotSource
      loot: KsTestGoldenLootTable
      minPerGroup: 1
      maxPerGroup: 2
      doorSign: KsTestGoldenSign
      minFreeTiles: 8
  - powered: true

# The sectored dungeon with ring zones: two kinds of outer sector, the belt and the core.
- type: ksRaidTheme
  id: KsTestRaidThemeGoldenSectored
  dungeon: KsTestDungeonSectored
  requireCore: true
  minCoreWalkRatio: 1.5
  insertionCount: 2
  extractionCount: 2
  minExtractionDistance: 20
  npcSafeDistance: 3
  power:
    generator: KsTestBusGenerator
    injector: KsTestBusInjector
    cable: CableApcExtension
  turretControl:
    console: KsTestGoldenConsole
  zones:
  - ring: Outer
    sectorWeight: 1
    minSectors: 1
    npcBudgetPerRoom: 3
    npcs:
    - entity: KsTestRaidNpcA
    loot: KsTestGoldenLootTable
    lootRollsPerRoom: 2
    tripwires:
      tripwire: KsTestGoldenTripwire
      minPerGroup: 2
      maxPerGroup: 3
      minSpacing: 4
      safeDistance: 4
  - ring: Outer
    sectorWeight: 2
    maxSectors: 2
    npcBudgetPerRoom: 2
    npcs:
    - entity: KsTestRaidNpcB
    turrets:
      turret: KsTestGoldenTurret
      minPerGroup: 3
      maxPerGroup: 4
      minSpacing: 4
      clearance: 5
  - ring: Belt
  - ring: Core
    powered: true

# The sectored dungeon with the district power grid: a substation strip per district, the HV trunk and its lead
# cable, one load channel per district. The live chain's machines, as the strips are what is being guarded.
- type: ksRaidTheme
  id: KsTestRaidThemeGoldenGrid
  dungeon: KsTestDungeonSectored
  requireCore: true
  minCoreWalkRatio: 1.5
  insertionCount: 2
  extractionCount: 2
  minExtractionDistance: 20
  npcSafeDistance: 3
  power:
    generator: KsRaidPlantGeneratorHv
    injector: KsRaidBusRelay
    cable: CableApcExtension
    joinNetwork: false
    grid:
      trunkCable: KsRaidCableHv
      leadCable: KsRaidCableHvLead
      feederCable: KsRaidCableMv
      substation: KsRaidSubstation
      apc: KsRaidApc
      relay: KsRaidBusRelay
      roomSign: SignElectricalMed
  zones:
  - ring: Outer
    sectorWeight: 1
    minSectors: 1
    corridorLights: KsTestRaidBusLights
    corridorLightSpacing: 4
  - ring: Outer
    sectorWeight: 2
    maxSectors: 2
    corridorLights: KsTestRaidBusLights
    corridorLightSpacing: 4
  - ring: Belt
    corridorLights: KsTestRaidBusLights
    corridorLightSpacing: 4
  - ring: Core
    powered: true
    corridorLights: KsTestRaidBusLights
    corridorLightSpacing: 4
";

    private static readonly string[] GridStages =
    [
        "KsRaidPlantGeneratorHv", "KsRaidSubstation", "KsRaidApc", "KsRaidBusRelay", "KsRaidCableHvLead", "KsRaidCableHv",
        "KsRaidCableMv", "KsTestRaidBusLight", "KsTestGoldenBeacon",
    ];

    private sealed record Config(string Name, ProtoId<KsRaidThemePrototype> Theme, string[] Stages);

    private static readonly Config Plain = new("Plain", "KsTestRaidThemePopulated", ["KsTestRaidNpcA", "KsTestRaidNpcB", "KsTestRaidLoot", "KsTestGoldenBeacon"]);
    private static readonly Config Facility = new("Facility", "KsTestRaidThemeGoldenFacility", FacilityStages);
    private static readonly Config Sectored = new("Sectored", "KsTestRaidThemeGoldenSectored", SectoredStages);
    private static readonly Config Grid = new("Grid", "KsTestRaidThemeGoldenGrid", GridStages);

    /// <summary>
    ///     The recorded digests, one per config, seed and kind (<c>dungeon</c> alone, or the whole <c>raid</c>). See
    ///         the remarks of the fixture before changing a line.
    /// </summary>
    private static readonly Dictionary<string, string> Expected = new()
    {
        ["Facility 1 dungeon"] = "dungeon=39:13dc0ca8d268 tiles=1606:6f2fa7754ace entities=1595:fd43166bbda7",
        ["Facility 1 raid"] = "layout=22:dbc94c0e2380 tiles=1606:0a568e51e32b entities=520:312334693130",
        ["Facility 2 dungeon"] = "dungeon=39:59f2ec37dbfa tiles=1488:7a5445c4cf8b entities=1503:eca54164ff94",
        ["Facility 2 raid"] = "layout=23:cc8e19b5927b tiles=1488:7a5445c4cf8b entities=489:8748343f2e97",
        ["Facility 3 dungeon"] = "dungeon=37:425323070785 tiles=1538:cdf6956c136e entities=1548:7614457f9d34",
        ["Facility 3 raid"] = "layout=21:9b383546df0d tiles=1532:5ef2bee52969 entities=472:d5e97e91c979",
        ["Facility 4 dungeon"] = "dungeon=39:f1f6e03012fe tiles=1720:c5738802a7a1 entities=1783:4327a152affc",
        ["Facility 4 raid"] = "layout=23:e6e739bfc3be tiles=1707:c90c50aa5a52 entities=510:a68be5715ce5",
        ["Grid 1 dungeon"] = "dungeon=154:72cbffba5cd2 tiles=7278:9ff1c71fb905 entities=5396:c4c297d82961",
        ["Grid 1 raid"] = "layout=78:b273944ea198 tiles=7278:cbad58748e8d entities=1390:6c50581e8302",
        ["Grid 2 dungeon"] = "dungeon=122:b015f294e9f6 tiles=6606:0cd6c65b9a60 entities=5089:872dd9299778",
        ["Grid 2 raid"] = "layout=65:ceaf745a3d16 tiles=6606:053c79ea0ee2 entities=1257:f13de0f1f07a",
        ["Grid 3 dungeon"] = "dungeon=147:ab120f91a297 tiles=7303:71bfd779400c entities=5446:03a613cdf477",
        ["Grid 3 raid"] = "layout=75:ca459a02fa25 tiles=7303:dc447eb808f1 entities=1350:0e51ea56f8bf",
        ["Grid 4 dungeon"] = "dungeon=148:623fc5392b8a tiles=6787:3611ff8b4b47 entities=5292:409969811420",
        ["Grid 4 raid"] = "layout=74:5c66d24054ab tiles=6787:fbc893e54124 entities=1500:eca1130bfc69",
        ["Plain 1 dungeon"] = "dungeon=18:33bd2a1f4d01 tiles=1638:eb3bf77917dd entities=1214:4199acd32399",
        ["Plain 1 raid"] = "layout=19:f7e7ca0f651a tiles=1638:eb3bf77917dd entities=251:3b8a0a6fccc7",
        ["Plain 2 dungeon"] = "dungeon=18:85d9f3f951fe tiles=1707:d7c9bc3041fd entities=1282:a8119ccc043f",
        ["Plain 2 raid"] = "layout=19:5ffb5dcbec4b tiles=1707:d7c9bc3041fd entities=247:b82bcfd57b7d",
        ["Plain 3 dungeon"] = "dungeon=18:b6dc340ff2eb tiles=1733:bc585321917e entities=1272:a212b6218cc1",
        ["Plain 3 raid"] = "layout=17:d042e69dc250 tiles=1733:075975cb7f05 entities=242:546bcc681c21",
        ["Plain 4 dungeon"] = "dungeon=18:354890154273 tiles=1985:26cf15ce3af4 entities=1440:41d7d0cf4b86",
        ["Plain 4 raid"] = "layout=19:6092f563ca90 tiles=1985:26cf15ce3af4 entities=299:e414e8b86917",
        ["Sectored 1 dungeon"] = "dungeon=154:72cbffba5cd2 tiles=7278:9ff1c71fb905 entities=5396:c4c297d82961",
        ["Sectored 1 raid"] = "layout=78:aecedf688a99 tiles=7278:92e9c9c84eb5 entities=847:2d89625e028a",
        ["Sectored 2 dungeon"] = "dungeon=122:b015f294e9f6 tiles=6606:0cd6c65b9a60 entities=5089:872dd9299778",
        ["Sectored 2 raid"] = "layout=65:6ef4e5b3f5b4 tiles=6606:0cd6c65b9a60 entities=752:5b2715e14596",
        ["Sectored 3 dungeon"] = "dungeon=147:ab120f91a297 tiles=7303:71bfd779400c entities=5446:03a613cdf477",
        ["Sectored 3 raid"] = "layout=75:bb21246a0bae tiles=7303:d35b9a427bba entities=783:5ab4119af7f7",
        ["Sectored 4 dungeon"] = "dungeon=148:623fc5392b8a tiles=6787:3611ff8b4b47 entities=5292:409969811420",
        ["Sectored 4 raid"] = "layout=74:2509f6248fd6 tiles=6787:a177c3cc6d35 entities=831:1788c3a0178b",
    };

    [Test]
    public Task PlainThemeMakesTheRecordedMaps()
    {
        return CheckConfig(Plain);
    }

    [Test]
    public Task FacilityThemeMakesTheRecordedMaps()
    {
        return CheckConfig(Facility);
    }

    [Test]
    public Task SectoredThemeMakesTheRecordedMaps()
    {
        return CheckConfig(Sectored);
    }

    [Test]
    public Task GridThemeMakesTheRecordedMaps()
    {
        return CheckConfig(Grid);
    }

    private async Task CheckConfig(Config config)
    {
        var theme = SProtoMan.Index(config.Theme);
        var mismatches = new List<string>();
        var recordLines = new List<string>();
        var placed = new HashSet<string>();

        foreach (var seed in Seeds)
        {
            var dungeon = await KsRaidGoldenGeneration.SnapshotDungeon(Pair, theme, seed);
            Compare(config, seed, "dungeon", dungeon, mismatches, recordLines);

            var raid = await KsRaidGoldenGeneration.SnapshotRaid(Pair, theme, _extractionPoint, seed);
            Compare(config, seed, "raid", raid, mismatches, recordLines);

            foreach (var line in raid.Sections.Where(section => section.Name == "entities").SelectMany(section => section.Lines))
            {
                placed.Add(line.Split(' ')[0]);
            }
        }

        // A stage that placed nothing on any seed guards nothing: the theme is wrong, not the generator.
        var missing = config.Stages.Where(stage => !placed.Contains(stage)).ToList();
        Assert.That(missing, Is.Empty, $"{config.Name}: no seed placed these, so the test would not notice their draws moving; fix the test theme");

        Assert.That(mismatches, Is.Empty, $"{config.Name}: the generated maps changed. If that is on purpose, paste over the lines of {config.Name} in Expected:\n{string.Join('\n', recordLines)}\n");
    }

    private static void Compare(Config config, int seed, string kind, KsRaidGoldenSnapshot snapshot, List<string> mismatches, List<string> recordLines)
    {
        var key = $"{config.Name} {seed} {kind}";
        var digest = snapshot.Digest();
        var difference = WriteOrReadBaseline(key, snapshot);

        if (Expected.TryGetValue(key, out var recorded) && recorded == digest)
            return;

        var what = recorded == null
            ? "has no recorded digest"
            : string.Join("; ", snapshot.DescribeDifferences(recorded));
        mismatches.Add($"{key}: {what}{(difference == null ? "" : "\n    " + difference.Replace("\n", "\n    "))}");
        recordLines.Add($"        [\"{key}\"] = \"{digest}\",");
    }

    /// <summary>
    ///     With <see cref="DumpDirectoryVariable"/> set: writes the snapshot as that case's baseline if there is none,
    ///         else returns where it first differs from the baseline.
    /// </summary>
    private static string? WriteOrReadBaseline(string key, KsRaidGoldenSnapshot snapshot)
    {
        var directory = Environment.GetEnvironmentVariable(DumpDirectoryVariable);
        if (string.IsNullOrEmpty(directory))
            return null;

        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, key.Replace(' ', '_') + ".txt");
        if (!File.Exists(path))
        {
            File.WriteAllText(path, snapshot.ToText());
            return null;
        }

        return snapshot.FirstDifferenceFrom(File.ReadAllText(path));
    }
}
