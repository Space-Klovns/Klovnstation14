using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Themes;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The typed ids of <see cref="KsRaidTestPrototypes"/>. Instance fields, reached through
///         <see cref="KsRaidTestPrototypes.Ids"/>: these prototypes exist only in tests, and the YAML linter checks every
///         static id field against the game's prototypes.
/// </summary>
public sealed class KsRaidTestIds
{
    /// <summary>
    ///     Live ids the tests spawn, kept beside the test-only ones.
    /// </summary>
    public readonly EntProtoId HumanPrototype = "MobHuman";
    public readonly EntProtoId ReturnPointPrototype = "KsRaidReturnPoint";
    public readonly EntProtoId RuleId = "KsTestExtractionRule";
    public readonly ProtoId<KsRaidThemePrototype> ThemeId = "KsTestRaidTheme";
    public readonly EntProtoId IsolatedRuleId = "KsTestExtractionRuleIsolated";
    public readonly ProtoId<KsRaidThemePrototype> IsolatedThemeId = "KsTestRaidThemeIsolated";
    public readonly EntProtoId BeaconId = "KsTestRaidBeacon";
    public readonly ProtoId<KsRaidThemePrototype> HandBuiltThemeId = "KsTestRaidThemeHandBuilt";
    public readonly ProtoId<KsRaidThemePrototype> ZonedThemeId = "KsTestRaidThemeZoned";
    public readonly ProtoId<KsRaidThemePrototype> CoredThemeId = "KsTestRaidThemeCored";
    public readonly EntProtoId MobBlockerId = "KsTestRaidMobBlocker";
    public readonly EntProtoId OwnerMobId = "KsTestExtractionOwnerMob";
    public readonly EntProtoId PadId = "KsTestRaidPad";
    public readonly EntProtoId MobId = "KsTestRaidMob";
    public readonly EntProtoId RespawnRuleId = "KsTestExtractionGhostRespawn";
    public readonly EntProtoId LongRuleId = "KsTestExtractionRuleLong";
    public readonly EntProtoId PopulatedRuleId = "KsTestExtractionRulePopulated";
    public readonly ProtoId<KsRaidThemePrototype> PopulatedThemeId = "KsTestRaidThemePopulated";
    public readonly EntProtoId CappedRuleId = "KsTestExtractionRuleCapped";
    public readonly ProtoId<KsRaidThemePrototype> CappedThemeId = "KsTestRaidThemeCapped";
    public readonly EntProtoId UnplaceableCappedRuleId = "KsTestExtractionRuleUnplaceableCapped";
    public readonly ProtoId<KsRaidThemePrototype> UnplaceableCappedThemeId = "KsTestRaidThemeUnplaceableCapped";
    public readonly EntProtoId CrowdedRuleId = "KsTestExtractionRuleCrowded";
    public readonly EntProtoId FlakyRuleId = "KsTestExtractionRuleFlaky";
    public readonly EntProtoId EndlessRuleId = "KsTestExtractionRuleEndless";
    public readonly EntProtoId EndlessLongRuleId = "KsTestExtractionRuleEndlessLong";
    public readonly EntProtoId EndlessLongAltRuleId = "KsTestExtractionRuleEndlessLongAlt";
    public readonly EntProtoId NonEndingRuleId = "KsTestExtractionRuleNonEnding";
    public readonly EntProtoId EndlessFailingRuleId = "KsTestExtractionRuleEndlessFailing";
    public readonly EntProtoId RoofLitRuleId = "KsTestExtractionRuleRoofLit";
    public readonly EntProtoId SealedCoreRuleId = "KsTestExtractionRuleSealedCore";
    public readonly EntProtoId PerRaidRuleId = "KsTestExtractionRulePerRaid";
    public readonly ProtoId<KsRaidThemePrototype> PerRaidThemeId = "KsTestRaidThemePerRaid";
    public readonly EntProtoId NpcAId = "KsTestRaidNpcA";
    public readonly EntProtoId NpcBId = "KsTestRaidNpcB";
    public readonly EntProtoId LootId = "KsTestRaidLoot";
    public readonly EntProtoId VoidItemId = "KsTestRaidVoidItem";
    public readonly EntProtoId PoweredRuleId = "KsTestExtractionRulePowered";
    public readonly ProtoId<KsRaidThemePrototype> PoweredThemeId = "KsTestRaidThemePowered";
    public readonly EntProtoId ShieldedRuleId = "KsTestExtractionRuleShielded";
    public readonly EntProtoId GatedRuleId = "KsTestExtractionRuleGated";
    public readonly EntProtoId WorkLightId = "KsTestRaidWorkLight";
    public readonly EntProtoId BusLightId = "KsTestRaidBusLight";
    public readonly EntProtoId ResponseRuleId = "KsTestExtractionRuleResponse";
    public readonly EntProtoId QuietResponseRuleId = "KsTestExtractionRuleResponseQuiet";
    public readonly EntProtoId ResponderId = "KsTestRaidResponder";
    public readonly EntProtoId ResponseGarrisonId = "KsTestRaidResponseGarrison";
    public readonly EntProtoId ResponseBystanderId = "KsTestRaidResponseBystander";
    public readonly EntProtoId ResponseLootId = "KsTestRaidResponseLoot";
}

/// <summary>
///     The prototypes the extraction mechanism tests share. Every pair loads every <c>[TestPrototypes]</c> field of the
///         assembly, so they are declared once, here, and the fixtures only name their ids, through <see cref="Ids"/>.
///         Geometry comes from upstream's room presets; nothing here is the module's data.
/// </summary>
public static class KsRaidTestPrototypes
{
    public static readonly KsRaidTestIds Ids = new();

    [TestPrototypes]
    private const string All = @"
- type: entity
  id: KsTestRelocationMark
- type: ksRaidTravelEffects
  id: KsTestRelocationEffects
  departure:
  - KsTestRelocationMark
  arrival:
  - KsTestRelocationMark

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
    relocationEffects: KsTestRelocationEffects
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

# For layouts with a structural core on grids built by hand: three zones, a core required.
- type: ksRaidTheme
  id: KsTestRaidThemeCored
  dungeon: KsTestRaidConfig
  requireCore: true
  insertionCount: 2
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

# Repeats and never ends the round: two short raids, then the list starts over.
- type: entity
  parent: BaseGameRule
  id: KsTestExtractionRuleEndless
  components:
  - type: KsRaidLedger
  - type: KsExtractionRule
    repeat: true
    endsRound: false
    claimAllSpawns: false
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
    - duration: 2
      themes:
      - KsTestRaidTheme
    - duration: 2
      themes:
      - KsTestRaidTheme

# Like the endless rule, with one raid that lasts until a test ends it, and a ledger with terms of its own.
- type: entity
  parent: BaseGameRule
  id: KsTestExtractionRuleEndlessLong
  components:
  - type: KsRaidLedger
    startingScrip: 7
    sellRate: 0.5
  - type: KsExtractionRule
    repeat: true
    endsRound: false
    claimAllSpawns: false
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

# The same with another sell rate, to tell the two ledgers apart.
- type: entity
  parent: KsTestExtractionRuleEndlessLong
  id: KsTestExtractionRuleEndlessLongAlt
  components:
  - type: KsRaidLedger
    sellRate: 0.25

# Runs out like a round-ending rule, but leaves the round alone.
- type: entity
  parent: BaseGameRule
  id: KsTestExtractionRuleNonEnding
  components:
  - type: KsExtractionRule
    endsRound: false
    firstRaidDelay: 0
    intermission: 0.5
    collapseGrace: 1
    purgeDamage:
      types:
        Blunt: 50
    purgeDamageInterval: 0.25
    roundEndCountdown: 600
    raids:
    - duration: 2
      themes:
      - KsTestRaidTheme

# Every raid fails to generate: one attempt, and it throws.
- type: ksRaidTheme
  id: KsTestRaidThemeFailing
  dungeon: KsTestRaidConfig
  insertionCount: 2
  extractionCount: 2
  minExtractionDistance: 8
  minReachableRooms: 3
  npcSafeDistance: 2
  generationAttempts: 1
  zones:
  - npcBudgetPerRoom: 1
    npcs:
    - entity: KsTestRaidNpcFlaky

- type: entity
  parent: BaseGameRule
  id: KsTestExtractionRuleEndlessFailing
  components:
  - type: KsExtractionRule
    repeat: true
    endsRound: false
    failureRetryDelay: 2
    firstRaidDelay: 0
    roundEndCountdown: 600
    raids:
    - duration: 600
      themes:
      - KsTestRaidThemeFailing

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

# As the capped theme, with an entry capped per raid that no room can afford: it can never be placed, so it must not
# keep places under the NPC cap from A.
- type: ksRaidTheme
  id: KsTestRaidThemeUnplaceableCapped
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
    - entity: KsTestRaidNpcB
      cost: 51
      maxPerRaid: 2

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

# A generated structural core, from the public sealed config, with nothing on it: how it is entered.
- type: ksRaidTheme
  id: KsTestRaidThemeSealedCore
  dungeon: KsRaidSealedSnowyLabs
  requireCore: true
  insertionCount: 2
  extractionCount: 2
  minExtractionDistance: 8
  minReachableRooms: 3
  zones:
  - maxDistanceFraction: 0.34
  - maxDistanceFraction: 0.67
  - {}

- type: entity
  parent: BaseGameRule
  id: KsTestExtractionRuleSealedCore
  components:
  - type: KsExtractionRule
    firstRaidDelay: 0
    roundEndCountdown: 600
    raids:
    - duration: 600
      themes:
      - KsTestRaidThemeSealedCore
      seed: 101
    - duration: 600
      themes:
      - KsTestRaidThemeSealedCore
      seed: 202
    - duration: 600
      themes:
      - KsTestRaidThemeSealedCore
      seed: 303

# The first attempt at every raid map throws as its NPC is spawned: the next seed must still be tried.
- type: ksRaidTheme
  id: KsTestRaidThemeFlaky
  dungeon: KsTestRaidConfig
  insertionCount: 2
  extractionCount: 2
  minExtractionDistance: 8
  minReachableRooms: 3
  npcSafeDistance: 2
  generationAttempts: 2
  zones:
  - npcBudgetPerRoom: 1
    npcs:
    - entity: KsTestRaidNpcFlaky

- type: entity
  parent: KsTestRaidNpcA
  id: KsTestRaidNpcFlaky
  components:
  - type: KsRaidTestThrowOnFirstAttempt

# A roof light of its own, to find on the raid grid.
- type: ksRaidTheme
  id: KsTestRaidThemeRoofLit
  dungeon: KsTestRaidConfig
  insertionCount: 2
  extractionCount: 2
  minExtractionDistance: 8
  minReachableRooms: 3
  roofLight: '#336699ff'
  zones:
  - {}

- type: entity
  parent: BaseGameRule
  id: KsTestExtractionRuleRoofLit
  components:
  - type: KsExtractionRule
    firstRaidDelay: 0
    roundEndCountdown: 600
    extractionPoint: KsTestRaidBeacon
    raids:
    - duration: 600
      themes:
      - KsTestRaidThemeRoofLit

- type: entity
  parent: BaseGameRule
  id: KsTestExtractionRuleFlaky
  components:
  - type: KsExtractionRule
    firstRaidDelay: 0
    roundEndCountdown: 600
    extractionPoint: KsTestRaidBeacon
    raids:
    - duration: 600
      themes:
      - KsTestRaidThemeFlaky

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
  parent: BaseGameRule
  id: KsTestExtractionRuleUnplaceableCapped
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
      - KsTestRaidThemeUnplaceableCapped

# Power: the cored test dungeon (KsDungeonGenerationTest's preset and layout) with AutoCabling joining every atlas APC
# and light into one network, as the raid configs do, and the core's corridors lit by a bus light. The plant is the
# bus test's (KsPowerBusTest). Outer zone unpowered, with a work light in every room; the rest powered.
- type: entityTable
  id: KsTestRaidBusLights
  table: !type:AllSelector
    children:
    - id: KsTestRaidBusLight

- type: entityTable
  id: KsTestRaidWorkLights
  table: !type:AllSelector
    children:
    - id: KsTestRaidWorkLight

- type: entity
  id: KsTestRaidBusLight
  components:
  - type: Transform
    anchored: true
  - type: PointLight
    enabled: false
  - type: ApcPowerReceiver
  - type: LitOnPowered
  - type: KsPowerBusLoad

- type: entity
  id: KsTestRaidWorkLight
  components:
  - type: Transform
    anchored: true
  - type: PointLight

- type: dungeonConfig
  id: KsTestRaidConfigPowered
  layers:
  - !type:PrefabDunGen
    roomWhitelist:
      tags:
      - SalvageExperiment
    presets:
    - KsTestDungeonCorePreset
  - !type:KsCoreDunGen
    cores:
    - KsTestDungeonCore
    coreRooms:
      tags:
      - KsDungeonCoreGeneric
    fallbackCoreRooms:
      tags:
      - SalvageExperiment
    connectorRooms:
      tags:
      - KsDungeonConnectorGeneric
  - !type:KsCorridorNetworkDunGen
    width: 3
    tile: FloorSteel
    coreTile: FloorBlueCircuit
  - !type:RoomEntranceDunGen
    tile: FloorSteel
    contents: KsTestDungeonDoor
  - !type:KsCoreDressingDunGen
    wall: WallPlastitanium
    tile: FloorSteel
    lights: KsTestRaidBusLights
  - !type:BoundaryWallDunGen
    wall: WallSolid
    tile: FloorSteel
  - !type:AutoCablingDunGen
    entity: CableApcExtension

- type: ksRaidTheme
  id: KsTestRaidThemePowered
  dungeon: KsTestRaidConfigPowered
  requireCore: true
  insertionCount: 2
  extractionCount: 1
  minExtractionDistance: 2
  minReachableRooms: 3
  npcSafeDistance: 0
  power:
    generator: KsTestBusGenerator
    injector: KsTestBusInjector
    cable: CableApcExtension
    feed:
      components:
      - PoweredLight
  zones:
  - maxDistanceFraction: 0.5
    lights: KsTestRaidWorkLights
    lightRollsPerRoom: 1
  - powered: true
  - powered: true

- type: entity
  parent: BaseGameRule
  id: KsTestExtractionRulePowered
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
      - KsTestRaidThemePowered
    - duration: 600
      themes:
      - KsTestRaidThemePowered
    - duration: 600
      themes:
      - KsTestRaidThemePowered

# The powered dungeon with one-tile corridors, whose passages are single tiles between walls.
- type: dungeonConfig
  id: KsTestRaidConfigNarrow
  layers:
  - !type:PrefabDunGen
    roomWhitelist:
      tags:
      - SalvageExperiment
    presets:
    - KsTestDungeonCorePreset
  - !type:KsCoreDunGen
    cores:
    - KsTestDungeonCore
    coreRooms:
      tags:
      - KsDungeonCoreGeneric
    fallbackCoreRooms:
      tags:
      - SalvageExperiment
    connectorRooms:
      tags:
      - KsDungeonConnectorGeneric
  - !type:KsCorridorNetworkDunGen
    width: 1
    tile: FloorSteel
    coreTile: FloorBlueCircuit
  - !type:RoomEntranceDunGen
    tile: FloorSteel
    contents: KsTestDungeonDoor
  - !type:KsCoreDressingDunGen
    wall: WallPlastitanium
    tile: FloorSteel
    lights: KsTestRaidBusLights
  - !type:BoundaryWallDunGen
    wall: WallSolid
    tile: FloorSteel
  - !type:AutoCablingDunGen
    entity: CableApcExtension

# Security: the powered theme with its connector rooms guarded and zone 1 populated. Shielded has no gates at its
# connectors (forcefield pairs where a row fits, gates where none does), Gated nothing but gates, and gates in the
# passages of zone 1 alone.
- type: entity
  parent: KsAtmosShieldGenEnabled
  id: KsTestRaidShieldGen
  components:
  - type: Transform
    anchored: true
  - type: KsPowerBusLoad

- type: ksRaidTheme
  id: KsTestRaidThemeShielded
  dungeon: KsTestRaidConfigPowered
  requireCore: true
  insertionCount: 2
  extractionCount: 1
  minExtractionDistance: 2
  minReachableRooms: 3
  npcSafeDistance: 0
  power:
    generator: KsTestBusGenerator
    injector: KsTestBusInjector
    cable: CableApcExtension
  connectorSecurity:
    gate: KsTeslaGateBusFed
    shieldGenerator: KsTestRaidShieldGen
    gateWeight: 0
  zones:
  - maxDistanceFraction: 0.5
  - powered: true
    npcBudgetPerRoom: 3
    npcs:
    - entity: KsTestRaidNpcA
    loot: KsTestRaidLootTable
    lootRollsPerRoom: 3
  - powered: true

- type: ksRaidTheme
  id: KsTestRaidThemeGated
  dungeon: KsTestRaidConfigNarrow
  requireCore: true
  insertionCount: 2
  extractionCount: 1
  minExtractionDistance: 2
  minReachableRooms: 3
  npcSafeDistance: 0
  power:
    generator: KsTestBusGenerator
    injector: KsTestBusInjector
    cable: CableApcExtension
  connectorSecurity:
    gate: KsTeslaGateBusFed
    shieldGenerator: KsTestRaidShieldGen
    shieldGeneratorWeight: 0
  zones:
  - maxDistanceFraction: 0.5
  - powered: true
    npcBudgetPerRoom: 3
    npcs:
    - entity: KsTestRaidNpcA
    loot: KsTestRaidLootTable
    lootRollsPerRoom: 3
    passageSecurity:
      gate: KsTeslaGateBusFed
      chance: 1
      maxPerZone: 100
      minSpacing: 2
      safeDistance: 3
  - powered: true

- type: entity
  parent: BaseGameRule
  id: KsTestExtractionRuleShielded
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
      - KsTestRaidThemeShielded
    - duration: 600
      themes:
      - KsTestRaidThemeShielded
    - duration: 600
      themes:
      - KsTestRaidThemeShielded

- type: entity
  parent: BaseGameRule
  id: KsTestExtractionRuleGated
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
      - KsTestRaidThemeGated
    - duration: 600
      themes:
      - KsTestRaidThemeGated
    - duration: 600
      themes:
      - KsTestRaidThemeGated

- type: entity
  id: KsTestExtractionOwnerMob
  components:
  - type: MobState

# The response force. The powered, cored test dungeon, with loot in the outer zone and in the core, for the item trigger.
- type: entity
  parent: BaseItem
  id: KsTestRaidResponseLoot

- type: entityTable
  id: KsTestRaidResponseLootTable
  table: !type:AllSelector
    children:
    - id: KsTestRaidResponseLoot

- type: ksRaidTheme
  id: KsTestRaidThemeResponse
  dungeon: KsTestRaidConfigPowered
  requireCore: true
  insertionCount: 2
  extractionCount: 1
  minExtractionDistance: 2
  minReachableRooms: 3
  npcSafeDistance: 0
  power:
    generator: KsTestBusGenerator
    injector: KsTestBusInjector
    cable: CableApcExtension
    feed:
      components:
      - PoweredLight
  zones:
  - maxDistanceFraction: 0.5
    loot: KsTestRaidResponseLootTable
    lootRollsPerRoom: 2
  - powered: true
  - powered: true
    loot: KsTestRaidResponseLootTable
    lootRollsPerRoom: 2

- type: npcFaction
  id: KsTestRaidResponseGarrison

- type: npcFaction
  id: KsTestRaidResponseBystander

# Hears orders, and dies.
- type: entity
  id: KsTestRaidResponder
  components:
  - type: MobState
  - type: NpcSensors

- type: entity
  id: KsTestRaidResponseGarrison
  components:
  - type: MobState
  - type: NpcFactionMember
    factions:
    - KsTestRaidResponseGarrison

- type: entity
  id: KsTestRaidResponseBystander
  components:
  - type: MobState
  - type: NpcFactionMember
    factions:
    - KsTestRaidResponseBystander

# Every kind of trigger, in this order: a contractor in the core (0), core loot taken (1), two of the garrison killed by
#   contractors (2), the power lost (3), and 120 s left (4).
- type: entity
  parent: BaseGameRule
  id: KsTestExtractionRuleResponse
  components:
  - type: KsExtractionRule
    firstRaidDelay: 0
    collapseGrace: 1
    contractorLeaveGrace: 20
    purgeDamage:
      types:
        Blunt: 50
    purgeDamageInterval: 0.25
    roundEndCountdown: 600
    extractionPoint: KsTestRaidBeacon
    raids:
    - duration: 600
      themes:
      - KsTestRaidThemeResponse
  - type: KsRaidResponse
    triggers:
    - !type:KsRaidResponseZoneEntered {}
    - !type:KsRaidResponseItemTaken {}
    - !type:KsRaidResponseGarrisonKilled
      count: 2
      factions:
      - KsTestRaidResponseGarrison
    - !type:KsRaidResponsePowerLost {}
    - !type:KsRaidResponseTimeRemaining
      remaining: 120
    delay: 2
    telegraphTime: 1
    minRemaining: 30
    squadCount: 2
    squad:
    - KsTestRaidResponder
    - KsTestRaidResponder
    - KsTestRaidResponder
    - KsTestRaidResponder
    telegraph: KsRaidResponseRift
    minInsertionDistance: 4
    extractionClearance: 2
    contractorClearance: 4
    contractorSightRange: 6
    minSeparation: 90
    squadSpread: 2
    arriveRadius: 2
    reorderInterval: 2
    maxTravelTime: 600
    checkInterval: 0.25
    arrivalComponents:
    - type: NpcHome
      hearingLeash: 5

# A response with nothing to set it off.
- type: entity
  parent: BaseGameRule
  id: KsTestExtractionRuleResponseQuiet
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
      - KsTestRaidThemeResponse
  - type: KsRaidResponse
    delay: 2
    telegraphTime: 1
    minRemaining: 30
    squad:
    - KsTestRaidResponder
    telegraph: KsRaidResponseRift
    minInsertionDistance: 4
    extractionClearance: 2
    contractorClearance: 4
    checkInterval: 0.25
";
}
