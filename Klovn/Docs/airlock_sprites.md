# Airlock sprites

The fork draws airlocks and firelocks with its own copies of the sprites, laid out as one RSI per door plus shared
overlay RSIs, and animated in one-pixel steps. Both are **generated**. Change the script and rerun it; don't edit the
output by hand.

| | Upstream art | Destiny art |
| --- | --- | --- |
| Script | `Tools/_KS14/airlock_sprites.py` | `Tools/_KS14/destiny_doors.py` |
| Sprites (written by the script) | `Textures/_KS14/Structures/Doors/Airlocks/` | `Textures/_KS14/Structures/Doors/Destiny/` |
| Effects mapping | `Prototypes/_KS14/Doors/airlock_effects.yml`, by hand | `Prototypes/_KS14/Doors/destiny_effects.yml` |
| Entity prototypes | upstream's, repointed and marked `# KS14` | `Prototypes/_KS14/Entities/Structures/Doors/destiny_airlocks.yml`, by hand |

## Layout

- **A door RSI** holds only the door: `closed`, `open`, `opening`, `closing`, and states no other door shares.
- **An effects RSI** (`Effects/`) holds the overlays: `*_unlit` lights, `panel_*`, `welded`, `sparks`. Every door with
  identical overlays shares one.
- **`ksDoorEffects` prototypes** say which effects RSI each door RSI uses. Entities with the `KsDoorEffects` component
  are pointed at theirs by `KsDoorEffectsSystem`, on startup and on repainting. This is why a door prototype only has
  to name its door RSI. `KsDoorEffectsSystem` only replaces layers whose RSI is in one of its `EffectsDirectories`.

## Rebuilding from upstream art

Needs Pillow and numpy.

```sh
python Tools/_KS14/airlock_sprites.py
python Tools/_KS14/validate_rsis.py Resources/Textures/_KS14/Structures/Doors
```

The script rewrites only the animated states (`opening`, `closing`, `open`, the moving `*_unlit` lights and `panel_*`)
of the RSIs that are already there. Everything else in them was copied from upstream once: if upstream changes a still
state, copy it over by hand. A new upstream door needs its RSI copied into the folder, overlays moved to an effects RSI,
an entry in `airlock_effects.yml` and one in the script.

**The script leaves xeno and xenoborg doors alone.** Xeno doors are organic, and xenoborg's slanted pieces don't slide
along straight axes. Their smoothed frames came from an earlier version of the script (see its git history) and are
kept as they are, apart from hand repairs to xenoborg's seam and side glow.

## How it animates

Each entry in the script's `DOORS` describes a door as a fixed frame and panels, with how far the panels have moved in
each upstream `opening` frame (`offsets`, in pixels). The script then:

- draws one frame per pixel of movement, all shown for the same time; `closing` is `opening` reversed;
- builds **each panel once**, as one picture of where it is on the closed door, from every upstream frame: each pixel
  is what most of the frames that can show it draw there. A connected patch goes to one panel as a whole, as panels
  have teeth that reach past a straight cut. Panels are then only slid, so their pixels can't come and go on the way;
- keeps under the panels whatever upstream's open sprite shows that no panel accounts for, and lays that sprite over the
  last frame;
- treats upstream's all but invisible pixels as empty;
- never changes a pixel of the frame, nor one on the sprite's edge that upstream draws the same in every frame;
- moves each light, halo included, and the maintenance panel by the same offsets as the panel they are on, so neither
  can lag behind. A lamp going under the frame fades, halo and all;
- moves the maintenance panel in one piece, loose wires included, under the frame with its door part, and drops it
  once nothing of it is on that part. Where upstream's `panel_open` is broken off, the art its animation draws is used.

It **stops with an error when a generated frame's shape differs from upstream's** at the same panel position by more
than the door's `tolerance` (`check`): a wrong offset, frame or panel shows up this way, for instance when upstream
redraws a door. It compares shapes only, at upstream's own positions, and skips `stepped_rows`. It says nothing about
colours, lights, the maintenance panel or the frames in between, so look at those (below).

| Setting | Meaning |
| --- | --- |
| `motion` | `columns`, `rows` or `quadrants` |
| `offsets` | where the panels are in each upstream frame; count them off the sprite |
| `opening`, `closing` | seconds; how long upstream's sprite played, at most `openingAnimationTime` / `closingAnimationTime` |
| `border` | frame widths (left, top, right, bottom) the panels slide behind |
| `framed` | pixels that are solid and alike in every upstream frame are frame too |
| `stepped_rows` | rows that change only on upstream frames (mining's toothed bars, the highlight inside shuttle's frame) |
| `panel_at` | moves the maintenance panel art onto the keypad (highsec) |
| `take_from` | build the panels from a later frame on, where the first ones are ragged (labs) |
| `first_on_top` | the left panel overlaps the right one, which is otherwise drawn on top (labs) |
| `underglow` | the lights include a glow that never moves |
| `panel_gone` | drop the maintenance panel once less than this share of it is left (shuttle's wire stubs) |
| `tolerance` | pixels of shape a frame may differ from upstream's; the script prints each door's figure |
| `RECOLOURED` | doors whose moving frames are repainted in the closed sprite's colours |

The client only reads the animation times. When a door starts and stops blocking movement is set by `openTimeOne` and
friends, so a longer animation makes a door look closed after it can be walked through.

## Lights

A door's lights glow only while something is happening: it moves, denies, is bolted or has emergency access. Nothing
stays lit on an idle door, closed or open. A light strip that is always visible is drawn unlit, in the door's own art.

The light layers don't know what the maintenance panel is doing, and the panel only covers the pixels it draws. So a
lamp under the panel has its halo removed (`without_halo`), or the halo shows round the wires as if the lamp were lit.
The bloom needs nothing: it is covered by whatever layers are drawn over the lamp.

## The maintenance panel on an open door

The panel is its own layer. An effects RSI has `panel_open` (on a closed door), `panel_opening`, `panel_closing` and
`panel_open_door`: what is left of the panel on an open door, often nothing. The client uses the last one only if the
RSI has it (`KsDoorEffectsSystem.HasOpenDoorPanel`). Upstream shows `panel_open` on open doors, which leaves it hanging
in the doorway, and never moves a firelock's panel. On a door with a `border`, the panel
art never draws over the frame, open, shut or moving. `FirelockEdge` has its own art and is untouched.

## Check the result by eye

Render each new frame enlarged, over a bright background, with the `_unlit` and `panel_*` overlays on top, and look for
specks or stray pixels in the doorway, doubled gaps, a changing frame, lights cut off or left behind, and the panel
floating over the opening.

## Destiny doors

Goonstation arranges doors the other way round: every state is a finished picture with its lights drawn in, and there
are no light overlays. The script takes each picture apart into two panels and the fixed track, and makes overlays
from whatever differs from the unlit door. Its docstring lists which source state becomes what.

The doors are extra airlocks, with their own spray painter groups so that one can't be painted into the other art
set. They have no `assembly` sprite (a dismantled one rebuilds as a normal airlock) and no access-locked variants.
Emergency access lights aren't in the source and are the bolt lights recoloured.

To redo the port:

```sh
curl -LO https://raw.githubusercontent.com/goonstation/goonstation/4059e4be90832b02b1228b1bee3db342094e4f1e/icons/obj/doors/destiny.dmi
python Tools/_KS14/destiny_doors.py destiny.dmi --preview /some/folder
python Tools/_KS14/validate_rsis.py Resources/Textures/_KS14/Structures/Doors/Destiny
```

For another commit, pass `--commit <full hash>`, which goes into every attribution line. The art is CC-BY-NC-SA.

A new door style needs its name in the script's `DEPARTMENTS` or `DOORS`, then an entity, a spray painter style, and
locale entries in `en-US` and `ru-RU`.

For other Goonstation door `.dmi`s: read the DM code to learn what each state means, find an unlit version of each
picture and subtract to get the overlays. Copying states across by name gives wrong results.

## Adding a third art set

Give it its own folder and mapping file (never inside a folder another script deletes), add its effects folder to
`EffectsDirectories` in `KsDoorEffectsSystem`, give its effects RSIs a `panel_open_door` state, and add its sprite folder to `SpriteDirectories` in
`KsAirlockSpritesTest`.

## Tests

```sh
dotnet test Content.IntegrationTests/Content.IntegrationTests.csproj -c Debug --filter "FullyQualifiedName~KsAirlockSpritesTest|FullyQualifiedName~Door|FullyQualifiedName~Airlock"
```

`KsAirlockSpritesTest` fails if a prototype still uses upstream's airlock sprites, which is how an airlock added by an
upstream merge shows up. No test can tell whether an animation looks right.

## Merging upstream

Upstream's airlock and firelock prototypes are edited in place with `# KS14` markers, so a change there conflicts
instead of being silently overridden. `DoorSystem`, `AirlockSystem` and `FirelockSystem` on the client, and `AirlockComponent`, carry small marked edits too.
