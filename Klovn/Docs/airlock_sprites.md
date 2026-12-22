# Airlock sprites

The fork draws airlocks and firelocks with its own copies of the sprites, laid out as one RSI per door plus shared
overlay RSIs, and animated in one-pixel steps. Both are **generated**. Change the script and rerun it; don't edit the
output by hand.

| | Upstream art | Destiny art |
| --- | --- | --- |
| Script | `Tools/_KS14/airlock_sprites.py` | `Tools/_KS14/destiny_doors.py` |
| Sprites (replaced on every run) | `Textures/_KS14/Structures/Doors/Airlocks/` | `Textures/_KS14/Structures/Doors/Destiny/` |
| Effects mapping (replaced too) | `Prototypes/_KS14/Doors/airlock_effects.yml` | `Prototypes/_KS14/Doors/destiny_effects.yml` |
| Entity prototypes | upstream's, repointed and marked `# KS14` | `Prototypes/_KS14/Entities/Structures/Doors/destiny_airlocks.yml`, by hand |

## Layout

- **A door RSI** holds only the door: `closed`, `open`, `opening`, `closing`, and states no other door shares.
- **An effects RSI** (`Effects/`) holds the overlays: `*_unlit` lights, `panel_*`, `welded`, `sparks`. Every door with
  identical overlays shares one.
- **`ksDoorEffects` prototypes** say which effects RSI each door RSI uses. Entities with the `KsDoorEffects` component
  are pointed at theirs by `KsDoorEffectsSystem`, on startup and on repainting. This is why a door prototype only has
  to name its door RSI. `KsDoorEffectsSystem` only replaces layers whose RSI is in one of its `EffectsDirectories`.

## The maintenance panel

The open panel is its own layer, so it has to be told to move. An effects RSI has `panel_open` (on a closed door),
`panel_opening`, `panel_closing` and `panel_open_door`: what is left of the panel on an open door, often nothing. The
client uses the last one only if the RSI has it (`KsDoorEffectsSystem.HasOpenDoorPanel`). Upstream shows `panel_open`
on open doors, which leaves it hanging in the doorway, and never moves a firelock's panel.

Where the source has no sliding panel (labs), the script slides it with the left door half (`ride`). `FirelockEdge`
has its own art and is untouched.

## Rebuilding from upstream art

Needs Pillow and numpy.

```sh
python Tools/_KS14/airlock_sprites.py --preview /some/folder
python Tools/_KS14/validate_rsis.py Resources/Textures/_KS14/Structures/Doors
```

`--preview` writes a GIF per door, original on the left and result on the right.

The upstream textures are only read. Rerun after upstream changes them. If upstream has since rearranged its airlock
RSIs, the script's loading has to follow; it stops if a door was added or removed.

### How it smooths

Between two original frames, the panels are moved one pixel at a time and the first frame's delay is shared among the
steps. Original frames keep their pixels and start times (the script checks this). The first closing frame is the
exception: the steps from the open sprite come before it.

An animation is cut off at the door's `openingAnimationTime` or `closingAnimationTime`. Longer ones are compressed to
the family's `limit` / `opening_limit`. If you raise a limit, set the same time in the prototype. Closing is kept
short on purpose: a door blocks movement before a long closing animation would look shut.

### Settings

Everything per door is in `FAMILIES`, a list of doors sharing overlays and a way of moving.

| Setting | Meaning | Reach for it when |
| --- | --- | --- |
| `motion` | `columns`, `rows`, `quadrants`, or `wipe` (a hole growing, for shapes that don't slide) | adding a door |
| `framed` | the panels slide behind a fixed frame, which the `open` sprite shows | panels smear into the frame |
| `jamb` | border widths (left, top, right, bottom) that only change on original frames | the frame, a fixed lamp or a differently moving part flickers |
| `shade_from_open` | in-betweens take their colours from the more open frame | edge shading or seam lines double up |
| `limit`, `opening_limit` | longest animation, in seconds | see above |
| `RECOLOURED` | doors whose moving frames are repainted in the closed sprite's colours | a door changes colour when it starts moving |

The open maintenance panel is moved by its own motion, not the door's (`glide`). Lights are moved whole (`follow`,
`moving_lights`), except where a panel seam runs through a long one.

### Check the result by eye

The script's own check covers original frames only, so every fault so far was in the frames in between. Render each
new frame enlarged, over a bright background, with and without the `_unlit` and `panel_*` overlays, and look for:

- pixels missing from lights, or lights blinking off for a frame (counting lit pixels against the two original frames
  around each in-between finds most of these);
- the door frame changing, or specks appearing beside it;
- doubled lines along the gap;
- a panel overlay breaking into pieces.

### Left as it is

- Xeno doors are organic shapes, and xenoborg panels don't slide cleanly, so parts still jump.
- Some upstream `open` sprites don't follow on from the last opening frame (highsec, external, firelocks). That jump
  stays.
- Upstream draws the hatch's open panel a frame ahead of the door, so a light shows above it briefly.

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
`EffectsDirectories` in `KsDoorEffectsSystem`, give its effects RSIs a `panel_open_door` state, and to `SpriteDirectories` in `KsAirlockSpritesTest`.

## Tests

```sh
dotnet test Content.IntegrationTests/Content.IntegrationTests.csproj -c Debug --filter "FullyQualifiedName~KsAirlockSpritesTest|FullyQualifiedName~Door|FullyQualifiedName~Airlock"
```

`KsAirlockSpritesTest` fails if a prototype still uses upstream's airlock sprites, which is how an airlock added by an
upstream merge shows up. No test can tell whether an animation looks right.

## Merging upstream

Upstream's airlock and firelock prototypes are edited in place with `# KS14` markers, so a change there conflicts
instead of being silently overridden. `DoorSystem`, `AirlockSystem` and `FirelockSystem` on the client carry small marked edits too.
