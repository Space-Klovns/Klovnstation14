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
    public const string MobBlockerId = "KsTestRaidMobBlocker";
    public const string OwnerMobId = "KsTestExtractionOwnerMob";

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
  zones:
  - maxDistance: 10
  - maxDistance: 30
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
  id: KsTestRaidBeacon

- type: entity
  parent: BaseGameRule
  id: KsTestExtractionRule
  components:
  - type: KsExtractionRule
    firstRaidDelay: 0
    intermission: 0.5
    collapseGrace: 1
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

- type: entity
  id: KsTestExtractionOwnerMob
  components:
  - type: MobState
";
}
