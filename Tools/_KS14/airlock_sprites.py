#!/usr/bin/env python3
"""Animates the fork's airlock sprites from the upstream ones.

Each sliding door is described below as a fixed frame and panels, with how far each panel has moved in every upstream
frame. From that the script draws one frame per pixel of movement, and cuts the lights and the maintenance panel from
the same positions, so they can't lag behind the door.

Only the animated states of the RSIs in Resources/Textures/_KS14/Structures/Doors/Airlocks are rewritten; the other
states there, and the xeno and xenoborg doors, are left as they are. See Klovn/Docs/airlock_sprites.md.

Usage:
    python Tools/_KS14/airlock_sprites.py

Requires Pillow and numpy.
"""

from __future__ import annotations

import json
import math
from dataclasses import dataclass
from pathlib import Path

import numpy as np
from PIL import Image

TEXTURES = Path(__file__).resolve().parents[2] / "Resources" / "Textures"
SOURCE = TEXTURES / "Structures" / "Doors" / "Airlocks"
LABS_SOURCE = TEXTURES / "_Manifest" / "Structures" / "Doors" / "Airlocks" / "labs.rsi"
OUTPUT = TEXTURES / "_KS14" / "Structures" / "Doors" / "Airlocks"
SIZE = 32

# Doors whose art draws the closed door in other colours than the moving and open ones. The closed colours are kept.
RECOLOURED = {"Standard/hatch_syndicate"}


@dataclass
class Door:
    effects: str
    doors: list[str]
    motion: str  # "columns": panels slide left and right; "rows": up and down; "quadrants": to the four corners
    # How far the panels have moved in each upstream "opening" frame. For columns and rows these are the left/top and
    # the right/bottom panel's distances; for quadrants, every panel's (vertical, horizontal) distance.
    offsets: list[tuple[int, int]]
    opening: float = 0.61  # seconds, as long as upstream's sprite plays, and no longer than the prototype's animation time
    closing: float = 0.61
    # The border (left, top, right, bottom) of a door frame the panels slide behind.
    border: tuple[int, int, int, int] = (0, 0, 0, 0)
    framed: bool = False  # everything that looks the same closed and open is frame too
    # Rows that don't slide, and change only when an upstream frame does.
    stepped_rows: tuple[int, ...] = ()
    # (down, right) to move the maintenance panel's art, where upstream drew it off the keypad it opens
    panel_at: tuple[int, int] = (0, 0)
    # The first upstream frame to cut the panels from, where earlier ones draw them ragged. Those are then redrawn too.
    take_from: int = 1
    first_on_top: bool = False  # the left panel overlaps the right one (labs, whose socket is hidden under it)
    underglow: bool = False  # the lights include a glow every upstream frame has, which stays put
    halo_on_door: bool = False  # a light's faint halo is cut off where the door has slid out from under it
    panel_gone: float = 0  # drop the maintenance panel once less than this share of it is left
    # How many pixels of a generated frame may be solid where upstream's is not, or the reverse, at the same position
    tolerance: int = 0


DEPARTMENTS = ("atmospherics", "cargo", "centcomm", "chemistry", "command", "engineering", "hydroponics", "maint",
               "medical", "salvage", "science", "security", "syndicate", "virology")
SLIDE = [(0, 0), (3, 3), (5, 5), (8, 8), (11, 11), (14, 13)]

DOORS = [
    Door("airlock-effects",
         [f"Standard/{name}" for name in ("basic", "freezer", *DEPARTMENTS)]
         + [f"Glass/{name}" for name in ("basic", *DEPARTMENTS)], "columns", SLIDE),
    Door("airlock-effects-glass", ["Glass/glass"], "columns", [(0, 0), (2, 2), (5, 5), (8, 8), (11, 11), (14, 13)], tolerance=5),
    Door("airlock-effects-clockwork", ["Standard/clockwork_pinion", "Glass/clockwork_pinion"], "columns",
         [(0, 0), (3, 3), (5, 5), (8, 8), (11, 11), (13, 13)]),
    Door("airlock-effects-highsec", ["highsec/highsec"], "columns", [(x, x) for x in range(0, 16, 2)],
         opening=0.75, closing=0.75, panel_at=(-1, -2)),
    Door("airlock-effects-labs", ["Standard/labs"], "columns",
         [(0, 0), (3, 4), (5, 5), (8, 9), (11, 12), (13, 14)], border=(3, 0, 0, 0), take_from=3,
         first_on_top=True, opening=0.51, tolerance=42, halo_on_door=True),
    Door("airlock-effects-mining", ["Standard/mining", "Glass/mining"], "columns",
         [(0, 0), (0, 0), (1, 2), (3, 3), (6, 6), (10, 10), (14, 14)], opening=0.6, closing=0.6,
         stepped_rows=(0, 1, 2, 3, 28, 29, 30, 31), tolerance=24),
    Door("airlock-effects-external", ["Standard/external", "Glass/external"], "rows",
         [(0, 0), (2, 2), (5, 5), (8, 8), (11, 11), (15, 13)], opening=0.8, closing=0.8,
         border=(4, 3, 4, 3), framed=True),
    Door("airlock-effects-firelock", ["Standard/firelock"], "rows",
         [(0, 0), (2, 2), (4, 4), (7, 7), (10, 10), (14, 14)], opening=0.6, closing=0.6, border=(4, 2, 4, 1),
         framed=True),
    Door("airlock-effects-firelock-glass", ["Glass/firelock"], "rows",
         [(0, 0), (2, 2), (5, 5), (8, 7), (10, 10), (14, 14)], opening=0.6, closing=0.6, border=(4, 2, 4, 1),
         framed=True, tolerance=6),
    Door("airlock-effects-shuttle", [f"Standard/shuttle{suffix}" for suffix in ("", "_syndicate", "_xenoborg")]
         + ["Glass/shuttle", "Glass/shuttle_syndicate"], "rows",
         [(0, 0), (0, 0), (2, 2), (4, 4), (6, 6), (8, 8), (10, 10), (12, 12)], opening=0.8, closing=0.8,
         border=(3, 3, 3, 3), framed=True, stepped_rows=(3, 28), panel_gone=0.25, tolerance=12),
    Door("airlock-effects-hatch", ["Standard/hatch"], "quadrants",
         [(0, 0), (1, 0), (1, 1), (3, 3), (6, 6), (9, 9)],
         opening=0.6, closing=0.6),
    Door("airlock-effects-hatch-maint", ["Standard/hatch_maint", "Standard/hatch_syndicate"], "quadrants",
         [(0, 0), (1, 0), (1, 1), (3, 3), (6, 6), (9, 9)],
         opening=0.6, closing=0.6),
]


# --- Files ----------------------------------------------------------------------------------------------------------

def load(path: Path) -> dict[str, list[np.ndarray]]:
    meta = json.loads((path / "meta.json").read_text(encoding="utf-8-sig"))
    states = {}
    for entry in meta["states"]:
        sheet = np.array(Image.open(path / f"{entry['name']}.png").convert("RGBA"))
        # Upstream art has pixels too faint to see, which would count as part of a door.
        sheet[sheet[..., 3] <= 1] = 0
        columns = sheet.shape[1] // SIZE
        count = len(entry["delays"][0]) if "delays" in entry else 1
        states[entry["name"]] = [
            sheet[y * SIZE:(y + 1) * SIZE, x * SIZE:(x + 1) * SIZE].copy()
            for y, x in (divmod(index, columns) for index in range(count))]
    return states


def delays(path: Path, name: str) -> list[float] | None:
    meta = json.loads((path / "meta.json").read_text(encoding="utf-8-sig"))
    return next(entry for entry in meta["states"] if entry["name"] == name).get("delays", [None])[0]


def save(path: Path, states: dict[str, tuple[list[np.ndarray], float | list[float] | None]]):
    """
    Writes the given states into an existing RSI. A state is its frames and how long they last, together or each.
    """
    meta = json.loads((path / "meta.json").read_text(encoding="utf-8"))
    entries = {entry["name"]: entry for entry in meta["states"]}
    for name, (frames, seconds) in states.items():
        columns = math.ceil(math.sqrt(len(frames)))
        sheet = np.zeros((math.ceil(len(frames) / columns) * SIZE, columns * SIZE, 4), np.uint8)
        for index, frame in enumerate(frames):
            y, x = divmod(index, columns)
            sheet[y * SIZE:(y + 1) * SIZE, x * SIZE:(x + 1) * SIZE] = frame
        Image.fromarray(sheet).save(path / f"{name}.png", optimize=True)

        entry = entries.get(name)
        if entry is None:
            entry = {"name": name}
            meta["states"].append(entry)
        entry.pop("delays", None)
        if isinstance(seconds, list):
            entry["delays"] = [seconds]
        elif len(frames) > 1:
            each = round(seconds / len(frames), 5)
            entry["delays"] = [[each] * (len(frames) - 1) + [round(seconds - each * (len(frames) - 1), 5)]]
    (path / "meta.json").write_text(json.dumps(meta, indent=2) + "\n", encoding="utf-8")


def recolour(states: dict[str, list[np.ndarray]]):
    """Repaints the moving and open states in the closed door's colours, learnt from the first opening frame."""
    closed, first = states["closed"][0], states["opening"][0]
    opaque = closed[..., 3] > 0
    table = {tuple(old): tuple(new) for old, new in zip(first[opaque].tolist(), closed[opaque].tolist())}
    known = np.array(list(table))
    for name in ("open", "opening"):
        for frame in states[name]:
            for colour in {tuple(pixel) for pixel in frame[frame[..., 3] > 0].tolist()}:
                distances = np.abs(known - colour).sum(1)
                if colour in table or distances.min() <= 24:
                    frame[(frame == colour).all(-1)] = table.get(colour, table[tuple(known[distances.argmin()])])


# --- Drawing --------------------------------------------------------------------------------------------------------

def shift(image: np.ndarray, dy: int, dx: int) -> np.ndarray:
    out = np.zeros_like(image)
    out[max(dy, 0):SIZE + min(dy, 0), max(dx, 0):SIZE + min(dx, 0)] = \
        image[max(-dy, 0):SIZE + min(-dy, 0), max(-dx, 0):SIZE + min(-dx, 0)]
    return out


def paint(under: np.ndarray, over: np.ndarray) -> np.ndarray:
    return np.where(over[..., 3:] > 0, over, under)


def vectors(door: Door, offset: tuple[int, int]) -> list[tuple[int, int]]:
    """Each panel's (dy, dx) at an offset. "rows" doors are worked on turned on their side, as "columns"."""
    first, second = offset
    if door.motion != "quadrants":
        return [(0, -first), (0, second)]
    return [(-first, -second), (-first, second), (first, -second), (first, second)]


def seams(picture: np.ndarray, frame: np.ndarray) -> np.ndarray | None:
    """Line by line, the column in the middle of the widest gap between the two panels; None if there is none."""
    out = np.full(SIZE, -1)
    for y in range(SIZE):
        best = run = 0
        for x in range(SIZE):
            run = run + 1 if picture[y, x, 3] == 0 and not frame[y, x] else 0
            if run > best:
                best, out[y] = run, x + 1 - run // 2
    found = np.nonzero(out >= 0)[0]
    if not len(found):
        return None
    return np.array([out[y] if out[y] >= 0 else out[found[np.abs(found - y).argmin()]] for y in range(SIZE)])


def quadrants() -> list[np.ndarray]:
    masks = []
    for y, x in ((0, 0), (0, 16), (16, 0), (16, 16)):
        mask = np.zeros((SIZE, SIZE), bool)
        mask[y:y + 16, x:x + 16] = True
        masks.append(mask)
    return masks


def patches(solid: np.ndarray, neighbours: tuple[tuple[int, int], ...]) -> list[np.ndarray]:
    """The connected patches of a mask, each as the (y, x) of its pixels."""
    seen, out = np.zeros((SIZE, SIZE), bool), []
    for start in zip(*np.nonzero(solid)):
        if seen[start]:
            continue
        seen[start] = True
        patch, pending = [], [start]
        while pending:
            y, x = pending.pop()
            patch.append((y, x))
            for near in ((y + dy, x + dx) for dy, dx in neighbours):
                if 0 <= near[0] < SIZE and 0 <= near[1] < SIZE and solid[near] and not seen[near]:
                    seen[near] = True
                    pending.append(near)
        out.append(np.array(patch))
    return out


SIDES = ((-1, 0), (1, 0), (0, -1), (0, 1))
CORNERS = SIDES + ((-1, -1), (-1, 1), (1, -1), (1, 1))


class Panels:
    """
    A door's panels, each one fixed picture of where it is on the closed door, put together from every upstream frame.
    Panels are only ever slid, so no pixel of one can come or go on the way, other than by leaving the sprite or going
    under the frame or the other panel.
    """

    def __init__(self, door: Door, pictures: list[np.ndarray], offsets: list[tuple[int, int]], frame: np.ndarray):
        self.door, self.pictures, self.offsets, self.frame = door, pictures, offsets, frame
        if door.motion == "quadrants":
            self.masks = quadrants()
        else:
            # The first frame in which the panels have parted
            first = next(index for index, picture in enumerate(pictures)
                         if index >= door.take_from and offsets[index] != (0, 0) and seams(picture, frame) is not None)
            seam = seams(pictures[first], frame)[:, None]
            a, b = offsets[first]
            columns = np.arange(SIZE)[None, :]
            self.masks = [columns < seam + a, columns >= seam - b]
        self.homes = self.gather()
        self.backdrop = np.zeros_like(pictures[0])

    def owners(self, picture: np.ndarray, offset: tuple[int, int]) -> np.ndarray | None:
        """
        Which panel each solid pixel of an upstream frame belongs to. Panels have teeth that reach past any straight
        cut, so a connected patch goes to one panel as a whole, unless two panels touch in it.
        """
        if self.door.motion == "quadrants":
            sides = quadrants()
        else:
            seam = seams(picture, self.frame)
            if seam is None:
                return None
            columns = np.arange(SIZE)[None, :]
            sides = [columns < seam[:, None], columns >= seam[:, None]]
        cut = np.argmax(np.stack(sides), 0)
        out = np.full((SIZE, SIZE), -1)
        for patch in patches((picture[..., 3] > 0) & ~self.frame, SIDES):
            ys, xs = patch[:, 0], patch[:, 1]
            counts = np.bincount(cut[ys, xs], minlength=len(sides))
            out[ys, xs] = counts.argmax() if counts.max() >= 0.8 * len(patch) else cut[ys, xs]
        return out

    def gather(self) -> list[np.ndarray]:
        """Each panel pixel as most upstream frames that can show it draw it, and as the closed door does if none."""
        seen = []
        for index, (picture, offset) in enumerate(zip(self.pictures, self.offsets)):
            if index >= self.door.take_from and offset != (0, 0):
                owners = self.owners(picture, offset)
                if owners is not None:
                    seen.append((picture, offset, owners))

        homes = []
        for number, mask in enumerate(self.masks):
            home = np.where((mask & ~self.frame)[..., None], self.pictures[0], 0).astype(np.uint8)
            votes = [[[] for _ in range(SIZE)] for _ in range(SIZE)]
            for picture, offset, owners in seen:
                dy, dx = vectors(self.door, offset)[number]
                for y in range(max(-dy, 0), SIZE + min(-dy, 0)):
                    for x in range(max(-dx, 0), SIZE + min(-dx, 0)):
                        at = (y + dy, x + dx)
                        if self.frame[at]:
                            continue
                        if picture[at][3] == 0:
                            votes[y][x].append(None)
                        elif owners[at] == number:
                            votes[y][x].append(tuple(int(value) for value in picture[at]))
            for y in range(SIZE):
                for x in range(SIZE):
                    solid = [vote for vote in votes[y][x] if vote is not None]
                    if solid and len(solid) * 2 >= len(votes[y][x]):
                        home[y, x] = max(solid, key=solid.count)
                    elif votes[y][x]:
                        home[y, x] = 0
            homes.append(home)
        return homes

    def layers(self, offset: tuple[int, int]) -> list[np.ndarray]:
        return [np.where(self.frame[..., None], 0, shift(home, dy, dx)).astype(np.uint8)
                for home, (dy, dx) in zip(self.homes, vectors(self.door, offset))]

    def slid(self, offset: tuple[int, int]) -> np.ndarray:
        """What stays put, with the panels at `offset` over it and the frame over them."""
        out = self.backdrop
        layers = self.layers(offset)
        for layer in layers[::-1] if self.door.first_on_top else layers:
            out = paint(out, layer)
        return np.where(self.frame[..., None], self.pictures[0], out).astype(np.uint8)

    def draw(self, index: int, offset: tuple[int, int]) -> np.ndarray:
        """
        The door with its panels at `offset`. Before they first move it is upstream's frame, bolts and all. Once they
        stop, upstream's open sprite goes over them, so that they are shaded as upstream shades them.
        """
        if offset == (0, 0):
            out = self.pictures[index]
        else:
            out = self.slid(offset)
            # A pixel missing from the middle of solid art, where upstream has it on both sides of this step, is a hole.
            following = self.pictures[min(index + 1, len(self.pictures) - 1)]
            around = np.pad(out[..., 3] > 0, 1, constant_values=True)
            enclosed = around[:-2, 1:-1] & around[2:, 1:-1] & around[1:-1, :-2] & around[1:-1, 2:]
            holes = (out[..., 3] == 0) & enclosed & (self.pictures[index][..., 3] > 0) & (following[..., 3] > 0)
            out = np.where(holes[..., None], following, out)
            if offset == self.offsets[-1]:
                out = paint(out, self.pictures[-1])
        return np.where(self.frame[..., None], self.pictures[0], out).astype(np.uint8)


def frame_mask(door: Door, closed: np.ndarray, keys: list[np.ndarray], opened: np.ndarray) -> np.ndarray:
    mask = np.zeros((SIZE, SIZE), bool)
    left, top, right, bottom = door.border
    mask[:, :left] = mask[:top, :] = mask[:, SIZE - right:] = mask[SIZE - bottom:, :] = True
    if door.framed:
        # Alike closed and open is not enough: a patch of doorway can be, and a panel passing it would lose its pixels.
        stack = np.stack([closed, *keys, opened]).astype(np.int16)
        mask |= (np.abs(stack - stack[0]).max((0, 3)) <= 24) & (stack[..., 3] > 0).all(0)
    return mask


def open_offset(panels: Panels, opened: np.ndarray) -> tuple[int, int]:
    """Where the panels are on the upstream "open" sprite: the last frame's offset or a little further."""
    last, index = panels.door.offsets[-1], len(panels.door.offsets) - 1
    candidates = [(last[0] + first, last[1] + second) for first in range(9) for second in range(9)]
    return min(candidates, key=lambda offset: (
        (panels.slid(offset) != opened).any(-1)[~panels.frame].sum(), sum(offset)))


def path(offsets: list[tuple[int, int]]):
    """Every step of one pixel from the first offset to the last, with the upstream frame each is drawn from."""
    for index, (start, end) in enumerate(zip(offsets, offsets[1:])):
        # A frame in which nothing moves, such as a panel sinking in before it slides, is still shown.
        steps = max(1, abs(end[0] - start[0]), abs(end[1] - start[1]))
        for step in range(steps):
            yield index, tuple(a + round((b - a) * step / steps) for a, b in zip(start, end))
    yield len(offsets) - 1, offsets[-1]


def components(image: np.ndarray) -> list[np.ndarray]:
    """
    The lights of an overlay, each as a picture of its own: a connected patch of solid pixels, with every pixel of halo
    going to the nearest one. Halos of neighbouring lights run into each other.
    """
    solid = image[..., 3] >= 200
    if not solid.any():
        solid = image[..., 3] > 0
    cores = patches(solid, CORNERS)
    if not cores:
        return []
    rows, columns = np.mgrid[0:SIZE, 0:SIZE]
    distances = np.stack([((rows[..., None] - core[:, 0]) ** 2 + (columns[..., None] - core[:, 1]) ** 2).min(-1)
                          for core in cores])
    nearest = distances.argmin(0)
    return [np.where((nearest == number)[..., None], image, 0).astype(np.uint8) for number in range(len(cores))]


def owner(patch: np.ndarray, masks: list[np.ndarray]) -> int:
    ys, xs = np.nonzero(patch[..., 3])
    y, x = round(ys.mean()), round(xs.mean())
    return next(index for index, mask in enumerate(masks) if mask[y, x])


def glow(under: np.ndarray, over: np.ndarray) -> np.ndarray:
    """Lays one light over another: where their halos overlap, the brighter wins."""
    return np.where(over[..., 3:] > under[..., 3:], over, under)


def dimmed(light: np.ndarray, covered: np.ndarray) -> np.ndarray:
    """
    A light going under the frame: it fades, halo and all, by the share of its solid middle now covered. Cutting the
    covered pixels out instead would leave a ragged lamp.
    """
    solid = light[..., 3] >= 200
    size = int(solid.sum())
    hidden = int((solid & covered).sum())
    if not hidden:
        return light
    halo = light[..., 3][~solid].max(initial=0)
    out = light.copy()
    out[..., 3] = (np.where(solid & covered, halo, light[..., 3]) * (1 - hidden / size)).astype(np.uint8)
    out[out[..., 3] == 0] = 0
    return out


def lights(door: Door, frames: list[np.ndarray], masks: list[np.ndarray], frame: np.ndarray,
           steps: list,
           steady: np.ndarray | None = None) -> list[np.ndarray] | None:
    """
    The lights at every step, or None when none of them moves. A light is a connected patch, halo included, and is moved
    or left as a whole. Its solid middle is hidden by the frame, and its halo spills over whatever is around.
    """
    if all(np.array_equal(frames[0], other) for other in frames):
        return None
    underglow = np.zeros_like(frames[0])
    if door.underglow:
        stack = np.stack(frames)
        underglow = np.take_along_axis(stack, stack[..., 3].argmin(0)[None, ..., None], 0)[0]
        frames = [np.where(picture[..., 3:] > underglow[..., 3:], picture, 0).astype(np.uint8) for picture in frames]
    # A light stays put if it is on the door frame, or its solid middle never changes. Its halo may, where another light passes by.
    unchanging = (np.stack(frames) == frames[0]).all((0, 3))
    # A light that is not lit at the same place in every frame is moving, or has moved: one that ends its way on the door
    # frame is not a light of the frame's own.
    persistent = (np.stack(frames)[..., 3] >= 200).all(0)
    static, moving, merged = np.zeros_like(frames[0]), [], []
    for picture in frames:
        patches = []
        merged.append(False)
        for patch in components(picture):
            solid = patch[..., 3] >= 200
            # On the door frame, nothing moves a light.
            if persistent[solid].all() and (unchanging[solid].all() or frame[solid].all()):
                static = glow(static, patch)
            else:
                patches.append(patch)
                merged[-1] |= bool(persistent[solid].any())  # ran into a light that stays
        moving.append(patches)
    # Read the moving lights off the upstream frame that shows the most of them.
    best = max(range(len(frames)), key=lambda index: (
        not merged[index], sum(int((patch[..., 3] >= 200).sum()) for patch in moving[index])))
    at = door.offsets[best]
    owned = []
    for patch in moving[best]:
        # Which panel it is on, going by where it would be on the closed door.
        for index, (dy, dx) in enumerate(vectors(door, at)):
            home = shift(patch, -dy, -dx)
            if (home[..., 3] > 0).any() and owner(home, masks) == index:
                owned.append((index, home))
                break
        else:
            raise SystemExit(f"{door.effects}: a light belongs to no panel")

    static = glow(static, underglow)
    if steady is not None:
        static = steady
    out = []
    for keyframe, offset in steps:
        picture = static.copy()
        for index, home in owned:
            if keyframe < best and not moving[keyframe]:  # not switched on yet
                continue
            move = vectors(door, offset)[index]
            # A light that starts on the frame rides along it, and only the frame it moves under puts it out.
            covered = frame & ~shift(frame & (home[..., 3] >= 200), *move)
            picture = glow(picture, dimmed(shift(home, *move), covered))
        if steady is not None:  # a light that stays looks the same, whatever passes it
            picture = np.where(steady[..., 3:] >= 200, steady, picture)
        out.append(picture.astype(np.uint8))
    return out


def without_halo(light: np.ndarray, panel: np.ndarray) -> np.ndarray:
    """
    A lamp the open maintenance panel is over loses its halo. The panel covers the lamp, but not the halo around it, which
    would show the lamp as lit through the wires.
    """
    out = light.copy()
    for patch in components(light):
        solid = patch[..., 3] >= 200
        if solid.any() and (solid & (panel[..., 3] > 0)).sum() * 2 >= solid.sum():
            out[(patch[..., 3] > 0) & ~solid] = 0
    return out


def unchanging(states: dict[str, list[np.ndarray]]) -> np.ndarray:
    """
    Pixels of the door's edge that every upstream frame draws alike, give or take a shade: frame, whether or not the door
    declares a border, and so never to be moved.
    """
    stack = np.stack([states["closed"][0], *states["opening"], states["open"][0]]).astype(np.int16)
    alike = (np.abs(stack - stack[0]).max((0, 3)) <= 8) & (stack[..., 3] == stack[0, ..., 3]).all(0)
    out = np.zeros((SIZE, SIZE), bool)
    pending = [(y, x) for y in range(SIZE) for x in range(SIZE) if (y in (0, SIZE - 1) or x in (0, SIZE - 1))]
    while pending:
        y, x = pending.pop()
        if 0 <= y < SIZE and 0 <= x < SIZE and alike[y, x] and not out[y, x]:
            out[y, x] = True
            pending += [(y - 1, x), (y + 1, x), (y, x - 1), (y, x + 1)]
    return out


def turn(door: Door, picture: np.ndarray) -> np.ndarray:
    """Turns a "rows" door on its side, or back."""
    return np.swapaxes(picture, 0, 1) if door.motion == "rows" else picture


def turn_offset(door: Door, offset: tuple[int, int]) -> tuple[int, int]:
    return offset[::-1] if door.motion == "rows" else offset


def check(name: str, panels: Panels, steps: list, frames: list[np.ndarray]):
    """
    Stops if a generated frame has a different shape from upstream's at the same position: a pixel solid in one and see
    through in the other. Upstream's frames were not drawn by sliding anything, so this catches a wrong offset, frame or
    panel, which would otherwise make pixels vanish or appear.
    """
    worst = 0
    for index, (offset, picture) in enumerate(zip(panels.offsets, panels.pictures)):
        number = steps.index((index, offset))
        differs = (frames[number][..., 3] >= 128) != (picture[..., 3] >= 128)
        for row in panels.door.stepped_rows:
            if panels.door.motion == "rows":
                differs[:, row] = False
            else:
                differs[row] = False
        worst = max(worst, int(differs.sum()))
    if worst > panels.door.tolerance:
        raise SystemExit(f"{name}: a frame is {worst} pixels off upstream's shape, over {panels.door.tolerance}")
    return worst


def build(door: Door) -> tuple[dict, dict]:
    sources, upstream_panel, upstream_delays = {}, {}, {}
    for name in door.doors:
        source = LABS_SOURCE if name == "Standard/labs" else SOURCE / f"{name}.rsi"
        states = load(source)
        if "panel_open" in states:
            upstream_panel[name] = (states["panel_open"], delays(source, "panel_open"))
        upstream_delays[name] = {kind: delays(source, f"{kind}_unlit") for kind in ("opening", "closing")}
        if name in RECOLOURED:
            recolour(states)
        sources[name] = {state: [turn(door, picture) for picture in frames] for state, frames in states.items()}

    outputs, first, framed = {}, None, None
    for name, states in sources.items():
        closed, opened, keys = states["closed"][0], states["open"][0], states["opening"]
        if len(keys) != len(door.offsets):
            raise SystemExit(f"{name}: {len(keys)} opening frames, but {len(door.offsets)} offsets")
        # The edge pixels upstream never changes are frame too, whether or not the door declares a border.
        still = unchanging({state: [turn(door, picture) for picture in pictures] for state, pictures in states.items()
                            if state in ("closed", "opening", "open")})
        # Doors of one group share their geometry, so the first, in the clearest colours, decides what is framed.
        if framed is None:
            framed = frame_mask(door, turn(door, closed), [turn(door, key) for key in keys], turn(door, opened))
        # A later door only shares what its own art also keeps, or its closed panels would show on the open door.
        own = np.abs(turn(door, closed).astype(np.int16) - turn(door, opened).astype(np.int16)).max(-1) <= 12
        left, top, right, bottom = door.border
        edge = np.zeros((SIZE, SIZE), bool)
        edge[:, :left] = edge[:top, :] = edge[:, SIZE - right:] = edge[SIZE - bottom:, :] = True
        frame = turn(door, (framed & (own | edge | (name == door.doors[0]))) | still)
        panels = Panels(door, [closed, *keys[1:]], door.offsets, frame)
        end = open_offset(panels, opened)
        panels = Panels(door, [closed, *keys[1:], opened], door.offsets + [end], frame)
        # What the open door shows that no panel accounts for stays where it is, under the panels.
        panels.backdrop = np.where((panels.slid(end)[..., 3:] == 0) & ~frame[..., None], opened, 0).astype(np.uint8)

        steps = list(path(panels.offsets))
        frames = []
        for index, offset in steps:
            picture = panels.draw(index, offset)
            stepped = list(door.stepped_rows)
            if stepped:  # rows of the upright sprite
                picture = turn(door, picture).copy()
                picture[stepped] = turn(door, panels.pictures[index])[stepped]
                picture = turn(door, picture)
            frames.append(turn(door, picture))
        worst = check(name, panels, steps, [turn(door, picture) for picture in frames])
        off = int((frames[-1] != turn(door, opened)).any(-1).sum())
        print(f"{name}: {len(frames)} frames, open at {end}, {off} pixels off upstream's open sprite, shape off by {worst}")
        outputs[name] = {
            "opening": (frames, door.opening),
            "closing": (frames[::-1], door.closing),
            "open": ([frames[-1]], None),
        }
        first = first or (name, states, panels, steps)

    first_name, states, panels, steps = first
    frame, masks = panels.frame, panels.masks
    effects = {}
    for kind, seconds in (("opening", door.opening), ("closing", door.closing)):
        frames = states[f"{kind}_unlit"]
        # Upstream's closing frames run the other way, from the open door to the closed one.
        closing = states["closing_unlit"]
        steady = closing[0] if all(np.array_equal(closing[0], other) for other in closing) else None
        moved = lights(door, frames if kind == "opening" else frames[::-1], masks, frame, steps, steady) \
            if len(frames) == len(door.offsets) else None
        if moved is not None:
            moved = [turn(door, picture) for picture in moved]
            if door.halo_on_door:
                pictures = outputs[first_name][kind][0]
                pictures = pictures if kind == "opening" else pictures[::-1]  # in the order of "moved"
                moved = [np.where(((picture[..., 3] == 0) & (light[..., 3] < 200))[..., None], 0, light).astype(np.uint8)
                         for light, picture in zip(moved, pictures, strict=True)]
            effects[f"{kind}_unlit"] = (moved if kind == "opening" else moved[::-1], seconds)
        else:
            # Upstream's own, at its own pace but as long as the door's. Written all the same, or an earlier run's
            # would stay.
            each = upstream_delays[first_name][kind]
            effects[f"{kind}_unlit"] = ([turn(door, picture) for picture in frames],
                                        each and [round(delay * seconds / sum(each), 5) for delay in each])

    # The maintenance panel stays on the part of the door it was opened on, and shows only where that part still does.
    if "panel_open" in states:
        # Upstream's open panel is sometimes broken off, where its animations still draw all of it.
        drawn = [states[state][0] for state in ("panel_open", "panel_opening") if state in states]
        whole = max(drawn, key=lambda picture: int((picture[..., 3] > 0).sum())) \
            if int((drawn[0][..., 3] > 0).sum()) * 4 < int((drawn[-1][..., 3] > 0).sum()) else drawn[0]
        panel = shift(whole, *turn_offset(door, door.panel_at))
        index = owner(panel, masks)
        # A door with a border has a frame around it, which the panel art never covers, open, shut or moving: neither the
        # frame it slides behind, nor the sides, nor the lights set into them.
        covering = frame if any(door.border) else np.zeros_like(frame)
        wires = []
        for _, offset in steps:
            # All of it moves as one, loose wires included, and is gone once nothing of it is on the door any more.
            move = vectors(door, offset)[index]
            # On other doors it goes under the frame where it was not on it to begin with.
            hidden = covering | (frame & ~shift(frame & (panel[..., 3] > 0), *move))
            moved = np.where(hidden[..., None], 0, shift(panel, *move)).astype(np.uint8)
            gone = (moved[..., 3] > 0).sum() < door.panel_gone * (panel[..., 3] > 0).sum()
            if gone or not ((moved[..., 3] > 0) & (panels.layers(offset)[index][..., 3] > 0)).any():
                moved = np.zeros_like(moved)
            wires.append(turn(door, moved))
        effects["panel_opening"] = (wires, door.opening)
        effects["panel_closing"] = (wires[::-1], door.closing)
        effects["panel_open_door"] = ([wires[-1]], None)
        # Upstream's own, which may blink, unless it had to be moved or mended.
        if door.panel_at == (0, 0) and whole is drawn[0] and not (covering & (panel[..., 3] > 0)).any():
            effects["panel_open"] = upstream_panel[first_name]
        else:
            effects["panel_open"] = ([turn(door, np.where(covering[..., None], 0, panel).astype(np.uint8))], None)

        # The lights don't know whether the panel is open, so this goes for a shut one too.
        source = LABS_SOURCE if first_name == "Standard/labs" else SOURCE / f"{first_name}.rsi"
        moving = {"opening_unlit": "panel_opening", "closing_unlit": "panel_closing"}
        for state in ("opening_unlit", "closing_unlit", "deny_unlit"):
            if state in effects:
                pictures, seconds = effects[state]
            elif state in states:
                pictures, seconds = [turn(door, picture) for picture in states[state]], delays(source, state)
            else:
                continue
            over = effects[moving[state]][0] if state in moving else []
            if len(over) != len(pictures):  # lights that don't move, under a panel that doesn't
                over = effects["panel_open"][0][:1] * len(pictures)
            cut = [without_halo(picture, wire) for picture, wire in zip(pictures, over, strict=True)]
            # Written even if nothing was cut, or an earlier run's cut would stay.
            if state == "deny_unlit" or any((a != b).any() for a, b in zip(cut, pictures)):
                effects[state] = (cut, seconds)

    return outputs, effects


def main():
    # Everything is built, and checked, before anything is written.
    for door, (outputs, effects) in [(door, build(door)) for door in DOORS]:
        for name, states in outputs.items():
            save(OUTPUT / f"{name}.rsi", states)
        save(OUTPUT / "Effects" / f"{door.effects}.rsi", effects)


if __name__ == "__main__":
    main()
