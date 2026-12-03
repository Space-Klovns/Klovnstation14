using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The prototypes the extraction mechanism tests share. Every pair loads every <c>[TestPrototypes]</c> field of the
///         assembly, so they are declared once, here, and the fixtures only name their ids. Geometry comes from
///         upstream's room presets; nothing here is the module's data.
/// </summary>
public static class KsRaidTestPrototypes
{
    public const string RuleId = "KsTestExtractionRule";
    public const string ThemeId = "KsTestRaidTheme";
    public const string IsolatedRuleId = "KsTestExtractionRuleIsolated";
    public const string IsolatedThemeId = "KsTestRaidThemeIsolated";
    public const string BeaconId = "KsTestRaidBeacon";
    public const string HandBuiltThemeId = "KsTestRaidThemeHandBuilt";
    public const string ZonedThemeId = "KsTestRaidThemeZoned";
    public const string MobBlockerId = "KsTestRaidMobBlocker";
    public const string OwnerMobId = "KsTestExtractionOwnerMob";
    public const string PadId = "KsTestRaidPad";
    public const string MobId = "KsTestRaidMob";
    public const string RespawnRuleId = "KsTestExtractionGhostRespawn";
    public const string LongRuleId = "KsTestExtractionRuleLong";
    public const string PopulatedRuleId = "KsTestExtractionRulePopulated";
    public const string PopulatedThemeId = "KsTestRaidThemePopulated";
    public const string CappedRuleId = "KsTestExtractionRuleCapped";
    public const string CappedThemeId = "KsTestRaidThemeCapped";
    public const string CrowdedRuleId = "KsTestExtractionRuleCrowded";
    public const string PerRaidRuleId = "KsTestExtractionRulePerRaid";
    public const string PerRaidThemeId = "KsTestRaidThemePerRaid";
    public const string NpcAId = "KsTestRaidNpcA";
    public const string NpcBId = "KsTestRaidNpcB";
    public const string LootId = "KsTestRaidLoot";
    public const string VoidItemId = "KsTestRaidVoidItem";

    [TestPrototypes]
    private const string All = @"
- type: dungeonConfig
  id: KsTestRaidConfig
  layers:
  - !type:PrefabDunGen
    roomWhitelist:
      tags:
      - SalvageExperiment
    presets:
    - Bucket
    - Wow

  - !type:CorridorDunGen
    width: 3
    tile: FloorSteel

  - !type:RoomEntranceDunGen
    tile: FloorSteel
    contents: BaseAirlock

  - !type:BoundaryWallDunGen
    wall: WallSolid
    cornerWall: WallReinforced
    tile: FloorSteel

# The same rooms with no corridors or doors between them: every room is walled in on its own.
- type: dungeonConfig
  id: KsTestRaidConfigIsolated
  layers:
  - !type:PrefabDunGen
    roomWhitelist:
      tags:
      - SalvageExperiment
    presets:
    - Bucket
    - Wow

  - !type:BoundaryWallDunGen
    wall: WallSolid
    cornerWall: WallReinforced
    tile: FloorSteel

- type: ksRaidTheme
  id: KsTestRaidTheme
  dungeon: KsTestRaidConfig
  insertionCount: 2
  extractionCount: 2
  minExtractionDistance: 8
  minReachableRooms: 3
  npcSafeDistance: 10
  decoherence:
    updateInterval: 0.5
    gainPerSecond: 0.5
    decayPerSecond: 0.25
    damagePerSecond:
      types:
        Cellular: 2
    relocationDamage:
      types:
        Blunt: 1
    relocationStun: 2
    itemLossDelay: 2
  zones:
  - maxDistanceFraction: 0.2
  - maxDistanceFraction: 0.6
  - {}

- type: ksRaidTheme
  id: KsTestRaidThemeIsolated
  dungeon: KsTestRaidConfigIsolated
  minReachableRooms: 3
  generationAttempts: 3
  zones:
  - {}

# For layouts on grids built by hand; the dungeon is never generated.
- type: ksRaidTheme
  id: KsTestRaidThemeHandBuilt
  dungeon: KsTestRaidConfig
  insertionCount: 1
  extractionCount: 1
  minExtractionDistance: 2
  minReachableRooms: 2
  zones:
  - {}

# For layouts on grids built by hand, in three zones by distance.
- type: ksRaidTheme
  id: KsTestRaidThemeZoned
  dungeon: KsTestRaidConfig
  insertionCount: 1
  extractionCount: 1
  minExtractionDistance: 2
  minReachableRooms: 3
  zones:
  - maxDistanceFraction: 0.34
  - maxDistanceFraction: 0.67
  - {}

# A plain item, for what raw bluespace does to loose things.
- type: entity
  parent: BaseItem
  id: KsTestRaidVoidItem

# Stops a walking mob without the Impassable layer, as airlocks and machines do.
- type: entity
  id: KsTestRaidMobBlocker
  components:
  - type: Transform
    anchored: true
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeAabb
          bounds: -0.49,-0.49,0.49,0.49
        layer:
        - HumanoidBlockLayer

- type: entity
  parent: KsRaidExtractionBeacon
  id: KsTestRaidBeacon
  components:
  - type: KsExtractionPoint
    extractDelay: 0.5

- type: entity
  parent: KsRaidDeployPad
  id: KsTestRaidPad
  components:
  - type: KsRaidDeployPad
    deployDelay: 0.5

# Can use the pad and the beacon, and dies of the purge.
- type: entity
  id: KsTestRaidMob
  components:
  - type: MindContainer
  - type: MobState
  - type: MobThresholds
    thresholds:
      0: Alive
      100: Dead
  - type: Damageable
  - type: Injurable
    damageContainer: Biological
  - type: DoAfter
  - type: ComplexInteraction

- type: entity
  parent: BaseGameRule
  id: KsTestExtractionGhostRespawn
  components:
  - type: KsGhostRespawnOverrideRule
    enabled: true
    alwaysStartTimer: false
    cooldown: 0
    penalty: 0

- type: entity
  parent: BaseGameRule
  id: KsTestExtractionRule
  components:
  - type: KsExtractionRule
    firstRaidDelay: 0
    intermission: 0.5
    collapseGrace: 1
    purgeDamage:
      types:
        Blunt: 50
    purgeDamageInterval: 0.25
    roundEndCountdown: 600
    extractionPoint: KsTestRaidBeacon
    raids:
    - duration: 3
      themes:
      - KsTestRaidTheme
      warnings:
      - 1
    - duration: 2
      themes:
      - KsTestRaidTheme
      warnings:
      - 1

# One raid that lasts until a test ends it.
- type: entity
  parent: BaseGameRule
  id: KsTestExtractionRuleLong
  components:
  - type: KsExtractionRule
    firstRaidDelay: 0
    collapseGrace: 1
    purgeDamage:
      types:
        Blunt: 50
    purgeDamageInterval: 0.25
    roundEndCountdown: 600
    extractionPoint: KsTestRaidBeacon
    raids:
    - duration: 600
      themes:
      - KsTestRaidTheme

- type: entity
  parent: BaseGameRule
  id: KsTestExtractionRuleIsolated
  components:
  - type: KsExtractionRule
    firstRaidDelay: 0
    roundEndCountdown: 600
    raids:
    - duration: 3
      themes:
      - KsTestRaidThemeIsolated

# Population. Zone 0 is the safe radius and holds nothing, zone 1 holds A (alone and in pairs), zone 2 holds B and loot.
- type: ksRaidTheme
  id: KsTestRaidThemePopulated
  dungeon: KsTestRaidConfig
  insertionCount: 2
  extractionCount: 2
  minExtractionDistance: 8
  minReachableRooms: 3
  npcSafeDistance: 14
  zones:
  - maxDistanceFraction: 0.15
  - maxDistanceFraction: 0.6
    npcBudgetPerRoom: 3
    npcs:
    - entity: KsTestRaidNpcA
    - entity: KsTestRaidNpcA
      count: 2
      cost: 2
  - npcBudgetPerRoom: 2
    npcs:
    - entity: KsTestRaidNpcB
    loot: KsTestRaidLootTable
    lootRollsPerRoom: 2

# Budgets far past the cap, and rooms to take it: the cap is what stops the filling.
- type: ksRaidTheme
  id: KsTestRaidThemeCapped
  dungeon: KsTestRaidConfig
  insertionCount: 2
  extractionCount: 2
  minExtractionDistance: 8
  minReachableRooms: 3
  npcSafeDistance: 2
  maxNpcs: 3
  zones:
  - npcBudgetPerRoom: 50
    npcs:
    - entity: KsTestRaidNpcA

# The outer zone could fill the whole NPC cap with B, and the inner zone's budget could place A in every room: A is
# capped to one per raid, and that one must not be crowded out by B.
- type: ksRaidTheme
  id: KsTestRaidThemePerRaid
  dungeon: KsTestRaidConfig
  insertionCount: 2
  extractionCount: 2
  minExtractionDistance: 8
  minReachableRooms: 3
  npcSafeDistance: 2
  maxNpcs: 6
  zones:
  - maxDistanceFraction: 0.5
    npcBudgetPerRoom: 50
    npcs:
    - entity: KsTestRaidNpcB
  - npcBudgetPerRoom: 5
    npcs:
    - entity: KsTestRaidNpcA
      maxPerRaid: 1

# Every free tile of every room is taken, whatever the safe radius: only the tiles kept for insertions and extractions
# can stay empty.
- type: ksRaidTheme
  id: KsTestRaidThemeCrowded
  dungeon: KsTestRaidConfig
  insertionCount: 2
  extractionCount: 2
  minExtractionDistance: 8
  minReachableRooms: 3
  npcSafeDistance: -1
  maxNpcs: 100000
  zones:
  - npcBudgetPerRoom: 100000
    npcs:
    - entity: KsTestRaidNpcA

# Dies to nothing, asleep from the start as a dungeon's mobs are, and offers itself to ghosts.
- type: entity
  id: KsTestRaidNpcA
  components:
  - type: MobState
  - type: Damageable
  - type: HTN
    enabled: false
    rootTask:
      task: IdleCompound
  - type: KsRaidTestSleeper
  - type: GhostRole
  - type: GhostTakeoverAvailable

- type: entity
  id: KsTestRaidNpcB
  components:
  - type: MobState
  - type: Damageable
  - type: HTN
    enabled: false
    rootTask:
      task: IdleCompound
  - type: KsRaidTestSleeper
  - type: GhostRole

- type: entity
  id: KsTestRaidLoot
  components:
  - type: Transform

- type: entityTable
  id: KsTestRaidLootTable
  table: !type:AllSelector
    children:
    - id: KsTestRaidLoot

- type: entity
  parent: BaseGameRule
  id: KsTestExtractionRulePopulated
  components:
  - type: KsExtractionRule
    firstRaidDelay: 0
    intermission: 0.5
    collapseGrace: 1
    purgeDamage:
      types:
        Blunt: 50
    purgeDamageInterval: 0.25
    roundEndCountdown: 600
    extractionPoint: KsTestRaidBeacon
    raids:
    - duration: 600
      themes:
      - KsTestRaidThemePopulated
    - duration: 600
      themes:
      - KsTestRaidThemePopulated
    - duration: 600
      themes:
      - KsTestRaidThemePopulated

- type: entity
  parent: BaseGameRule
  id: KsTestExtractionRuleCrowded
  components:
  - type: KsExtractionRule
    firstRaidDelay: 0
    collapseGrace: 1
    purgeDamage:
      types:
        Blunt: 50
    purgeDamageInterval: 0.25
    roundEndCountdown: 600
    extractionPoint: KsTestRaidBeacon
    raids:
    - duration: 600
      themes:
      - KsTestRaidThemeCrowded
    - duration: 600
      themes:
      - KsTestRaidThemeCrowded

- type: entity
  parent: BaseGameRule
  id: KsTestExtractionRulePerRaid
  components:
  - type: KsExtractionRule
    firstRaidDelay: 0
    collapseGrace: 1
    purgeDamage:
      types:
        Blunt: 50
    purgeDamageInterval: 0.25
    roundEndCountdown: 600
    extractionPoint: KsTestRaidBeacon
    raids:
    - duration: 600
      themes:
      - KsTestRaidThemePerRaid
    - duration: 600
      themes:
      - KsTestRaidThemePerRaid
    - duration: 600
      themes:
      - KsTestRaidThemePerRaid

- type: entity
  parent: BaseGameRule
  id: KsTestExtractionRuleCapped
  components:
  - type: KsExtractionRule
    firstRaidDelay: 0
    collapseGrace: 1
    purgeDamage:
      types:
        Blunt: 50
    purgeDamageInterval: 0.25
    roundEndCountdown: 600
    extractionPoint: KsTestRaidBeacon
    raids:
    - duration: 600
      themes:
      - KsTestRaidThemeCapped

- type: entity
  id: KsTestExtractionOwnerMob
  components:
  - type: MobState
";
}
