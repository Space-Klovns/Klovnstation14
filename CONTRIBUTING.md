# Contributing to Klovnstation 14

Coding conventions for this repo. Written for coding agents first, humans second — precise over chatty, examples over prose.

**Quick reference:**
- New code → `Content.<project>/_KS14/<Feature>/...` (see §2).
- Fork-owned files (`_KS14/`, `.Klovn`/`.Ks` filenames, or `Ks`/`KS14` namespaces/types) need no provenance headers (see §3).
- Editing existing upstream code *outside* `_KS14/` → mark it with `// KS14:` / `# KS14:` (see §3).
- **Marking a change on a single line → `/* KS14: ... */` sitting at the change itself**, not a trailing `//` at the end of the line (see §3).
- Otherwise follow upstream SS14 conventions, plus the local rules in §4.
- Before you ship: the traps in §6 that fail *silently* — no build error, no log, no failing test.
- Popups, prototype names and anything else a player reads must follow *their* language, not the server's (see §7).
- **Before starting work, check the Skills table below** and read every matching skill.
- Work economically, but never at the cost of missing information (see §8).

## Skills: read them, every time

Much of this guide lives in skills under `.claude/skills/`. **Before working on anything in the table, call the Skill tool for each matching row**, even when the change looks small or you think you know the area. The stubs in this file are summaries; the rules and the traps that fail silently are in the skills. Read `events`, `component-state`, `engine-traps`, `partial-prototypes` and `localization` whole. For large area skills (`npc-htn`, `tgui`, ...), read the overview and every section your change touches. When several rows match, read them all; they cover different traps and don't override each other. A subagent prompt names the skills its task needs and, in case the agent has no Skill tool, their paths (`.claude/skills/<name>/SKILL.md`).

| When the work touches | Read |
| --- | --- |
| **`[SubscribeLocalEvent]` subscriptions, or a new project** | **§4 *Subscriptions*** (not a skill): without the generator import, converted subscriptions silently stop firing |
| Raising, handling, naming or relaying an event; a drag and drop, or another event a client raises | `events` |
| Adding or changing a component or its fields; networked state, hiding data or entities from some players, `[Access]`, VV, map saves, `UninitializedSaveTest` | `component-state` |
| Any cvar; `stackalloc`, `unsafe`, `Span` return types, `Unsafe`/`MemoryMarshal`/`CollectionsMarshal`, or any `System.*` API you can't find used elsewhere in `Content.*` | `engine-traps` |
| Float or `Vector2`/coordinate fields in client-sent messages; randomness in shared code; timers and `TimeSpan` fields | `engine-traps` |
| Work inside engine callbacks (reparenting, grids, maps); a range or line-of-sight check that an open window uses; an overlay, `Control` or viewport that holds a system; `[Dependency]` fields outside an `EntitySystem` | `engine-traps` |
| Changing an upstream prototype from a fork file (`Partials`) | `partial-prototypes` |
| Any popup, examine text, item description, verb label, prototype name, `.ftl` file | `localization` (a popup from shared code: also §4 *Popups*) |
| Spawning from predicted shared code, predicted effects | `prediction` |
| Writing or debugging integration tests | `integration-testing` (cvars or disconnected clients in tests: also `engine-traps`) |
| XAML, `Control`s, windows, styles | `ui` |
| Bound user interfaces: state, messages, opening and closing | `bui` |
| Making a window look like /tg/station's tgui | `tgui` |
| Overlays | `overlays` (also `engine-traps` if it holds a system) |
| Draw order, render passes, lights and FOV | `rendering` |
| Glow and emissive layers | `client-lighting` |
| `.swsl` shaders | `shaders` |
| Sprite layers and animation | `sprites` |
| Displacement maps | `displacement-maps` |
| A sound that runs while something is on (hum, engine, machine loop, start/loop/end); replacing `ItemToggleActiveSound`, a looping `PlayPvs` or an `AmbientSound` that follows toggled or powered state | `continuous-sound` |
| Collisions, contacts, rays, tile air | `physics-queries` |
| NPC behaviour (HTN) | `npc-htn` |
| NPC shooting, turrets | `npc-ranged-combat` |
| Guidebook pages | `guidebook` |
| Porting SS13 code or sprites | `dreammaker`, `/dmi-to-rsi` |
| Seeing UI in a running client | `game-screenshots` |
| Bumping `RobustToolbox` | §4 *Engine version* |
| Changing `CONTRIBUTING.md` or any skill | `agent-docs` |

## 1. Project lineage

Klovnstation 14 is a fork of SS14:

- [space-wizards/space-station-14](https://github.com/space-wizards/space-station-14) — upstream, vanilla SS14.
- **Klovnstation 14** — this repo, a modded downstream.

We merge from upstream regularly. PRs mix upstream ports with Klovnstation 14-specific work; the conventions below keep the two easy to tell apart during those merges.

### Submodule access

The main repo is public. Every `_KsModule*` submodule (`_KsModule`, `_KsModule_ReplacedPrototypes`, and any future one matching that prefix) is private, and all of them share one access list: either you have access to all of them or to none. Don't design around partial access; it isn't a state that exists.

Public files must build and run without the submodules, so they never reference an id that only a `_KsModule*` defines. Private additions to public prototypes go through `Partials` (§4).

### Docs

`Klovn/Docs/` holds public write-ups of fork features: how one works, why it was built that way, and plans for what is left. Each private module may have a `Docs/` folder of its own (`Resources/Prototypes/_KsModule/Docs/`) for what must stay private: a mode's design decisions, owner rulings, balance and story. Read the doc for an area before changing it.

### Changing a submodule

The main repo pins each `_KsModule*` submodule to one commit. A PR that needs a module change is two PRs, and the order matters:

1. **If the module's files depend on something public** (a parent prototype, a component), merge the public PR first. Module `main` must never reference an id the public `master` lacks, or every checkout of the two breaks (the Field Commander magazine and #573 did exactly this).
2. **Open the module PR** in the module's own repo, and test with your branch checked out in the submodule.
3. **Merge the module PR with a merge commit**, never a squash or rebase. Those replace your commit with a new hash, so a pointer to the one you tested names a commit that isn't on `main`.
4. **Point the main PR at the commit that merge produced** (`git -C <module> checkout <hash> && git add <module>`), link the module PR in the description, then merge it.

`Tools/_KS14/ks-check-submodule-pointers.sh origin/master` runs the check CI runs (`ks-submodule-pointer-check.yml`): every pointer your branch moves must be on the module's `main`. It needs `gh` logged in with module access. PRs from forks can't be checked and are skipped.

Pitfalls:

- Submodules update by plain checkout: a build (`BuildChecker`) or `git submodule update` puts each module back on the pinned commit, detached. Commits you made on a module branch stay on that branch, but the working tree moves off them, so **testing a module branch means creating `BuildChecker/DISABLE_SUBMODULE_AUTOUPDATE`** (an empty file, git-ignored) or the next build resets it. An `M` on a module in `git status` means it is not on the pin.
- Older clones still carry `update = merge` in `.git/config` (copied from the old `.gitmodules`), which makes `git submodule update` leave an ahead module where it is ("Already up to date"). Clear it once: `for p in $(git config -f .gitmodules --get-regexp '^submodule\..*\.path$' | cut -d' ' -f2); do git config --unset "submodule.$p.update"; done`.
- Never commit a pointer to a commit that only exists on your machine or a module branch.
- With that file present, or where the git hooks don't run, switching branches leaves the submodules where they were, and tests run against the wrong prototypes. Check `git submodule status`: a leading `+` is a module off its pin.
- Don't bundle an unrelated pointer bump into a feature PR: it pulls in other people's module changes. Bump on its own, as `ksmodule bump` commits do.

## 2. The `_KS14/` rule

**New Klovnstation 14 code lives under a `_KS14/` folder**, in every project tree that has one:

- `Content.Server/_KS14/`, `Content.Client/_KS14/`, `Content.Shared/_KS14/`
- `Content.IntegrationTests/Tests/_KS14/`
- `Resources/Prototypes/_KS14/`, `Resources/Maps/_KS14/`, `Resources/Locale/en-US/_KS14/`, `Resources/Textures/_KS14/`, `Resources/Audio/_KS14/`, `Resources/ServerInfo/_KS14/`, `Resources/ConfigPresets/_KS14/`

Inside `_KS14/`, mirror upstream's feature-driven layout (`_KS14/Atmos/Components/...`, `_KS14/Cargo/Systems/...`): group by feature, not by type. Give each feature its own subfolder rather than leaving files loose in a shared one (`Entities/Effects/SupplyPod/`, not `Effects/podglow.yml`), and mirror it in `Resources/Locale/`.

- **C#**: a new announcements system goes in `Content.Server/_KS14/Announcements/*`, where upstream would use `Content.Server/Announcements/*`. Skip the `Components`/`Systems` split for small additions; it's for large pieces of work.
- **YAML**: a new species goes in `Resources/Prototypes/_KS14/Body/Species/*`. Prefer feature-scoped files to type-scoped ones, and split a generic file into a folder of specific ones (`shaders.yml` → `Shaders/misc.yml`).
- **Exception**: the dev map is at `Maps/Test/_KS14/klovndev.yml`, not `Maps/_KS14/Test/klovndev.yml`, because that gives it more leeway in integration tests. Exceptions that reduce divergence and avoid tweaking tests are allowed.

A file at `Content.<project>/_KS14/<Feature>/<Sub>/File.cs` declares `namespace Content.<project>._KS14.<Feature>.<Sub>;`.

## 3. Upstream edits: the `// KS14:` marker

Mark each logical change to an **existing upstream file outside `_KS14/`** (upstream SS14, other forks, `_Manifest`, `_sin`, etc.) inline, so the next upstream merge can find it. Fork-owned files (§2, and `*.Klovn.*`/`*.Ks.*` in any case, or `Ks`/`KS14`-named files and types) need no markers or headers. New files outside `_KS14/` need no blanket header either, but prefer `_KS14/` unless extending an upstream class or tree is the right home. YAML and Fluent (`.ftl`) use the same forms with `#`.

- **Adding members to an upstream class**: make it `partial` (marked, saying why) and put them in a same-folder `*.Klovn.<Feature>.cs` file.
- **Keep the original upstream value in the comment**: `100 -> 50`; a later change becomes `100 -> 30`, not `50 -> 30`.
- **Porting from another fork**: use its tag (`Goobstation`) instead of `KS14`.
- **Put the marker at the change.** On a single line, `/* KS14: ... */` right after the changed token is the default. A trailing `// KS14:` only says "something on this line changed", so use it only when the marker can't sit at the change.

| Change | Form |
| --- | --- |
| Part of a line (a token, an argument, one element of a collection) | `/* KS14: concise statement */` right after it |
| A value that is the whole tail of the line, bar the semicolon | `// KS14: OLD -> NEW, reason (optional)` |
| An added or changed multi-line block | `// KS14 start: reason` … `// KS14 end` |
| A removed multi-line block | `// KS14: reason` above the commented-out block |
| Several changes on one line, or a whole added line | trailing `// KS14: short reason` |
| A removed line | comment it out: `/* public bool Inverted; */ // KS14: removed, reason` |
| An added `using` | trailing `// KS14` |

When forms overlap, the later row wins. Lines inside a marked block need no markers of their own.

```csharp
internal /* KS14: public -> internal */ sealed partial /* KS14: made partial */ class OldClass
{
    public const int MaxPlayers = 50; // KS14: 100 -> 50, too high
    public void Main(int nuParam /* KS14: added param */, int oldParam)
    {
        PredictedSpawn/* KS14: made predicted */(entityId);
        IgnoredCategories = ["Spawner", "Debug", "KsTrail" /* KS14: added */];
    }
}
```

Not a trailing `// KS14: added KsTrail` on that last line: it doesn't say which part of the line is ours.

```yaml
  - type: HealthAnalyzer
    scanDelay: 0.8 # KS14: 1.2 -> 0.8
```

**A type from a new namespace used once** is written fully qualified at the use site (marked) rather than adding a `using`: one edit, one fewer line to conflict. Add the marked `using` once it is used twice in the file.

```csharp
if (Content.Client._KS14.Portal.KsPortalRenderSystem.PassActive /* KS14: added */)
    return false;
```

## 4. Code style and upstream SS14 standards

Klovnstation 14 follows upstream Space Wizards' Den coding standards ([codebase info](https://docs.spacestation14.com/en/general-development/codebase-info.html)). Read the [conventions](https://docs.spacestation14.com/en/general-development/codebase-info/conventions.html) and [style guide](https://docs.spacestation14.com/en/general-development/codebase-info/style-guide.html) before a PR touching C# or YAML; see also [codebase organization](https://docs.spacestation14.com/en/general-development/codebase-info/codebase-organization.html) and [PR guidelines](https://docs.spacestation14.com/en/general-development/codebase-info/pull-request-guidelines.html) (one PR per feature, fix or refactor; test in game; no web edits; no force-push after review). The essentials: components hold only data and systems hold the logic; prefer `TimeSpan` end times to accumulated deltas; every player-facing string is localised; prototypes go in `base.yml` plus per-type files, never a `misc/` folder.

**One exception to upstream**: `codebase-organization` puts game code directly under `Content.Client/Shared/Server`. New fork code goes under `_KS14/` instead (§2). Upstream files edited in place keep their layout and carry markers (§3). Don't relocate or reformat **upstream** code unless you're already changing it: every move is a merge conflict paid for nothing. Fork code under `_KS14/` merges cleanly and is fair game to tidy whenever it has drifted from these rules.

Area guides are skills: see the table under *Skills* at the top.

### YAML prototypes

Summarised from the upstream conventions doc, which stays the authority.

**Field order**: `type` → `abstract` → `parent` → `id` → `categories` → `name` → `suffix` → `description` → `components`, then the rest.

```yaml
- type: entity
  abstract: true            # omit entirely when not abstract
  parent: BaseStructure
  id: KsCatwalkIron
  categories: [ HideSpawnMenu ]
  name: catwalk
  suffix: Iron
  description: A metal walkway.
  components:
  - type: Sprite
    sprite: _KS14/Structures/catwalk.rsi
  - type: KsCatwalkIconsmoother
```

- **Casing**: prototype ids and component names `PascalCase`; every other field, and prototype *type* names, `camelCase`. Never `prefix.Something` as an id. Locale ids are `kebab-case`, no capitals, specific enough not to clash (`antag-traitor-user-was-traitor-message`).
- **Components**: `- type:` entries take no extra indent under `components:`, with no blank lines between them. Generalised and engine components near the top, specific ones near the bottom.
- **Spacing**: exactly one blank line between prototypes.
- **Lists**: inline (`[ A, B ]`) for `categories` and multi-`parent`; block lists everywhere else.
- **Text**: no quotes on `name`/`description` unless punctuation demands them, then single quotes. Every player-facing string is localised.
- **Variants**: separate spawn-menu variants with `suffix`, not by baking the distinction into `name`.
- **Shared parts go in a parent, not a YAML anchor.**

### Assets from another repository

Attribution (an RSI's `copyright`, an audio `attributions.yml`) gives a source URL with at least the **full hash of the commit** the asset was taken at. "Taken from tgstation" alone makes the original very hard to trace.

- One file: point at its exact path, `Taken from tgstation at https://github.com/tgstation/tgstation/blob/<full commit hash>/icons/mob/telegraphing/telegraph.dmi`, the form `/dmi-to-rsi` writes.
- Several files from the same repository and commit: one entry for all of them, pointing at their shared parent folder, or at the repository at that hash and nothing more. An `attributions.yml` entry already lists many files under one licence, copyright and source; don't split them into an entry each.

### Engine version

The `RobustToolbox` submodule is pinned (`git -C RobustToolbox describe --tags`). When bumping it, read [RELEASE-NOTES.md](https://github.com/space-wizards/RobustToolbox/blob/master/RELEASE-NOTES.md) for every version in between and check whether upstream SS14 already shipped the content-side fix (porting it is cheaper and keeps merges clean). Bumps bring new debug assertions, so run the tests in Debug as well as building Release (§5).

### Partial prototypes

Change an upstream prototype from a fork-owned file: same kind and id, in a file that is partial by name: anything in a folder named `Partials` (`Prototypes/_KS14/Reagents/Partials/x.yml`), or any `*.partial.yml`, anywhere below `Resources/Prototypes/`. It merges into the original instead of failing as `Duplicate ID`. Prefer it to editing the upstream file or a `_KsModule_ReplacedPrototypes` copy. Write only the changed fields. Put `!PartialOnly` on `type` (`- type: !PartialOnly <kind>`), so it does nothing if upstream removed the original, unless the partial is meant to create the prototype. Cover it with a test that the merged prototype has your change *and* upstream's data. Syntax (`!Remove`, `!Clear`, `!Index`, `!CombineIndex`) and traps: skill `partial-prototypes`, read it before writing one.

### Types, numbers and naming (C#)

- **Cast explicitly**: `var myFloat = (float)GetMyInt();`, not `float myFloat = GetMyInt();`.
- **`FixedPoint2` has its own conversions**: `FixedPoint2.New(float)` in, the `(float)` cast out (not `quantity.Float()`), never a hand-rolled rounding helper: `var used = (float)FixedPoint2.New(MathF.Min(availableFoam, foamPerTile));`. `New` applies an epsilon before truncating to 0.01u, so a copy of it can disagree with what lands in the solution by 0.01u.
- **Name every optional argument**: `FindGridsIntersecting(mapId, bounds, ref _grids, approx: true)`, not `..., true)`. Required parameters stay positional.
- **No string literals as prototype ids**, tests included: `RA0033` rejects a literal passed to `Index`, `TryIndex` and similar. Declare a typed id once: `private static readonly ProtoId<ReagentPrototype> WaterReagent = "Water";`. An id that only exists in a test's `[TestPrototypes]` goes in a non-`static` field (`private readonly ProtoId<T> _id = "..."`): the YAML linter validates only static ones, and an instance field still satisfies `RA0033`. Entity ids use `EntProtoId`; `EntProtoId<T>` also requires the entity to have a `T`, which the linter checks on a `[DataField]` (`public EntProtoId<InstantActionComponent> Action;`).
- **Angles are `Angle`, not `float`**: bearings, turns, arcs and rotations are an `Angle` (`Robust.Shared.Maths`), made with `Angle.FromDegrees(25)`, `new Angle(radians)` or `vector.ToAngle()`, turned back with `.ToVec()`, compared with `Angle.ShortestDistance(a, b)` (which wraps; `bearing - other` on floats gets 359° against 1° wrong). Read `.Theta` or `.Degrees` only at the edge. As a `[DataField]`, YAML gives degrees (`flankArc: 70`), or radians with a `rad` suffix. A `float` only where `Angle`'s 64-bit `double` is specifically unwanted: a measurably hot loop over many angles, or a buffer for the GPU or the network.
- **Locale string ids are `LocId`, not `string`**: `LocId` (`Robust.Shared.Localization`) is just a wrapper around a `string` marking it as the id of a locale (Fluent) string, converting to and from `string` implicitly. As a `[DataField]`, dictionary keys included, the YAML linter checks it against the locale files (`LocIdSerializer`), so a mistyped id fails the linter rather than showing in game as the raw key: `[DataField] public LocId Name = "ks-thing-name";`, `Dictionary<LocId, SoundSpecifier>`.
- **Verbose names**, even where existing code is terse: `_transformSystem`, `physicsComponent`, `spriteComponent`, not `_xform`, `body`, `sprite`. `[DataField]` members get some leeway.
- **Names imply type**: `...Uid` (`EntityUid`), `...Entity` (`Entity<T>`), `...NetEntity`, `...Component`, `...Query`. The primary subject of a handler may stay bare (`entity`, `ent`, `uid`) and a local event is `ev`; once a second thing of the same kind is in scope, use suffixes.
- **`Ks` prefix** on a new prototype id or type name that could plausibly collide with upstream's, now or later (`KsCCVars`, `KsBlack`, `KsCatwalkIron`). Skip it when the name is distinctive enough already (`Anchorless`, `ArcFlash`). Ask "would upstream plausibly ship this exact name?".
- **`Ks` comes first**, before any other prefix on the name, so every fork type, id and method sorts and searches under `Ks`: `KsSharedLawnmowerBladesSystem`, `KsFakeTranslator`, `KsActionRally`, `KsBaseSplatter`, `KsOnVehicleStartup`, not `SharedKs...`, `FakeKs...`, `ActionKs...`, `BaseKs...`, `OnKsVehicleStartup`. The one exception is an interface's `I`, which .NET naming puts in front: `IKsTranslator`. The client and server halves of a shared system keep the plain name (`KsLawnmowerBladesSystem`).
  - **A method's `Ks` stays where it is only if the words from `Ks` onward begin with one of these, spelled exactly**; otherwise it moves to the front, however closely the method relates to something `Ks`-named:
    1. a type, minus a trailing `Event`, `Component`, `System` or `Prototype`: a handler for `KsGetDrawDepthEvent` is `OnKsGetDrawDepth` (not `KsOnGetDrawDepth` or `KsOnKsGetDrawDepth`); a strap's handler for `KsDrawDepthChangedEvent` is `OnStrapKsDrawDepthChanged`; one for `EndCollideEvent` on a `KsClimbSurfacesComponent` is `OnKsClimbSurfacesEndCollide`.
    2. a prototype id.
    3. a member of the same class, partial files included, reading a field's `_ks` as `Ks`: `UpdateKsSpacingThrust` (the `KsSpacingThrust` property of `AtmosphereSystem`), `HideKsFolderIcon` (`ActionButton._ksFolderIcon`).

    Not on that list: namespaces, folders, and members of other classes. So `KsTryOpenTgui` (nothing is named `KsTgui`), `KsSetTheme` (an extension on `Control`; `KsTheme` is `FancyWindow`'s), `KsOnClimbStartCollide` (no `KsClimbStart...`), `KsOnVehicleStartup`.
- **No `Ks` prefix on path-referenced files inside `_KS14/`** (shaders, textures, audio, fonts): `/Textures/_KS14/Shaders/lobby_contrast.swsl`, not `ks_lobby_contrast.swsl`. Prototype ids, type names (and their `.cs` files), locale keys and style classes still follow the prefix rule, as they share one namespace with upstream.
- **`TryGet...` is a pure lookup.** If it creates the thing when missing, call it `Resolve...` or `Ensure...`.
- **`"metaAtlas": false`** in a large sprite's `meta.json` keeps it out of the startup atlas (VRAM for the whole session) and loads it on demand.

### Entities and components (C#)

**An entity and its component travel together as `Entity<T>`** (`RobustToolbox/Robust.Shared/GameObjects/Entity.cs`), never as an `EntityUid` parameter beside a component parameter, so the pair can't drift apart.

```csharp
[SubscribeLocalEvent]
private void OnShutdown(Entity<NpcHolderComponent> entity, ref ComponentShutdown args) { }

public bool TryStartAttack(Entity<NpcHolderComponent?> entity, string attackId)
{
    if (!_holderQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false))
        return false;
    // ...entity.Comp from here on
}
```

- A component the caller may not have: `Entity<T?>`, resolved inside (a bare `EntityUid` converts implicitly). Several components: `Entity<T1, T2>`. No component touched: plain `EntityUid`.
- Members: `.Owner`, `.Comp` (or `.Comp1`, `.Comp2`…); deconstruct with `var (uid, component) = entity;`; build with `(uid, component)`; `.AsNullable()` makes every component nullable. Conversions to `EntityUid`, to each component, and between arities (`Entity<T1, T2>` → `Entity<T1>` → `Entity<T1, T2?>`) are implicit.
- Resolve: `_query.Resolve(ref entity, logMissing: false)` on an `EntityQuery<T>`, or `Resolve(entity.Owner, ref entity.Comp1, ref entity.Comp2)` on `EntitySystem`. It's a mutable `record struct`: assigning `.Comp` on a copy doesn't reach the caller.
- **Exception**: by-value `class` events (`DamageChangedEvent`) can't use `Entity<T>` handlers (`RA0054`). Keep `(EntityUid uid, TComp component, TEvent args)`, say why in a comment, and pass the pair on as an `Entity<T>`.
- Upstream signatures stay as they are unless you're already changing them.

**Per-entity state is a component, not a system `Dictionary<EntityUid, T>`**, which leaks entries for deleted entities, is invisible to VV and needs clearing by hand. Put the data on the entity, `[Access]` it to the owning system, read it through an injected query. Transient per-tick work lists and collections *inside* a component are fine.

**No `static` mutable state on systems**: integration tests run several pooled servers in one process, and a static is shared by all of them (`PuddleSystem`'s static `_nextTileEffectUpdate` stopped heated puddles igniting in tests, and the tests passed anyway). `static readonly` constants are fine.

**No scratch collection on a system for anything a UI range check reaches** (interaction range, line of sight, access through a camera): the engine checks the range of open windows on several threads at once, and the checks overwrite each other's list. Use a local. Details: skill `engine-traps`.

**Act when a value changes, not every tick in case it did.** Whatever follows a value (a fixture, a cache, a sprite state) is updated by the code that changes it: a setter, an event handler, `AfterAutoHandleState`, a cvar subscription. That holds only while the setter is the only way in, so `[Access]` the field and close off VV (next section).

**Cheapest rejection first** in a filter loop: a field you already have before `HasComp`, `HasComp` before a fixture or layer loop.

### `[Access]` and ViewVariables (C#)

Enforce "only written through this system" with `[Access(typeof(TheSystem))]` (analyzer `RA0002`), not a comment. VV writes straight past `[Access]` to every `[DataField]`/`[ViewVariables]` member, so a field that must change only through a setter also needs `[ViewVariables(VVAccess.ReadOnly)]` plus a registered VV path (removed in `Shutdown`). Examples: skill `component-state`.

### Dependencies and queries (C#)

- **`[Dependency]` fields are writable, and their class `partial`** (source-generated injection): `[Dependency] private EntityLookupSystem _entityLookupSystem = default!;`.
- **Don't re-declare what the base already injects.** A second field pointing at the same object compiles, works, and reads as if the two might differ; nothing warns. The inherited names break the verbosity rule, and that's fine. `EntitySystem` gives `EntityManager`, `ProtoMan`, `Factory`, `Log` and `Loc`; the members `BoundUserInterface`, `Overlay` and the command bases inherit are tabled in skill `engine-traps`.
- **Not everything on a base is visible**: `EntitySystem` injects `ISharedPlayerManager` and `IReplayRecordingManager` *privately*, so declaring your own is correct. And only `EntitySystem` has `ProtoMan`: an overlay, BUI, window, manager or HTN operator declares its own `IPrototypeManager`. Check the base before you declare.
- **Use `EntityManager.TransformQuery` and `MetaQuery`**, not your own `EntityQuery<TransformComponent>` or `<MetaDataComponent>`. `Transform(uid)` and `MetaData(uid)` are fine when you only need the component.
- **Inject `EntityQuery<T>`** (`[Dependency] private EntityQuery<SpriteComponent> _spriteQuery = default!;`) rather than calling `GetEntityQuery<T>()` in `Initialize`: the systems' dependency collection (`IEntitySystemManager.DependencyCollection`) resolves queries and systems, unlike the default `IoCManager` one. Fall back to `GetEntityQuery<T>()` only where injection isn't available. Non-systems (overlays, UI, managers) can use `SystemCollectionHookManager.HookAction(collection => collection.InjectDependencies(overlay, oneOff: true))`.

- **Every entity with all of up to four components**: `var query = EntityQueryEnumerator<TComp1, TComp2>(); while (query.MoveNext(out var uid, out var comp1, out var comp2)) { ... }` (`EntityManager.EntityQueryEnumerator` outside a system; `MoveNext(out comp1, out comp2)` without the uid). The components come back non-null; paused entities are skipped (below, *Engine helpers*). Removing an enumerated component, or deleting an entity, inside the loop needs the deferred forms (§6).
- **Put the rarest component first.** It walks every entity with `TComp1` and looks each of the rest up by uid, skipping those without: the cost is how many have `TComp1`, whatever the others are. So `EntityQueryEnumerator<NpcSuppressiveFireComponent, TransformComponent>()`, never `<TransformComponent, ...>`, which visits every entity there is.

### Subscriptions (C#)

**Subscribe with `[SubscribeLocalEvent]`, not a call in `Initialize`.** The generator infers the event and component from the handler's signature and emits an `AutoSubscriptions()` override, so the class must be `partial` (`RA0056`). Ordering goes in the attribute: `[SubscribeLocalEvent(after: [typeof(SharedGunSystem)])]`. `[SubscribeNetworkEvent]` and `[EventSubscription]` (for `SubscribeAllEvent`) work the same. Delete an `Initialize` left holding only `base.Initialize();`.

Keep the explicit call when the subscription is conditional (an `if`, loop or `#if`), the handler is a lambda, generic, `virtual` or `abstract`, a type argument comes from the class's own type parameters (`BaseHierarchySystem`), one handler serves several subscriptions (`KsSensorConsoleSystem.OnEmitterAddedOrRemoved`), or the handler's parameter is a *base* of the subscribed event.

`RA0058` flags convertible calls and has a fixer. It's Info severity, so raise it in `.editorconfig` for the run and put it back afterwards, or the unconverted calls elsewhere become Release errors:

```sh
dotnet format analyzers Content.Shared/Content.Shared.csproj --diagnostics RA0058 --severity info --include Content.Shared/_KS14/
```

The generator only runs in projects that import `RobustToolbox/MSBuild/Robust.EntitySystemSubscriptionsGenerator.targets` (`Content.Client`, `.Server`, `.Shared`, `.IntegrationTests` do). Without it the attribute compiles and **every converted subscription silently stops firing**. A new project also needs `Robust.Shared.Analyzers` imported globally (`<Using Include="Robust.Shared.Analyzers" />` or a `GlobalUsings.cs`), since the generated code uses `[MustCallBase]` unqualified. A handler signature the generator can't bind is `RA0054`. To check a handler really generated, emit the generated files (`--no-incremental` matters: an up-to-date build emits nothing, which looks exactly like a refused handler):

```sh
dotnet build Content.Shared/Content.Shared.csproj -c Release --no-incremental \
  -p:EmitCompilerGeneratedFiles=true -p:CompilerGeneratedFilesOutputPath=/tmp/gen
cat /tmp/gen/Robust.Shared.EntitySystemSubscriptionsGenerator/*/Content.Shared.<Namespace>.<System>.g.cs
```

A broadcast `ref` handler (`void OnFoo(ref SomeByRefEvent args)`) is accepted, on an `abstract partial` system as well as a sealed one.

### Popups (C#)

In shared code, call `PopupEntity`, `PopupCoordinates` or `PopupCursor` directly: they predict themselves, and the server's copy is matched to the client's rather than shown twice. `PopupPredicted*` and `PopupClient` are `[Obsolete]` wrappers. **`recipient` is a filter, not a prediction hint**: `PopupEntity(message, uid, recipientUid)` shows the popup to that player only. So `PopupPredicted(message, uid, recipient)` becomes `PopupEntity(message, uid)`, and `PopupClient(message, uid, recipient)` becomes `PopupEntity(message, uid, recipient)`. The message itself is a `KsPopupMessage` (§7; read skill `localization`).

### Randomness in shared code

- **Shared code that rolls a predicted outcome** seeds a `System.Random` with `KsSharedRandomExtensions.RandomWithHashCodeCombinedSeed((int)_gameTiming.CurTick.Value, KsSharedRandomExtensions.GetNetId(uid, EntityManager), discriminator)` (`Content.Shared/_KS14/Random/Helpers/`), not `IRobustRandom`, which rolls differently on client and server and on every re-prediction. Two rolls in one tick for one entity need an input that differs (the `discriminator`). Seed once per action; gate side effects on `IsFirstTimePredicted`. Server-only code keeps `IRobustRandom`.

### Engine helpers

- **`Resolve` logs an error when the component is missing** and tests fail on error logs: pass `logMissing: false` for optional components. `CompOrNull(uid)` returns null; `Comp(uid)` throws.
- **`EntityQueryEnumerator` skips paused entities**; `AllEntityQueryEnumerator` doesn't.
- **`[AutoPausedField]`** (with `[AutoGenerateComponentPause]`) on every absolute end-time `TimeSpan`, or paused timers expire on unpause. Not on a copy of a time whose original doesn't pause with the entity: the two drift apart.
- **Enum `Equals` boxes**: use `==`, `!=` or `(flags & Flag) != 0`, above all in `Equals`/`GetHashCode` of dictionary keys.
- Engine `GameObjects` namespaces are flat: search types by name, not path.
- More (`TimeSpan` datafield format, `ValueList<T>`, reading prototype components without spawning, sound timing): skill `engine-traps`.

### Component state that differs per player

A networked component goes to everyone who can see the entity, and a modified client reads all of it. Pick the first that fits: **`SendOnlyToOwner`** (only the controlling player), **`SessionSpecific`** + a `ComponentGetStateAttemptEvent` handler (some players get it, others don't), a hand-written **`ComponentGetState`** reading `args.Player` (everyone gets a different answer). Silent traps: stale answers (`Dirty` whenever what the answer depends on changes), null `args.Player` in replays, refusing is not removing, a client's copy of unsent data is the prototype's. Only worth it for information that gives a player an advantage. Read skill `component-state` before using any of them (see the Skills table), and for hiding whole entities (a few groups of them, via visibility layers), not just their data.

### Events

The system that owns state raises; others subscribe. Call directly when the callee is known; raise an event when unknown subscribers must observe or change the outcome. New events are `[ByRefEvent] record struct`s raised with `ref`, named `...Event`; handlers are `On<Name>` without the `Event` suffix (naming rules in §4).

**Names are a contract.** `Can…`, `Get…`, `Modify…`, `Refresh…` are **pure**: handlers change only the event (no component writes, `Dirty`, popups, audio, damage or RNG). `…Attempt` is a real try and may have side effects. **To ask, raise a Can, never an Attempt.** Several handlers write in no set order (YAML order sets nothing), so writes must commute (`|=`, `*=`); where one handler reads what another changes, or might later, declare `before:`/`after:`. A client's own checks prove nothing: check again on the server, drag and drop included. `Refresh…` results are cached: call `Refresh…()` whenever a contribution changes. A directed event stops at the entity's own components, and a missing relay (worn, held, status effects, organs) fails silently: test it. Relay table, ordering, Modify vs notification: skill `events`.

## 5. Build configurations, and what each one catches

`Release` and `Debug` fail on **disjoint** sets of problems, so a change is green only when both are.

| | `Release` | `Debug` / `DebugOpt` |
| --- | --- | --- |
| `TreatWarningsAsErrors` | **on** (`MSBuild/Content.props`) | off |
| `DebugTools.Assert`, `DebugTools.AssertNotNull` | **compiled out** | live |

- **Build `-c Release`**: the only configuration that reproduces CI's warnings-as-errors failures.
- **Read build output by `error CS` and the `Passed!`/`Failed!` line**, not by grepping `error`: obsolete-API warnings contain it.
- **Run tests `-c Debug`**, as CI does. A Release-only run skips every assertion; treat its coverage of them as zero.

```sh
dotnet build Content.Shared/Content.Shared.csproj -c Release                       # warnings-as-errors
dotnet test Content.IntegrationTests/Content.IntegrationTests.csproj -c Debug -- RunConfiguration.TreatNoTestsAsError=true NUnit.Where="test =~ '_KS14[.]<Feature>'"   # assertions
```

Debug-only asserts bite hardest in test prototypes, where a wrong component combination is legal C# and YAML and only the assert objects (examples in skill `integration-testing`).

**Select tests with `NUnit.Where`, not `--filter`**, which spends minutes choosing tests on a suite this size. Escape a dot as `[.]`: `\.` matches nothing, which passes unless `TreatNoTestsAsError` is set.

**Both configurations share `bin/`.** After a Release build, build Debug again before `dotnet test -c Debug --no-build`, and stop if a build fails: otherwise the tests run old code and pass.

**Before a PR**, besides the feature's own tests:

- the YAML linter (`dotnet run --project Content.YAMLLinter/Content.YAMLLinter.csproj -c Release`), after any prototype, locale or static prototype id change;
- `SandboxTest`, after any change to `Content.Client` or `Content.Shared`: a refused API is easy to use without noticing it is new (§6);
- `UninitializedSaveTest`, after a component or prototype change (§6), and `_KS14[.]Localization` after a popup or prototype name change;
- `PrototypeTests`, after changing a prototype, a prototype type or any `[TestPrototypes]`: it validates every fixture's test prototypes, and a feature filter never reaches it.

Integration-test compile errors CI catches:

- **`CS8632`**: nullable annotations without `#nullable enable`. `Content.IntegrationTests` has nullable *off*, so `GasMixture? air` in a test is a warning, and in CI an error. Drop the `?` or add `#nullable enable` and fix what it surfaces.
- **`RA0033`**: literal prototype ids (§4); test-only ids go in non-static fields.

## 6. Cross-codebase pitfalls

Each of these produced working, compiling, apparently-tested code that was wrong anyway, and none belongs to one feature. Area-specific traps live in the area's skill.

### CVars

- **Unsubscribe anything shorter-lived than the process** (`Control`s, `Overlay`s, BUIs, windows) from process-lifetime registries (cvars, `IPlayerManager`/`INetManager` events, `IOverlayManager`, UI managers): keep the handler in a field and unsubscribe in `Dispose`; a fresh lambda won't match. `EntitySystem`s are exempt for `Subs.CVar`.
- **`CLIENTONLY`/`SERVERONLY` mean "not registered on the other side"**: shared code reading one throws and stops the server at `Initialize`. Pick by who reads it: client only `CLIENTONLY | ARCHIVE`; server only `SERVERONLY`; shared, player-set `CLIENT | ARCHIVE`; shared, server-set `SERVER | REPLICATED`. `OverrideCVar(Side.Server, ...)` on a `CLIENT` cvar is silently ignored in tests, and a disconnected pooled client has no systems, so a test that resolves one needs `Connected = true`.

### The sandbox rejects APIs no build warns about

Content is checked against a whitelist only when a real client loads it; both builds pass. **Run `SandboxTest` whenever you use an API content hasn't used before** (`dotnet test Content.IntegrationTests/Content.IntegrationTests.csproj -c Debug -- NUnit.Where="test =~ 'SandboxTest'"`). Known refusals: `stackalloc`, `unsafe`/pointers, methods *returning* `Span<T>`, `CollectionsMarshal`/`Unsafe`/`MemoryMarshal`, `System.Buffer`, `System.Tuple`, `System.Diagnostics.Debug`/`ConditionalAttribute`, `"..."u8`, non-empty collection expressions targeting `List<T>`, `new()` constraints. Full list and fixes: skill `engine-traps`. "Pool manager has not been initialized" across many tests is one pool-setup failure: find the single result that failed differently, or, if the run reached the pool's time limit, split it (skill `integration-testing`). When the sandbox forces a worse implementation, leave `// TODO SANDBOX: <what you'd use, and why>`.

### Client-sent numbers

The server flushes NaN only in plain `float`/`double`/`Half` message fields. Not `±Infinity`, not `Vector2/3/4`, `EntityCoordinates` and other coordinates (check `SharedTransformSystem.IsValid`), not out-of-range integer casts, and not NaN the server makes itself (`0 / 0`, or `Vector2.Normalized()` of a zero-length direction). A NaN guard on a plain float field is dead code. Clamp, bounds-check, and enforce limits where the server reads the message, never only in the sending UI.

### Only one system may subscribe to a given component and event pair

A second subscription to the same pair throws `Duplicate Subscriptions` at startup and breaks every test at SetUp. Call into the second place from the one handler, or have the component's owner re-broadcast. Details: skill `events`.

### Clean up on `ComponentShutdown`, not `EntityTerminatingEvent`

`EntityTerminatingEvent` misses a component removed from a living entity; `ComponentShutdown` covers both, so undo a component's setup there. Details: skill `component-state`.

### Tests

The `integration-testing` skill has the detail and the mechanics behind these; read it whenever you're unsure.

- **Prove each test fails.** Break what it covers (comment the fix out, unsubscribe the handler), rebuild, watch it go red with *your* message, restore. A test only ever seen passing is unchecked, and it is the reason nobody looks again.
- **Mechanism tests use their own `[TestPrototypes]` data.** YAML is where balance changes, often, by people who shouldn't have to think about tests. Use live prototypes only to test that content itself is set up right, and then derive every number from them.
- **Never copy a prototype's tuning into a test** (a loop count, a wait, a threshold). Derive it from the prototype, or loop until the thing happens, up to a generous cap.
- **Assert behaviour, not how a prototype is written**: "has this component" fails only on purpose. The YAML linter and `UninitializedSaveTest` already catch malformed prototypes.
- **PVS is off in pooled pairs**: a visibility test needs `OverrideCVar(Side.Server, CVars.NetPVS, true)`, an entity spawned after the state under test began, and a control that must *not* arrive.
- **A failed test in a batch can report as `Skipped`/`NotExecuted`** with only `Test was dirty-disposed.`: treat it as a failure and rerun it alone.
- **Random failures have a cause**: a seed nobody reports, another entity's popup, a wait too short for the thing to happen. Causes and fixes: skill `integration-testing`, *Tests that fail now and then*.

### Map saves: only `[DataField]`s persist

A save writes `[DataField]`s only; plain and `[ViewVariables]` fields come back at default (fine for caches, a silent bug for an owner, charge or timer). After adding or changing a component or prototype run `dotnet test Content.IntegrationTests/Content.IntegrationTests.csproj -c Debug -- NUnit.Where="test =~ 'UninitializedSaveTest'"`. Fixes for `modifies component on spawn` and `readOnly`/`serverOnly`: skill `component-state`.

### Removing or deleting while enumerating: use the deferred forms

Removing a component inside an enumeration of it, or deleting an entity the enumeration can reach, mutates the storage being walked. Use the deferred forms rather than gathering uids first:

| Immediate | Deferred | What waits |
| --- | --- | --- |
| `RemComp` | `RemCompDeferred` | Only removal from storage; `ComponentShutdown` runs **now** |
| `Del` | `QueueDel` | **Everything** |
| `PredictedDel` | `PredictedQueueDel` | As `QueueDel`, for predicted shared code |

Both queues drain at the end of the tick (`EntityManager.TickUpdate`), and calling either twice is harmless. Each leaves a trap until then:

- **A `RemCompDeferred`'d component is shut down but still stored**: enumerations and `HasComp` still find it, so skip it (`if (component.LifeStage > ComponentLifeStage.Running) continue;`) or you undo what its shutdown cleaned up.
- **A `QueueDel`'d entity is fully alive**: `TerminatingOrDeleted` says `false` and queries return it. Ask `EntityManager.IsQueuedForDeletion(uid)`.

Use the immediate forms only when nothing up the call stack is iterating what you remove *and* the caller needs it gone before continuing.

### Reparenting and map work inside engine callbacks

Never reparent, move a grid or delete a map from inside an engine callback (a grid split is the known case): the engine is mid-iteration, and it takes the server down rather than throwing. Queue the work into a set and drain it in `Update` through a second list, since acting on an entry can queue more (`KsZLevelPhysicsSystem`, `PuddleSystem`).

### Never leak the old entity world past a reconnect

**Overlays, `Control`s and viewports outlive the entity systems across a reconnect**: a cached `_system ??= _entityManager.System<T>()` keeps the old connection's whole entity world alive and draws with it. Look the system up on each use into a local, not a field that outlives the pass. An overlay its own system removes at shutdown may resolve it in `BeforeDraw`. `KsReconnectReleasesOldWorldTest` never draws, so it can't catch a field set on the draw path (skill `engine-traps`).

## 7. Localisation

The server runs in `en-US`; each client picks its own culture. **Text formatted on the server doesn't follow the recipient's language.** So:

- Popups carry a **`KsPopupMessage`** with deferred arguments, never `Loc.GetString(...)` (which sends formatted text) or a pre-formatted string.
- Prototype names and descriptions come from **`ContentLocalizationManager`**, not `prototype.Name`.
- Every new prototype gets an **`ent-` entry in both `en-US` and `ru-RU`**, under `Resources/Locale/<culture>/_KS14/`, with the prototype's path as a comment above it.
- Keep fixes in content; never modify `RobustToolbox` to work around the engine's metadata cache.
- A description says what a thing is, in flavour, with **no number or rule a component also defines** (it goes stale in both languages; the numbers belong in the examine verbs) and no how-to. State and notes are examine lines pushed with `args.PushKsGroup(nameof(TheComponent), KsExaminePriority.State)` (`ExaminedEvent.PushGroup` in one of our priority bands), or listed in a `KsExamineText` component if they never change, so their order doesn't depend on spelling. `KsDescriptionStyleTest` checks it. Rules and examples: skill `localization`.

## 8. Working economically

The cost of a session is roughly its context size times its turn count. Spend tokens on information that changes what you do, and skip the rest. **These are defaults, not limits: when you're missing something you need, read it.** Opening a file you haven't read, a skill, or running one more check is cheaper than circling on a guess. Never economise on verification: the §5 Release build and Debug tests, and proving each new test fails (§6), always run.

- **Read what answers the question.** In a large file, grep and then read the relevant range rather than the whole file. Read whole files when you need the whole picture. Don't re-read a file only to confirm an edit you just made.
- **Keep tool output small.** Build and test output goes to a file. Read the result line (`Passed!`/`Failed!`), the first `error CS` and the first failure block of each kind, and open more of the file when those don't explain it. Filter tests to the feature (`NUnit.Where`, §5) rather than running the whole suite, then widen the filter once the feature is green.
- **Run long commands in the background** and wait for the notification rather than polling.
- **Batch independent tool calls** in one message.
- **Subagents only when they pay off.** Do lookups of a few tool calls yourself; use `Explore` (or a cheaper model) for a sweep across many files or to keep a long log out of your context. Parallel agents are fine for independent, especially read-only, work; agents that edit or build at once need disjoint files and separate output dirs. For a large orchestrated task, suggest the `director` skill and let the user decide.
- **Brief subagents with what they can't find themselves**: the goal, verified facts with `file:line`, what's already ruled out, and the sections and skills to read (by name, not pasted). Reuse an agent with `SendMessage` for a follow-up in its area.
- **Two `dotnet` processes must not build the same output directory at once.** They lock each other's `bin/`/`obj/` files and fail with file-in-use errors that look like code errors. Parallel agents build into separate output dirs or take turns. The user's running client or debugger locks `bin/` too.
