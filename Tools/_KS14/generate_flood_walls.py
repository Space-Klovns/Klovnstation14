"""Draws the Flood's smoothing walls and windows, from its plain wall and membrane.

Reads the `wall` state of `Resources/Textures/_KS14/Flood/wall.rsi` and the `membrane` state of `membrane.rsi`. Writes:

- `wall.rsi`: the smoothing states `wall0` to `wall7`, next to the `wall` state, which is left as it is.
- `reinforced_wall.rsi`: dark cords of muscle under branching veins that pulse, clasped by a toothed rim of bone.
  Drawn from scratch in the wall's colours, with the wall's frame count and timing.
- `window.rsi`: the membrane, clouded over and framed in the wall's flesh.

Each RSI has an icon state (an unconnected tile) and the eight states `IconSmooth` picks from in its `Corners` mode,
whose numbers add up which neighbours a corner has: 1 counter-clockwise, 2 diagonal, 4 clockwise. Each of the four
directions of a state holds one corner of the tile. 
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

SIZE = 32
HALF = SIZE // 2
BORDER = 2  # Pixels of outline around the plain wall.
FRAME = 4  # Pixels of flesh around a window, the outline included.

COUNTER_CLOCKWISE, DIAGONAL, CLOCKWISE = 1, 2, 4

# The corners in the order of an RSI's directions (south, north, east, west), as (x side, y side): 1 is right or down.
# The last value is whether the neighbour to the side, and not the one above or below, is counter-clockwise.
CORNERS = [(1, 1, True), (0, 0, True), (1, 0, False), (0, 1, False)]

# The reinforced wall's colours, from shadow to light.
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
SWELL = 0.55  # How much wider a thick vein is, in pixels, where the pulse passes.
LIGHT = (-0.5, -0.62, 0.6)  # Towards the light: up and to the left, out of the wall.

RIM = 3.4  # Pixels of bone along a side without a neighbour, the outline included.
TOOTH = 8  # Pixels of side per tooth of the rim. Has to divide the tile.
TEETH = [4.0, 2.0, 4.8, 2.8]  # How far each tooth of a side reaches in from the rim.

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


def draw_veins(phase: float) -> list:
    """For each pixel, None or the brightness of the vein there. The pulse is `phase` of the way along, from 0 to 1."""
    lines = [(curve(TRUNK, closed=True), 0.0)]
    lines += [(curve(points, closed=False), 0.2 * index) for index, points in enumerate(BRANCHES)]
    result = [[None] * SIZE for _ in range(SIZE)]
    heights = [[0.0] * SIZE for _ in range(SIZE)]
    for samples, delay in lines:
        for x, y, radius, along in samples:
            behind = (along + delay - phase) % 1
            beat = max(0.0, 1 - min(behind, 1 - behind) / 0.22)
            radius += SWELL * beat * min(1.0, radius / 2)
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


def muscle(x: int, y: int) -> float:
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


def draw_reinforced(veins: list, x: int, y: int, distance: int) -> tuple:
    if distance == 0:
        return OUTLINE + (255,)

    upright = distance in (x, SIZE - 1 - x)
    along = y if upright else x
    from_middle = along % TOOTH - (TOOTH - 1) / 2
    rim = RIM + TEETH[along // TOOTH % len(TEETH)] * max(0.0, 1 - abs(from_middle) / 3.2)
    if distance < rim:
        lit = distance in (x, y)
        if distance <= 2:
            value = (0.95 if lit else 0.3) if distance == 1 else (0.85 if lit else 0.55)
            if along % TOOTH == TOOTH - 1:
                value -= 0.3  # The seam between two plates of the rim.
        else:
            value = 0.57 - 0.04 * (distance - 2) + (0.14 if from_middle < 0 else -0.14)
        return pick(BONE, value)

    if veins[y][x] is not None:
        return pick(VEIN, veins[y][x])

    value = muscle(x, y)
    if veins[y - 1][x - 1] is not None or veins[y - 1][x] is not None:
        value -= 0.2  # In the shadow of a vein.
    if distance < rim + 1.3:
        value -= 0.25  # In the shadow of the rim.
    return pick(FLESH, value)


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


def write_rsi(folder: Path, base: str, painters: list, delays: list, meta: dict, icon: bool) -> None:
    """Writes the smoothing states, and the icon state unless the RSI has its own."""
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
        for draw in painters:
            corners = [compose(draw, 0, index) for index in range(4)]
            frames.append([[max((corner[y][x] for corner in corners), key=lambda pixel: pixel[3])
                            for x in range(SIZE)] for y in range(SIZE)])
        write_png(folder / f"{base}.png", pack(frames))

    states = [state(base, 1)]
    for fill in range(8):
        write_png(folder / f"{base}{fill}.png",
                  pack([compose(draw, fill, index) for index in range(4) for draw in painters]))
        states.append(state(f"{base}{fill}", 4))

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

    walls, reinforced = [], []
    for index, frame in enumerate(wall_frames):
        body = seamless(frame)
        walls.append(lambda x, y, distance, frame=frame, body=body: draw_wall(frame, body, x, y, distance))
        veins = draw_veins(index / len(wall_frames))
        reinforced.append(lambda x, y, distance, veins=veins: draw_reinforced(veins, x, y, distance))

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
    reinforced_note = NOTE.replace("Smoothing states made from it", "Redrawn in its colours")
    reinforced_meta = {**wall_meta, "copyright": wall_copyright + reinforced_note}
    write_rsi(out / "reinforced_wall.rsi", "wall", reinforced, delays, reinforced_meta, icon=True)
    window_meta = {**membrane_meta, "copyright": f"{membrane_meta['copyright']}. Framed with the Flood wall: {wall_copyright}.{NOTE}"}
    write_rsi(out / "window.rsi", "window", [draw_window], [1], window_meta, icon=True)


if __name__ == "__main__":
    main()
