# Squad tactics: the planned split of `NpcSquadTacticsSystem`

This document is a plan, not a description of code that exists. It records a structure review of
`Content.Server/_KS14/NPC/Squad/Tactics/` and the refactor it proposed, so that whoever picks the work up does not
have to repeat the review.

## Status

- **Done:**
  - The low-risk first part: eight method extractions inside the existing files (S1-S8 in the review), and the tuning
    constants and squad-size limits that were written into the code moved into `NpcSquadTacticsSettings` as fields, with
    the old values as defaults.
  - M8: the settings are partial files by region.
  - M1: `Orders/NpcSquadOrderSystem` holds the orders. The tactics system still reads `NpcOrderComponent` through its own
    query where it wants the component.
  - M2: `NpcSquadGroup` is handed down from `UpdateGroup`, and the `_members`, `_recovering` and `_groupSight` fields are
    gone.
- **Not done, described here:** M3-M7 and M9, so steps 4 to 10 of the step order. Tracked in
  [#550](https://github.com/Space-Klovns/Klovnstation14/issues/550).

What M2 left on purpose, for whoever does the next moves:

- A method takes the group if it needs the members, the recovering or the sight cache, or two or more of the issuer,
  leader, settings and time. One that needs only the time or only the settings takes just that.
- `settings` stays a parameter beside the group where the caller passes others: a plan's (`TryMakePlan` and everything it
  asks goes by `plan.Hunt.Settings`), a charge's, or a carrier's own (`GetBreachSettings`). These are not the group's once
  the leader has changed.
- `leaderUid` stays a parameter beside the group from `UpdateStage` and `UpdateEntry` down to `GetWalker`: a plan's steps
  pass null there, so the first member stands for the group rather than the leader.

Line numbers below are those of the review, taken before the first part was done. Find things by method name.

## Why

`NpcSquadTacticsSystem` is one class in 13 partial files, about 10,500 lines. The files' sizes are not the real
problem: about 30 per-update scratch fields on the class (`_members`, `_recovering`, `_groupSight`, the `_fighters*`
set) are the channel between the partials. No partial can be read or moved alone, and "where is X" has 13 answers.

## Rules for the refactor

- No behaviour changes. The tests under `Content.IntegrationTests/Tests/_KS14/NPC` are green before and after each
  step, and none is edited except for a renamed or moved type or member.
- Every method stays synchronous and is called from `NpcSquadTacticsSystem.Update`. No new system gets an `Update`
  override, so the tick order cannot change.
- One move per commit. Each step builds in Release and passes `--filter "FullyQualifiedName~_KS14.NPC"` in Debug.
- This class drives Field Commander squads as well as raid NPCs: run the Field Commander tests too.
- The review read about 40% of the method bodies and the rest by outline. Treat the "Breaks" notes as a starting
  list, and read a method before moving it.

## What the class does today

| Responsibility | Where today | State it reads/writes |
| --- | --- | --- |
| Tick, squad/loner enumeration, priority ladder | `.cs` `Update`, `UpdateNow`, `UpdateGroup` (110-271) | system fields `_members`, `_recovering`, `_groupSight` |
| Order book (public API for HTN and tests) | `.cs` 355-605 | `NpcOrderComponent.Order`; system `_lastOrderId`, `_givingPlanOrders` (declared Plan.cs 108) |
| Group sight / withdraw check | Plan.cs 132-302 | `_groupSight`, `_groupSightTargetUid`, `_combatContacts` |
| Plan state machine (grace, probe, run, cooldown) | Plan.cs 132-576, 1619-1721 | `NpcSquadPlanComponent.Plan` (`NpcSquadPlan`) |
| Plan step runners | Plan.cs 581-1064, Charges.cs 1038-1323, ChargeRoute.cs | `NpcSquadPlan`, `NpcSquadCharge`, orders |
| GOAP facts + costs | Plan.cs 1066-1265, Smoke.cs 74; table in `NpcSquadGoap` | `NpcSquadPlan.Facts/Steps` |
| Candidate finders (throwers, breakers, patients, reloaders) | Plan.cs 883-966, 1273-1617 | `NpcSquadPlan` fields; `_carried`, `_entranceAimClear` |
| Charge site geometry | Charges.cs 285-1037, BreachScore.cs | scratch dicts on system; `NpcBreachMemoryComponent` |
| Fight snapshot | Fight.cs 141-455 | 9 system fields (`_fighters`...) |
| Push | Fight.cs 462-627 | `NpcSquadFightComponent` Push* |
| Flank | Fight.cs 629-1268 | `NpcSquadFightComponent` Flank*, path tasks |
| Hunt start/phases/staging/breach/entry | Hunt.cs | `NpcHuntComponent.Hunt` (`NpcHunt`), `NpcPendingDisturbanceComponent` |
| Entrance assignment | Hunt.cs 448-722 | `NpcHunt.StagedMembers` |
| Hunt blast / soften / lockers | Charges.cs 120-211, Soften.cs, Lockers.cs | `NpcHunt.Blast*`, `Soften*` (a nested `NpcSquadPlan`) |
| Search, coverage, sweeps | Search.cs | `NpcHunt.SearchPoints/Sweeps`; scratch sets |
| Regroup / walk home | Regroup.cs | orders only |
| Debug frames | `NpcHuntDebugSystem`, `NpcSquadPlanDebugSystem` | own |

## The moves

Tests named by file only (not read). "Fight tests" = KsNpcSquadFightTest, KsNpcSquadFightEdgeTest, KsNpcPushTest,
KsOperativePushTest. "Plan tests" = KsNpcSquadPlanTest, KsNpcSquadGoapTest, KsNpcPlanDebugTest,
KsNpcHuntSoftenRecoveringTest. "Hunt tests" = KsNpcSquadTacticsTest, KsNpcHuntTimingTest, KsNpcSquadBreachTest,
KsNpcSearchBreakLockerTest, KsNpcSensorDisturbanceTest, KsNpcSeeThroughTest. "Order tests" = KsNpcPeekOrderGateTest,
KsOperativeHtnRootTest, KsNpcHomeTest, KsFieldCommanderStuckTest, KsFieldCommanderEnemiesContentTest.
All moves keep every method synchronous and called from `NpcSquadTacticsSystem.Update`; no new system gets an
`Update` override, so tick order cannot change.

- **M1 Order book -> `NpcSquadOrderSystem`** (S/M). Move from .cs: `TryGetOrder`, `TryGetCurrentOrder`,
  `IsOrderCurrent`, `IssueOrder`, `SetOrder`, `ClearOrder` x3, `ClearOrders`, `GivePlanOrders`/`PlanOrderScope`,
  `OrderWatch`, `OrderWatchToward` x2, `HasOrder`, `ToLocalFacing`, `GetFacing`, `OnGetDeliberateHold`,
  constants `OrderMoveTolerance`, `OrderTurnTolerance`, `HoldSlack`, `OrderRange`, fields `_lastOrderId`,
  `_givingPlanOrders` (from Plan.cs 108). `OrderAtEntrance`/`TryOrderAtEntrance` take an `NpcHunt` and stay with the
  hunt. Then `[Access(typeof(NpcSquadOrderSystem))]` on `NpcOrderComponent`.
  Why: it is the one part other code uses (9 HTN/server files, tests) and it has its own data; a reader looking for
  "how does an NPC get an order" finds it by name. Breaks: callers of `TryGetOrder`/`IssueOrder`/`IsOrderCurrent`/
  `TryGetCurrentOrder` change their injected system (test edits allowed: moved member). The `NpcOrderComponent` +
  `NpcGetDeliberateHoldEvent` subscription moves; make sure it is deleted from the old file in the same commit
  (duplicate subscription = startup failure, CLAUDE.md §6). `_lastOrderId` must stay one counter (order ids compared
  across squads). Tests: Order tests, all.
- **M2 Per-group context `NpcSquadGroup`** (L, mechanical). A sealed class, one instance reused per update, holding
  `IssuerUid`, `LeaderUid`, `Settings`, `Now`, `Members`, `Recovering`, sight cache (`_groupSight`,
  `_groupSightTargetUid`). Replaces the `(issuerUid, leaderUid, settings, now)` quartet on ~120 methods and the
  `_members`/`_recovering` fields. Why: the lifetime rules now in prose become a type; it is the prerequisite for
  every system split below, since split systems cannot share private fields. Breaks: any method that reads
  `_members` after `RemoveRecovering` moved entries out (Plan.cs 493, .cs 241) must read the same list object;
  `EveryMemberEnumerator` (Smoke.cs 141) walks both lists. Keep reuse (no per-update allocation). Tests: all.
- **M3 Fight snapshot `NpcSquadFightSnapshot`** (M). Fight.cs 130-165 fields + `GatherFight` result,
  `EnsureFighterTraits`, `AnyFighterHasShot`, `GetNearestFighterDistance`, `GetFurthestFighterIndex`,
  `GetNearestArmedFighterIndex`, `IsInSquadLineOfFire`. Lives on `NpcSquadGroup`. Methods that need systems
  (`_gunSystem`, `_npcLineOfFireSystem`) take them as arguments or stay on the system as one-liners over the snapshot.
  Why: deletes the 14-line validity comment. Breaks: `_fighterTraitsKnown` reset per group; `_fightCounts` is read by
  `UpdateFlank` 642. Tests: Fight tests.
- **M4 Push and flank systems** (M each). `NpcSquadPushSystem` = Fight.cs 462-627 (+ `TryFindStandSpot`/`IsStandSpot`/
  `HaveAllArrived`, shared, or put those on a static `NpcStandSpots` helper). `NpcSquadFlankSystem` = Fight.cs
  629-1268 + `OnFightShutdown` + `KeepFlankWhileUnseen` + `IsFlanking`. The tactics system keeps `UpdateFight`,
  `EndFight`, `IsFightLive`, `IsGrenadeAbout`, `NoteBlast`, calling both. Use a `NpcFightContext` (group + fight
  component + hostile uid + hostile coordinates) to replace the 7-parameter lists. `NpcSquadFightComponent` keeps
  both halves' state; `[Access]` it to the three systems. Breaks: the `ComponentShutdown` subscription for
  `NpcSquadFightComponent` must exist in exactly one system; `_robustRandom` roll in `UpdateFlank` 678 must stay the
  only draw at that point (the random stream is shared server-wide, so one extra or missing call shifts every later
  roll, though no test should depend on that). Tests: Fight tests.
- **M5 Charge site geometry -> `NpcChargeSiteSystem`** (L). Charges.cs 285-1037 (sealed room, outside finding,
  door/wall/barrier candidates, `IsThin`, `IsUnsafeToBlow`, `TryPickPlanter`, `TryFindStandOff`) with its scratch
  collections (104-114), plus BreachScore.cs (`OrderByBreachScore` and its scratch; it scores the same candidates).
  Public surface: `FindDoorCharge`, `FindWallCharge`, `FindLockerCharge` (from Lockers.cs 159), `TryPrepareSealedRoom`,
  `IsSealedIn`, `RecordBreach`. Why: ~950 lines of tile geometry that read no squad state except the hunt and
  candidate members; it is what a reader means by "where does it decide where to blow". Breaks: `_wallCandidates`
  is shared with BreachScore (Charges.cs 108 / BreachScore.cs 33) - move together; `IsAnyMemberOn` reads members
  (pass the group). `RecordBreach` is public, used by a test. Tests: KsNpcSquadBreachTest, KsNpcBreachScoreTest.
- **M6 Plan split** (L, two steps).
  - M6a `NpcSquadKitSystem` ("who carries what"): `FindThrowers` x2, `FindPatients`, `FindReloaders`, `FindBreakers`,
    `TryGetBreakDamage`, `TryGetBreakThreshold`, `StopsShot`, `CarriesAny` x2, `IsGrenade`, `IsHealingItem`,
    `GetAmmo`, `AnyoneHasACharge`, `CarriesCharge`, `FindCharges`, `IsStillGood`, Smoke.cs `TryGetSmokeUse`,
    `SeesThroughSmoke`, `DoesSquadSeeThroughSmoke`, `CanSquadGoOnInternals`; throw-aim geometry
    (`GetThrowCoordinates`, `GetFragLanding`, `IsAimClearFromEntrance`, `IsClearOfEveryone`). Takes ~10 of Plan's 21
    dependencies with it.
  - M6b `NpcSquadPlanSystem`: `UpdateSquadPlan` -> `Update(group)`, lifecycle (grace, probe, steps, replan, cooldown,
    end/drop/remove), `TryMakePlan` + facts (`GetFacts`, `RefreshPlanCandidates`, `ReadFacts`, `GetWayInFacts`,
    `AreExitsCovered`) + cost helpers, `RunStep` dispatch and the step runners (Plan.cs 581-1064, Charges.cs
    1038-1323, ChargeRoute.cs). Group sight (`LookForShot*`, `ShouldWithdraw`) goes with it or stays on the tactics
    system (used by `UpdateGroup` too) - prefer staying, exposed as `LookForShotOnce(group)`.
  Breaks: hunts own plans (`NpcHunt.Blast`, `NpcHunt.Soften` are `NpcSquadPlan`s run by `RunCharge`/`RunThrow` from
  Charges.cs `UpdateBlast` and Soften.cs `UpdateSoften`), and the plan calls hunt code (`AssignEntrances`,
  `SetPhase`, `AnyDoorToForce`, `GetDoorToForce`). That is a cycle: hunt <-> plan. Mutual `[Dependency]` between
  entity systems works, but a reader sees the cycle; acceptable for one step, flagged for a follow-up (not part of
  this plan) that lifts the step runners into their own `NpcSquadStepSystem` used by both. `FailPlanStep` (Plan.cs
  1058) not reviewed: check what it calls before choosing. Tests: Plan tests, KsNpcSquadBreachTest.
- **M7 Hunt split** (M). `NpcHuntEntranceSystem`: Hunt.cs 448-722 (`AssignEntrances`, `EntranceCosts`,
  `BuildEntranceCosts`, `PickEntrances`, `FindDetours`, `GetEntryMethod`, `NpcEntryMethod`, `TryPickEntrance`,
  `IsEntranceUsed`). `NpcHuntSearchSystem`: Search.cs whole (and Lockers.cs `TryOrderLockerBreak`,
  `IsWorthShootingOpen`, `IsBelievedIn*`, `CanAnyoneOpen`). What remains as `NpcHuntSystem`: start/end, phases,
  stage/breach/entry, blast phase (Charges.cs 120-211), soften (Soften.cs), shut-out. Breaks: `NoteEmptied` public
  (Search.cs 316) moves; `GetCoverage` internal static read by debug. `_freeMembers` (Hunt.cs 64) scratch: find its
  readers first. Tests: Hunt tests.
- **M8 Settings file split** (S). `NpcSquadTacticsSettings` into partial files by region (`.Hunt.cs`, `.Search.cs`,
  `.Plan.cs`, `.Breach.cs`, `.Fight.cs`). No YAML change; nested DataDefinitions would change the YAML shape in the
  private `_KsModule` prototypes and their inheritance merge, so no.
- **M9 (optional, last)** `NpcHunt` sub-state: `Blast*` (NpcHunt.cs 124-153) and `Soften*` (160-177) into
  `NpcHuntBlast` / `NpcHuntSoften` classes held by the hunt. Only after M7. S/M.

Checked after writing the moves:
- `_freeMembers` (Hunt.cs 64) is scratch shared by `PickEntrances`/`TryPickEntrance` (Hunt.cs 561-690) and
  `AssignSearchPoints`/`UpdateSweeps` (Search.cs 641-701); each clears it before use, so under M7 each new system
  gets its own list. Safe.
- `FailPlanStep` (Plan.cs 1058-1064) bans the action and calls `TryMakePlan`/`FailPlan`: step runners depend on the
  plan lifecycle, which is why M6b keeps runners in `NpcSquadPlanSystem` rather than a separate step system.

### Stays in code, and why

- **Work caps**: `MaxFlankProbes`, `ChargeRouteSteps`, `SealedRoomSteps`, `MaxWallCandidates`, `MaxOutsideChecks`,
  `StandOffSearchSteps`, `FollowChargeWalk`, `LockerChargeWalk`, `MaxRememberedBreaches`, `UpdateInterval`. They bound
  server cost, not behaviour a designer tunes; a YAML typo there is a lag spike.
- **Geometry and steering tolerances**: `FlankTurns`, `StandSpotTurns`, `CardinalOffsets`, `ChargeSiteOffsets`,
  `OrderMoveTolerance`, `OrderTurnTolerance`, `HoldSlack`, `OrderRange`, `WaypointAdvanceRange`,
  `WaypointOrderRange`, `BreachOrderRange`, `FightOrderRange`, `PlantOrderRange`, `AsideOrderRange`, `StandOffRange`,
  `ProbeRange`, `SearchPointSpacing`, `SearchReachSlack`, `SweepSpacing`, `FlankFrontWidth`, `FlankStartClearance`,
  the `+0.5f`/`+2f`/`-1.5f` literals (Fight.cs 743, 1205, 1321). They are matched to steering arrival radii and tile
  size; no second consumer would set them differently.
- **The GOAP action table** (`NpcSquadGoap.Actions`, 34-54: requires/adds per action). A contract between code that
  computes facts (`ReadFacts`) and code that runs steps (`RunStep`): an action in YAML with no runner, or a fact no
  code sets, makes plans that cannot be carried out. One consumer. Stays.
- **`RunStep`'s switch, `OnGetDeliberateHold`'s order-kind list** (.cs 474): enum-keyed dispatch with no data.
- **The `UpdateGroup` priority ladder**: its rungs have interlocking guards (comments .cs 193, 200-203, 231-232,
  238-240); a YAML-ordered list would let reordering break those invariants silently.
- **Squad-level choices into HTN**: push, flank, plan, hunt staging are cross-member coordination; HTN plans per NPC
  and already does the per-member half by reading the order (`GetOrderOperator`, `HasOrderPrecondition`). Nothing
  here is a per-NPC decision HTN could take over without a second coordinator.

### Optional new capability (not a refactor; only if wanted)

`bannedPlanActions: [ BlowWall, FragRoom ]` (a `List<NpcSquadAction>` field, default empty) OR-ed into
`NpcSquadPlan.BannedActions` when a plan starts: lets a squad type forbid steps from YAML, in place of adding more
bools like `HuntCharges`/`HuntSoftening`/`PlanChargeBarrier`. Default empty keeps behaviour. Do not convert the
existing bools: they gate more than the plan (hunt blasts, softening).

## Target layout

Folder `Content.Server/_KS14/NPC/Squad/Tactics/` keeps the data types; new subfolders by feature:

- `NpcSquadTacticsSystem.cs` - tick, squad/loner enumeration, `UpdateGroup` ladder, group sight, regroup
  (Regroup.cs merged or kept), facade for tests (`UpdatesPaused`, `UpdateNow`, `GetHunt`, `NoteDisturbance`,
  `NoteBlast`), `UpdateFight`/`EndFight`/`IsGrenadeAbout`. Target < 500 lines.
- `NpcSquadGroup.cs` - per-update context: issuer, leader, settings, now, members, recovering, sight cache, fight
  snapshot.
- `NpcSquadFightSnapshot.cs` - who is fighting what this update, with armed/shot-mask lookups.
- `NpcSquadTacticsSettings*.cs` - tuning, split by region (+ D1-D3 fields).
- `Orders/NpcSquadOrderSystem.cs` - order book; `NpcOrder.cs`, `NpcOrderComponent.cs` move here.
- `Fight/NpcSquadPushSystem.cs` - push on a reload or a blast.
- `Fight/NpcSquadFlankSystem.cs` - flank probes, route choice, following, ending. ~650 lines: also split
  `Fight/NpcFlankRouting.cs` (static avoided-tile and scoring helpers, Fight.cs 818-930, 1029-1121).
- `Fight/NpcStandSpots.cs` - stand-spot geometry shared by push and flank.
- `Fight/NpcSquadFightComponent.cs` - unchanged data, `[Access]` to the three fight systems.
- `Plan/NpcSquadPlanSystem.cs` - plan lifecycle and GOAP; `Plan/NpcSquadPlanSystem.Steps.cs` and
  `.Charge.cs`/`.ChargeRoute.cs` - step runners (a partial here splits one responsibility, "carry out the plan", for
  reading only). `NpcSquadPlan.cs`, `NpcSquadPlanComponent.cs`, `NpcSquadGoap.cs`, `NpcSquadCharge.cs` move here.
- `Plan/NpcSquadKitSystem.cs` - who carries throwables, charges, meds, ammo, and where a throw lands.
- `Charges/NpcChargeSiteSystem.cs` (+ `.BreachScore.cs`) - where a charge can go: sealed rooms, walls, barriers,
  doors, lockers, stand-offs; breach memory. `NpcBreachMemoryComponent.cs` moves here.
- `Hunt/NpcHuntSystem.cs` - hunt start/end, phases, stage/breach/entry, shut-out; `.Blast.cs`, `.Soften.cs`.
  `NpcHunt.cs`, `NpcHuntComponent.cs`, `NpcPendingDisturbanceComponent.cs` move here.
- `Hunt/NpcHuntEntranceSystem.cs` - who takes which way in.
- `Hunt/NpcHuntSearchSystem.cs` - search points, coverage, sweeps, lockers to break.
- `Debug/` - `NpcHuntDebugSystem`, `NpcSquadPlanDebugSystem`, the two commands.

Namespaces follow folders (`Content.Server._KS14.NPC.Squad.Tactics.Hunt`, ...).

## Step order

Each step builds and is green alone, and is sized for one sitting.

1. M8 settings file split; M1 order system (update the HTN operators and preconditions, and the tests' injected
   type).
2. M2a `NpcSquadGroup` introduced; main, Hunt, Search, Regroup, Lockers, Soften converted.
3. M2b Plan, Charges, ChargeRoute, Smoke, BreachScore, Fight converted; remove the `_members`, `_recovering` and
   `_groupSight` fields.
4. M3 fight snapshot.
5. M4 push system, then flank system (two commits).
6. M5 charge site system.
7. M6a kit system.
8. M6b plan system.
9. M7 entrance system, then search system, then rename the remainder `NpcHuntSystem` (three commits).
10. M9 (optional). The optional new capability above is a feature, not part of the refactor.

## Leave alone

- `ReadFacts` (Plan.cs 1161-1207, 17 branches, nest 0): flat list of independent flag tests. Fine.
- `RunStep` (Plan.cs 581-597): enum dispatch.
- The `UpdateHunt` phase fall-through chain (Hunt.cs 265-286): the shape is the behaviour (a finished phase falls
  into the next in the same tick).
- `TryMakePlan` cost table (Plan.cs 1075-1088): one line per action; only its constants move (D1).
- `NpcSquadGoap` (128 lines): pure, tested by KsNpcSquadGoapTest.
- Debug `BuildFrame`s (`NpcHuntDebugSystem` 100 lines, `NpcSquadPlanDebugSystem` 85): flat field copies.
- Lockers.cs, BreachScore.cs, Soften.cs, Smoke.cs, Regroup.cs as topics: small and single-purpose; they only move
  with their owner.
- `NpcSquadTacticsSettings` YAML shape: nested definitions would touch private `_KsModule` YAML and inheritance.

## Not reviewed

Method bodies outside the ranges named above (notably Fight.cs 691-931 and 1022-1379, Hunt.cs 1-224 and 310-1041,
Charges.cs, ChargeRoute.cs, Lockers.cs, Soften.cs, Smoke.cs, Regroup.cs, BreachScore.cs, Search.cs except 216-303,
both debug systems) were reviewed by outline and the measurement list only. Test bodies were not read.
