# Raid generation: the refactor steps still to do

This document is a plan, not a description of code that exists. It records what is left of a structure review of the
raid map generation code (`Content.Server/Procedural/DungeonJob/DungeonJob.Klovn.*.cs` and
`Content.Server/_KS14/Extraction/{Generation,Hazards,Population,Signs}/`), so that whoever picks the work up does not
have to repeat the review. Tracked in a GitHub issue (see
"Tracking" below).

## Status

The review proposed steps 0-13, each one move, each building and passing tests alone.

- **Done:** 0 (golden layout test), 1 (one `CompareTiles`/`Shuffle`; the nested tile-flags enum renamed
  `KsRaidLayoutTileFlags`), 2 (theme types split one per file under `Content.Shared/_KS14/Extraction/Themes/`, ring-zone
  validation moved onto the theme), 3 (zones shape note), 4 (`KsRaidReservations`), 5 (`KsRaidWallSignSystem` out of
  Turrets), 6-8 (CorridorNetwork split into `.Doors`, `.Tree`, `.Spurs` and friends, with the data knobs), 9
  (population run state and split), 13 (named seed salts in `KsRaidGenerationJob`).
- **Not done, described here:** 10 (turrets), 11 (layout), 12 (theme data knobs for turrets and role zones).

Line numbers below are today's. Find things by method name.

## Rules for the refactor

- No behaviour changes, and the same raid for the same seed. `KsRaidGoldenLayoutTest`
  (`Content.IntegrationTests/Tests/_KS14/Extraction/`) holds recorded digests of the dungeon and the raid per config and
  seed. It must stay green unchanged after every step. **Never re-record it for a refactor**: a red golden test means a
  draw moved or a branch changed, and the fix is in the code. `KsDungeonGenerationTest.StockConfigsAreUntouched` must
  stay green too (stock dungeon configs generate as before).
- Each stage draws from its own `System.Random(seed * 31 + salt)` (`KsRaidGenerationJob`). Inside a stage, the order
  and count of draws is the seed contract: a move may not add, drop or reorder one, and an early `return false` before
  a draw must stay before it. Places that draw are named per step below.
- One move per commit. Each step builds in Release and passes the golden test and the step's tests in Debug.
- A subscription that moves is deleted from the old file in the same commit (one system per component and event pair).

## Step 10: turrets (`KsRaidHazardSystem.Turrets.cs`, 698 lines)

Already done from the review's list: the wall-sign placer lives in `Signs/KsRaidWallSignSystem.cs`, and the reserved
tiles come from `KsRaidReservations`.

**Problem.** The file is over the 500-line bar and holds three things: where turrets go, where their console goes, and
their signs. Two methods are past the 60-line bar: `PlaceTurrets` (141 lines, lines 60-200: room and group indices, site
collection, the per-group weighted draw and spawn) and `PlaceTurretSigns` (110 lines, 535-644: three independent sign
rules). Control-room code (`PlaceControlRoom`, `GetControlRoomOrder`, `LeadsToTurrets`, `GetConsoleSpots`, about 354-533)
sits in the same file. The weighted pick is written out three times: Turrets.cs 162, `KsRaidLayoutSystem.cs` 682 (zone
draw), `Population/KsRaidPopulationSystem.Npcs.cs` 115. `KsRaidRandom.cs` (19 lines) holds only `Shuffle`.

**Reshaping.**

- `PlaceTurrets` into `CollectTurretSites` (the `starts` loop), `PlaceGroupTurrets(group, settings, sites, ...)` (the
  count draw and the placement loop) and the log. The count draw stays unconditional, at the top of the group.
- `PlaceTurretSigns` into `PlaceWarningSigns`, `PlaceControlRoomSigns`, `PlaceDirectionSigns`, sharing `doors` and
  `signed`. `signed` is first come first served: keep the order warning, room, direction.
- Control room into `KsRaidHazardSystem.TurretControl.cs` (partial: the same system, split for reading), so
  `.Turrets.cs` is "where turrets go" and `.TurretControl.cs` is "where the console goes and what points to it". Signs
  go with the control file or a third `.TurretSigns.cs`.
- A `KsRaidRandom.PickWeighted(System.Random, int count, Func<int, float> weight, ...)` for the three copies. It must
  keep: one `NextDouble()` per pick, the `(float)` cast, the sum in index order as a float, the subtraction in index
  order, the break on `< 0f`. The fallback differs (turrets: the last site whatever its weight; layout: the last
  eligible zone), so the helper takes a flag. Compare the third copy (Npcs.cs) line by line before using it there; if it
  differs in more than the fallback, leave it.

**Must stay byte-identical.** Draws, in order: per turret group in group order `Next(min, max + 1)` (always), then per
attempt `NextDouble`, then `Next(4)` for the facing only when a site is accepted; then the two `Shuffle`s in
`GetControlRoomOrder`; then `Next(spots.Count)` once. Turret tiles join `hazardComponent.ReservedTiles` as they spawn
and the console front tile after; later stages read that set, so the hazard step order in `KsRaidHazardSystem.Place`
stays. Proof: `KsRaidGoldenLayoutTest`, plus `KsRaidTurretPlacementTest`, `KsRaidTurretTest`, `KsRaidTripwirePlacementTest`,
`KsRaidHotRoomTest` (they share the reserved set), `KsRaidBreachTest` (uses the sign placer).

**Size.** M. Three commits: the sign split, the control-room file move, the `PlaceTurrets` split with the pick helper.

## Step 11: layout (`KsRaidLayoutSystem.cs`, 1209 lines)

Already done: the tile-flags enum rename (`KsRaidLayoutTileFlags`) and the theme validation (`GetRingZonesProblem` is now
called on the theme).

**Problem.** The file is 1209 lines. `TryBuildLayout` is 242 lines (77-318) and does everything from checking that the
theme agrees with the map to writing `KsRaidMapComponent`. `CheckSectors` is 167 lines (457-623) with four separate
guarantees. `CheckCore` is 83 lines (761-843). The flood-with-doors-shut loop is written twice with small differences
(`CheckSectors` about 589-615, `CheckCore` about 811-837), and both build their `blocked` set from the same rooms and two
doors. `TryPickInsertionTile` and `TryPickRelocationTile` (about 848-908) are runtime queries on the built map, used
after generation with `IRobustRandom`; they are not layout, yet the system carries `IRobustRandom`, `TurfSystem` and a
grid query for them. Callers: `KsRaidDeployPadSystem`, `KsRaidDecoherenceSystem`, `KsRaidGenerationJob`, and tests.

**Reshaping.**

- Runtime pickers (and `RelocationTries`) to a `KsRaidMapQuerySystem` (or the system that owns `KsRaidMapComponent` at
  runtime). Callers change type; that is an allowed test edit (moved member).
- `TryBuildLayout` into a pipeline of named steps on a `KsRaidLayoutBuild` context (theme, random, tiles, component, room
  indices, gates, sectors): `CheckThemeAgrees`, `BuildRaidRooms`, `CheckZoneRoomCount`, the core and sector checks,
  `DrawRingZones`, `CollectTilePools`, `BuildFarEnoughPredicate`, `PickInsertions`, `AssignRoomDistances`,
  `AssignDistanceZones`, `PickExtractions`, `WriteLayout`. Each failure stays a `return false` with the same message.
- `CheckSectors` into `TryCollectGates`, `CheckAreasWalked`, `CheckPlannedGatesWalkable`,
  `CheckAreasMeetOnlyThroughGates`, in that order (the order decides which failure message shows).
- One flood helper (for example `KsFloodHits(tiles, blocked, visited, queue, isForbidden, out hit)`) and one
  `AddRoomAndDoors(blocked, ...)`. `CheckCore` seeds every start and then drains; `CheckSectors` drains per start: each
  caller keeps its own seeding, the helper only drains.
- To get under the file bar, as the review also proposed: `FlattenCore`/`FlattenSectors` (324-395) onto `KsDungeonCore` /
  `KsDungeonSectors` (check first which project they live in), and the grid analysis (`FindLargestComponent`,
  `WalkingDistance`, `IsPassable`, plus the layout `ClassifyTiles`) into `KsRaidTileSystem` or a static `KsRaidTileGraph`;
  the pickers (`PickInsertions`, `PickSpreadOut`) and `AssignZones` into their own files.

**Must stay byte-identical.** Three draws, in this order, all on the one passed `System.Random`: `TryDrawSectorZones`
(`Next` per minimum sector, then `NextDouble` per free sector), `PickInsertions`, `PickSpreadOut`. A failure before a draw
means fewer draws, so every early `return false` before a draw stays before it, and `extractionPool.Sort` stays before
`PickInsertions`. The algorithms themselves (`AssignZones` boundary clamping, `TryDrawSectorZones`, `PickSpreadOut`) are
the seed contract: move them, do not rewrite them. Proof: `KsRaidGoldenLayoutTest`, `KsRaidLayoutTest`,
`KsRaidCoreLayoutTest`, `KsRaidSectorLayoutTest`, `KsRaidGenerationJobTest`, `KsRaidModuleThemesTest`,
`KsRaidDecoherenceTest`, `KsRaidDeployExtractTest`, `KsRaidResponseTest`, `KsRaidReinforcementTest`.

**Size.** M for the review's step 11 (pickers out, pipeline, guards, flood helper): about five commits. The file-bar
extras (flatten, grid analysis, pickers) are another S/M, three commits.

## Step 12: theme data knobs for turrets and role zones

Nothing done yet. Both items default to today's behaviour, so no existing YAML changes.

**Problem.** Numbers and a rule a designer would tune are written in code:

- `DefaultTurretRange = 10f`, `ClearanceBeyondRange = 4f`, `SightTiles = 4` (Turrets.cs 27-37) and
  `KsRaidWallSignSystem.SignReach = 3`.
- Turret site weights are two fields (`EntranceWeight`, `CornerWeight` on `KsRaidZoneTurrets`) tied to the two site kinds.
- The role-to-zone table in `TryBuildLayout` (about 265-277): core takes the last zone, connectors and gates the second
  to last, outer rooms go by distance, and `outerZoneCount = Zones.Count - 1` when there is a core.

**Reshaping.**

- Fields on `KsRaidZoneTurrets`: `defaultRange`, `clearanceBeyondRange`, `sightTiles`; `signReach` on
  `KsRaidTurretControl`. Defaults 10, 4, 4, 3.
- Optional: `siteWeights` keyed by site kind (make `TurretSiteKind` public), keeping `entranceWeight`/`cornerWeight` as
  the fallback. Worth doing only when a third site kind is added; until then the two fields are enough.
- `roleZones: { Core: Last, Connector: SecondLast, Gate: SecondLast }` on the theme, with an enum
  `KsRaidZonePick { ByDistance, Last, SecondLast }`; absent means today's table. Do this after step 11, which moves the
  code it replaces into `AssignDistanceZones`.

**Must stay byte-identical.** No draw moves. The turret facing `90 * Next(4)` and the unconditional per-group count draw
stay in code: putting them behind data or a condition changes the stream. Insertion and extraction eligibility by role
(`AllowCoreExtraction`) stays code: it is a design guarantee, not tuning. Proof: `KsRaidGoldenLayoutTest` (defaults
reproduce the digests), `KsRaidModuleThemesTest`, the YAML linter, `KsRaidTurretPlacementTest`; add one test per new
field that sets it and sees the change.

**Size.** S. Two commits: turret knobs, then `roleZones`.

## Files over 500 lines that these steps cover

| File | Lines today | Step |
| --- | --- | --- |
| `Content.Server/_KS14/Extraction/Generation/KsRaidLayoutSystem.cs` | 1209 | 11 |
| `Content.Server/_KS14/Extraction/Hazards/KsRaidHazardSystem.Turrets.cs` | 698 | 10 |

No other file in `Extraction/Generation`, `Extraction/Hazards`, `Extraction/Population`, `Extraction/Signs` or the
`DungeonJob.Klovn.*` files is over 500 lines now (the next largest are `DungeonJob.Klovn.Core.cs` at 475 and
`KsRaidGenerationJob.cs` at 371). Methods still over the 60-line bar: `TryBuildLayout` 242, `CheckSectors` 167,
`PlaceTurrets` 141, `PlaceTurretSigns` 110, `CheckCore` 83, `TryDrawSectorZones` 71 (the last is an algorithm: leave it).

## Step order

1. Step 10, sign split, then control-room file, then `PlaceTurrets` with the weighted-pick helper.
2. Step 11, pickers out; guards; flood helper; pipeline; then the file-bar extras.
3. Step 12, turret knobs, then `roleZones` (after step 11).

Steps 10 and 11 are independent; do 10 first only if more tesla gates will reuse turret placement.

## Leave alone

- The algorithms: Kruskal, spurs and loops in the corridor network, `AssignZones`, `TryDrawSectorZones`, `PickSpreadOut`,
  `TryTakeTiles` anchor clustering, `PlaceSign`'s candidate order.
- `KsRaidZone*` `MinPerGroup`/`MaxPerGroup` duplication across hazard types (different defaults; YAML churn).
- `KsWalkIsShorterThan`, `GetNextStepsToRoom`, `LeadsToTurrets`: short BFS each with different stop rules; one generic BFS
  would hide that.
- `SectorCount = 4`: a property of the quartered preset; keep the constant until a non-4 preset exists.

## Not reviewed

The bodies of `KsRaidLayoutSystem.cs` after about line 1000 and the turret site predicates were reviewed by outline
only. The line numbers above were taken from the code as it is now, but read a method before moving it.

## Tracking

See the GitHub issue titled "finish the raid generation refactor: turrets, layout, theme data knobs".
