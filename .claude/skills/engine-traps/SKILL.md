---
name: engine-traps
description: Silent engine and runtime traps in this repo - predicted randomness in shared code, engine helper behaviour (Resolve logging, paused enumerators, TimeSpan fields, AutoPausedField, enum Equals), CVar subscription leaks and CLIENTONLY/SERVERONLY flags, sandbox whitelist and ILVerify refusals, client-sent NaN/Infinity, UI range checks running on several threads, reparenting inside engine callbacks, reconnect leaks. Use when touching cvars, using a new BCL API, handling client-sent numbers, rolling randomness in shared code, or when a client fails at connect with a sandbox violation.
---

# engine-traps

§ numbers refer to sections of CLAUDE.md.

## Randomness in shared code (C#)

Shared code runs on the client too, predicted, and runs again on every re-prediction. `IRobustRandom` rolls differently on each side and each run, so a roll the client predicts shows one result, then snaps to the server's. Where a roll in shared code decides something predicted (a dodge, a disarm, which limb, where blood lands), seed a `System.Random` from what both sides agree on, with `KsSharedRandomExtensions` (`Content.Shared/_KS14/Random/Helpers/`):

```csharp
var predictedRandom = KsSharedRandomExtensions.RandomWithHashCodeCombinedSeed(
    (int) _gameTiming.CurTick.Value,
    KsSharedRandomExtensions.GetNetId(bodyEntity.Owner, EntityManager),
    (int) partType); // what tells this roll from another one this tick
var dodged = predictedRandom.NextDouble() < (double) dodgeChance;
```

- **Same inputs, same rolls**: two rolls in one tick for one entity need an input that differs (`partType` above, the other entity's net id in a disarm). Two systems meant to agree on one roll seed it alike (`GunDodgerSystem.RollDodge`, for both the dodge and whether a hitscan shot is let through, the same tick).
- **Seed once per action** and pass the `Random` down to what rolls after, rather than seeding again in each helper.
- **Side effects still once**: the roll is the same on every re-prediction, but a popup or a sound off it is gated on `IsFirstTimePredicted` as ever.
- **Extensions on `System.Random`**: `NextVector2(maxMagnitude)`, `NextUnitVector2`, `NextVector2Box`, besides `Next`/`NextDouble` and Robust's `Pick`/`Prob`.
- **Each seed allocates a `Random`**: fine for an action, not in a per-tick loop over many entities. Server-only code keeps `IRobustRandom`.

## Engine helpers whose behaviour isn't in their name

Everything under `Robust.{Shared,Client,Server}/GameObjects/`, subfolders included, is in the flat namespace `Robust.{Shared,Client,Server}.GameObjects` (`!NO_FOLDER_NAMESPACES`), so search engine types by name, not path.

- **`Resolve` logs an error by default** (`logMissing` defaults to `true`, with a stack trace), and an integration test fails on an error log. Pass `logMissing: false` where the component is legitimately optional. `EntityQuery<T>.CompOrNull(uid)` returns null; `Comp(uid)` throws.
- **`EntityQueryEnumerator` skips paused entities; `AllEntityQueryEnumerator` doesn't.** Anything on a paused or uninitialised map is invisible to the first.
- **Two components' handlers for one directed event run in no order you can rely on.** Not the order of the components in YAML, and
  an engine bump can change it. Where the order matters, declare it (skill `events`).
- **Read a prototype's component without spawning**: `ProtoMan.Index(id).TryComp<TComp>(out var component, Factory)`. The instance is shared by every reader: read-only.
- **A `TimeSpan` `[DataField]`** reads a plain number as seconds (`2.5`), or one number with one unit suffix (`s`, `m`, `h`: `1.5m`). No `ms`, no `1h30m` (`TimeSpanExt.TryTimeSpan`).
- **`[AutoPausedField]`** (with `[AutoGenerateComponentPause]`) shifts a `TimeSpan`, `TimeSpan?` or `Dictionary<TKey, TimeSpan>` forward by however long the entity was paused, and dirties it if it's also `[AutoNetworkedField]`. Use it on every absolute end time, or paused timers expire the moment they unpause. Not on a field that copies a time from something that doesn't pause with the entity (a round clock, another entity's timer): after a pause the copy no longer matches its original.
- **A sound played from a system starts on a tick**, so a clip queued for when the last one ends starts up to a tick late: queue it a tick early (`TickPeriod`) to loop without a gap (`KsSharedLawnmowerBladesSystem.PickDriveSound`).
- **`ValueList<T>`** (`Robust.Shared.Collections`) is a `List<T>` in a struct, for method-local scratch lists. A copy shares the array but not the count, so pass it by `ref`; it doesn't throw if changed while enumerated.
- **An enum's `Equals` boxes both sides** (it's `System.Enum`'s, taking `object`): two allocations where `==` is one integer compare. It matters in bulk: `PathfindingData.Equals` boxed `PathfindingBreadcrumbFlag`s under every `PathPoly` lookup and was most of an NPC tactical search's allocations. Use `==`, `!=` or `(flags & Flag) != 0`, above all in any `IEquatable<T>.Equals` or `GetHashCode` of a dictionary key, which runs on every lookup. `HasFlag` doesn't box on current .NET, but `&` doesn't rely on the JIT. To find allocations, `GC.GetTotalAllocatedBytes(precise: true)` says how much and an `EventListener` on `Microsoft-Windows-DotNETRuntime` (GC keyword `0x1`, `Verbose`) gets `GCAllocationTick` events naming the type; both work in integration tests.

## CVars: unsubscribe from anything that doesn't live as long as the process

`IConfigurationManager`'s subscriber list lives for the whole process, so a handler closing over `this` keeps `this` alive forever, with everything it references. An `EntitySystem` may ignore this only because `Subs.CVar` unsubscribes at shutdown. Everything else (`Control`s, viewports, `Overlay`s, `BoundUserInterface`s, windows, anything made and dropped during a round) unsubscribes itself, holding the handler in a field, because a fresh lambda won't match:

```csharp
private Action<bool>? _drawGapLevelsHandler;

private void Initialise()
{
    _drawGapLevelsHandler = value => _drawGapLevels = value;
    _configurationManager.OnValueChanged(KsCCVars.ZLevelDrawGapLevels, _drawGapLevelsHandler, invokeImmediately: true);
}

protected override void Dispose(bool disposing)
{
    if (_drawGapLevelsHandler != null)
    {
        _configurationManager.UnsubValueChanged(KsCCVars.ZLevelDrawGapLevels, _drawGapLevelsHandler);
        _drawGapLevelsHandler = null;
    }

    base.Dispose(disposing);
}
```

The same applies to every other process-lifetime registry: `IPlayerManager` and `INetManager` events, `IOverlayManager`, `IUserInterfaceManager` handlers, any static or manager-held list. Ask what owns what you handed `this` to, and whether it outlives you.

## CVars: `CLIENTONLY` is not "a client-side setting"

`CLIENTONLY`/`SERVERONLY` mean "don't register this on the other side at all". Shared code touching one throws there (`KeyNotFoundException: The given key '<cvar name>' was not present`), and from `Initialize` that stops the server and fails every test at SetUp. Pick by **who reads it**:

| Read from | Changed by | Flags |
| --- | --- | --- |
| Client code only | the player | `CLIENTONLY \| ARCHIVE` |
| Server code only | the server | `SERVERONLY` |
| **Shared code** | the player | `CLIENT \| ARCHIVE` (registered both sides, only the client sets it) |
| Shared code, must agree | the server | `SERVER \| REPLICATED` |

In tests, `OverrideCVar(Side.Server, ...)` on a `CLIENT` cvar is silently ignored, and a *disconnected* pooled client has never started its systems, so resolving one throws `UnregisteredTypeException`: such a test needs `Connected = true`.

## The sandbox rejects APIs no build warns about

Content assemblies are type-checked against a whitelist at load, not at compile time. Both configurations build clean, and a real client fails at connect with `Sandbox violation: Access to method not allowed: ...`. **Only `SandboxTest` checks it** (`Content.IntegrationTests/Tests/Utility/SandboxTest.cs`): it starts its own client and calls `CheckSandboxed` on `Content.Client` and `Content.Shared`, which applies the whitelist *and* ILVerify. Pooled pairs load content through `TestingModLoader`, whose `SetEnableSandboxing` does nothing, so a `stackalloc` planted in `Content.Shared` leaves every other test green. Run it whenever you use an API content hasn't used before:

```sh
dotnet test Content.IntegrationTests/Content.IntegrationTests.csproj -c Debug -- NUnit.Where="test =~ 'SandboxTest'"
```

It reports `Sandbox violation: Access to type not allowed: ...` for the whitelist (`RobustToolbox/Robust.Shared/ContentPack/Sandbox.yml`, worth a search first) and `ILVerify: Instruction cannot be verified., method: ...` for IL. When the sandbox forces a worse implementation, leave `// TODO SANDBOX: <what you'd use, and why>`.

- **Refused by the whitelist**: `CollectionsMarshal`, `Unsafe`, `MemoryMarshal`, most of `System.Runtime.InteropServices`, reflection that writes, direct filesystem or process access. Also, from vendoring Concentus (`Content.Klovn.Concentus/README.md`): `System.Buffer` (use `Array.Copy`, which counts elements, not bytes); `System.Diagnostics.Debug` and `ConditionalAttribute` (use `DebugTools.Assert`, as `Solution.cs` notes); `System.Numerics.Vector<T>`; `System.Tuple` (value tuples are fine); `ArgumentNullException` (`ArgumentException` is fine); `string.Create(IFormatProvider, $"...")` (use `value.ToString(format, provider)`); `Convert.ToString(object, IFormatProvider)` (use the value's own `ToString(provider)`); a *field* of type `MethodImplOptions` (the attribute itself is fine, compiling to method flags).
- **ILVerify refuses** `stackalloc` (even into a `Span<T>`), `unsafe` code and pointers (use `new T[n]`, as `AtmosphereSystem.Gases.cs` notes), and a method that *returns* a `Span<T>`/`ReadOnlySpan<T>` (taking or slicing one locally is fine; return a count and hand out the array, as `KsTguiHazardStyleBox.StripeTriangles` does).
- **The compiler makes these, so the source never names them** (both hit in `KsTtsOpus.cs`): `"..."u8` literals, a pointer into static data (build the bytes once: `static readonly byte[] Magic = Encoding.ASCII.GetBytes("OggS")`); and a non-empty collection expression targeting `List<T>` (`Method([item])` compiles to `CollectionsMarshal.SetCount`; use `new List<T> { item }`; empty ones and array targets are fine). A `new()` generic constraint too, as `new T()` compiles to `Activator.CreateInstance<T>()`: have the subclass make the instance (an abstract `CreateOverlay()`).
- **Fine**: plain `Dictionary`, `Span`, `MathF`, and `System.Numerics`' `Vector2`/`3`/`4`. A struct copy is almost always cheaper than finding this out.

A run with a hundred-odd failures across unrelated features, all `SetUp : InvalidOperationException : Pool manager has not been initialized`, has **one** cause in pool setup, not in any test named: find the single result that failed with something else (`--logger "trx;LogFileName=..."` and group by message; `-v q` hides it). If none did, the run hit the pool's time limit: split it (skill `integration-testing`, *Running*).

## Client-sent floats: the server flushes NaN, but not everywhere, and never Infinity

`Content.Server/Entry/EntryPoint.cs` sets `SerializerFloatFlags.RemoveReadNan`, so every `float`, `double` and `Half` **field** of an incoming message reads NaN as `0` (`SafePrimitives.cs`). A NaN guard there is dead code, and a test sending NaN through the real path proves nothing.

| Not covered | Why | Do |
| --- | --- | --- |
| `±Infinity`, huge finite values | Only NaN is flushed | `Math.Clamp`, deltas too (`ControlRodInsertion + args.Change`) |
| `Vector2`/`3`/`4`, `Quaternion`, `Matrix3x2`, `Matrix4x4` | `NetMathSerializer.ReadFloatObject` reads them raw | NaN arrives intact |
| …so `EntityCoordinates`, `MapCoordinates`, `NetCoordinates` | Their position is a `Vector2` | `SharedTransformSystem.IsValid(coordinates)` |
| `UnsafeFloat`/`UnsafeHalf`/`UnsafeDouble` fields | Opt out by design | Validate them yourself |
| NaN made on the server | `0 / 0` from a zero-length direction, which `Vector2.Normalized()` does without a check | Guard the arithmetic: return early on a zero direction |
| Integer conversions | `(int)1e30` and `(int)double.PositiveInfinity` are out of range | Bounds-check before casting to an index |
| The client | The flag is server-only | A server-sent NaN reaches the client |

`Vector2d` is two `double` fields, serialised one by one, so it *is* flushed. None of this checks meaning: an index can be past the end of a list, and a list can omit what it should count. Derive those, and enforce amounts, cooldowns and limits, where the server reads the message, never only in the UI that sends it.

## UI range checks run on several threads

Each tick the engine checks the range of every open window in a parallel job (`SharedUserInterfaceSystem`'s `ActorRangeCheckJob`), which calls content through `BoundUserInterfaceCheckRangeEvent` and the interaction range checks. Whatever they reach must keep no scratch list, set or cache on a system: two checks at once overwrite each other's, so a window closes in range or stays open through a wall, and now and then a collection throws. Make the collection local (`SharedInteractionSystem.KsTryGetFirstHit`). `KsInteractionThreadingTest` shows how to test it.

## Reparenting and map work inside engine callbacks

Some engine events are raised mid-operation, with the engine's iteration, broadphase or chunk structures in flight. Reparenting, moving a grid or deleting a map from one is reentrant mutation of the caller, and it takes the server down rather than throwing something catchable. `GridFixtureSystem`'s split, reached by editing many tiles at once, is the known case. Queue the work into a set from the callback and drain it in `Update`, through a second list, because acting on an entry can raise the very events that queue into the set (`KsZLevelPhysicsSystem`'s deferred transit checks; `PuddleSystem`'s one-puddle-per-tile merge).

## Never leak the old entity world past a reconnect

**A client builds new entity systems on every connection, but the overlay manager, the UI and the viewports outlive them.** Something that lives longer than the systems (an overlay that is never removed, a `Control`, a `ScalingViewport`) and caches a system in a field (`_system ??= _entityManager.System<T>()`) keeps the old connection's whole entity world alive, and keeps drawing with it. Look the system up each time it is used, into a local (`var system = _entityManager.System<T>();`, one dictionary read), not a field: a field reassigned on each use still holds the last use's world, and a disconnect can fall between two uses. Where several methods of one pass need it, resolve into fields at the start of the pass and clear them in a `finally` at its end (`ScalingViewport.ResolveZLevelSystems` and `ReleaseZLevelSystems`). An overlay its own system removes at shutdown may resolve one in `BeforeDraw`. `KsReconnectReleasesOldWorldTest` checks that a reconnect releases the old world, but a headless client never draws, so it cannot see a field set only on the draw path.

## Members a base type already injects

Don't re-declare these (CLAUDE.md §4 *Dependencies and queries*):

| Base type | Inherited member | Type |
| --- | --- | --- |
| `EntitySystem` (incl. `GameRuleSystem<T>`) | `EntityManager`, `ProtoMan`, `Factory`, `LogManager` / `Log`, `Loc` | `EntityManager`, `IPrototypeManager`, `IComponentFactory`, `ILogManager` / `ISawmill`, `ILocalizationManager` |
| `BoundUserInterface` | `EntMan`, `PlayerManager`, `UiSystem` | `IEntityManager`, `ISharedPlayerManager`, `SharedUserInterfaceSystem` |
| `Overlay` | `OverlayManager` | `IOverlayManager` (resolved in its constructor) |
| `LocalizedCommands` | `LocalizationManager`, or `Loc` | `ILocalizationManager` |
| `LocalizedEntityCommands` | the above, plus `EntityManager` | `EntityManager` |
| `ToolshedCommand` | `Toolshed`, `Loc` | `ToolshedManager`, `ILocalizationManager` |
