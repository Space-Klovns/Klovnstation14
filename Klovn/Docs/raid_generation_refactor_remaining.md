# Raid generation: what is left of the refactor

A structure review of the raid map generation code (`Content.Server/Procedural/DungeonJob/DungeonJob.Klovn.*.cs` and
`Content.Server/_KS14/Extraction/{Generation,Hazards,Population,Signs}/`) planned a series of moves. All but the one
below are done. Tracked in a GitHub issue (see "Tracking").

## Rules for the refactor

- No behaviour changes, and the same raid for the same seed. `KsRaidGoldenLayoutTest`
  (`Content.IntegrationTests/Tests/_KS14/Extraction/`) holds recorded digests of the dungeon and the raid per config and
  seed. It must stay green unchanged after every step. **Never re-record it for a refactor**: a red golden test means a
  draw moved or a branch changed, and the fix is in the code. `KsDungeonGenerationTest.StockConfigsAreUntouched` must
  stay green too (stock dungeon configs generate as before).
- Each stage draws from its own `System.Random(seed * 31 + salt)` (`KsRaidGenerationJob`). Inside a stage, the order
  and count of draws is the seed contract: a move may not add, drop or reorder one, and an early `return false` before
  a draw must stay before it.
- One move per commit. Each step builds in Release and passes the golden test and the step's tests in Debug.
- A subscription that moves is deleted from the old file in the same commit (one system per component and event pair).
- Every flood fill keeps a bound (`KsRaidReach`'s step cap): an unbounded fill over a bad layout runs the machine out
  of memory.

## Theme data knobs for turrets and role zones

Nothing done yet. Deferred until someone has a reason to touch the code. Both items default to today's behaviour, so no
existing YAML changes.

**Problem.** Numbers and a rule a designer would tune are written in code:

- `DefaultTurretRange = 10f`, `ClearanceBeyondRange = 4f`, `SightTiles = 4` (`KsRaidHazardSystem.Turrets.cs`) and
  `KsRaidWallSignSystem.SignReach = 3`.
- Turret site weights are two fields (`EntranceWeight`, `CornerWeight` on `KsRaidZoneTurrets`) tied to the two site kinds.
- The role-to-zone table in `KsRaidLayoutSystem.AssignDistanceZones`: core takes the last zone, connectors and gates the
  second to last, outer rooms go by distance, over `KsRaidLayoutBuild.OuterZoneCount` zones.

**Reshaping.**

- Fields on `KsRaidZoneTurrets`: `defaultRange`, `clearanceBeyondRange`, `sightTiles`; `signReach` on
  `KsRaidTurretControl`. Defaults 10, 4, 4, 3.
- Optional: `siteWeights` keyed by site kind (make `TurretSiteKind` public), keeping `entranceWeight`/`cornerWeight` as
  the fallback. Worth doing only when a third site kind is added; until then the two fields are enough.
- `roleZones: { Core: Last, Connector: SecondLast, Gate: SecondLast }` on the theme, with an enum
  `KsRaidZonePick { ByDistance, Last, SecondLast }`; absent means today's table.

**Must stay byte-identical.** No draw moves. The turret facing `90 * Next(4)` and the unconditional per-group count draw
stay in code: putting them behind data or a condition changes the stream. Insertion and extraction eligibility by role
(`AllowCoreExtraction`) stays code: it is a design guarantee, not tuning. Proof: `KsRaidGoldenLayoutTest` (defaults
reproduce the digests), `KsRaidModuleThemesTest`, the YAML linter, `KsRaidTurretPlacementTest`; add one test per new
field that sets it and sees the change.

**Size.** S. Two commits: turret knobs, then `roleZones`.

## Over the method bar

- `KsRaidLayoutSystem.TryDrawSectorZones` is just over 60 lines: an algorithm and part of the seed contract, leave it.
- The `KsRaidGenerationJob` constructor is just over 60 lines, mostly parameters. Fix it when its parameters next change.

## Leave alone

- The algorithms: Kruskal, spurs and loops in the corridor network, `AssignZones`, `TryDrawSectorZones`, `PickSpreadOut`,
  `TryTakeTiles` anchor clustering, `PlaceSign`'s candidate order.
- `KsRaidZone*` `MinPerGroup`/`MaxPerGroup` duplication across hazard types: the settings share a base,
  `KsRaidPerGroupSettings`, but each class keeps its own defaults (changing them is YAML churn).
- `KsWalkIsShorterThan`, `GetNextStepsToRoom`, `LeadsToTurrets`: short BFS each with different stop rules; one generic BFS
  would hide that.
- `SectorCount = 4`: a property of the quartered preset; keep the constant until a non-4 preset exists.

## Not reviewed

The turret site predicates were reviewed by outline only. Read a method before moving it.

## Tracking

See the GitHub issue titled "finish the raid generation refactor: turrets, layout, theme data knobs".
