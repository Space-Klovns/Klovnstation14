"""Draws the Flood's smoothing walls and windows.

Reads the `membrane` state of `Resources/Textures/_KS14/Flood/membrane.rsi`, the credits of `wall.rsi`, and
`flood_wall_grain.png` beside this script: the first frame of the flat, speckled `wall` state that `wall.rsi` had before
it was redrawn, under the same credits. Its speckle is laid over the plain wall's flesh as grain. Writes:

- `wall.rsi`: lumpy muscle with dark hollows, raw flecks in its folds and clusters of pale growth, standing up from the floor with a lit cap and a shaded face.
  It redraws a sprite of Halo SpaceStation13 with the same subject and colours but more volume. The variants have other
  muscles in their middle, and more, less or none of the growth. The flesh turns greener where it lies deep.
- `reinforced_wall.rsi`: spore sacs that swell and puff, over a dark film with a net of threads and a few veins, a
  little like a leaf's, clasped by a toothed rim of bone. Drawn from scratch, as a slow loop.
- `veined_flesh.rsi`: an earlier reinforced wall, cords of muscle under red veins that pulse. Not used by the Flood.
- `window.rsi`: the membrane, clouded over and framed in the wall's flesh.

Each RSI has an icon state (an unconnected tile) and the eight states `IconSmooth` picks from in its `Corners` mode,
whose numbers add up which neighbours a corner has: 1 counter-clockwise, 2 diagonal, 4 clockwise. Each of the four
directions of a state holds one corner of the tile.

The two walls come in four variants, to be mixed at random: `wall0` to `wall7`, `wallb0`, `wallc0`, `walld0` and so on.
They only differ inside the tile. The pixels along its border are the same in all of them, so that any variant joins up
with any other; `check_borders` makes sure of it.

The same sources always give the same pixels. Uses only the standard library.

Usage:
    python Tools/_KS14/generate_flood_walls.py                  # rewrite the committed RSIs
    python Tools/_KS14/generate_flood_walls.py --out /tmp/walls # write elsewhere, to compare first
"""

import argparse
import json
import math
from functools import partial
from pathlib import Path

from generate_flood_fire import TEXTURES, read_png, write_png

VEINED_FLESH = TEXTURES.parent / "Structures/Walls/veined_flesh.rsi"

SIZE = 32
HALF = SIZE // 2
FRAME = 4  # Pixels of flesh around a window, the outline included.
FRAMES = 9  # How long the loops of the reinforced and the veined wall are.
VEINED_DELAY = 0.1  # Seconds per frame.

COUNTER_CLOCKWISE, DIAGONAL, CLOCKWISE = 1, 2, 4

# The corners in the order of an RSI's directions (south, north, east, west), as (x side, y side): 1 is right or down.
# The last value is whether the neighbour to the side, and not the one above or below, is counter-clockwise.
CORNERS = [(1, 1, True), (0, 0, True), (1, 0, False), (0, 1, False)]

VARIANTS = ["", "b", "c", "d"]  # What the variants of a wall add to the name of its smoothing states.

# The veined wall's colours, from shadow to light.
FLESH = [(36, 26, 17), (49, 36, 22), (62, 47, 27), (75, 58, 33), (89, 70, 40), (104, 85, 49), (121, 101, 60)]
VEIN = [(50, 22, 16), (78, 35, 22), (104, 49, 28), (133, 68, 37), (166, 104, 63)]
BONE = [(58, 46, 35), (82, 67, 51), (106, 88, 69), (130, 109, 87), (154, 132, 108), (182, 161, 133)]
OUTLINE = (26, 19, 13)

# The veins, as points of (x, y, radius) that a curve is drawn through. Everything wraps around the tile, so a vein that
# leaves it goes on in the next one. The trunk comes back to its start one tile right and down, which makes it one long
# vein across a whole stretch of wall rather than a mark on each tile.
TRUNK = [(0, 7, 2.3), (7, 11, 1.9), (11, 19, 2.2), (19, 23, 2.6), (27, 31, 2.0)]
BRANCHES = [
    [(7, 11, 1.5), (14, 13, 1.2), (20, 11, 1.0), (26, 12, 1.0), (33, 8, 1.3)],
    [(11, 19, 1.3), (7, 23, 1.0), (6, 28, 0.8), (2, 31, 0.6), (0, 35, 0.5)],
    [(19, 23, 1.3), (26, 21, 1.0), (30, 24, 0.8), (36, 23, 0.6), (39, 25, 0.5)],
    [(20, 11, 0.9), (20, 6, 0.8), (24, 3, 0.6), (23, -2, 0.5)],
]
PULSE = 0.55  # How much wider a thick vein is, in pixels, where the pulse passes.
LIGHT = (-0.5, -0.62, 0.6)  # Towards the light: up and to the left, out of the wall.

# The reinforced wall is drawn like the veined one, but for these. Its veins are few and wander, with a net between them.
LEAF = [(50, 38, 20), (75, 58, 28), (98, 79, 37), (121, 99, 48), (146, 123, 66)]
NET = [(68, 54, 28), (88, 71, 37), (110, 91, 48)]
FILM = [(29, 21, 14), (38, 28, 18), (47, 36, 21), (57, 44, 25), (68, 53, 30)]  # What the net is stretched over.
# Where veins cross the border of the tile, the same in every variant: two over its sides, two over its top and bottom.
CROSSINGS = [
    [(-4, 8.6, 1.2), (0, 12, 1.1), (4, 15, 1.2)],
    [(23.6, -4, 1.1), (21, 0, 1.0), (18.6, 4, 1.1)],
    [(-3, 27.8, 0.8), (0, 25.6, 0.75), (3, 23.6, 0.8)],
    [(6, -3, 0.8), (7.4, 0, 0.7), (8.8, 3, 0.8)],
]
# The veins of each variant, from one crossing to another. Each variant joins other crossings, so that across a stretch
# of wall they wander instead of making the same stripe on every tile.
ROUTES = [
    [
        [(4, 15, 1.2), (9, 17.4, 1.4), (14, 18, 1.6), (19, 22, 1.6), (23.6, 28, 1.1)],
        [(18.6, 4, 1.1), (20.6, 8, 1.1), (24, 11.4, 1.0), (28, 8.6, 1.2)],
        [(8.8, 3, 0.8), (10.4, 9, 0.8), (9, 17.4, 0.9)],
        [(3, 23.6, 0.8), (7, 25.6, 0.7), (6, 29, 0.8)],
        [(19, 22, 1.0), (24, 23.6, 0.8), (29, 27.8, 0.8)],
    ],
    [
        [(4, 15, 1.2), (10, 13, 1.3), (17, 14.6, 1.6), (23, 13, 1.4), (28, 8.6, 1.2)],
        [(18.6, 4, 1.1), (16.4, 8, 1.0), (17, 14.6, 1.0)],
        [(23, 13, 1.1), (24.4, 19, 1.0), (21.6, 24, 1.0), (23.6, 28, 1.1)],
        [(3, 23.6, 0.8), (9, 22, 0.8), (13, 24.4, 0.7), (11.4, 28, 0.55)],
        [(21.6, 24, 0.8), (25, 25.4, 0.7), (29, 27.8, 0.8)],
        [(8.8, 3, 0.8), (6, 6.4, 0.7), (6.4, 10, 0.5)],
        [(6, 29, 0.8), (7.4, 26, 0.6), (9, 22, 0.6)],
    ],
    [
        [(18.6, 4, 1.1), (17.4, 9, 1.5), (13, 14, 1.7), (15, 21, 1.6), (19.6, 24.4, 1.4), (23.6, 28, 1.1)],
        [(4, 15, 1.2), (8.6, 17, 1.1), (13, 14, 1.0)],
        [(17.4, 9, 1.0), (22, 8, 0.9), (28, 8.6, 1.2)],
        [(15, 21, 0.9), (21, 18.6, 0.8), (26, 21, 0.7), (29, 27.8, 0.8)],
        [(3, 23.6, 0.8), (8, 23.6, 0.7), (9, 19.6, 0.5)],
        [(8.8, 3, 0.8), (10, 6, 0.7), (17.4, 9, 0.6)],
        [(6, 29, 0.8), (8, 26.6, 0.7), (8, 23.6, 0.6)],
    ],
    [
        [(4, 15, 1.2), (9.4, 14, 1.5), (14, 8, 1.5), (18.6, 4, 1.1)],
        [(23.6, 28, 1.1), (20, 23, 1.5), (23.4, 16.6, 1.5), (28, 8.6, 1.2)],
        [(9.4, 14, 0.9), (12.4, 17.4, 0.9), (20, 23, 0.9)],
        [(3, 23.6, 0.8), (8, 21.6, 0.8), (12.4, 17.4, 0.7)],
        [(6, 29, 0.8), (11, 26.6, 0.7), (14.6, 28, 0.5)],
        [(8.8, 3, 0.8), (7, 7, 0.7), (9.4, 14, 0.7)],
        [(29, 27.8, 0.8), (25.6, 23.4, 0.6), (26, 20, 0.5)],
    ],
]
# The middles of the cells between the threads of the net.
CELLS = [(4, 2), (12, 4), (18, 1), (26, 3), (7, 10), (15, 11), (21, 8), (29, 10), (2, 17), (10, 18), (18, 17), (25, 16),
         (6, 24), (14, 25), (22, 23), (30, 23), (10, 30), (27, 29)]
GRAINS = 0.5  # How many of the cells have a grain of spore in them, from 0 to 1.
THREAD = 0.8  # How much further than the nearest cell the next one can be for a pixel between them to be a thread.
STRAY = 6  # How far apart a cell in the middle of the tile can be between variants, in pixels.

SAC = [(54, 40, 24), (86, 71, 38), (113, 95, 50), (139, 119, 66), (164, 144, 87), (192, 174, 118)]
PORE = (66, 46, 28)
SPORES = [(218, 200, 140), (200, 179, 114), (174, 149, 86)]  # A puff, from fresh to nearly gone.

# The spore sacs of each variant, as (x, y, radius). They stay off the border, or they would be on every tile.
SACS = [
    [(24.2, 21.6, 4.1), (26.8, 25.4, 2.4), (20.4, 18.8, 2.2), (6, 20.4, 3.6), (9.6, 22.8, 2.2), (4.4, 24, 1.5),
     (13.6, 5.6, 2.8), (16.6, 7.6, 1.7), (15.6, 27.4, 1.9), (27, 5.4, 1.8)],
    [(10, 14.8, 4.0), (13.8, 17.6, 2.7), (6.2, 16.6, 2.0), (26, 5.6, 2.8), (28.2, 8.4, 1.6), (22.8, 4.4, 1.6),
     (17, 26, 2.8), (19.8, 24, 1.7), (27.4, 20, 2.4), (4.4, 5, 1.7)],
    [(23, 15, 3.8), (26.6, 17.6, 2.6), (6.4, 8, 2.8), (9.4, 10.2, 1.8), (4.6, 11.4, 1.4), (20.6, 21.6, 1.9),
     (11.4, 25.8, 3.0), (8.4, 23.8, 1.8), (27, 5.6, 2.2)],
    [(15.4, 17, 4.1), (19, 19.6, 2.6), (14.8, 21.4, 2.1), (26.2, 25.8, 3.0), (23.4, 27.8, 1.6), (5.4, 18, 2.6),
     (25, 6.4, 2.6), (22.4, 8.4, 1.6), (4.8, 4.8, 1.8), (11, 27.4, 1.6)],
]
PUFF_STEP = 2  # Frames between the puffs of one variant and the next, so that a whole wall doesn't puff at once.

RIPE = 2.9  # Sacs of at least this radius have a pore, and puff once per loop. A puff has to stay inside the tile.
BREATH = {0: -0.6, 1: -0.45, 2: -0.3, 3: -0.15, 7: 0.25, 8: 0.45}  # Change of a ripe sac's radius by frames since its puff.
PITS = [(-0.45, 0.3), (0.45, 0.1), (0.05, 0.55)]  # Dimples of a ripe sac, in radii.
PUCKER = [(0, 0), (1, 0)]  # The pixels of a closed pore, from its middle.
TEAR = [  # The pixels of an open one, by frames since the puff.
    [(-1, 0), (0, 0), (1, 0), (0, 1), (1, 1)],
    [(0, 0), (1, 0), (0, 1)],
    [(0, 0), (1, 0)],
]
PUFF = [0.6, 0.7, 0.65, 0.6, 0.45, 0.3]  # How dense a puff is, by frames since it left the pore.
RISE = 1.3  # Pixels a puff rises per frame.
REINFORCED_DELAY = 0.15  # Seconds per frame. Spores drift slower than the plain wall writhes.

RIM = 3.4  # Pixels of bone along a side without a neighbour, the outline included.
TOOTH = 8  # Pixels of side per tooth of the rim. Has to divide the tile.
# How far each tooth of a side reaches in from the rim, by variant. The veined wall has the first.
TEETH = [[4.0, 2.0, 4.8, 2.8], [2.6, 4.4, 2.2, 4.6], [4.6, 3.0, 2.0, 4.2], [3.2, 4.8, 3.6, 2.0]]

# The plain wall's colours, from shadow to light: those of the sprite it redraws, with a few darker and lighter ones.
MEAT = [(66, 56, 31), (78, 66, 36), (90, 76, 42), (101, 84, 46), (115, 95, 53), (127, 106, 60), (139, 118, 68), (149, 127, 74)]
OLIVE = [(82, 72, 38), (97, 87, 43), (110, 99, 48), (122, 110, 54), (135, 122, 62)]  # Where the flesh is tinged with green.
RAW = [(92, 58, 26), (118, 70, 26), (138, 84, 33)]  # The flecks in the folds.
GROWTH = [(84, 69, 56), (116, 97, 81), (138, 118, 99), (156, 135, 114), (173, 151, 129), (187, 166, 143)]
# Along a side without a neighbour the plain wall stands up from the floor: a cap that catches the light along its top and
# left, a dimmer one along its right, and along its bottom the face of the wall, seen from the front.
WALL_OUTLINE = (32, 27, 13)
CAP = {"top": [(170, 153, 94), (150, 134, 80), (130, 116, 68)], "left": [(158, 142, 86), (140, 126, 74), (122, 110, 63)],
       "right": [(120, 106, 61), (108, 96, 54), (94, 84, 47)]}  # Each from the outline inwards.
LEDGE = (160, 144, 88)  # The edge of the cap over the face.
CAP_WIDTH = 4  # Pixels from a side to the flesh, the outline included.
FACE = 8  # The same along the bottom, where the face and its ledge are.
FACE_LIGHT = [0.42, 0.52, 0.62, 0.66, 0.64, 0.46]  # How bright the flesh of the face is, from the floor up.
NICKS = (5, 15, 16, 26)  # Where along a side the cap is notched.
GREEN = (-0.14, 0.05, -0.04)  # How the red, green and blue of the flesh change where it lies deepest.
GRAIN_SOURCE = Path(__file__).with_name("flood_wall_grain.png")
GRAIN_STRENGTH = 0.75  # How much of the old speckle shows in the plain wall, from 0 to 1.

# The muscles of the plain wall, as (x, y, half the length, half the width, degrees). The first ones cross the border of
# the tile and are the same in every variant.
SHARED_MUSCLES = [(0.5, 1.5, 5.8, 3.2, -35), (-1, 9.5, 5.6, 3.2, 30), (1.5, 17.5, 5.8, 3.2, -20), (-0.5, 25, 5.4, 3.2, 55),
                  (9, 0.8, 5.4, 3.0, 60), (16.6, -1.2, 5.6, 3.2, -25), (24.8, 1.2, 5.4, 3.0, 40)]
MUSCLES = [
    [(7.5, 6.5, 4.9, 2.5, 40), (12.5, 12.5, 6, 2.8, -25), (16.5, 6.5, 5.2, 2.7, 15), (24.5, 8, 5.2, 3.2, -50),
     (22, 15.5, 5.8, 2.8, 25), (8, 19.5, 5.2, 2.7, 65), (14.5, 20.5, 4.7, 2.7, -35), (26.5, 20.5, 4.5, 2.5, -60),
     (20.5, 25.5, 5.2, 2.7, -20), (11.5, 27, 5.2, 2.5, 20), (5.5, 13.5, 2.9, 1.9, 0)],
    [(8, 8, 6, 2.8, -30), (15.5, 8, 4.7, 2.7, 55), (22.5, 7, 5.4, 2.7, -15), (25, 14, 4.5, 2.8, 40),
     (16.5, 15.5, 5.6, 3, -20), (8.5, 15, 4, 2.5, 30), (10.5, 22, 5.6, 2.8, -45), (19, 22.5, 5.2, 2.7, 50),
     (25.5, 23, 5.2, 2.7, -35), (14, 27.5, 4.5, 2.1, 0)],
    [(6.5, 7.5, 4.3, 2.5, -60), (13, 7, 5.6, 2.8, 20), (21, 8.5, 5.4, 3, -40), (26, 13, 4, 2.5, 70),
     (10, 14.5, 5.4, 2.8, -15), (18.5, 16.5, 4.9, 2.8, 35), (8.5, 22, 4.9, 2.8, 30), (16, 24, 5.6, 2.7, -25),
     (24.5, 21.5, 5.6, 2.8, 15), (22.5, 27, 4, 1.9, -10)],
    [(7.5, 7, 5.2, 2.8, 15), (15, 7.5, 4.9, 2.7, -45), (23, 8, 5.8, 2.8, 30), (11, 14.5, 5.6, 2.8, 40),
     (18.5, 14, 4.9, 2.8, -10), (25.5, 16.5, 4.7, 2.7, -55), (8, 21.5, 4.7, 2.7, -20), (15, 22, 5.2, 2.8, 60),
     (22, 23, 5.6, 2.8, -25), (11, 27.5, 4.3, 2.1, 10)],
]
# The knobs of the pale growth on each variant, as (x, y, radius).
KNOBS = [
    [(18.8, 5.8, 2.5), (15.4, 8.8, 2.7), (22.8, 8.6, 3.4), (18.8, 13.2, 2.4), (24, 14.2, 2.8)],
    [(9, 17, 3.2), (13, 14.4, 2.4), (13.2, 19.4, 2.7), (8.4, 21.8, 2.3), (17, 17, 1.7)],
    [(20, 20.2, 2.6), (23.8, 22.4, 2), (20.8, 24.4, 1.5)],
    [],
]

NOTE = " Smoothing states made from it by Tools/_KS14/generate_flood_walls.py of Klovnstation 14."
WALL_NOTE = NOTE.replace("Smoothing states made from it", "Redrawn after it, with its speckle as grain,")


def load_frames(rsi: str, state_name: str) -> tuple:
    """The frames of an RSI state without directions, their delays, and the RSI's meta."""
    folder = TEXTURES / rsi
    meta = json.loads((folder / "meta.json").read_text(encoding="utf-8-sig"))
    state = next(state for state in meta["states"] if state["name"] == state_name)
    delays = state.get("delays", [[1]])[0]
    image = read_png(folder / f"{state_name}.png")
    columns = len(image[0]) // SIZE
    frames = []
    for index in range(len(delays)):
        x, y = index % columns * SIZE, index // columns * SIZE
        frames.append([row[x:x + SIZE] for row in image[y:y + SIZE]])
    return frames, delays, meta


def shade(pixel: tuple, factor: float) -> tuple:
    return tuple(min(255, round(channel * factor)) for channel in pixel[:3]) + (pixel[3],)


def edge_distance(x: int, y: int, corner: tuple, fill: int) -> int:
    """How far a pixel of a corner is from the nearest side without a neighbour, 0 being on it."""
    right, down, side_first = corner
    side = SIZE - 1 - x if right else x
    level = SIZE - 1 - y if down else y
    beside, above = (COUNTER_CLOCKWISE, CLOCKWISE) if side_first else (CLOCKWISE, COUNTER_CLOCKWISE)

    distances = [SIZE]
    if not fill & beside:
        distances.append(side)
    if not fill & above:
        distances.append(level)
    # Both neighbours but not the one between them: only the very corner is bare.
    if fill == COUNTER_CLOCKWISE | CLOCKWISE:
        distances.append(max(side, level))
    return min(distances)


def raised_edge(x: int, y: int, corner: tuple, fill: int, face: int = FACE) -> tuple:
    """Which part of the raised edge a pixel of a corner is on, and how far it is from the floor, 0 being next to it.

    The part is "top", "left", "right" or "face", and "" inside the wall."""
    right, down, side_first = corner
    side = SIZE - 1 - x if right else x
    level = SIZE - 1 - y if down else y
    beside, above = (COUNTER_CLOCKWISE, CLOCKWISE) if side_first else (CLOCKWISE, COUNTER_CLOCKWISE)
    upright, flat = "right" if right else "left", "face" if down else "top"

    found = []
    if not fill & above:
        if down and level < face:
            return (flat, 0 if side == 0 and not fill & beside else level)
        if not down:
            found.append((level, flat))
    if not fill & beside:
        found.append((side, upright))
    # Both neighbours but not the one between them: the edges of the two turn the corner here.
    if fill == COUNTER_CLOCKWISE | CLOCKWISE:
        if down and side == 0 and level == face - 1:
            return flat, level  # The ledge of the face beside it turns up into this side.
        if down and side < CAP_WIDTH and level < face:
            found.append((side, upright))
        elif not down and max(side, level) < CAP_WIDTH:
            found.append((max(side, level), upright if side > level else flat))
    distance, part = min(found, key=lambda entry: entry[0], default=(SIZE, ""))
    return (part, distance) if distance <= CAP_WIDTH else ("", SIZE)


def pick(ramp: list, value: float) -> tuple:
    """The colour of a ramp for a brightness from 0 to 1."""
    return ramp[max(0, min(len(ramp) - 1, int(value * len(ramp))))] + (255,)


def curve(points: list, closed: bool, steps: int = 24) -> list:
    """Samples of (x, y, radius, how far along from 0 to 1) on a Catmull-Rom spline through the points."""
    def point(index: int) -> tuple:
        if not closed:
            return points[max(0, min(len(points) - 1, index))]
        tiles = index // len(points)
        x, y, radius = points[index % len(points)]
        return x + tiles * SIZE, y + tiles * SIZE, radius

    segments = len(points) if closed else len(points) - 1
    samples = []
    for segment in range(segments):
        a, b, c, d = (point(segment + offset) for offset in (-1, 0, 1, 2))
        for step in range(steps):
            t = step / steps
            position = [0.5 * (2 * b[i] + (c[i] - a[i]) * t + (2 * a[i] - 5 * b[i] + 4 * c[i] - d[i]) * t ** 2
                               + (3 * b[i] - a[i] - 3 * c[i] + d[i]) * t ** 3) for i in range(3)]
            samples.append((*position, (segment + t) / segments))
    return samples


def draw_veins(phase: float, lines: list, pulse: float) -> list:
    """For each pixel, None or the brightness of the vein there. The pulse is `phase` of the way along, from 0 to 1.

    The lines are the samples of a curve, and how far ahead of the others the pulse is in it."""
    result = [[None] * SIZE for _ in range(SIZE)]
    heights = [[0.0] * SIZE for _ in range(SIZE)]
    for samples, delay in lines:
        for x, y, radius, along in samples:
            behind = (along + delay - phase) % 1
            beat = max(0.0, 1 - min(behind, 1 - behind) / 0.22)
            radius += pulse * beat * min(1.0, radius / 2)
            for pixel_y in range(math.floor(y - radius), math.ceil(y + radius) + 1):
                for pixel_x in range(math.floor(x - radius), math.ceil(x + radius) + 1):
                    # The vein is round: this is the direction its surface faces.
                    right, down = (pixel_x - x) / radius, (pixel_y - y) / radius
                    if right ** 2 + down ** 2 > 1:
                        continue
                    out = math.sqrt(1 - right ** 2 - down ** 2)
                    row, column = pixel_y % SIZE, pixel_x % SIZE
                    if result[row][column] is None or out * radius > heights[row][column]:
                        heights[row][column] = out * radius
                        light = right * LIGHT[0] + down * LIGHT[1] + out * LIGHT[2]
                        thin = max(0.0, 1 - radius)  # A hair of a vein has no room for a highlight.
                        result[row][column] = light * 0.85 + 0.05 + 0.2 * beat - 0.5 * thin
    return result


def muscle(x: float, y: float) -> float:
    """The brightness of the flesh: fat cords that cross the veins, lit from above. Repeats every tile."""
    turn = 2 * math.pi / SIZE
    warp = 1.1 * math.sin(turn * (x + y) + 1) + 0.7 * math.sin(turn * (2 * x - y) + 3) + 0.4 * math.sin(turn * (x + 3 * y))
    across = (2 * x - 3 * y) / SIZE + warp / (2 * math.pi)
    across -= math.floor(across)
    side = 2 * across - 1  # From -1 to 1 over a cord, 1 being its upper side.
    if abs(side) > 0.9:
        return 0.1
    fibre = (across * 4 + 0.3 * math.sin(turn * 3 * (x - y))) % 1 < 0.3
    return 0.46 + 0.3 * side - 0.26 * side ** 4 - 0.1 * fibre


def draw_veined(tile: list, x: int, y: int, distance: int, variant: int = 0, spores: list | None = None) -> tuple:
    """A pixel of a wall with a rim of bone around what `tile` holds, and spores in the air before it."""
    if distance == 0:
        return OUTLINE + (255,)

    upright = distance in (x, SIZE - 1 - x)
    along = y if upright else x
    from_middle = along % TOOTH - (TOOTH - 1) / 2
    rim = RIM + TEETH[variant][along // TOOTH] * max(0.0, 1 - abs(from_middle) / 3.2)
    if distance < rim:
        lit = distance in (x, y)
        if distance <= 2:
            value = (0.95 if lit else 0.3) if distance == 1 else (0.85 if lit else 0.55)
            if along % TOOTH == TOOTH - 1:
                value -= 0.3  # The seam between two plates of the rim.
        else:
            value = 0.57 - 0.04 * (distance - 2) + (0.14 if from_middle < 0 else -0.14)
        pixel = pick(BONE, value)
    else:
        colours, brightness = tile[y][x]
        if colours in (FLESH, FILM) and distance < rim + 1.3:
            brightness -= 0.25  # In the shadow of the rim.
        pixel = pick(colours, brightness)

    if spores and spores[y][x] is not None:
        colour, density = spores[y][x]
        pixel = tuple(round(old + (new - old) * density) for old, new in zip(pixel, colour)) + (255,)
    return pixel


def flesh_and_veins(veins: list) -> list:
    """For each pixel, the ramp it takes its colour from and its brightness."""
    tile = [[(VEIN, veins[y][x]) for x in range(SIZE)] for y in range(SIZE)]
    for y in range(SIZE):
        for x in range(SIZE):
            if veins[y][x] is None:
                tile[y][x] = FLESH, muscle(x, y) - 0.2 * in_shadow(veins, x, y)
    return tile


def in_shadow(veins: list, x: int, y: int) -> bool:
    return veins[y - 1][x - 1] is not None or veins[y - 1][x] is not None


def film_and_veins(veins: list, variant: int) -> list:
    """Like `flesh_and_veins`, but with a net of fine threads over a dark film between the veins."""
    cells = []
    for index, (x, y) in enumerate(CELLS):
        inside = max(0.0, min(1.0, (min(x, y, SIZE - x, SIZE - y) - 9) / 3))
        cells.append((x + STRAY * inside * (noise(index, variant) - 0.5), y + STRAY * inside * (noise(index, variant + 9) - 0.5)))

    def nearest(x: float, y: float) -> tuple:
        """The cell a pixel is in, and how much further the next one is."""
        turn = 2 * math.pi / SIZE  # A little bent, as straight threads look like masonry.
        x, y = x + 0.9 * math.sin(turn * (3 * y + x) + 1), y + 0.9 * math.sin(turn * (3 * x - y) + 2)
        distances = []
        for index, (cell_x, cell_y) in enumerate(cells):
            across, down = abs(x - cell_x) % SIZE, abs(y - cell_y) % SIZE
            distances.append((math.hypot(min(across, SIZE - across), min(down, SIZE - down)), index))
        first, second = sorted(distances)[:2]
        return first[1], second[0] - first[0]

    threads = [[nearest(x, y)[1] < THREAD for x in range(SIZE)] for y in range(SIZE)]
    tile = [[(LEAF, veins[y][x]) for x in range(SIZE)] for y in range(SIZE)]
    for y in range(SIZE):
        for x in range(SIZE):
            if veins[y][x] is not None:
                continue
            cell, depth = nearest(x, y)
            if threads[y][x]:
                # Threads that run across catch the light.
                tile[y][x] = NET, 0.75 - 0.35 * threads[y - 1][x] - 0.3 * in_shadow(veins, x, y)
            else:
                tile[y][x] = FILM, 0.18 + 0.1 * min(depth, 5) + 0.25 * (noise(cell, 5) - 0.5) - 0.25 * in_shadow(veins, x, y)

    for index, (x, y) in enumerate(cells):
        column, row = round(x), round(y)
        if noise(index, variant + 20) < GRAINS and 2 < x < SIZE - 3 and 2 < y < SIZE - 3 and tile[row][column][0] is FILM:
            for a, b, value in ((0, 0, 0.8), (1, 0, 0.55), (0, 1, 0.45), (1, 1, 0.2)):
                if tile[row + b][column + a][0] is FILM:
                    tile[row + b][column + a] = SAC, value
    return tile


def noise(x: int, y: int) -> float:
    """A number from 0 to 1 that looks random, but is always the same for the same pixel."""
    value = (x * 374761393 + y * 668265263) & 0xFFFFFFFF
    value = ((value ^ (value >> 13)) * 1274126177) & 0xFFFFFFFF
    return ((value ^ (value >> 16)) & 0xFFFF) / 0xFFFF


def around(x: float, y: float, reach: float) -> list:
    """The pixels within a square around a point, which may lie outside the tile."""
    return [(pixel_x, pixel_y) for pixel_y in range(math.floor(y - reach), math.ceil(y + reach) + 1)
            for pixel_x in range(math.floor(x - reach), math.ceil(x + reach) + 1)]


def draw_sacs(tile: list, sacs: list, frame: int, frames: int) -> None:
    """Draws the sacs over a tile of flesh and veins."""
    radii, ages = [], []
    for index, (_, _, radius) in enumerate(sacs):
        age = (frame - index * 4 - 1) % frames  # Frames since this sac's puff.
        if radius >= RIPE:
            radius += BREATH.get(age, 0)
        elif radius > 1.7:
            radius += 0.2 * math.sin(2 * math.pi * (frame / frames + index * 0.29))
        radii.append(radius)
        ages.append(age)

    # Which sac is in front at each pixel, and where on it that is. They are balls, so where two meet there is a crease.
    front = [[None] * SIZE for _ in range(SIZE)]
    for index, (x, y, _) in enumerate(sacs):
        radius = radii[index]
        for pixel_x, pixel_y in around(x, y, radius + 2):
            row, column = pixel_y % SIZE, pixel_x % SIZE
            right, down = (pixel_x - x) / radius, (pixel_y - y) / radius
            edge = right ** 2 + down ** 2
            if edge <= 1:
                height = math.sqrt(1 - edge) * radius
                if front[row][column] is None or height > front[row][column][0]:
                    front[row][column] = height, index, right, down
            elif math.hypot(pixel_x - 1 - x, pixel_y - 1.4 - y) < radius:
                tile[row][column] = FILM, 0  # In the shadow of the sac.

    for y in range(SIZE):
        for x in range(SIZE):
            if front[y][x] is None:
                continue
            height, index, right, down = front[y][x]
            radius = radii[index]
            light = right * LIGHT[0] + down * LIGHT[1] + height / radius * LIGHT[2]
            value = light * 0.8 + 0.07 - 0.15 * (radius < 1.7)
            beside = [front[(y + b) % SIZE][(x + a) % SIZE] for a, b in ((-1, 0), (0, -1), (1, 0), (0, 1))]
            if any(other and other[1] != index and other[0] > height for other in beside):
                value -= 0.4  # In a crease between two sacs.
            elif math.hypot(right, down) > 1 - 1 / radius and light < 0.4:
                value = 0
            tile[y][x] = SAC, value

    for index, (x, y, radius) in enumerate(sacs):
        if radius < RIPE:
            continue
        for right, down in PITS[index % 2:]:
            row, column = round(y + down * radius) % SIZE, round(x + right * radius) % SIZE
            colours, value = tile[row][column]
            if colours is SAC:
                tile[row][column] = SAC, value - 0.18

        # The pore: a faint pucker that tears open for the puff. A round, dark hole would make an eye of the sac.
        pore_x, pore_y = pore(sacs[index])
        torn = ages[index] < len(TEAR)
        for a, b in TEAR[ages[index]] if torn else PUCKER:
            tile[(pore_y + b) % SIZE][(pore_x + a) % SIZE] = ([PORE], 0) if torn else (SAC, 0.2)


def pore(sac: tuple) -> tuple:
    x, y, radius = sac
    return round(x - radius * 0.15), round(y - radius * 0.35)


def draw_spores(sacs: list, frame: int, frames: int) -> list:
    """For each pixel, None or the colour of the spores in the air there and how dense they are."""
    result = [[None] * SIZE for _ in range(SIZE)]
    for index, sac in enumerate(sacs):
        age = (frame - index * 4 - 1) % frames
        if sac[2] < RIPE or age >= len(PUFF):
            continue
        x, y = pore(sac)
        x, y = x + 0.5 + 0.5 * math.sin(age + index), y - 1.2 - age * RISE
        radius = 1.1 + 0.5 * age
        colour = SPORES[age // 2]
        puff = []
        for pixel_x, pixel_y in around(x, y, radius + 1):
            edge = ((pixel_x - x) ** 2 + (pixel_y - y) ** 2) / radius ** 2
            edge += 0.45 * (noise(pixel_x + 3 * index, pixel_y + age) - 0.5)
            if edge < 1:
                puff.append((pixel_x, pixel_y, PUFF[age] * (1 if edge < 0.45 else 0.6)))
        for spore in range(3 if age else 0):  # A few that stray from the puff.
            angle = 2.1 * spore + index
            puff.append((round(x + math.cos(angle) * (radius + 0.8)), round(y + math.sin(angle) * (radius + 0.5)),
                         min(1, PUFF[age] + 0.15)))
        for pixel_x, pixel_y, density in puff:
            row, column = pixel_y % SIZE, pixel_x % SIZE
            if result[row][column] is None or density > result[row][column][1]:
                result[row][column] = colour, density
    return result


def veined_painter(frame: int, frames: int):
    lines = [(curve(TRUNK, closed=True), 0.0)]
    lines += [(curve(points, closed=False), 0.2 * index) for index, points in enumerate(BRANCHES)]
    tile = flesh_and_veins(draw_veins(frame / frames, lines, PULSE))
    return lambda x, y, distance: draw_veined(tile, x, y, distance)


def reinforced_painter(frame: int, frames: int, variant: int):
    # The pulse is at all crossings at once and takes a loop to get from one to the next, so it carries on across tiles.
    lines = [([(x, y, radius, 0.0) for x, y, radius, _ in curve(points, closed=False)], 0.0) for points in CROSSINGS]
    lines += [(curve(points, closed=False), 0.0) for points in ROUTES[variant]]
    tile = film_and_veins(draw_veins(frame / frames, lines, PULSE / 2), variant)
    sac_frame = frame + PUFF_STEP * variant
    draw_sacs(tile, SACS[variant], sac_frame, frames)
    spores = draw_spores(SACS[variant], sac_frame, frames)
    return lambda x, y, distance: draw_veined(tile, x, y, distance, variant, spores)


def ripple(x: float, y: float) -> tuple:
    """A point moved a little, so that muscles drawn there have uneven outlines. Repeats every tile."""
    turn = 2 * math.pi / SIZE
    return (x + 0.9 * math.sin(turn * (x + 2 * y) + 1) + 0.5 * math.sin(turn * (5 * y - 2 * x) + 2),
            y + 0.9 * math.sin(turn * (2 * x - y) + 4) + 0.5 * math.sin(turn * (5 * x + 3 * y)))


def bulges(x: float, y: float, muscles: list) -> list:
    """The muscles under a point, highest first, as (height, along, across), the last two from -1 to 1 over the muscle."""
    x, y = ripple(x, y)
    found = []
    for middle_x, middle_y, length, width, degrees in muscles:
        cos, sin = math.cos(math.radians(degrees)), math.sin(math.radians(degrees))
        right = (x - middle_x + HALF) % SIZE - HALF
        down = (y - middle_y + HALF) % SIZE - HALF
        along, across = (right * cos + down * sin) / length, (down * cos - right * sin) / width
        if along ** 2 + across ** 2 < 1:
            found.append((width * math.sqrt(1 - along ** 2 - across ** 2), along, across))
    return sorted(found, reverse=True)


def flesh_height(x: float, y: float, muscles: list) -> float:
    """How far the flesh stands out, with the muscles run together where they meet."""
    return sum(bulge[0] ** 3 for bulge in bulges(x, y, muscles)) ** (1 / 3)


def draw_flesh(x: int, y: int, muscles: list) -> tuple:
    """The colours and brightness of a pixel of the plain wall's flesh, and how deep it lies, from 0 to 1."""
    height = flesh_height(x, y, muscles)
    right = flesh_height(x + 0.6, y, muscles) - flesh_height(x - 0.6, y, muscles)
    down = flesh_height(x, y + 0.6, muscles) - flesh_height(x, y - 0.6, muscles)
    light = (1.26 * LIGHT[2] - right * LIGHT[0] - down * LIGHT[1]) / math.sqrt(right ** 2 + down ** 2 + 1.6)
    value = 0.14 + 0.62 * light + 0.075 * height + 0.06 * (noise(x, y) - 0.5)
    under = bulges(x, y, muscles)
    if under:
        top, along, across = under[0]
        if top > 1.2 and (across * 2.2 + 0.3 * math.sin(3 * along)) % 1 < 0.28:
            value -= 0.09  # Between two fibres.

    turn = 2 * math.pi / SIZE
    tinge = (math.sin(turn * (3 * x + y) + 0.7) + math.sin(turn * (x - 4 * y) + 2) + math.sin(turn * (4 * x + 3 * y) + 4))
    depth = max(0.0, min(1.0, (2.4 - height) / 1.6))
    if 0.6 < height < 2.3 and tinge > 0.3 and value < 0.6:
        return RAW, 0.15 + 1.1 * value, depth
    value -= 0.11 * max(0.0, 1.7 - height)  # The hollows between muscles.
    return (OLIVE if tinge < -1 and value > 0.35 else MEAT), value, depth


def load_grain() -> list:
    """For each pixel, how far the old speckle's red, green and blue there are from its average.

    The old sprite's frame and pale growth are no part of the speckle, so other parts of it are copied over them."""
    image = read_png(GRAIN_SOURCE)

    def speckle(x: int, y: int) -> bool:
        red, _, blue = image[y][x][:3]
        return min(x, y, SIZE - 1 - x, SIZE - 1 - y) > 2 and blue < 0.62 * red

    # The growth has a shadow around it.
    usable = [[speckle(x, y) and all(speckle(x + a, y + b) or min(x + a, y + b, SIZE - 1 - x - a, SIZE - 1 - y - b) <= 2
                                     for a, b in ((-1, 0), (0, -1), (1, 0), (0, 1))) for x in range(SIZE)]
              for y in range(SIZE)]
    shifts = [(0, 0), (13, 17), (-11, 14), (17, -12), (7, 23), (-19, -9), (5, -15), (23, 5)]

    def take(x: int, y: int) -> tuple:
        return next(image[(y + b) % SIZE][(x + a) % SIZE][:3] for a, b in shifts if usable[(y + b) % SIZE][(x + a) % SIZE])

    pixels = [[take(x, y) for x in range(SIZE)] for y in range(SIZE)]
    mean = [sum(pixel[i] for row in pixels for pixel in row) / SIZE ** 2 for i in range(3)]
    return [[tuple(pixel[i] / mean[i] - 1 for i in range(3)) for pixel in row] for row in pixels]


def add_grain(colour: tuple, grain: tuple) -> tuple:
    """Multiplies a colour by the speckle, without changing how bright the wall is on the whole."""
    return tuple(min(255, max(0, round(channel * (1 + GRAIN_STRENGTH * grain[i])))) for i, channel in enumerate(colour))


def wall_painter(variant: int):
    muscles = SHARED_MUSCLES + MUSCLES[variant]
    tile = [[draw_flesh(x, y, muscles) for x in range(SIZE)] for y in range(SIZE)]
    grain = load_grain()
    heights = [[0.0] * SIZE for _ in range(SIZE)]
    for y in range(SIZE):
        for x in range(SIZE):
            # The growth throws a shadow down and to the right.
            if any(math.hypot(x - knob_x - 1, y - knob_y - 1.2) < radius + 0.6 for knob_x, knob_y, radius in KNOBS[variant]):
                tile[y][x] = MEAT, min(0.2, tile[y][x][1]), 1.0
            for knob_x, knob_y, radius in KNOBS[variant]:
                right, down = (x - knob_x) / radius, (y - knob_y) / radius
                if right ** 2 + down ** 2 >= 1:
                    continue
                out = math.sqrt(1 - right ** 2 - down ** 2)
                if out * radius > heights[y][x]:
                    heights[y][x] = out * radius
                    tile[y][x] = GROWTH, 0.15 + 0.8 * (right * LIGHT[0] + down * LIGHT[1] + out * LIGHT[2]), 0.0

    def flesh(x: int, y: int) -> tuple:
        colours, value, depth = tile[y][x]
        colour = pick(colours, value)
        if colours is GROWTH:
            return colour
        green = tuple(min(255, round(channel * (1 + depth * change))) for channel, change in zip(colour, GREEN))
        return add_grain(green, grain[y][x]) + (255,)

    def draw(x: int, y: int, edge: tuple) -> tuple:
        part, distance = edge
        if distance == 0:
            return WALL_OUTLINE + (255,)
        if part == "face":
            if distance > len(FACE_LIGHT):
                return add_grain(LEDGE, grain[y][x]) + (255,)
            # The flesh hangs down the face in folds.
            return shade(flesh(x, y), FACE_LIGHT[distance - 1] * (0.7 if x % 8 in (2, 3) else 1))
        if part and distance < CAP_WIDTH:
            along = x if part == "top" else y
            colour = add_grain(CAP[part][distance - 1], grain[y][x]) + (255,)
            return shade(colour, 0.75) if along in NICKS else colour
        if part and distance == CAP_WIDTH:
            return shade(flesh(x, y), 0.55)  # The groove under the cap.
        return flesh(x, y)

    return draw


def check_borders(variants: list, measure=edge_distance) -> None:
    """Fails if a pixel along the border of a tile inside a wall is not the same in every variant, in every frame."""
    border = [(x, y) for y in range(SIZE) for x in range(SIZE) if min(x, y, SIZE - 1 - x, SIZE - 1 - y) == 0]
    for index, painters in enumerate(zip(*variants)):
        for x, y in border:
            inside = measure(x, y, CORNERS[0], 7)
            if len({draw(x, y, inside) for draw in painters}) > 1:
                raise ValueError(f"The variants differ at {x}, {y} in frame {index}, so they would not join up.")


def cloud(membrane: list) -> list:
    """The membrane with its holes closed, a denser film and darker veins."""
    film = [pixel for row in membrane for pixel in row if 0 < pixel[3] < 255]
    average = tuple(sum(pixel[i] for pixel in film) // len(film) for i in range(3)) if film else (128, 112, 90)
    result = []
    for y, row in enumerate(membrane):
        line = []
        for x, pixel in enumerate(row):
            if pixel[3] == 255:
                line.append(shade(pixel, 0.85))
            else:
                # A faint slanting sheen, that carries on across tiles.
                gleam = (x + y) % SIZE in (6, 7, 8, 11)
                line.append(tuple(min(255, value + 50 * gleam) for value in average) + (120 if gleam else 95,))
        result.append(line)
    return result


def compose(draw, fill: int, corner_index: int, measure) -> list:
    """One direction of a smoothing state: a tile that is empty but for one corner."""
    corner = CORNERS[corner_index]
    right, down, _ = corner
    return [[draw(x, y, measure(x, y, corner, fill)) if (x >= HALF, y >= HALF) == (right, down) else (0, 0, 0, 0)
             for x in range(SIZE)] for y in range(SIZE)]


def pack(frames: list) -> list:
    """Frames laid out in rows, in a sheet about as wide as it is high."""
    columns = next(count for count in range(1, len(frames) + 1) if count * count >= len(frames))
    empty = [[(0, 0, 0, 0)] * SIZE for _ in range(SIZE)]
    sheet = []
    for start in range(0, len(frames), columns):
        row = frames[start:start + columns]
        row += [empty] * (columns - len(row))
        sheet += [sum((frame[y] for frame in row), []) for y in range(SIZE)]
    return sheet


def write_rsi(folder: Path, base: str, variants: list, delays: list, meta: dict, measure=edge_distance) -> None:
    """Writes the smoothing states and the icon state. `variants` has the frames of each.

    `measure` is what tells a painter how near a side without a neighbour a pixel is."""
    check_borders(variants, measure)
    folder.mkdir(parents=True, exist_ok=True)

    def state(name: str, directions: int) -> dict:
        entry = {"name": name}
        if directions > 1:
            entry["directions"] = directions
        if len(delays) > 1:
            entry["delays"] = [delays] * directions
        return entry

    frames = []
    for draw in variants[0]:
        corners = [compose(draw, 0, index, measure) for index in range(4)]
        frames.append([[max((corner[y][x] for corner in corners), key=lambda pixel: pixel[3])
                        for x in range(SIZE)] for y in range(SIZE)])
    write_png(folder / f"{base}.png", pack(frames))

    states = [state(base, 1)]
    for suffix, painters in zip(VARIANTS, variants):
        for fill in range(8):
            name = f"{base}{suffix}{fill}"
            write_png(folder / f"{name}.png", pack([compose(draw, fill, index, measure) for index in range(4) for draw in painters]))
            states.append(state(name, 4))

    meta = {**meta, "states": states}
    (folder / "meta.json").write_text(json.dumps(meta, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--out", type=Path, default=TEXTURES, help="folder to write the RSIs to")
    out = parser.parse_args().out

    wall_meta = json.loads((TEXTURES / "wall.rsi/meta.json").read_text(encoding="utf-8-sig"))
    (membrane,), _, membrane_meta = load_frames("membrane.rsi", "membrane")
    wall_copyright = wall_meta["copyright"].removesuffix(WALL_NOTE)
    wall_meta["copyright"] = wall_copyright + WALL_NOTE

    walls = [[wall_painter(variant)] for variant in range(len(VARIANTS))]
    reinforced = [[reinforced_painter(index, FRAMES, variant) for index in range(FRAMES)] for variant in range(len(VARIANTS))]
    veined = [[veined_painter(index, FRAMES) for index in range(FRAMES)]]

    pane = cloud(membrane)
    flesh = wall_painter(KNOBS.index([]))  # The variant without growth, so that no knob is cut off by the pane.

    def draw_window(x, y, edge):
        distance = edge[1]
        if distance == FRAME - 1:
            return shade(flesh(x, y, ("", SIZE)), 0.6)
        return flesh(x, y, edge) if distance < FRAME else pane[y][x]

    write_rsi(out / "wall.rsi", "wall", walls, [1], wall_meta, raised_edge)
    redrawn_note = NOTE.replace("Smoothing states made from it", "Redrawn in its colours")
    redrawn_meta = {**wall_meta, "copyright": wall_copyright + redrawn_note}
    write_rsi(out / "reinforced_wall.rsi", "wall", reinforced, [REINFORCED_DELAY] * FRAMES, redrawn_meta)
    write_rsi(VEINED_FLESH if out == TEXTURES else out / VEINED_FLESH.name, "wall", veined, [VEINED_DELAY] * FRAMES, redrawn_meta)
    window_meta = {**membrane_meta, "copyright": f"{membrane_meta['copyright']}. Framed with the Flood wall: {wall_copyright}.{NOTE}"}
    write_rsi(out / "window.rsi", "window", [[draw_window]], [1], window_meta, partial(raised_edge, face=FRAME))


if __name__ == "__main__":
    main()
