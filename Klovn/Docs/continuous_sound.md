# Continuous sounds

A sound that runs for as long as something is on: an optional start clip, an optional loop, an optional end clip.
A microwave's whirr, an engine, an energy sword's hum. One call turns it on or off; each client plays and
sequences the clips itself. The agent-facing summary is the `continuous-sound` skill.

## How it is put together

| Piece | Where | Role |
| --- | --- | --- |
| `KsContinuousSoundPrototype` (`type: ksContinuousSound`) | `Content.Shared/_KS14/Audio/ContinuousSound/` | The sound: its start, loop and end clips and how they hand over. |
| `KsContinuousSoundComponent` | shared, networked | The only state: `ActiveSince` (sounds that are on, and when each turned on) and `StoppedAt` (sounds that turned off recently, and when). |
| `KsSharedContinuousSoundSystem` | shared | The API: `SetActive`, `IsActive`, `StopAll`. Writes the component and marks it dirty. |
| `KsContinuousSoundOnToggleComponent`, `KsContinuousSoundOnPoweredComponent` | shared | YAML triggers: on while an `ItemToggle` is on, on while an `ApcPowerReceiver` is powered. |
| `KsContinuousSoundTriggerSystem` | shared | Drives the two triggers from `ItemToggledEvent`, `PowerChangedEvent` and map init. |
| `KsContinuousSoundPlanner` | shared | Pure code: state, clip lengths and the time in, what to stop, fade and play out. No entities, so it is tested without a server. |
| `KsTimeOffsetDictionarySerializer` | `Content.Shared/_KS14/Serialization/` | Saves `ActiveSince` as offsets from now. |
| `KsContinuousSoundSystem` (server) | `Content.Server/_KS14/Audio/ContinuousSound/` | The shared system plus the periodic sweep that prunes expired stop records. |
| `KsContinuousSoundSystem` (client) | `Content.Client/_KS14/Audio/ContinuousSound/` | The playback: picks files, asks the planner, plays and stops client-only audio entities. |
| `KsContinuousSoundPlaybackComponent`, `KsContinuousSoundPendingComponent` | client, not networked | What this client is playing for an emitter; a marker that the emitter has something due. |

### Why not one entity per sound

The first idea was a networked entity per playing sound. It costs more and buys nothing:

- A networked entity per sound means PVS sends, entity churn, and an owner-to-entity reference that goes stale
  (`ItemToggleActiveSoundComponent.PlayingStream` does, and lands in map saves).
- Predicting it means predicted spawns, the hardest thing in this codebase (skill `prediction`). A predicted
  dictionary entry on an existing component is the easy case.
- It still needs a client brain to sequence start, loop and end, since the engine's audio entities can't. With that
  brain, the extra entity only adds cost.

A component on the emitter instead gets, for free: state dies with the emitter, PVS follows it, map saves keep
"this machine was humming", replays record it, and VV shows it. The engine's audio entities are still the leaves,
client-only.

## Using it

```yaml
- type: ksContinuousSound
  id: KsMicrowaveRunning
  start:
    path: /Audio/_KS14/Machines/Microwave/start.ogg
  loop:
    path: /Audio/_KS14/Machines/Microwave/loop.ogg   # always looped
  end:
    collection: KsMicrowaveEnd                       # a collection is picked the same on every client
  params:                                            # every clip; a clip's own params override what they set, volumes summed
    volume: -4
  loopLead: 0.05   # the loop starts this long before the start clip ends, hiding the seam
```

All three clips are optional; a test checks every sound defined has at least one.

| Field | Default | Meaning |
| --- | --- | --- |
| `start`, `loop`, `end` | none | A `SoundSpecifier` each (a path or a collection). The loop is looped whatever its params say. |
| `params` | default | Under each clip's own params: volumes add, any other field a clip leaves at default comes from here. |
| `loopLead` | 0 | How long before the start clip ends the loop begins. |
| `stopDuringStart` | `Cut` | Turning off while the start plays: `Cut` stops it and plays the end; `Finish` lets it play out, then the end, and the loop never starts. |
| `endCutsLoop` | true | The loop stops the moment the end begins. Off, it fades out under the end clip over `fadeOut`. |
| `fadeIn` | 0 | Ramps the loop in when there is no start clip. |
| `fadeOut` | 0 | Ramps the start or loop out when a stop has no end clip, or under the end clip when `endCutsLoop` is off. |
| `freshWindow` | 0.5 s | A change a client hears of sooner than this after it happened plays from the top; an older one is joined part way. |

`fadeIn` and `fadeOut` of 0 cut at once.

### From code

```csharp
private static readonly ProtoId<KsContinuousSoundPrototype> RunningSound = "KsMicrowaveRunning";

_continuousSoundSystem.SetActive(uid, RunningSound, isRunning);
```

- **`SetActive` is idempotent.** Turning on a sound that is on changes nothing: no `Dirty`, the start time kept.
  State the truth wherever it is known, every tick if need be; never track "did I start it".
- It works from predicted shared code and from server-only code, and adds the component if the entity lacks it.
  Turning off records the stop, and the end clip plays.
- `IsActive(entity, sound)` asks. `StopAll(entity)` turns every sound on the entity off, each playing its end clip.
- An unknown prototype id logs an error and does nothing.

### From YAML

| You want | Write |
| --- | --- |
| On while an item is toggled on | `- type: KsContinuousSoundOnToggle` with `sound: <id>`. Needs `ItemToggle`. |
| On while a machine is powered | `- type: KsContinuousSoundOnPowered` with `sound: <id>`. Needs `ApcPowerReceiver`. |
| On from spawn | `- type: KsContinuousSound` with `activeSince: { <id>: 0 }`. Map init sets the real time. |

Both triggers also settle the state at map init, from the item's toggle state or the power state.

```yaml
- type: entity
  id: KsExampleHummingMachine
  components:
  - type: ApcPowerReceiver
  - type: KsContinuousSound          # in the prototype: predicted code that turns it on needs it
  - type: KsContinuousSoundOnPowered
    sound: KsMicrowaveRunning
```

## What the server and client each do

**Server.** Records `ActiveSince` and `StoppedAt` on the component and dirties it, once per real change. No audio
entities and no per-tick work beyond a once-a-second check; stop records older than their lifetime are pruned on the
next change and by that sweep so idle emitters do not keep holding old state.

**Client.** Does work only in three cases: a state arrived or this client predicted a change (the emitter gets a
`KsContinuousSoundPendingComponent` with `Reconcile` set), a handoff or fade falls due, or the component shuts
down. In `FrameUpdate` it walks only the emitters carrying the marker, asks the planner per sound what to do, and
applies it: client-only audio entities parented to the emitter (start, loop, end and fading ones), with the
planner's offsets. When nothing is due the marker is removed, so a steady loop costs nothing per frame.

It reconciles in `FrameUpdate`, not in the state handler: while the client resets to server state a predicted-on
sound reads off for a moment, then is predicted back on. Reacting inside that window would stop and restart it.

Which file a collection plays is picked from the emitter's net id, when the sound began, the prototype id and
which clip it is, so every client picks the same one and a re-plan doesn't flip it. Lengths are read once per file
and cached in the system (the same file is the same length everywhere).

### The planner's phases

`None`, `Start` (start clip playing, loop due), `Loop`, `Idle` (on with nothing left to play: no loop, start
finished), `Finishing` (off, start playing out under `stopDuringStart: Finish`, end due) and `End` (end clip
playing). The planner returns a set of actions (stop, fade, play start/loop/end) with the offsets to play from.

## Prediction and late joiners

- **Prediction.** The predicting client sets the sound on and plays the start at once. The server applies the same
  input and its `ActiveSince` matches within a small tolerance, so nothing restarts. The server plays nothing, so
  nothing is doubled. Everyone else hears the start from the top through `freshWindow`.
- **A refused prediction.** The settled state reads off with no fresh `StoppedAt`: a silent stop (softened by
  `fadeOut`), not an end clip.
- **PVS entry and late join.** A client that sees the emitter late joins the sequence part way: inside the start
  clip at the right offset, or in the loop at the right place (offset into the loop modulo its length). It never
  hears the start of a sound that began long ago, and never an old end: a stop with no record, or one older than
  its end clip, is silent. A stop only a little old joins the end clip part way.
- **`freshWindow`.** Compared against how long ago the change happened when the client acts on it. Younger: play
  from the top and shift the schedule by the same amount. Older: seek.
- **Leaving PVS.** The engine mutes the emitter's child audio but keeps it playing, so the loop keeps its phase.
- **Turned on again while ending.** The end clip stops and the sound joins afresh.

## Saving, loading and pausing

`ActiveSince` is a `[DataField]` with `KsTimeOffsetDictionarySerializer`: each time is saved as an offset from the
current time and read back relative to the loading server's, so a saved humming machine still hums and the loop
joins at the right place. In a prototype and on a map that is not initialised it reads as zero, as the engine's
`TimeOffsetSerializer` does; `MapInit` then sets every listed key to the current time. `StoppedAt` is not saved
(stale after a load anyway). Both dictionaries are `[AutoPausedField]`, so pausing the emitter shifts the times.
They are VV read-only.

## Costs

- **Server:** a dictionary write and one `Dirty` per real change.
- **Network:** one small component state per change, to clients that see the emitter.
- **Client:** work per change or handoff, none per frame for a steady loop; one audio entity per audible sound
  (two briefly at a handoff).
- **Ceiling:** every sound that is on within PVS holds an audio source, muted or not, and identical files share the
  per-file concurrency cap. Fine for a few machines; nothing culls by range.

## Limits and traps

- **Deleting the emitter plays no end clip.** It goes quiet. Turn the sound off first if the end should be heard.
- **One instance per prototype per entity.** The key is the prototype id; two independent hums on one entity need
  two prototypes.
- **Don't also play the clips yourself** (`PlayPvs`, `PlayPredicted`, an `AmbientSound`): they double.
- **A stereo file is not positional**: it plays at full volume everywhere. Loops for emitters are mono.
- **The per-file concurrency cap** (`CVars.AudioDefaultConcurrent`): identical loops share it, and past it extra
  emitters are silently refused. There is no range cull, so don't back station-wide machinery with one file.
- **Predicted code on an entity without the component adds it from prediction.** Put `- type: KsContinuousSound` in
  the prototype of anything predicted code turns on.
- **A missing or empty clip plays nothing, with no log**: a bad path, an empty collection or a zero-length file.
  Its length is cached per file, so fixing it needs a client restart to be heard.
- **The triggers need what they listen to.** Without `ItemToggle` or `ApcPowerReceiver` the sound never turns on,
  and nothing says why.
- **The component stays once every sound is off.**

## Testing

`Content.IntegrationTests/Tests/_KS14/Audio/ContinuousSound/`. A headless client still creates the audio entities,
so tests assert on the emitter's `AudioComponent` children (`FileName`, `Params.Loop`, `Params.Volume`) on the
client. Clip lengths are read with `SharedAudioSystem.GetAudioLength` inside `Client.WaitPost`: off the game
thread it throws.

| Test class | Covers |
| --- | --- |
| `KsContinuousSoundPlannerTest` | The planner alone, no pair: fresh and old starts, the handoff, stops fresh, late and old, missing clips, `Finish`, fades, the stable collection pick. |
| `KsContinuousSoundStateTest` | `SetActive` recording and idempotence, every defined sound having a usable mono clip, `StopAll`, pausing, save and load, pruning old stop records. |
| `KsContinuousSoundTriggerTest` | A sound listed in YAML on from spawn; following a toggle; following power. |
| `KsContinuousSoundPlaybackTest` | Start, loop and end in order; a client that sees the emitter late joining the loop and hearing no old end; the loop fading in and out. |

A misprediction cannot be forced cleanly headless: it is covered by the planner cases and an in-game check.
