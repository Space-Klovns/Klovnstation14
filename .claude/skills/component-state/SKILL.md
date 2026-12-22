---
name: component-state
description: Component data rules in this repo - [Access] and ViewVariables write bypass (VV paths), per-player networked state (SendOnlyToOwner, SessionSpecific, per-player ComponentGetState) and its stale-answer traps, hiding whole entities from some players with visibility layers, and map-save persistence (only DataFields persist, UninitializedSaveTest fixes, readOnly/serverOnly). Use when adding or changing a component or its fields, hiding data or entities from some players (or keeping them from modified clients), locking a field behind a setter, or when UninitializedSaveTest fails.
---

# component-state

§ numbers refer to sections of CLAUDE.md.

## `[Access]` and ViewVariables (C#)

**Enforce "only written through this system" with `[Access]`, not a doc comment.** A comment is advice; `[Access]` is an analyzer error (`RA0002`):

```csharp
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(IvDripSystem))]
public sealed partial class IvDripComponent : Component
{
    /// <seealso cref="IvDripSystem.SetInjectionEnabled"/>
    [DataField, AutoNetworkedField]
    public bool InjectionEnabled;
}
```

Defaults are `Self`/`Friend` = `ReadWriteExecute` and `Other` = `Read`; tighten with `Other = AccessPermissions.None`, or put it on individual members. It guards the *member*, not what it points at: `Other = Read` on a `List<T>` still lets anyone `Add`. Reach for it whenever a system method exists to keep two things in step (a networked field and an action's state, a list and an index into it, a cache and its source).

**VV (ViewVariables) writes past `[Access]`.** Every `[DataField]` and `[ViewVariables]` member is writable in the VV window and by `vvwrite`, by reflection, and the server hears only that the component was dirtied. When a field must change only through a setter:

1. `[ViewVariables(VVAccess.ReadOnly)]`: the window writes by reflection and ignores custom paths, so read-only is the only way to keep it out.
2. Register a VV path named after the field whose setter calls yours; `vvread`/`vvwrite` resolve a registered path first. Remove it in `Shutdown`: the VV manager outlives the system.

```csharp
[DataField, AutoNetworkedField, Access(typeof(KsPortalTravelSystem)), ViewVariables(VVAccess.ReadOnly)]
public float Width = 1f;

_viewVariablesManager.GetTypeHandler<KsPortalViewComponent>().AddPath(
    nameof(KsPortalViewComponent.Width),
    (_, component) => component.Width,                             // getter: (uid, component)
    (uid, width, component) => SetWidth((uid, component), width)); // setter: (uid, value, component?)

_viewVariablesManager.GetTypeHandler<KsPortalViewComponent>().RemovePath(nameof(KsPortalViewComponent.Width));
```

The command is `vvwrite /entity/<uid>/KsPortalView/Width 3`: the local `EntityUid` number, the component's name without `Component`, then the path. Upstream registers a path this way for `EventHorizonComponent.TargetConsumePeriod` but leaves the field writable in the window, which still bypasses it. Test it through `IConsoleHost` and assert on what it keeps in step (`KsPortalTravelTest.TestVvWriteOfWidthResizesTheSensor`).

## Component state that differs per player

A networked component's state goes to every player who can see the entity, and a modified client can read all of it. When that is wrong (private data, a hidden role, an answer that is different for each player), there are three tools. Pick the first that fits.

**When secrecy is the only reason, hide only what gives a player an advantage** (positions, plans, hidden roles, timers they could act on); hiding the rest from modified clients costs code and server time for nothing. Answers that differ per player so the game behaves correctly still need these tools.

| You want | Use | Cost |
| --- | --- | --- |
| Only the player controlling this entity gets it | `SendOnlyToOwner` | One comparison per send |
| Some players get the component and others don't | `SessionSpecific` and a `ComponentGetStateAttemptEvent` handler | An event per player per send |
| Everyone gets it, saying something different to each | A `ComponentGetState` handler that reads `args.Player` | Building a state per player |

**`SendOnlyToOwner`**: an override on the component, nothing else. For what only the player in that body should know (`AlertsComponent`, `ChangelingIdentityComponent`).

```csharp
[RegisterComponent, NetworkedComponent]
public sealed partial class AlertsComponent : Component
{
    public override bool SendOnlyToOwner => true;
}
```

**`SessionSpecific`**: makes the engine ask, for each player, whether to send the component at all. The override only turns the question on; the handler answers it, and without one everybody is sent it as before. All or nothing: for hiding a whole component (`RevolutionaryComponent`, `FollowedComponent`).

```csharp
public override bool SessionSpecific => true; // on the component

[SubscribeLocalEvent]
private void OnGetStateAttempt(Entity<RevolutionaryComponent> entity, ref ComponentGetStateAttemptEvent args)
{
    args.Cancelled = !CanGetState(args.Player); // SharedRevolutionarySystem: revs, and whoever sees antag icons
}
```

**A per-player state**: a hand-written `ComponentGetState` handler, with neither override. For one answer about the receiving player, where the data behind it must stay on the server: whether *their* shots pass through this mob, without sending anyone's factions (`KsFactionCollisionSystem`, `KsAmmoPickupSystem`).

```csharp
[SubscribeLocalEvent]
private void OnGetState(Entity<NpcFactionMemberComponent> entity, ref ComponentGetState args)
{
    var shotsPass = args.Player?.AttachedEntity is { } playerUid && ShotsPass(playerUid, entity);
    args.State = new KsNpcFactionMemberComponentState(shotsPass);
}
```

`[AutoGenerateComponentState]` builds one state for everyone, so this needs its own `[Serializable, NetSerializable]` state class and a `ComponentHandleState` handler too.

Traps, all silent:

- **Stale answers.** A state is only sent again when the component is dirtied, and what the answer depends on is usually somewhere else: the receiving player's side, role or body. The engine re-sends a `SendOnlyToOwner` or `SessionSpecific` component only when a player attaches to *that* entity (`ServerMetaDataSystem.OnActorPlayerAttach`). Everything else is yours: `Dirty` every affected component when the thing it depends on changes (`SharedRevolutionarySystem.DirtyRevComps`; `KsFactionCollisionSystem` on a change of side or body). Forgotten, a client keeps an answer that was true once. Test the change, not just the first send (`KsFactionCollisionPredictionTest`).
- **`args.Player` is null** when the state is for a replay. Treat it as nobody.
- **Refusing is not removing.** A refused player is sent nothing; a copy their client already has, from an earlier send or from the entity's prototype, stays as it was. Don't read `HasComp` on a client as "I was allowed to see this" unless the component is only ever added at runtime.
- **A client's own copy of unsent data is the prototype's.** Shared code that reads it on a client decides wrongly, the same way every time: NPC factions are the standing example (the `prediction` skill).

## Hiding a whole entity

The tools above withhold a component; the entity, its position and its sprite still arrive. To withhold entities altogether, use **visibility layers**. They suit a few whole groups of entities (ghosts, subfloor pipes, admin stealth: `VisibilityFlags`), not one-off secrets about single entities.

- An entity's layer lives on `VisibilityComponent` and is changed with `VisibilitySystem.AddLayer`/`RemoveLayer`/`SetLayer` (server). A player is sent the entity only if their mask (all their viewers' eye masks combined) holds **every** bit of its layer, and children inherit their parent's bits. PVS force-send overrides ignore masks, and with `net.pvs` off everything is sent.
- A player's mask is collected by `GetVisMaskEvent`: add the bit in a handler (`GhostSystem.OnGhostVis`), and call `SharedEyeSystem.RefreshVisibilityMask` whenever the answer changes, including when the component granting it starts and shuts down (the engine never does; a shutting-down component is still found, so the handler checks `LifeStage`). Forgotten, the player keeps seeing, or not seeing, what they did before.
- A new group needs a new bit in `VisibilityFlags` (an upstream file: mark it).
- A client that was already sent the entity keeps a stale copy after it becomes hidden.
- PVS is off in pooled test pairs, so nothing is hidden there: test with `CVars.NetPVS` on (skill `integration-testing`).

## Map saves: only `[DataField]`s persist

A map save writes a component's `[DataField]`s and nothing else, so a `[ViewVariables]`-only or plain field comes back at its default: fine for caches, a silent bug for an owner, a charge or a timer. Mobs are never written to map saves by default, so mob data gets leeway, but keep it as serialisable as is reasonable.

| Parameter | Effect | Use for |
| --- | --- | --- |
| `readOnly: true` | Read from YAML, **never written**, so never saved | Setup-only input consumed at init (`AccessComponent.Groups`, merged into `Tags` at `MapInit`) |
| `serverOnly: true` | The client neither reads nor writes it, and keeps the default | Server-only types inside shared prototypes or components (`ReactionPrototype.Impact`) |

**`PrototypeSaveTest.UninitializedSaveTest`** spawns every map-savable prototype on an **uninitialised** map, saves each component and diffs it against the prototype; nothing else checks this. Run it after adding or changing a component or prototype:

```sh
dotnet test Content.IntegrationTests/Content.IntegrationTests.csproj -c Debug --filter "FullyQualifiedName~UninitializedSaveTest"
```

It fails with `modifies component on spawn: <Comp>. Modified yaml: ...`. Fixes:

- A `[DataField]` written in `ComponentInit`/`ComponentStartup`/a constructor, or defaulting to something computed (`_random`, `CurTime`): set it in `MapInit`, or compute it lazily.
- Runtime state as a `[DataField]` that needn't survive a save: make it `[ViewVariables]` only.
- A non-nullable `EntityUid` written before `MapInit`: make it `EntityUid?`, null until then.
- A component added, removed or changed on spawn (anchoring at spawn makes `Physics` static, for one): put it in the prototype as it ends up, or do it in `MapInit`.

The test's own exclusions (`Metadata`/`Transform`/`Fixtures`, test prototypes, the `DEBUG` suffix) are not a fix.

## Clean up on `ComponentShutdown`, not `EntityTerminatingEvent`

`EntityTerminatingEvent` fires only when the entity is deleted; `ComponentShutdown` also covers the component being removed, since deleting an entity shuts down each component. Undo a component's setup on its shutdown, and skip the parts that are pointless when the whole entity is going with `Terminating(uid)`. If another system already has that pair, call into yours from its handler (`PuddleSystem.OnPuddleCacheShutdown` for `KsHotPuddleSystem`).
