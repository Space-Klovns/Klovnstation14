"""Draws the Flood's smoothing walls and windows, from its plain wall and membrane.

Reads the `wall` state of `Resources/Textures/_KS14/Flood/wall.rsi` and the `membrane` state of `membrane.rsi`. Writes:

- `wall.rsi`: the smoothing states `wall0` to `wall7`, next to the `wall` state, which is left as it is.
- `reinforced_wall.rsi`: the same wall, darker, with a lattice of bone through it.
- `window.rsi`: the membrane, clouded over and framed in the wall's flesh.

Each RSI has an icon state (an unconnected tile) and the eight states `IconSmooth` picks from in its `Corners` mode,
whose numbers add up which neighbours a corner has: 1 counter-clockwise, 2 diagonal, 4 clockwise. Each of the four
directions of a state holds one corner of the tile. The walls keep the animation of the plain wall.

The output is seeded, so the same sources give the same pixels. Uses only the standard library.

Usage:
    python Tools/_KS14/generate_flood_walls.py                  # rewrite the committed RSIs
    python Tools/_KS14/generate_flood_walls.py --out /tmp/walls # write elsewhere, to compare first
"""

import argparse
import json
import random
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

BONE = [(196, 174, 146), (170, 146, 121), (132, 110, 88)]  # Lit edge, middle and shadow, after the wall's polyps.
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


def is_polyp(pixel: tuple) -> bool:
    """Whether a wall pixel belongs to the pale growth, which has far more blue than the flesh."""
    return pixel[2] > 80


def brace(body: list) -> list:
    """The flesh darkened, with bones that cross it from corner to corner, so that they join between tiles."""
    result = [[pixel if is_polyp(pixel) else shade(pixel, 0.72) for pixel in row] for row in body]
    generator = random.Random(14)
    for y in range(SIZE):
        wobble = generator.random() < 0.18
        for start, step in ((y, 1), (SIZE - 1 - y, -1)):
            for offset in range(-2, 3):
                x = start + offset
                if not 0 <= x < SIZE or is_polyp(body[y][x]):
                    continue
                if abs(offset) == 2:
                    result[y][x] = shade(body[y][x], 0.45)
                else:
                    tone = BONE[offset + 1]
                    result[y][x] = shade(tone + (255,), 0.88 if wobble else 1)
    return result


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

    walls, braced = [], []
    for frame in wall_frames:
        body = seamless(frame)
        bones = brace(body)
        walls.append(lambda x, y, distance, frame=frame, body=body: draw_wall(frame, body, x, y, distance))

        def draw_braced(x, y, distance, frame=frame, bones=bones):
            if distance >= BORDER:
                return bones[y][x]
            # The lighter line of the outline is a rim of bone.
            return shade(frame[0][0], 0.7) if distance == 0 else BONE[1] + (255,)

        braced.append(draw_braced)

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
    write_rsi(out / "reinforced_wall.rsi", "wall", braced, delays, wall_meta, icon=True)
    window_meta = {**membrane_meta, "copyright": f"{membrane_meta['copyright']}. Framed with the Flood wall: {wall_copyright}.{NOTE}"}
    write_rsi(out / "window.rsi", "window", [draw_window], [1], window_meta, icon=True)


if __name__ == "__main__":
    main()
