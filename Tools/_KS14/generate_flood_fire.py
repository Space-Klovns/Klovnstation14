"""Draws the Flood's on-fire sprites: `onfire.rsi` and `onfire_juggernaut.rsi`.

Each mob's flames are shaped to its own body sprite, which is read from the other RSIs under
`Resources/Textures/_KS14/Flood`. Every mob gets a `_small` and a `_big` state in four directions, and those
that leave a burning corpse also get `_dead_small` and `_dead_big`. The game shows the `_big` states above the
`fireStackAlternateState` of the mob's `FireVisuals`. All states are 20 looping frames, in the palette of
tgstation's `onfire.dmi`.

The output is seeded, so the same body sprites give the same pixels. Changing a body sprite changes its flames,
and both RSIs (`meta.json` included) are deleted and written again. Uses only the standard library.

A new mob needs an entry in `MOBS`: its body RSI and states, and the ellipses `(x, y, radius x, radius y)`, in
body sprite pixels, that the small flames sprout from. Append it, as an entry's position seeds its flames.

Usage:
    python Tools/_KS14/generate_flood_fire.py                 # rewrite the committed RSIs
    python Tools/_KS14/generate_flood_fire.py --out /tmp/fire # write elsewhere, to compare first
"""

import argparse
import json
import math
import random
import shutil
import struct
import zlib
from pathlib import Path
from typing import NamedTuple

TEXTURES = Path(__file__).resolve().parents[2] / "Resources/Textures/_KS14/Flood"

FRAMES = 20
DELAY = 0.08

COPYRIGHT = (
    "Fire drawn for the Klovnstation 14 Flood in the style of, and with the palette of, tgstation's onfire.dmi, "
    "https://github.com/tgstation/tgstation/blob/0ec110a053794a0eb272449009da4225a4da9148/icons/mob/effects/onfire.dmi. "
    "Shaped to the Flood sprites by HaloSpaceStation13 contributors (Cael_Aislinn, X0-11, Kendel Vendettie, "
    "lambsie11, YourPalHolidays, BDpuffy420), from "
    "https://github.com/HaloSpaceStation/HaloSpaceStation13/tree/bbb7a8406c16e818e081e049e96afd0e6576016e"
)

# Heat threshold to colour, cold to hot, sampled from the tg reference.
RAMP = [
    (0.10, (200, 58, 30, 70)), (0.16, (226, 74, 32, 130)), (0.21, (250, 94, 37, 255)), (0.25, (251, 109, 42, 255)),
    (0.30, (251, 125, 51, 255)), (0.35, (251, 143, 61, 255)), (0.41, (251, 165, 72, 255)),
    (0.49, (251, 183, 82, 255)), (0.60, (255, 229, 93, 255)), (0.67, (255, 255, 119, 255)),
    (0.76, (255, 255, 152, 255)), (0.87, (255, 255, 208, 255)), (0.96, (255, 255, 255, 255)),
]

CLEAR = (0, 0, 0, 0)


class Mob(NamedTuple):
    name: str
    body_rsi: str
    alive_state: str
    size: float  # Base half-width of a flame tongue, in pixels.
    rise: float  # Pixels a tongue climbs per frame.
    density: float  # Tongues alive per body pixel in the big fire.
    south: list  # Small fire ellipses facing south; mirrored for north.
    east: list  # Small fire ellipses facing east; mirrored for west.
    dead_state: str | None = None  # None: leaves no burning corpse.
    corpse: list | None = None  # Small fire ellipses on the corpse.


class Sheet(NamedTuple):
    rsi: str
    width: int
    height: int
    mobs: list


SHEETS = [
    Sheet("onfire.rsi", 48, 48, [
        Mob("combat", "combat", "combat", 1.7, 1, 0.155,
            [(15, 9, 7, 5), (9, 19, 3, 5), (24, 22, 4, 5), (13, 27, 4, 3)],
            [(16, 11, 6, 4), (20, 19, 3, 5), (13, 27, 4, 4)],
            "combat_dead", [(5, 16, 3, 3), (13, 11, 4, 3), (20, 18, 4, 5)]),
        Mob("vanguard", "combat", "vanguard", 1.8, 1, 0.15,
            [(17, 4, 8, 5), (6, 18, 4, 6), (25, 22, 4, 6)],
            [(15, 4, 5, 5), (18, 14, 5, 5), (15, 27, 6, 4)],
            "vanguard_dead", [(3, 12, 3, 4), (15, 13, 4, 4), (21, 20, 4, 5), (29, 14, 3, 3)]),
        Mob("carrier", "carrier", "static", 1.8, 1, 0.15,
            [(16, 5, 8, 5), (6, 16, 4, 5), (26, 16, 4, 5), (16, 27, 4, 3)],
            [(13, 5, 9, 5), (22, 22, 4, 4), (14, 26, 3, 4)]),
        Mob("infector", "infector", "static", 1.35, 0.8, 0.17,
            [(15, 22, 6, 4)],
            [(15, 22, 6, 4)]),
        Mob("constructor", "constructor", "alive", 1.7, 1, 0.155,
            [(15, 6, 7, 5), (20, 17, 4, 3), (8, 25, 3, 4), (23, 25, 3, 4)],
            [(15, 5, 7, 4), (9, 15, 4, 4), (20, 25, 4, 4)],
            "dead", [(3, 21, 4, 3), (15, 9, 3, 3), (24, 13, 4, 5), (20, 19, 3, 3)]),
        Mob("overseer", "overseer", "alive", 1.8, 1, 0.15,
            [(15, 6, 7, 5), (4, 17, 4, 4), (24, 20, 4, 6), (11, 27, 4, 4)],
            [(17, 6, 8, 4), (11, 17, 4, 5), (18, 27, 4, 4)],
            "dead", [(4, 16, 4, 3), (14, 11, 4, 4), (25, 12, 4, 4), (17, 21, 4, 3)]),
    ]),
    Sheet("onfire_juggernaut.rsi", 85, 90, [
        Mob("juggernaut", "juggernaut", "movement_state", 2.3, 1.4, 0.11,
            [(38, 12, 14, 9), (11, 30, 6, 12), (62, 30, 8, 8), (28, 55, 6, 8), (48, 48, 6, 8)],
            [(45, 10, 14, 8), (47, 45, 8, 10), (70, 45, 8, 8), (38, 62, 7, 6)],
            "death_state", [(28, 5, 10, 5), (12, 24, 8, 5), (14, 47, 9, 6), (58, 33, 11, 10),
                            (37, 60, 10, 5), (50, 18, 8, 4)]),
    ]),
]


def read_png(path: Path) -> list:
    """Rows of RGBA tuples. Handles the non-interlaced colour types the body sprites use."""
    data = path.read_bytes()
    offset, compressed, palette, transparency = 8, b"", None, b""

    while offset < len(data):
        length, = struct.unpack(">I", data[offset:offset + 4])
        kind = data[offset + 4:offset + 8]
        chunk = data[offset + 8:offset + 8 + length]
        offset += 12 + length

        if kind == b"IHDR":
            width, height, depth, colour_type = struct.unpack(">IIBB", chunk[:10])
        elif kind == b"PLTE":
            palette = [tuple(chunk[i:i + 3]) for i in range(0, length, 3)]
        elif kind == b"tRNS":
            transparency = chunk
        elif kind == b"IDAT":
            compressed += chunk

    raw = zlib.decompress(compressed)
    channels = {0: 1, 2: 3, 3: 1, 4: 2, 6: 4}[colour_type]
    stride = (width * channels * depth + 7) // 8
    step = max(1, channels * depth // 8)
    previous = bytearray(stride)
    image = []

    for y in range(height):
        start = y * (stride + 1)
        method = raw[start]
        row = bytearray(raw[start + 1:start + 1 + stride])

        for x in range(stride):
            left = row[x - step] if x >= step else 0
            up = previous[x]
            corner = previous[x - step] if x >= step else 0
            if method == 4:
                guess = left + up - corner
                predicted = min((left, up, corner), key=lambda value: abs(guess - value))
            else:
                predicted = (0, left, up, (left + up) // 2)[method]
            row[x] = (row[x] + predicted) & 255

        previous = row

        if depth < 8:
            mask = (1 << depth) - 1
            samples = [(row[i * depth // 8] >> (8 - depth - i * depth % 8)) & mask for i in range(width * channels)]
            if colour_type != 3:
                samples = [value * 255 // mask for value in samples]
        else:
            samples = row[::2] if depth == 16 else row

        pixels = []
        for x in range(width):
            pixel = tuple(samples[x * channels:(x + 1) * channels])
            if colour_type == 3:
                index = pixel[0]
                pixel = palette[index] + (transparency[index] if index < len(transparency) else 255,)
            elif colour_type == 0:
                pixel = pixel * 3 + (255,)
            elif colour_type == 4:
                pixel = pixel[:1] * 3 + pixel[1:]
            elif colour_type == 2:
                pixel = pixel + (255,)
            pixels.append(pixel)
        image.append(pixels)

    return image


def write_png(path: Path, image: list) -> None:
    def chunk(kind: bytes, payload: bytes) -> bytes:
        return struct.pack(">I", len(payload)) + kind + payload + struct.pack(">I", zlib.crc32(kind + payload))

    header = struct.pack(">IIBBBBB", len(image[0]), len(image), 8, 6, 0, 0, 0)
    raw = b"".join(b"\0" + b"".join(bytes(pixel) for pixel in row) for row in image)
    path.write_bytes(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", header)
                     + chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b""))


def load_state(rsi: Path, state_name: str) -> list:
    """The first frame of each direction of an RSI state."""
    meta = json.loads((rsi / "meta.json").read_text(encoding="utf-8-sig"))
    width, height = meta["size"]["x"], meta["size"]["y"]
    state = next(state for state in meta["states"] if state["name"] == state_name)
    image = read_png(rsi / f"{state_name}.png")
    columns = len(image[0]) // width
    directions = state.get("directions", 1)
    delays = state.get("delays") or [[1]] * directions

    frames, index = [], 0
    for direction in range(directions):
        x, y = index % columns * width, index // columns * height
        frames.append([row[x:x + width] for row in image[y:y + height]])
        index += len(delays[direction])

    return frames


def body_mask(body: list, width: int, height: int) -> set:
    """The solid pixels of a body sprite, centred in a frame of the fire's size."""
    offset_x, offset_y = (width - len(body[0])) // 2, (height - len(body)) // 2
    return {(x + offset_x, y + offset_y)
            for y, row in enumerate(body) for x, pixel in enumerate(row) if pixel[3] > 100}


def depth_map(mask: set) -> dict:
    """How many layers in from the outline every mask pixel is."""
    depths, remaining, depth = {}, set(mask), 1
    while remaining:
        edge = {(x, y) for x, y in remaining
                if any((x + dx, y + dy) not in remaining for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)))}
        depths.update(dict.fromkeys(edge, depth))
        remaining -= edge
        depth += 1
    return depths


def heat_colour(heat: float) -> tuple:
    colour = CLEAR
    for threshold, candidate in RAMP:
        if heat >= threshold:
            colour = candidate
    return colour


def render(mask: set, width: int, height: int, seed: int, density: float, size: float, rise: float,
           zones: list | None = None) -> list:
    """One direction's looped flame tongues. Without zones they sprout from the whole body."""
    rng = random.Random(seed)
    depths = depth_map(mask)
    sources = sorted(mask)
    if zones:
        sources = [(x, y) for x, y in sources
                   if any(((x - zx) / rx) ** 2 + ((y - zy) / ry) ** 2 <= 1 for zx, zy, rx, ry in zones)]

    # Best-candidate sampling keeps tongues evenly spread in space and time instead of clumping into a blob.
    average_life = 10
    count = max(6, round(len(sources) * density * FRAMES / average_life))
    tongues, taken = [], []
    for _ in range(count):
        best = None
        for _ in range(7):
            point = rng.choice(sources)
            born = rng.randrange(FRAMES)
            spread = min((((point[0] - x) ** 2 + (point[1] - y) ** 2) ** .5
                          + 1.1 * min((born - other) % FRAMES, (other - born) % FRAMES)
                          for x, y, other in taken), default=99)
            spread *= 1.12 if depths[point] <= 2 else .92
            if best is None or spread > best[0]:
                best = (spread, point, born)

        _, point, born = best
        taken.append((*point, born))
        # The order of these draws is part of the seed.
        tongues.append((
            point[0] + rng.uniform(-.3, .3),
            point[1] + rng.uniform(.5, 2.5),
            born,
            rng.randint(8, 12),  # life
            rng.uniform(.75, 1.2) * rise,
            size * (rng.uniform(.75, 1.2) if size < 2 else rng.uniform(.4, 1.3)),
            rng.uniform(.85, 1.12),  # heat
            rng.uniform(0, 6.28),  # sway phase
            rng.uniform(.3, .9),  # sway
        ))

    frames = []
    for frame in range(FRAMES):
        field = [[0.0] * width for _ in range(height)]
        for x0, y0, born, life, climb, radius, heat, phase, sway in tongues:
            age = (frame - born) % FRAMES
            if age >= life:
                continue

            progress = age / life
            grow = min(1, .55 + progress * 2.2) * (1 - progress ** 2.2 * .75)
            centre_x = x0 + sway * math.sin(phase + age * .55) * (.3 + progress)
            centre_y = y0 - climb * age * (.6 + .6 * progress)
            hot = heat * (1.12 - .95 * progress ** 1.35)
            half_width = max(.55, radius * grow)
            tip = half_width * 2.3

            for y in range(int(centre_y - tip - 1), int(centre_y + half_width + 2)):
                if not 0 <= y < height:
                    continue

                for x in range(int(centre_x - half_width - 1), int(centre_x + half_width + 2)):
                    if not 0 <= x < width:
                        continue

                    above = centre_y - y
                    lick = .7 * math.sin(phase * 3 + above * 1.3 - age * .9) if size >= 2 else 0
                    bend = .35 * math.sin(phase + age * .55 + above * .6) if above > 0 else 0
                    across = abs(x - centre_x - lick - bend)
                    along = above / tip if above > 0 else -above / half_width
                    if along >= 1:
                        continue

                    spread = across / (half_width * (1 - along) ** .75 + .2)
                    if spread >= 1.05:
                        continue

                    field[y][x] = max(field[y][x], hot * (1 - .55 * spread * spread - .38 * along))

        image = [[CLEAR] * width for _ in range(height)]
        for y in range(height):
            for x in range(width):
                heat = field[y][x]
                if not heat:
                    continue

                # Flicker grain, keyed on the rising gas so it travels up with the flame.
                grain = random.Random((x * 7349 + (y + frame) % FRAMES * 9151 + seed) % 1000003).random()
                heat *= (.92 + .14 * grain) if size < 2 else (.8 + .32 * grain)
                if (x, y) not in mask:
                    # Off the body only what rose off it survives, quickly cooling.
                    drop = next((i for i in range(1, 9) if (x, y + i) in mask), None)
                    if drop is not None:
                        heat *= max(.45, .95 - .07 * drop)
                    elif (x - 1, y) in mask or (x + 1, y) in mask:
                        heat *= .72
                    else:
                        heat = 0
                elif depths[(x, y)] >= 4:
                    heat -= .12

                image[y][x] = heat_colour(heat)

        frames.append(image)

    return frames


def pack(directions: list, width: int, height: int) -> list:
    """Every direction's frames, in order, in the near-square grid an RSI expects."""
    frames = [frame for direction in directions for frame in direction]
    columns = math.ceil(len(frames) ** .5)
    image = [[CLEAR] * (columns * width) for _ in range(math.ceil(len(frames) / columns) * height)]
    for index, frame in enumerate(frames):
        for y, row in enumerate(frame):
            left = index % columns * width
            image[index // columns * height + y][left:left + width] = row
    return image


def build(sheet: Sheet, out: Path) -> None:
    rsi = out / sheet.rsi
    shutil.rmtree(rsi, ignore_errors=True)
    rsi.mkdir(parents=True)
    width, height = sheet.width, sheet.height
    states = []

    def save(name: str, directions: list) -> None:
        write_png(rsi / f"{name}.png", pack(directions, width, height))
        state = {"name": name}
        if len(directions) > 1:
            state["directions"] = len(directions)
        state["delays"] = [[DELAY] * FRAMES for _ in directions]
        states.append(state)

    for index, mob in enumerate(sheet.mobs):
        body_path = TEXTURES / f"{mob.body_rsi}.rsi"
        bodies = load_state(body_path, mob.alive_state)
        masks = [body_mask(body, width, height) for body in bodies]
        offset_x = (width - len(bodies[0][0])) // 2
        offset_y = (height - len(bodies[0])) // 2

        def place(zones: list, mirrored: bool = False) -> list:
            body_width = len(bodies[0][0])
            return [((body_width - 1 - x if mirrored else x) + offset_x, y + offset_y, rx, ry)
                    for x, y, rx, ry in zones]

        # RSI direction order is south, north, east, west.
        zones = [place(mob.south), place(mob.south, True), place(mob.east), place(mob.east, True)]
        seed = 100 * index

        save(f"{mob.name}_small", [
            render(mask, width, height, seed + i + 50, mob.density * .62, mob.size * .92, mob.rise * .9, zones[i])
            for i, mask in enumerate(masks)])
        save(f"{mob.name}_big", [
            render(mask, width, height, seed + i, mob.density, mob.size, mob.rise)
            for i, mask in enumerate(masks)])

        if mob.dead_state is None:
            continue

        corpse = load_state(body_path, mob.dead_state)[0]
        mask = body_mask(corpse, width, height)
        # Unlike the standing zones, these are shifted by the corpse's own offset.
        corpse_x, corpse_y = (width - len(corpse[0])) // 2, (height - len(corpse)) // 2
        zones = [(x + corpse_x, y + corpse_y, rx, ry) for x, y, rx, ry in mob.corpse]

        save(f"{mob.name}_dead_small", [
            render(mask, width, height, seed + 140, mob.density * .62, mob.size * .92, mob.rise * .9, zones)])
        save(f"{mob.name}_dead_big", [
            render(mask, width, height, seed + 90, mob.density, mob.size, mob.rise * 1.1)])

    meta = {"version": 1, "license": "CC-BY-SA-3.0", "copyright": COPYRIGHT,
            "size": {"x": width, "y": height}, "states": states}
    (rsi / "meta.json").write_text(json.dumps(meta, indent=2), encoding="utf-8")


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--out", type=Path, default=TEXTURES, help="folder to write the two RSIs into")
    arguments = parser.parse_args()

    for sheet in SHEETS:
        build(sheet, arguments.out)
        print(f"wrote {arguments.out / sheet.rsi}")


if __name__ == "__main__":
    main()
