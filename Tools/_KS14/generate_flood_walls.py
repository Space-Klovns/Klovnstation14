"""Draws the Flood's smoothing walls and windows, from its plain wall and membrane.

Reads the `wall` state of `Resources/Textures/_KS14/Flood/wall.rsi` and the `membrane` state of `membrane.rsi`. Writes:

- `wall.rsi`: the smoothing states, next to the `wall` state, which is left as it is. The variants move, shrink or
  leave out the pale growth on the wall.
- `reinforced_wall.rsi`: spore sacs that swell and puff, on dark flesh under veins that branch like a leaf's, clasped by
  a toothed rim of bone. Drawn from scratch, with the wall's frame count but a slower loop.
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
import shutil
from pathlib import Path

from generate_flood_fire import TEXTURES, read_png, write_png

VEINED_FLESH = TEXTURES.parent / "Structures/Walls/veined_flesh.rsi"

SIZE = 32
HALF = SIZE // 2
BORDER = 2  # Pixels of outline around the plain wall.
FRAME = 4  # Pixels of flesh around a window, the outline included.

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

# The reinforced wall is drawn like the veined one, but for these. Its veins are a midrib and the ribs that leave it to
# either side, with a fine net between them.
LEAF = [(50, 38, 20), (76, 59, 28), (100, 80, 37), (125, 102, 49), (152, 129, 70)]
NET = (118, 97, 52)
MIDRIB = [(0, 7, 1.8), (7, 10.8, 1.6), (13, 18.5, 2.0), (22, 26.5, 1.9)]
RIBS = [
    [(7, 10.8, 1.2), (13, 11.4, 1.0), (20, 10, 0.8), (26, 8.7, 0.6)],
    [(22, 26.5, 1.2), (28, 27, 1.0), (34, 25.4, 0.8), (40, 23.2, 0.6)],
    [(13, 18.5, 1.2), (14.2, 25, 1.0), (13, 32, 0.8), (12.6, 38, 0.6)],
    [(2.5, 8.2, 1.1), (3.6, 15, 0.9), (2.4, 21, 0.75), (1.9, 26, 0.6)],
]
# The middles of the cells between the threads of the net.
CELLS = [(2, 1), (9, 3), (16, 2), (23, 4), (29, 1), (5, 8), (13, 9), (20, 7), (27, 11), (1, 14), (9, 17), (16, 15), (22, 13),
         (30, 18), (6, 23), (12, 24), (19, 19), (25, 18), (27, 24), (3, 28), (10, 30), (20, 26), (31, 25)]

SAC = [(54, 40, 24), (86, 71, 38), (113, 95, 50), (139, 119, 66), (164, 144, 87), (192, 174, 118)]
PORE = (44, 28, 20)
SPORES = [(218, 200, 140), (200, 179, 114), (174, 149, 86)]  # A puff, from fresh to nearly gone.

# The spore sacs, as (x, y, radius). Those that reach over the border of the tile are in every variant.
SACS = [(18.2, 1.4, 4.1), (22.6, 4.6, 2.7), (6.6, 2.6, 2.8), (30.4, 13.8, 2.9), (30.8, 30.4, 2.2)]
INNER_SACS = [
    [(21, 16.4, 4.6), (25.8, 20.2, 3.3), (25, 13.6, 2.2), (8, 22.4, 4.0), (6.4, 26.6, 2.1)],
    [(22.6, 17.6, 4.3), (18.8, 15.2, 2.8), (26.6, 21.2, 2.4), (8.8, 24, 3.7), (7, 19.6, 2.5), (5.8, 26.4, 1.8)],
    [(24, 18.6, 3.9), (19.8, 15.8, 3.4), (24.2, 13.8, 1.9), (7.4, 21.6, 3.2), (9, 25.4, 2.5)],
    [(20.6, 16, 3.8), (25, 18.6, 3.6), (22.4, 20.8, 2.0), (8.4, 23.4, 4.3), (6.4, 18.8, 1.9)],
]
SHIFTS = [(0, 0), (2.4, -1.8), (-2.2, 1.6), (1.2, 2.4)]  # How far the middle of a variant is moved, veins and flesh alike.

RIPE = 2.8  # Inner sacs of at least this radius have a pore, and puff once per loop. A puff has to stay inside the tile.
BREATH = {0: -0.6, 1: -0.45, 2: -0.3, 3: -0.15, 7: 0.25, 8: 0.45}  # Change of a ripe sac's radius by frames since its puff.
PITS = [(-0.45, 0.25), (0.4, -0.3), (0.1, 0.45)]  # Dimples of a ripe sac, in radii.
PUCKER = [(-1, 1), (0, 0)]  # The pixels of a closed pore, from its middle.
TEAR = [  # The pixels of an open one, by frames since the puff.
    [(-2, 1), (-1, 1), (-1, 0), (0, 0), (1, 0), (1, -1)],
    [(-1, 1), (-1, 0), (0, 0), (1, -1)],
    [(-1, 1), (0, 0), (1, -1)],
]
PUFF = [0.85, 0.8, 0.7, 0.6, 0.45, 0.3]  # How dense a puff is, by frames since it left the pore.
RISE = 1.3  # Pixels a puff rises per frame.
REINFORCED_DELAY = 0.15  # Seconds per frame. Spores drift slower than the plain wall writhes.

RIM = 3.4  # Pixels of bone along a side without a neighbour, the outline included.
TOOTH = 8  # Pixels of side per tooth of the rim. Has to divide the tile.
# How far each tooth of a side reaches in from the rim, by variant. The veined wall has the first.
TEETH = [[4.0, 2.0, 4.8, 2.8], [2.6, 4.4, 2.2, 4.6], [4.6, 3.0, 2.0, 4.2], [3.2, 4.8, 3.6, 2.0]]

# The pale growth on the plain wall, by variant: its columns and rows to keep, whether to mirror it, and where to move it.
GROWTHS = [
    ((0, 31), (0, 31), False, (0, 0)),
    ((0, 31), (0, 31), True, (1, 10)),
    ((19, 31), (11, 31), False, (-4, -4)),
    None,
]
GROWTH_BLUE = 70  # Only the growth has colours with this much blue or more.

NOTE = " Smoothing states made from it by Tools/_KS14/generate_flood_walls.py of Klovnstation 14."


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


def seamless(frame: list) -> list:
    """The frame with its outline replaced by a reflection of what is inside it."""
    def inside(value: int) -> int:
        if value < BORDER:
            return 2 * BORDER - 1 - value
        last = SIZE - 1 - BORDER
        return 2 * last + 1 - value if value > last else value

    return [[frame[inside(y)][inside(x)] for x in range(SIZE)] for y in range(SIZE)]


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


def draw_wall(frame: list, body: list, x: int, y: int, distance: int) -> tuple:
    if distance >= BORDER:
        return body[y][x]
    # The outline of the plain wall: from where it is drawn, or its corner's colours where it is not.
    return frame[distance][distance] if min(x, y, SIZE - 1 - x, SIZE - 1 - y) != distance else frame[y][x]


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


def moved(x: float, y: float, variant: int) -> tuple:
    """Where a variant has what the first one has at a point: elsewhere in its middle, the same place near its border."""
    amount = 1.0
    for value in (x % SIZE, y % SIZE):
        inside = max(0.0, min(1.0, (min(value, SIZE - value) - 6) / 7))
        amount *= inside * inside * (3 - 2 * inside)
    return x + SHIFTS[variant][0] * amount, y + SHIFTS[variant][1] * amount


def draw_veins(phase: float, trunk: list, branches: list, pulse: float, variant: int = 0) -> list:
    """For each pixel, None or the brightness of the vein there. The pulse is `phase` of the way along, from 0 to 1."""
    lines = [(curve(trunk, closed=True), 0.0)]
    lines += [(curve(points, closed=False), 0.2 * index) for index, points in enumerate(branches)]
    result = [[None] * SIZE for _ in range(SIZE)]
    heights = [[0.0] * SIZE for _ in range(SIZE)]
    for samples, delay in lines:
        for x, y, radius, along in samples:
            behind = (along + delay - phase) % 1
            beat = max(0.0, 1 - min(behind, 1 - behind) / 0.22)
            x, y = moved(x, y, variant)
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
        if colours is FLESH and distance < rim + 1.3:
            brightness -= 0.25  # In the shadow of the rim.
        pixel = pick(colours, brightness)

    if spores and spores[y][x] is not None:
        colour, density = spores[y][x]
        pixel = tuple(round(old + (new - old) * density) for old, new in zip(pixel, colour)) + (255,)
    return pixel


def flesh_and_veins(veins: list, ramp: list, variant: int = 0) -> list:
    """For each pixel, the ramp it takes its colour from and its brightness."""
    tile = [[(ramp, veins[y][x]) for x in range(SIZE)] for y in range(SIZE)]
    for y in range(SIZE):
        for x in range(SIZE):
            if veins[y][x] is None:
                shadow = veins[y - 1][x - 1] is not None or veins[y - 1][x] is not None
                tile[y][x] = FLESH, muscle(*moved(x, y, variant)) - 0.2 * shadow
    return tile


def draw_net(tile: list, variant: int) -> None:
    """Draws the fine threads between the ribs, over the flesh only."""
    cells = [moved(x, y, variant) for x, y in CELLS]

    def nearest(x: int, y: int) -> int:
        def distance(index: int) -> float:
            across, down = abs(x - cells[index][0]) % SIZE, abs(y - cells[index][1]) % SIZE
            return min(across, SIZE - across) ** 2 + min(down, SIZE - down) ** 2
        return min(range(len(cells)), key=distance)

    for y in range(SIZE):
        for x in range(SIZE):
            here = nearest(x, y)
            if tile[y][x][0] is FLESH and (here > nearest(x + 1, y) or here > nearest(x, y + 1) or here > nearest(x - 1, y)):
                tile[y][x] = [NET], 0


def noise(x: int, y: int) -> float:
    """A number from 0 to 1 that looks random, but is always the same for the same pixel."""
    value = (x * 374761393 + y * 668265263) & 0xFFFFFFFF
    value = ((value ^ (value >> 13)) * 1274126177) & 0xFFFFFFFF
    return ((value ^ (value >> 16)) & 0xFFFF) / 0xFFFF


def around(x: float, y: float, reach: float) -> list:
    """The pixels within a square around a point, which may lie outside the tile."""
    return [(pixel_x, pixel_y) for pixel_y in range(math.floor(y - reach), math.ceil(y + reach) + 1)
            for pixel_x in range(math.floor(x - reach), math.ceil(x + reach) + 1)]


def is_ripe(index: int, radius: float) -> bool:
    return index >= len(SACS) and radius >= RIPE


def draw_sacs(tile: list, sacs: list, frame: int, frames: int) -> None:
    """Draws the sacs over a tile of flesh and veins."""
    radii, ages = [], []
    for index, (_, _, radius) in enumerate(sacs):
        age = (frame - index * 4 - 1) % frames  # Frames since this sac's puff.
        if is_ripe(index, radius):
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
                tile[row][column] = FLESH, 0  # In the shadow of the sac.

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
        if not is_ripe(index, radius):
            continue
        for right, down in PITS[index % 2:]:
            row, column = round(y + down * radius) % SIZE, round(x + right * radius) % SIZE
            colours, value = tile[row][column]
            if colours is SAC:
                tile[row][column] = SAC, value - 0.33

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
        if not is_ripe(index, sac[2]) or age >= len(PUFF):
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
    tile = flesh_and_veins(draw_veins(frame / frames, TRUNK, BRANCHES, PULSE), VEIN)
    return lambda x, y, distance: draw_veined(tile, x, y, distance)


def reinforced_painter(frame: int, frames: int, variant: int):
    tile = flesh_and_veins(draw_veins(frame / frames, MIDRIB, RIBS, PULSE / 2, variant), LEAF, variant)
    draw_net(tile, variant)
    sacs = SACS + INNER_SACS[variant]
    draw_sacs(tile, sacs, frame, frames)
    spores = draw_spores(sacs, frame, frames)
    return lambda x, y, distance: draw_veined(tile, x, y, distance, variant, spores)


def vary_wall(frame: list, variant: int) -> list:
    """A frame of the plain wall with its growth moved, and the flesh in its middle a little as well."""
    if variant == 0:
        return frame
    growth = {(x, y): pixel for y, row in enumerate(frame) for x, pixel in enumerate(row) if pixel[2] >= GROWTH_BLUE}
    # Flesh from further left goes where the growth was.
    bare = [[frame[y][x - 13] if (x, y) in growth else frame[y][x] for x in range(SIZE)] for y in range(SIZE)]
    result = []
    for y in range(SIZE):
        sources = [moved(x, y, variant) for x in range(SIZE)]
        result.append([bare[round(source_y)][round(source_x)] for source_x, source_y in sources])
    if GROWTHS[variant]:
        columns, rows, mirror, (right, down) = GROWTHS[variant]
        for (x, y), pixel in growth.items():
            if columns[0] <= x <= columns[1] and rows[0] <= y <= rows[1]:
                result[y + down][(SIZE - 1 - x if mirror else x) + right] = pixel
    return result


def check_borders(variants: list) -> None:
    """Fails if a pixel along the border of a tile inside a wall is not the same in every variant, in every frame."""
    border = [(x, y) for y in range(SIZE) for x in range(SIZE) if min(x, y, SIZE - 1 - x, SIZE - 1 - y) == 0]
    for index, painters in enumerate(zip(*variants)):
        for x, y in border:
            if len({draw(x, y, SIZE) for draw in painters}) > 1:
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


def compose(draw, fill: int, corner_index: int) -> list:
    """One direction of a smoothing state: a tile that is empty but for one corner."""
    corner = CORNERS[corner_index]
    right, down, _ = corner
    return [[draw(x, y, edge_distance(x, y, corner, fill)) if (x >= HALF, y >= HALF) == (right, down) else (0, 0, 0, 0)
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


def write_rsi(folder: Path, base: str, variants: list, delays: list, meta: dict, icon: bool) -> None:
    """Writes the smoothing states, and the icon state unless the RSI has its own. `variants` has the frames of each."""
    check_borders(variants)
    folder.mkdir(parents=True, exist_ok=True)

    def state(name: str, directions: int) -> dict:
        entry = {"name": name}
        if directions > 1:
            entry["directions"] = directions
        if len(delays) > 1:
            entry["delays"] = [delays] * directions
        return entry

    if icon:
        frames = []
        for draw in variants[0]:
            corners = [compose(draw, 0, index) for index in range(4)]
            frames.append([[max((corner[y][x] for corner in corners), key=lambda pixel: pixel[3])
                            for x in range(SIZE)] for y in range(SIZE)])
        write_png(folder / f"{base}.png", pack(frames))

    states = [state(base, 1)]
    for suffix, painters in zip(VARIANTS, variants):
        for fill in range(8):
            name = f"{base}{suffix}{fill}"
            write_png(folder / f"{name}.png", pack([compose(draw, fill, index) for index in range(4) for draw in painters]))
            states.append(state(name, 4))

    meta = {**meta, "states": states}
    (folder / "meta.json").write_text(json.dumps(meta, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--out", type=Path, default=TEXTURES, help="folder to write the RSIs to")
    out = parser.parse_args().out

    wall_frames, delays, wall_meta = load_frames("wall.rsi", "wall")
    (membrane,), _, membrane_meta = load_frames("membrane.rsi", "membrane")
    wall_copyright = wall_meta["copyright"].removesuffix(NOTE)
    wall_meta["copyright"] = wall_copyright + NOTE

    def wall_painter(frame: list):
        body = seamless(frame)
        return lambda x, y, distance: draw_wall(frame, body, x, y, distance)

    frames = len(wall_frames)
    walls = [[wall_painter(vary_wall(frame, variant)) for frame in wall_frames] for variant in range(len(VARIANTS))]
    reinforced = [[reinforced_painter(index, frames, variant) for index in range(frames)] for variant in range(len(VARIANTS))]
    veined = [[veined_painter(index, frames) for index in range(frames)]]

    flesh, pane = wall_frames[0], cloud(membrane)
    flesh_body = seamless(flesh)

    def draw_window(x, y, distance):
        if distance < BORDER:
            return draw_wall(flesh, flesh_body, x, y, distance)
        if distance == FRAME - 1:
            return shade(flesh_body[y][x], 0.6)
        return flesh_body[y][x] if distance < FRAME else pane[y][x]

    if out != TEXTURES:
        (out / "wall.rsi").mkdir(parents=True, exist_ok=True)
        shutil.copy(TEXTURES / "wall.rsi/wall.png", out / "wall.rsi/wall.png")
    write_rsi(out / "wall.rsi", "wall", walls, delays, wall_meta, icon=False)
    redrawn_note = NOTE.replace("Smoothing states made from it", "Redrawn in its colours")
    redrawn_meta = {**wall_meta, "copyright": wall_copyright + redrawn_note}
    write_rsi(out / "reinforced_wall.rsi", "wall", reinforced, [REINFORCED_DELAY] * frames, redrawn_meta, icon=True)
    write_rsi(VEINED_FLESH if out == TEXTURES else out / VEINED_FLESH.name, "wall", veined, delays, redrawn_meta, icon=True)
    window_meta = {**membrane_meta, "copyright": f"{membrane_meta['copyright']}. Framed with the Flood wall: {wall_copyright}.{NOTE}"}
    write_rsi(out / "window.rsi", "window", [[draw_window]], [1], window_meta, icon=True)


if __name__ == "__main__":
    main()
