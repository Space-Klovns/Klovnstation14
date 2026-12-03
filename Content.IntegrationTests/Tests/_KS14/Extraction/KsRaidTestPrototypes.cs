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

- type: entity
  parent: BaseGameRule
  id: KsTestExtractionRule
  components:
  - type: KsExtractionRule
    firstRaidDelay: 0
    intermission: 0.5
    collapseGrace: 1
    roundEndCountdown: 600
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
  id: KsTestExtractionOwnerMob
  components:
  - type: MobState
";
}
