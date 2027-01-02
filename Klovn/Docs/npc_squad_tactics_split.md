# Squad tactics: the split of `NpcSquadTacticsSystem`

`NpcSquadTacticsSystem` was one class in 13 partial files, and is now one system for each thing a squad can be at. This
records how `Content.Server/_KS14/NPC/Squad/Tactics/` is laid out and why, what was left as it is on purpose, and what
is still to do.

## Status

The split is done: M1 to M8 of the review's moves, each named below where its reasons are kept. What is left is tracked in
[#550](https://github.com/Space-Klovns/Klovnstation14/issues/550):

- **The hunt and the plan call each other.**
  - The plan asks the hunt for its own hunt and the phases of it (`StartPlanHunt`, `RunPlanPhase`, `SetPhase`), and for what a
    hunt believes (`GetBelievedSofteningTarget`, `KeepsHuntThroughSighting`). It asks `NpcHuntEntranceSystem` for the ways
    in, which is no cycle.
  - The hunt asks the plan to carry out a blast or a throw (`RunCharge`, `RunThrow`, `ReleaseCharge`), and for what a throw
    goes by (`GetWayInFacts`, `GetSofteningCosts`).
  - The way out: the charge and throw runners in systems that both sides call. They only call back into the plan's lifecycle
    to fail a step, always just before returning, so they could return that instead; `FinishCharge` also hands out the ways
    in again.
- **M9 (optional, step 10)**: `NpcHunt`'s `Blast*` and `Soften*` fields into `NpcHuntBlast` and `NpcHuntSoften` classes held
  by the hunt.
- **Methods still over 60 lines**, moved whole: `StartFlankProbes`, `GetFlankAvoidedBase`, `UpdatePlanProbe`, `RunThrow`,
  `GiveOrdersWhileClearing`, and by a few lines `BuildEntranceCosts`, `AssignSweeps`, `UpdateRegroup`,
  `OrderByBreachScore` and `FindBarrierCandidates`.

## Why

The files' sizes were not the real problem: about 30 per-update scratch fields on the class were the channel between the
partials. No partial could be read or moved alone, and "where is X" had 13 answers. So what an update works on is handed
down (`NpcSquadGroup`), and scratch belongs to one system and is never in use across a call to another.

## Rules for the refactor

For what is left, too:

- No behaviour changes. The tests under `Content.IntegrationTests/Tests/_KS14/NPC` are green before and after each
  step, and none is edited except for a renamed or moved type or member.
- Every method stays synchronous and is called from `NpcSquadTacticsSystem.Update`. No new system gets an `Update`
  override, so the tick order cannot change.
- One move per commit. Each step builds in Release and passes `-- NUnit.Where="test =~ '_KS14[.]NPC'"` in Debug.
- This class drives Field Commander squads as well as raid NPCs: run the Field Commander tests too.

## Left on purpose

**The group (M2)**

- A method takes the group if it needs the members, the recovering or the sight cache, or two or more of the issuer,
  leader, settings and time. One that needs only the time or only the settings takes just that.
- `settings` stays a parameter beside the group where the caller passes others: a plan's (`TryMakePlan` and everything it
  asks goes by `plan.Hunt.Settings`), a charge's, or a carrier's own (`GetBreachSettings`). These are not the group's once
  the leader has changed.
- `leaderUid` stays a parameter beside the group from `UpdateStage` and `UpdateEntry` down to `NpcSquadGroup.GetWalker`: a
  plan's steps pass null there, so the first member stands for the group rather than the leader.

**The fight (M4)**

- `IsGrenadeAbout` stays on the tactics system, and the push and flank systems call back into it: a dependency cycle
  between them, as `UpdateFight` and `EndFight` call those two.
- No `NpcFightContext`: with the group handed down, the longest list left is the group, the fight component, the hostile
  and where it is.

**Charges, kit and plan (M5, M6)**

- `FindCharges` and `IsStillGood` are `NpcChargeSiteSystem`'s: they ask where a charge can go, and in the kit system they
  would have made the two depend on each other.
- The plan picks a throw's target (`GetSofteningTarget`, which asks the hunt's beliefs), so its own
  `FindThrowers(group, plan, settings)` is on the plan system and hands the target to the kit system.
- `GetSofteningCosts` and `PutSquadOnInternals` are the plan system's: a plan's cost and step, not what anyone carries.
- `AnyCarrierHuntsWithCharges` and `CountChargeCarriers` stay with the blast and the plan that ask them.
- `FailPlanStep` bans the action and calls `TryMakePlan` or `FailPlan`: step runners depend on the plan's lifecycle, which
  is why they are in `NpcSquadPlanSystem` rather than a system of their own.
- `NpcSquadSightSystem` is apart because the plan and the hunt both ask it and it asks neither.

**The hunt (M7)**

- The calls go one way: hunt to search to entrances. `NpcHuntSearchSystem.UpdateSearch` says whether the search is over, and
  stops at the phase going to Blast; `NpcHuntSystem.UpdateSearch` then gives up or runs the blast. So the search never calls
  the hunt but for the static `NpcHuntSystem.SetPhase`, for a charge on a locker.
- `NpcChargeSiteSystem` asks `NpcHuntEntranceSystem` for the static `GetAvoidTiles`, and the entrances ask it nothing.
- `PickFollowers` is with the entrances rather than with the followers' orders, as it takes whoever `PickEntrances` left over
  in `_freeMembers`.
- `PrepareSearch`, `SealIn`, `ClearRoom` and `EndLockerBlast` are the hunt's: they move it from one phase to another, rather
  than find a way in, a site or a spot to check.
- `NoteDisturbance` stays on the tactics system, as it finds the issuer the way `NoteBlast` does, so
  `NpcPendingDisturbanceComponent` gives both systems access.
- `NpcSquadTacticsSystem.GetHunt` is only a facade for tests. Code asks `NpcHuntSystem.GetHunt`.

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
- **The GOAP action table** (`NpcSquadGoap.Actions`: requires/adds per action). A contract between code that
  computes facts (`ReadFacts`) and code that runs steps (`RunStep`): an action in YAML with no runner, or a fact no
  code sets, makes plans that cannot be carried out. One consumer. Stays.
- **`RunStep`'s switch, `OnGetDeliberateHold`'s order-kind list**: enum-keyed dispatch with no data.
- **The `UpdateGroup` priority ladder**: its rungs have interlocking guards (see its comments);
  a YAML-ordered list would let reordering break those invariants silently.
- **Squad-level choices into HTN**: push, flank, plan, hunt staging are cross-member coordination; HTN plans per NPC
  and already does the per-member half by reading the order (`GetOrderOperator`, `HasOrderPrecondition`). Nothing
  here is a per-NPC decision HTN could take over without a second coordinator.

### Optional new capability (not a refactor; only if wanted)

`bannedPlanActions: [ BlowWall, FragRoom ]` (a `List<NpcSquadAction>` field, default empty) OR-ed into
`NpcSquadPlan.BannedActions` when a plan starts: lets a squad type forbid steps from YAML, in place of adding more
bools like `HuntCharges`/`HuntSoftening`/`PlanChargeBarrier`. Default empty keeps behaviour. Do not convert the
existing bools: they gate more than the plan (hunt blasts, softening).

## Layout

Folder `Content.Server/_KS14/NPC/Squad/Tactics/`, with subfolders by feature. Namespaces follow folders
(`Content.Server._KS14.NPC.Squad.Tactics.Hunt`, ...).

- `NpcSquadTacticsSystem.cs` - tick, squad/loner enumeration, `UpdateGroup` ladder, `NoteDisturbance`, and what tests use
  (`UpdatesPaused`, `UpdateNow`, `GetHunt`); `.Fight.cs` - `UpdateFight`, `EndFight`, `GatherFight`, `NoteBlast`,
  `IsGrenadeAbout`; `.Regroup.cs` - regrouping, closing up and walking home.
- `NpcSquadGroup.cs` - per-update context: issuer, leader, settings, now, members, recovering, sight cache, fight
  snapshot.
- `NpcSquadSightSystem.cs` - whether anyone has a shot, or is too hurt to fight on; which hostiles are out of it.
- `NpcSquadFightSnapshot.cs` - who is fighting what this update, with armed/shot-mask lookups.
- `NpcSquadTacticsSettings*.cs` - tuning, split by region.
- `Orders/NpcSquadOrderSystem.cs` - order book. `_lastOrderId` is one counter: order ids are compared across squads.
- `Fight/NpcSquadPushSystem.cs` - push on a reload or a blast.
- `Fight/NpcSquadFlankSystem.cs` - flank probes, route choice, following, ending.
- `Fight/NpcFlankRoutingSystem.cs` - the tiles a way round keeps off, and what each way found costs.
- `Fight/NpcStandSpotSystem.cs` - stand-spot geometry shared by push and flank.
- `Plan/NpcSquadPlanSystem.cs` - plan lifecycle; `.Facts.cs` - facts and costs for the GOAP; `.Steps.cs`, `.Throws.cs`,
  `.Charge.cs` and `.ChargeRoute.cs` - step runners.
- `Plan/NpcSquadGoap.cs` - the action table, and the order of steps.
- `Plan/NpcSquadKitSystem.cs` (+ `.Throws.cs`) - who carries throwables, charges, meds, ammo, and where a throw lands.
- `Charges/NpcChargeSiteSystem.cs` (+ `.Rooms.cs`, `.Walls.cs`, `.BreachScore.cs`) - where a charge can go: sealed rooms,
  walls, barriers, doors, lockers, stand-offs; breach memory.
- `Hunt/NpcHuntSystem.cs` - how a hunt goes from one phase to the next, and ends; `.Start.cs` - what starts one, and the
  watch; `.Entry.cs` - stage, breach, entry, followers; `.Plan.cs` - what a plan runs of a hunt; `.Soften.cs`;
  `.Blast.cs` - a hunt's own charge, and being shut out.
- `Hunt/NpcHuntEntranceSystem.cs` - who takes which way in, who follows, and the ways there; `.Room.cs` - the room, its
  doors, and orders at them.
- `Hunt/NpcHuntSearchSystem.cs` - who checks which spot; `.Points.cs` - what there is to check; `.Sweeps.cs` - coverage and
  sweeps; `.Lockers.cs` - lockers to break.
- `Debug/` - `NpcHuntDebugSystem`, `NpcSquadPlanDebugSystem`, the two commands.

Components and data types sit with the system that owns them.

## Leave alone

- `NpcSquadPlanSystem.ReadFacts`: a flat list of independent flag tests, with many branches and no nesting.
- `NpcSquadPlanSystem.RunStep`: enum dispatch.
- The `NpcHuntSystem.UpdateHunt` phase fall-through chain: the shape is the behaviour (a finished phase falls into the
  next in the same tick).
- `TryMakePlan`'s cost table: one line per action.
- `NpcSquadGoap`: pure, tested by `KsNpcSquadGoapTest`.
- Debug `BuildFrame`s (`NpcHuntDebugSystem`, `NpcSquadPlanDebugSystem`): flat field copies.
- `NpcSquadTacticsSettings`' YAML shape: nested definitions would touch private `_KsModule` YAML and its inheritance merge.
