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
  - M3: `NpcSquadFightSnapshot`, on the group as `NpcSquadGroup.Fight`, emptied with it.
  - M4: `Fight/NpcSquadPushSystem` and `Fight/NpcSquadFlankSystem`, with `Fight/NpcFlankRoutingSystem` (avoided tiles,
    scoring and picking of ways round) and `Fight/NpcStandSpotSystem`. `NpcSquadFightComponent` moved to `Fight/`.
    `FightOrderRange` and `ClearFightOrder` are on `NpcSquadOrderSystem`.
  - M5: `Charges/NpcChargeSiteSystem` (partial files: doors, lockers, planter and safety; `.Rooms.cs`; `.Walls.cs`;
    `.BreachScore.cs`) holds where a charge can go, and `NpcBreachMemoryComponent` moved to `Charges/`.
    `HoldsBackDanger` is on `NpcDoorSystem`. The tactics system keeps putting a charge to use, and calls the site
    system to find one.
  - M6a: `Plan/NpcSquadKitSystem` (charges, meds, ammo, breaking rounds; `.Throws.cs` for what goes into a room).
    `FindCharges` and `IsStillGood` went to `NpcChargeSiteSystem` instead: they ask where a charge can go, and in the
    kit system they would have made the two depend on each other. `FindDoorCharge` and `FindWallCharge` are private
    there.
  - M6b: `Plan/NpcSquadPlanSystem` (lifecycle; `.Facts.cs`; `.Steps.cs`; `.Throws.cs`; `.Charge.cs`; `.ChargeRoute.cs`),
    with `NpcSquadPlan`, `NpcSquadPlanComponent`, `NpcSquadGoap` and `NpcSquadCharge` moved to `Plan/`. Group sight went
    to `NpcSquadSightSystem` rather than staying on the tactics system, as the plan and the hunt both ask it and it asks
    neither. `RemoveRecovering` is on `NpcSquadOrderSystem`.
- **Not done, described here:** M7 and M9, so steps 9 and 10 of the step order. Tracked in
  [#550](https://github.com/Space-Klovns/Klovnstation14/issues/550).

What M2 left on purpose, for whoever does the next moves:

- A method takes the group if it needs the members, the recovering or the sight cache, or two or more of the issuer,
  leader, settings and time. One that needs only the time or only the settings takes just that.
- `settings` stays a parameter beside the group where the caller passes others: a plan's (`TryMakePlan` and everything it
  asks goes by `plan.Hunt.Settings`), a charge's, or a carrier's own (`GetBreachSettings`). These are not the group's once
  the leader has changed.
- `leaderUid` stays a parameter beside the group from `UpdateStage` and `UpdateEntry` down to `GetWalker`: a plan's steps
  pass null there, so the first member stands for the group rather than the leader.

What M4 left on purpose:

- `IsGrenadeAbout` stays on the tactics system, and the push and flank systems call back into it: a dependency cycle
  between them, as `UpdateFight` and `EndFight` call those two.
- No `NpcFightContext`: with the group handed down, the longest list left is the group, the fight component, the hostile
  and where it is.
- `StartFlankProbes` and `GetFlankAvoidedBase` are still over 60 lines; they were moved whole.

What M5 left on purpose:

- `NpcChargeSiteSystem` calls the static `GetAvoidTiles` on the tactics system, which is the hunt's.
- `PrepareSealedRoom`, `SealIn` and `ClearRoom` stay on the tactics system: they change the hunt, not find a site.

What M6a left on purpose:

- The plan still picks a throw's target (`GetSofteningTarget`, which asks the hunt's beliefs), so its own
  `FindThrowers(group, plan, settings)` is on the plan system and hands the target to the kit system.
- `GetSofteningCosts` and `PutSquadOnInternals` are the plan system's: a plan's cost and step, not what anyone carries.
- `AnyCarrierHuntsWithCharges` and `CountChargeCarriers` stay with the blast and the plan that ask them.

What M6b left on purpose:

- The hunt and the plan call each other. The plan asks the hunt for:
  - its own hunt and the phases of it (`StartPlanHunt`, `RunPlanPhase`, `SetPhase`);
  - the ways in (`AssignEntrances`, `IsEntranceUsed`, `AnyDoorToForce`, `GetDoorToForce`, `TryOrderAtEntrance`);
  - what a hunt believes (`GetBelievedSofteningTarget`, `KeepsHuntThroughSighting`).
- The hunt asks the plan to carry out a blast or a throw (`RunCharge`, `RunThrow`, `ReleaseCharge`), and for what a throw
  goes by (`GetWayInFacts`, `GetSofteningCosts`). `UpdatePlan` and `DropPlan` are the tick's.
- The way out of the cycle, once M7 has moved the ways in to a system of their own: the charge and throw runners in
  systems that both sides call. They only call back into the plan's lifecycle to fail a step, always just before
  returning, so they could return that instead; `FinishCharge` also hands out the ways in again.
- `NpcSquadTacticsSystem.PlanHunt.cs` (what a plan runs of a hunt) and `.Blast.cs` (a hunt's own charge) are the hunt's,
  and go with it in M7.
- `UpdatePlanProbe`, `RunThrow` and `GiveOrdersWhileClearing` are still over 60 lines; they were moved whole.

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
- One move per commit. Each step builds in Release and passes `-- NUnit.Where="test =~ '_KS14[.]NPC'"` in Debug.
- This class drives Field Commander squads as well as raid NPCs: run the Field Commander tests too.
- The review read about 40% of the method bodies and the rest by outline. Treat the "Breaks" notes as a starting
  list, and read a method before moving it.

## What the class does today

| Responsibility | Where today | State it reads/writes |
| --- | --- | --- |
| Tick, squad/loner enumeration, priority ladder | `.cs` `Update`, `UpdateNow`, `UpdateGroup` (110-271) | system fields `_members`, `_recovering`, `_groupSight` |
| Order book (public API for HTN and tests) | `.cs` 355-605 | `NpcOrderComponent.Order`; system `_lastOrderId`, `_givingPlanOrders` (declared Plan.cs 108) |
| Group sight / withdraw check | `NpcSquadSightSystem` | `NpcSquadGroup.Sight`, `SightTargetUid`; its own scratch |
| Plan state machine (grace, probe, run, cooldown) | `Plan/NpcSquadPlanSystem` | `NpcSquadPlanComponent.Plan` (`NpcSquadPlan`) |
| Plan step runners | `Plan/NpcSquadPlanSystem` `.Steps.cs`, `.Throws.cs`, `.Charge.cs`, `.ChargeRoute.cs` | `NpcSquadPlan`, `NpcSquadCharge`, orders |
| GOAP facts + costs | `Plan/NpcSquadPlanSystem.Facts.cs`; table in `Plan/NpcSquadGoap` | `NpcSquadPlan.Facts/Steps` |
| Candidate finders (throwers, breakers, patients, reloaders) | `Plan/NpcSquadKitSystem` | `NpcSquadPlan` fields; its own scratch |
| Charge site geometry | `Charges/NpcChargeSiteSystem` | its own scratch; `NpcBreachMemoryComponent` |
| Fight snapshot | `NpcSquadFightSnapshot`, filled by Fight.cs `GatherFight` | `NpcSquadGroup.Fight` |
| Push | `Fight/NpcSquadPushSystem` | `NpcSquadFightComponent` Push* |
| Flank | `Fight/NpcSquadFlankSystem`, `Fight/NpcFlankRoutingSystem` | `NpcSquadFightComponent` Flank*, path tasks |
| Hunt start/phases/staging/breach/entry | Hunt.cs | `NpcHuntComponent.Hunt` (`NpcHunt`), `NpcPendingDisturbanceComponent` |
| Entrance assignment | Hunt.cs 448-722 | `NpcHunt.StagedMembers` |
| Hunt blast / soften / lockers | Blast.cs, Soften.cs, Lockers.cs | `NpcHunt.Blast*`, `Soften*` (a nested `NpcSquadPlan`) |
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
- **M3 Fight snapshot** and **M4 Push and flank systems**: done, see Status.
- **M5 Charge site geometry**: done, see Status.
- **M6 Plan split** (L, two steps).
  - M6a: done, see Status.
  - M6b: done, see Status.
- **M7 Hunt split** (M). `NpcHuntEntranceSystem`: Hunt.cs 448-722 (`AssignEntrances`, `EntranceCosts`,
  `BuildEntranceCosts`, `PickEntrances`, `FindDetours`, `GetEntryMethod`, `NpcEntryMethod`, `TryPickEntrance`,
  `IsEntranceUsed`). `NpcHuntSearchSystem`: Search.cs whole (and Lockers.cs `TryOrderLockerBreak`,
  `IsWorthShootingOpen`, `IsBelievedIn*`, `CanAnyoneOpen`). What remains as `NpcHuntSystem`: start/end, phases,
  stage/breach/entry, blast phase (Blast.cs), soften (Soften.cs), shut-out. Breaks: `NoteEmptied` public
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
- `FailPlanStep` bans the action and calls `TryMakePlan`/`FailPlan`: step runners depend on the plan lifecycle, which is
  why M6b keeps runners in `NpcSquadPlanSystem` rather than a separate step system.

### Stays in code, and why

- **Work caps**: `MaxFlankProbes`, `ChargeRouteSteps`, `SealedRoomSteps`, `MaxWallCandidates`, `MaxOutsideChecks`,
  `StandOffSearchSteps`, `FollowChargeWalk`, `LockerChargeWalk`, `MaxRememberedBreaches`, `UpdateInterval`. They bound
  server cost, not behaviour a designer tunes; a YAML typo there is a lag spike.
- **Geometry and steering tolerances**: `FlankTurns`, `StandSpotTurns`, `CardinalOffsets`, `ChargeSiteOffsets`,
  `OrderMoveTolerance`, `OrderTurnTolerance`, `HoldSlack`, `OrderRange`, `WaypointAdvanceRange`,
  `WaypointOrderRange`, `BreachOrderRange`, `FightOrderRange`, `PlantOrderRange`, `AsideOrderRange`, `StandOffRange`,
  `ProbeRange`, `SearchPointSpacing`, `SearchReachSlack`, `SweepSpacing`, `FlankFrontWidth`, `FlankStartClearance`,
  the `+0.5f`/`+2f`/`-1.5f` literals (the push and flank systems, `StartFlankProbes`). They are matched to steering arrival radii and tile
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

- `NpcSquadTacticsSystem.cs` - tick, squad/loner enumeration, `UpdateGroup` ladder, regroup
  (Regroup.cs merged or kept), facade for tests (`UpdatesPaused`, `UpdateNow`, `GetHunt`, `NoteDisturbance`,
  `NoteBlast`), `UpdateFight`/`EndFight`/`IsGrenadeAbout`. Target < 500 lines.
- `NpcSquadGroup.cs` - per-update context: issuer, leader, settings, now, members, recovering, sight cache, fight
  snapshot.
- `NpcSquadSightSystem.cs` - whether anyone has a shot, or is too hurt to fight on; which hostiles are out of it.
- `NpcSquadFightSnapshot.cs` - who is fighting what this update, with armed/shot-mask lookups.
- `NpcSquadTacticsSettings*.cs` - tuning, split by region (+ D1-D3 fields).
- `Orders/NpcSquadOrderSystem.cs` - order book; `NpcOrder.cs`, `NpcOrderComponent.cs` move here.
- `Fight/NpcSquadPushSystem.cs` - push on a reload or a blast.
- `Fight/NpcSquadFlankSystem.cs` - flank probes, route choice, following, ending.
- `Fight/NpcFlankRoutingSystem.cs` - the tiles a way round keeps off, and what each way found costs.
- `Fight/NpcStandSpotSystem.cs` - stand-spot geometry shared by push and flank.
- `Fight/NpcSquadFightComponent.cs` - unchanged data, `[Access]` to the tactics, push and flank systems.
- `Plan/NpcSquadPlanSystem.cs` - plan lifecycle; `.Facts.cs` - facts and costs for the GOAP; `.Steps.cs`, `.Throws.cs`,
  `.Charge.cs` and `.ChargeRoute.cs` - step runners (a partial here splits one responsibility, "carry out the plan", for
  reading only). `NpcSquadPlan.cs`, `NpcSquadPlanComponent.cs`, `NpcSquadGoap.cs`, `NpcSquadCharge.cs` move here.
- `Plan/NpcSquadKitSystem.cs` (+ `.Throws.cs`) - who carries throwables, charges, meds, ammo, and where a throw lands.
- `Charges/NpcChargeSiteSystem.cs` (+ `.Rooms.cs`, `.Walls.cs`, `.BreachScore.cs`) - where a charge can go: sealed rooms, walls, barriers,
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
