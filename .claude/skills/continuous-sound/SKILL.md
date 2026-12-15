---
name: continuous-sound
description: How to make a sound that runs while something is on in this repo - ksContinuousSound prototypes (optional start, loop and end clips, loopLead, stopDuringStart, endCutsLoop, fadeIn, fadeOut, freshWindow), KsSharedContinuousSoundSystem.SetActive/IsActive/StopAll, the YAML triggers KsContinuousSoundOnToggle and KsContinuousSoundOnPowered, always-on sounds in YAML, what the server and client each do, and the traps (no end clip on deletion, one instance per prototype per entity, stereo files are not positional, the per-file concurrency cap). Use when adding a hum, engine, motor, machine loop or any start/loop/end sound, replacing a hand-rolled looping PlayPvs or ItemToggleActiveSound, or when such a sound restarts, doubles, plays its start for a late joiner, or never stops.
---

# Continuous sounds

A sound that runs for as long as something is on: an optional start clip, an optional loop, an optional end clip.
Code: `Content.Shared/_KS14/Audio/ContinuousSound/` (prototype, component, `KsSharedContinuousSoundSystem`, the pure
`KsContinuousSoundPlanner`), the client's playback in `Content.Client/_KS14/Audio/ContinuousSound/`. Tests:
`Content.IntegrationTests/Tests/_KS14/Audio/ContinuousSound/`.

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

```csharp
private static readonly ProtoId<KsContinuousSoundPrototype> RunningSound = "KsMicrowaveRunning";

_continuousSoundSystem.SetActive(uid, RunningSound, isRunning);
```

- **`SetActive` is idempotent**: turning on a sound that is on changes nothing (no `Dirty`, the start time kept), so
  state the truth wherever the truth is known, every tick if need be. Never track "did I start it" yourself.
- It works from predicted shared code and from server-only code. Turning off records the stop, and the end clip plays.
  `StopAll` turns every sound on the entity off; `IsActive` asks.
- **No code at all**: `KsContinuousSoundOnToggle` (while an `ItemToggle` is on) and `KsContinuousSoundOnPowered` (while
  an `ApcPowerReceiver` is powered), each with `sound: <id>`. A sound on from spawn goes in YAML as
  `- type: KsContinuousSound` with `activeSince: { <id>: 0 }`; map init sets the real time.
- Other settings: `stopDuringStart: Finish` lets the start clip play out before the end (no loop); `endCutsLoop: false`
  fades the loop under the end clip over `fadeOut`; `fadeIn` ramps a loop that has no start clip; `fadeOut` also
  softens a stop with no end clip. `fadeIn` and `fadeOut` of 0 cut at once. `freshWindow` (see the prototype's default): a change a client hears of
  sooner than this plays from the top, an older one is joined part way.

## What happens where

The server only records `ActiveSince` and `StoppedAt` (prototype id to time) on `KsContinuousSoundComponent`: no
audio entities, only a periodic sweep that prunes expired stop records. Each client turns that into client-only audio entities parented to the emitter,
sequencing start, loop and end itself, and does work only when the state changes or a handoff or fade falls due. A
client that sees the emitter late (PVS, late join) joins the loop at the right offset and never hears an old start or
end. A predicted change is played at once, and the server's matching state doesn't restart it.

## Traps

- **Deleting the emitter plays no end clip** (by design): it goes quiet. Turn the sound off first if the end should
  be heard.
- **One instance per prototype per entity**: the key is the prototype id. Two independent hums on one entity need two
  prototypes.
- **Don't also play the clips yourself** (`PlayPvs`, `PlayPredicted`, an `AmbientSound`): they double.
- **A stereo file is not positional**: OpenAL plays it at full volume everywhere. Loops for emitters are mono.
- **Identical loops share the client's per-file concurrency cap** (`CVars.AudioDefaultConcurrent`); past it extra
  emitters are silently refused. There is no range cull, so don't back station-wide machinery with one file.
- **Turning on from predicted code on an entity without the component adds it from prediction.** Put
  `- type: KsContinuousSound` in the prototype of anything predicted code turns on.
- **A missing or empty clip plays nothing, with no log**: a bad path, an empty collection or a zero-length file is
  skipped, and its length is cached per file, so fixing the file needs a client restart to be heard.
- **The YAML triggers need what they listen to**: `KsContinuousSoundOnToggle` follows `ItemToggledEvent`, so the
  entity needs `ItemToggle`; `KsContinuousSoundOnPowered` follows `PowerChangedEvent`, so it needs `ApcPowerReceiver`.
  Without them the sound never turns on, and nothing says why.
- **Testing**: a headless client still creates the audio entities, so assert on the emitter's `AudioComponent`
  children (`FileName`, `Params.Loop`, `Params.Volume`) on the client. Read clip lengths with
  `SharedAudioSystem.GetAudioLength` inside `Client.WaitPost`: off the game thread it throws. Planner cases need no
  pair at all (`KsContinuousSoundPlannerTest`).
