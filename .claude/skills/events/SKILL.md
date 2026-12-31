---
name: events
description: How events are designed in this repo - event or call, ByRef events, Can/Get/Modify/Refresh/Attempt naming contracts and purity, combining handler results, explicit handler order, repeating a client's checks on the server (drag and drop), relays (inventory, hands, status effects, organs), stale Refresh caches. Use when adding or raising an event, writing a handler, choosing a name for an event, handling a drag and drop or another client-raised event, or relaying an event to worn items, held items, status effects or organs.
---

# events

§ numbers refer to sections of CLAUDE.md.

## Events

A system that owns state raises; any system that cares subscribes. A new behaviour adds a subscription and changes nothing in the raiser.

- **Event or call**: call a system when the callee is known. Raise an event when subscribers the raiser doesn't know must be able to observe or change the outcome. Dependencies point one way: lower-level systems raise, features subscribe (`NpcSquadSystem` raises `NpcSquadMemberDownedEvent`, `NpcMeterOnSquadLossSystem` subscribes). When callers need the result, wrap the raise in a public method (`SharedFlashSystem.CanFlash` wraps `KsCanFlashEvent`).
- **Raising**: new events are `[ByRefEvent] record struct`s raised with `ref` (no allocation); `class` events are older and by-value. `RaiseLocalEvent(uid, ref ev)` reaches that entity's components; `RaiseLocalEvent(ref ev)` broadcasts, for events with no owning entity (`ChemicalFireTileChangedEvent`); `broadcast: true` does both. One subscription per component and event pair (CLAUDE.md §6), so unrelated systems that need the same moment get a re-broadcast from the component's owner.
- **Combining results**: several handlers write to the event in no set order, so writes must commute (`args.CanMove |= ...`, `args.Duration *= 2`, `ModifySpeed`). `Cancelled` only ever goes to `true`. Where order is inherent, declare it with `before:`/`after:` (`DisposalSignallerSystem` on `GetDisposalsNextDirectionEvent`).
- **Declare the order whenever a later change could make it matter**, not only once it has gone wrong: it costs one attribute argument, and the wrong order has no error to show for it. Order is set per system: all of a system's subscriptions to one event must declare the same one, or startup throws, and it can't order two handlers of the same system (call one from the other). The usual case is a handler that changes a value another handler of the same event reads (a power laser's shots dealt the wrong damage this way). Order in YAML or in the file sets nothing.
- **Repeat the client's checks on the server.** What a client-raised event asks for may have been checked by that client alone. The shared code behind drag and drop, verbs and UI messages covers the general part (range, being able to interact, having the UI open); the system that acts still checks what is its own, such as state and access. A `DragDropTargetEvent` handler checks again whatever its `CanDropTargetEvent` handler does, best through one shared method.
- **Relays**: a directed event stops at the entity's own components, and a missing relay fails silently, so test it.

| To reach | The event needs | Handlers subscribe to |
| --- | --- | --- |
| Worn items | `IInventoryRelayEvent` with `TargetSlots`, and a line in `InventorySystem.Relay.cs` | `InventoryRelayedEvent<T>` |
| Held items | A line in `SharedHandsSystem.Relay.cs` | `HeldRelayedEvent<T>` |
| Status effects | A line in `StatusEffectSystem.KlovnRelay.cs` | `StatusEffectRelayedEvent<T>` |
| Organs | A subscription on `BodyComponent` to `BodySystem.RelayEvent` | `BodyRelayedEvent<T>` |

Handlers read and write the original through `args.Args`. `Subs.SubscribeWithRelay` subscribes one handler to the plain, worn and held forms at once.

**Event names are a contract** about when an event is raised and what its handlers may change. **Pure** means a handler changes only the event: no component writes, `Dirty`, popups, audio, damage or RNG rolls.

| Pattern | Asks | Raised | Handlers |
| --- | --- | --- | --- |
| `Can...Event` | May this happen? | Any number of times: per tick, by a UI, while an NPC plans | Pure |
| `Get...Event` | What is this value? | On demand; the raiser returns the result | Pure |
| `Modify...Event` | What does this value become? | Mid-calculation, on a value about to be applied; the raiser reads it back | Pure |
| `Refresh...Event` | What should the cached value be? | By a `Refresh...()` method when an input changes, which stores the result on a component | Pure |
| `...AttemptEvent` | This is happening: stop it or respond | Once per real try, right before the act | May have side effects |

- **Name a new event for how it is raised**: a pure question is a Can or a Get.
- **To ask, raise a Can, never an Attempt**: Attempt handlers run side effects for a try that never happened (`ClumsySystem.OnCatchAttempt` rolls RNG and deals damage). A `Silent` or `ShowPopup` flag (`StorageOpenAttemptEvent`, `BasePickupAttemptEvent`) doesn't make an Attempt pure: it only quiets the handlers that read it.
- **An action that needs both raises both**: `SharedFlashSystem.Flash` raises `KsCanFlashEvent`, then `FlashAttemptEvent` for a real flash; `CanDropTargetEvent` and `DragDropTargetEvent` split the same way.
- **Modify isn't a notification**: it doesn't mean the value was applied. `DamageableSystem.ChangeDamage`: `BeforeDamageChangedEvent` can cancel, `DamageModifyEvent` transforms (skipped for `ignoreResistances`, and fired at full strength even if armour absorbs it all), `DamageDealtEvent` carries the final amount. React to `DamageDealtEvent` (`IvDripSpillageSystem`).
- **Get or Modify**: a Get builds from a default and anything can ask (`GetPryTimeModifierEvent`); a Modify passes through a value the raiser computed and is about to use (`ModifyUncuffDurationEvent`). A handler of one may raise the other (`SlowOnDamageSystem` raises `ModifySlowOnDamageSpeedEvent` while handling `RefreshMovementSpeedModifiersEvent`).
- **Refresh results are cached and can go stale**: everything reads the component the result is stored on, not the event, so a contributing system calls `Refresh...()` whenever its contribution changes, or the cached value stays wrong silently. `SlowOnDamageSystem` calls `RefreshMovementSpeedModifiers()` on equip, unequip, its component's startup and shutdown, and `DamageChangedEvent`.
- **Existing code isn't proof**: `CanSeeAttemptEvent` and `NpcPushableAttemptEvent` are pure queries named as Attempts; `BlockingSystem.OnUserDamageModified` and `SharedFirelockSystem.OnDoorGetPryTimeModifier` have side effects on events that must be pure. Before raising an event more often than today, read every subscriber, relays included, and move side effects out.

## Only one system may subscribe to a given component and event pair

A second subscription for the same pair throws `Duplicate Subscriptions for comp=<Component>, event=<Event>` at **startup**, which breaks every test at SetUp and reads as "everything is broken". A partial system split over files can't subscribe to one pair twice: call into the second file from the one handler. Where unrelated systems need the same moment, the component's owner re-broadcasts it as an event of its own (`KsZLevelTransitEvents.cs`).
