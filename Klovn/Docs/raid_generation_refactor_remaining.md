# Raid generation: the refactor steps still to do

This document is a plan, not a description of code that exists. It records what is left of a structure review of the
raid map generation code (`Content.Server/Procedural/DungeonJob/DungeonJob.Klovn.*.cs` and
`Content.Server/_KS14/Extraction/{Generation,Hazards,Population,Signs}/`), so that whoever picks the work up does not
have to repeat the review. Tracked in a GitHub issue (see
"Tracking" below).

## Status

The review proposed steps 0-13, each one move, each building and passing tests alone. A conventions pass in
December 2026 then split most methods over the 60-line bar and shared the helpers this plan asked for; what it did is
folded in below. Line counts are as of commit `0aab387f62` (after the escape pod room added `KsRaidLayoutSystem.ExitRooms.cs`).

- **Done:** 0 (golden layout test), 1 (one `CompareTiles`/`Shuffle`; the layout's own tile-flags enum is gone: every
  stage reads tiles through `KsTileWalkFlags` and `KsTileWalkability` in `Content.Server/_KS14/Procedural/`), 2 (theme
  types split one per file under `Content.Shared/_KS14/Extraction/Themes/`, ring-zone validation moved onto the theme),
  3 (zones shape note), 4 (`KsRaidReservations`), 5 (`KsRaidWallSignSystem` out of Turrets), 6-8 (CorridorNetwork
  split into `.Doors`, `.Tree`, `.Spurs` and friends, with the data knobs), 9 (population run state and split), 13
  (named seed salts in `KsRaidGenerationJob`).
- **Mostly done:** 10 (turrets). The code is split over four files, all under the bar, and `KsRaidRandom.PickWeighted`
  exists; what is left is below.
- **Not done, described here:** 11 (layout), 12 (theme data knobs for turrets and role zones). Both stay deferred until
  someone has a reason to touch the code (golden first, then refactors; no refactor for its own sake).

### Split by the conventions pass (no golden change)

These were over the 60-line bar and are now split into named steps, each with the same draws in the same order:

- `KsRaidGenerationJob.TryMakeRaid`; `KsRaidWallSignSystem.PlaceSign`; the sector, room-link (two methods),
  corridor-path, core and core-dressing methods of `DungeonJob.Klovn.*`.
- `KsRaidPowerSystem.PlaceCorridorLights` (`.CorridorLights.cs`, lights ordered by `KsTileOrder`).
- `KsRaidPowerSystem.TryPower` and `KsRaidPowerGridSystem.TryLayTrunk` (power plant and trunk cabling).
- The hot-room and breach placers (on the shared per-group settings and placement helpers).
- `PlaceTurrets` and `PlaceTurretSigns` (see step 10).

The layout's early-exit flood fills (the "flood with doors shut" checks in `CheckSectors` and `CheckCore`) now go
through `KsRaidReach.FirstReached`, which stops at the first tile a predicate accepts and keeps a step bound.
`WalkingDistance` and `IsPassable` in the layout are thin wrappers over `KsRaidReach` and `KsTileWalkability`.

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
- Every flood fill keeps a bound (`KsRaidReach`'s step cap): an unbounded fill over a bad layout runs the machine out
  of memory.

## Step 10: turrets (what is left)

Done: the wall-sign placer lives in `Signs/KsRaidWallSignSystem.cs`; the reserved tiles come from `KsRaidReservations`;
the turret code is split over four files of `KsRaidHazardSystem` (`Content.Server/_KS14/Extraction/Hazards/`):

| File | Lines | Holds |
| --- | --- | --- |
| `KsRaidHazardSystem.Turrets.cs` | 434 | `PlaceTurrets` (about 50 lines), `PlaceTurretSigns` (about 60: calls `PlaceTurretWarnings`, keeps the control-room and direction sign rules inline), `LeadsToTurrets`, `GetConsoleSpots`, the constants |
| `KsRaidHazardSystem.TurretSites.cs` | 137 | `GetTurretSitesOfGroups`, `PlaceTurretsInGroup` (the per-group count draw and the weighted placement) |
| `KsRaidHazardSystem.ControlRoom.cs` | 193 | `PlaceControlRoom`, `GetControlRoomOrder`, `TryUseMappedControlRoom`, `FindConsoles`, `LinkAllTurrets` |
| `KsRaidHazardSystem.TurretWarnings.cs` | 102 | `PlaceTurretWarnings` |

`KsRaidRandom.PickWeighted(entries, weightOf, totalWeight, roll)` exists (the roll is passed in, float math). The
opening population (`KsRaidPopulationSystem.Npcs.cs`, passing `random.NextDouble()`) and reinforcements
(`KsRaidReinforcementSystem.Arrivals.cs`, passing `(double) _random.NextFloat()`) use it.

**Left.**

- `PlaceTurretWarnings` is 63 lines, just over the bar.
- The turret site draw (`PlaceTurretsInGroup`, `TurretSites.cs` about 104) and the layout zone draw
  (`TryDrawSectorZones`, `KsRaidLayoutSystem.cs` about 671) still write the weighted pick out. Their fallbacks differ
  from `PickWeighted`'s (turrets: the last site whatever its weight; layout: the last eligible zone), so adopting it
  needs a fallback option. It must keep: one `NextDouble()` per pick, the `(float)` cast, the sum in index order as a
  float, the subtraction in index order, the break on `< 0f`.
- Optionally move the control-room and direction sign rules out of `PlaceTurretSigns` next to `PlaceTurretWarnings`,
  and `LeadsToTurrets`/`GetConsoleSpots` beside the control room. `signed` is first come first served: keep the order
  warning, room, direction.

**Must stay byte-identical.** Draws, in order: per turret group in group order `Next(min, max + 1)` (always), then per
attempt `NextDouble`, then `Next(4)` for the facing only when a site is accepted; then the two `Shuffle`s in
`GetControlRoomOrder`; then `Next(spots.Count)` once. Turret tiles join `hazardComponent.ReservedTiles` as they spawn
and the console front tile after; later stages read that set, so the hazard step order in `KsRaidHazardSystem.Place`
stays. Proof: `KsRaidGoldenLayoutTest`, plus `KsRaidTurretPlacementTest`, `KsRaidTurretTest`, `KsRaidTripwirePlacementTest`,
`KsRaidHotRoomTest` (they share the reserved set), `KsRaidBreachTest` (uses the sign placer).

**Size.** S. One or two commits.

## Step 11: layout (`KsRaidLayoutSystem.cs`, 1162 lines)

Already done: the theme validation (`GetRingZonesProblem` is called on the theme); tile classification through
`KsTileWalkability` (`ClassifyTiles` returns `KsTileWalkFlags`); the early-exit floods through `KsRaidReach.FirstReached`.

**Problem.** The file is 1162 lines. `TryBuildLayout` is 265 lines (from line 59) and does everything from checking
that the theme agrees with the map to writing `KsRaidMapComponent`. `CheckSectors` is 161 lines (from 452) with four
separate guarantees. `CheckCore` is 78 lines (from 750). Both flood checks still build their `blocked` set from the
same rooms and two doors. `TryPickInsertionTile` and `TryPickRelocationTile` (about 832-890) are runtime queries on
the built map, used after generation with `IRobustRandom`; they are not layout, yet the system carries
`IRobustRandom`, `TurfSystem` and a grid query for them. Callers: `KsRaidDeployPadSystem`, `KsRaidDecoherenceSystem`,
`KsRaidGenerationJob`, and tests. `FindLargestComponent` keeps its own flood: it visits everything, so `FirstReached`
does not fit it.

**Reshaping.**

- Runtime pickers (and `RelocationTries`) to a `KsRaidMapQuerySystem` (or the system that owns `KsRaidMapComponent` at
  runtime). Callers change type; that is an allowed test edit (moved member).
- `TryBuildLayout` into a pipeline of named steps on a `KsRaidLayoutBuild` context (theme, random, tiles, component, room
  indices, gates, sectors): `CheckThemeAgrees`, `BuildRaidRooms`, `CheckZoneRoomCount`, the core and sector checks,
  `DrawRingZones`, `CollectTilePools`, `BuildFarEnoughPredicate`, `PickInsertions`, `AssignRoomDistances`,
  `AssignDistanceZones`, `PickExtractions`, `WriteLayout`. Each failure stays a `return false` with the same message.
- `CheckSectors` into `TryCollectGates`, `CheckAreasWalked`, `CheckPlannedGatesWalkable`,
  `CheckAreasMeetOnlyThroughGates`, in that order (the order decides which failure message shows).
- One `AddRoomAndDoors(blocked, ...)` for the two flood checks. `CheckCore` seeds every start and then drains;
  `CheckSectors` drains per start: each caller keeps its own seeding.
- To get under the file bar, as the review also proposed: `FlattenCore`/`FlattenSectors` (from about 319) onto
  `KsDungeonCore` / `KsDungeonSectors` (check first which project they live in), and the grid analysis
  (`FindLargestComponent`, `WalkingDistance`, `IsPassable`, `ClassifyTiles`) into `KsRaidTileSystem` or a static
  `KsRaidTileGraph`; the pickers (`PickInsertions`, `PickSpreadOut`) and `AssignZones` into their own files.

**Must stay byte-identical.** Three draws, in this order, all on the one passed `System.Random`: `TryDrawSectorZones`
(`Next` per minimum sector, then `NextDouble` per free sector), `PickInsertions`, `PickSpreadOut`. A failure before a draw
means fewer draws, so every early `return false` before a draw stays before it, and `extractionPool.Sort` stays before
`PickInsertions`. The algorithms themselves (`AssignZones` boundary clamping, `TryDrawSectorZones`, `PickSpreadOut`) are
the seed contract: move them, do not rewrite them. Proof: `KsRaidGoldenLayoutTest`, `KsRaidLayoutTest`,
`KsRaidCoreLayoutTest`, `KsRaidSectorLayoutTest`, `KsRaidGenerationJobTest`, `KsRaidModuleThemesTest`,
`KsRaidDecoherenceTest`, `KsRaidDeployExtractTest`, `KsRaidResponseTest`, `KsRaidReinforcementTest`.

**Size.** M for the review's step 11 (pickers out, pipeline, guards): about four commits. The file-bar extras (flatten,
grid analysis, pickers) are another S/M, three commits.

## Step 12: theme data knobs for turrets and role zones

Nothing done yet. Both items default to today's behaviour, so no existing YAML changes.

**Problem.** Numbers and a rule a designer would tune are written in code:

- `DefaultTurretRange = 10f`, `ClearanceBeyondRange = 4f`, `SightTiles = 4` (`KsRaidHazardSystem.Turrets.cs` 26-36) and
  `KsRaidWallSignSystem.SignReach = 3` (`KsRaidWallSignSystem.cs` 38).
- Turret site weights are two fields (`EntranceWeight`, `CornerWeight` on `KsRaidZoneTurrets`) tied to the two site kinds.
- The role-to-zone table in `TryBuildLayout`: core takes the last zone, connectors and gates the second to last, outer
  rooms go by distance, and `outerZoneCount = Zones.Count - 1` when there is a core.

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

## Files over 500 lines

| File | Lines today | Step |
| --- | --- | --- |
| `Content.Server/_KS14/Extraction/Generation/KsRaidLayoutSystem.cs` | 1162 | 11 |
| `Content.Server/Procedural/DungeonJob/DungeonJob.Klovn.Core.cs` | 521 | none yet |

`DungeonJob.Klovn.Core.cs` grew past the bar after the review. Its one method over 60 lines is
`KsTryPlaceFixedDoorRoom` (64); the fixed-door room placement would make a natural partial file of its own. The same
draw rules apply: move it, do not reorder its draws.

No other file in `Extraction/Generation`, `Extraction/Hazards`, `Extraction/Population`, `Extraction/Signs` or the
`DungeonJob.Klovn.*` files is over 500 lines (the next largest are `KsRaidGenerationJob.cs` at 464, whose constructor is
61 lines of mostly parameters, and `KsRaidHazardSystem.Turrets.cs` at 434). Methods still over the 60-line bar:
`TryBuildLayout` 265, `CheckSectors` 161, `CheckCore` 78, `TryDrawSectorZones` 71 (an algorithm: leave it),
`KsTryPlaceFixedDoorRoom` 64, `PlaceTurretWarnings` 63, the `KsRaidGenerationJob` constructor 61.

## Step order

1. Step 11, pickers out; guards; `AddRoomAndDoors`; pipeline; then the file-bar extras.
2. Step 12, turret knobs, then `roleZones` (after step 11).
3. The rest of step 10 and the `DungeonJob.Klovn.Core.cs` split whenever that code is next touched.

## Leave alone

- The algorithms: Kruskal, spurs and loops in the corridor network, `AssignZones`, `TryDrawSectorZones`, `PickSpreadOut`,
  `TryTakeTiles` anchor clustering, `PlaceSign`'s candidate order.
- `KsRaidZone*` `MinPerGroup`/`MaxPerGroup` duplication across hazard types: the settings share a base,
  `KsRaidPerGroupSettings`, but each class keeps its own defaults (changing them is YAML churn).
- `KsWalkIsShorterThan`, `GetNextStepsToRoom`, `LeadsToTurrets`: short BFS each with different stop rules; one generic BFS
  would hide that.
- `SectorCount = 4`: a property of the quartered preset; keep the constant until a non-4 preset exists.

## Not reviewed

The bodies of `KsRaidLayoutSystem.cs` after about line 1000 and the turret site predicates were reviewed by outline
only. Read a method before moving it.

## Tracking

See the GitHub issue titled "finish the raid generation refactor: turrets, layout, theme data knobs".
