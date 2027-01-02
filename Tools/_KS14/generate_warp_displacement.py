"""Draws `warp.rsi`, two looping displacement maps that pull a 32x32 sprite out of shape.

`torn` splits it down the middle, the halves sliding against each other, and sways it, with a strip knocked
sideways now and then: wrong at a glance, but whoever it is can still be told. `convulse` shakes it to pieces.
Both have a single direction, which serves every way the sprite faces.

A pixel's red and green say where it is read from, as an offset from 128 in sprite pixels: red to the right,
green below. The output is seeded, so running it again gives the same pixels. Uses only the standard library.

Usage:
    python Tools/_KS14/generate_warp_displacement.py                 # rewrite the committed RSI
    python Tools/_KS14/generate_warp_displacement.py --out /tmp/warp # write elsewhere, to compare first
"""

import argparse
import json
import math
import random
from pathlib import Path
from typing import Callable, NamedTuple

from generate_flood_fire import write_png

RSI = Path(__file__).resolve().parents[2] / "Resources/Textures/_KS14/Effects/Displacement/warp.rsi"

SIZE = 32
COLUMNS = 4
NEUTRAL = 128
SEED = 14


class Strip(NamedTuple):
    """Rows knocked sideways together."""
    top: int
    height: int
    shift: int


class State(NamedTuple):
    name: str
    frames: int
    delay: float
    draw: Callable


def strips_shift(strips: list, y: int) -> int:
    return sum(strip.shift for strip in strips if strip.top <= y < strip.top + strip.height)


def draw_torn(frame: int, frames: int, rng: random.Random) -> Callable:
    phase = 2 * math.pi * frame / frames
    slide = 3 + math.sin(phase)
    strips = []
    if frame % 4 == 3:
        strips.append(Strip(rng.randrange(3, 24), rng.randrange(3, 6), rng.choice((-5, 5))))

    def offset(x: int, y: int) -> tuple:
        sway = 2 * math.sin(2 * math.pi * y / 18 + phase)
        return sway + strips_shift(strips, y), slide if x < SIZE // 2 else -slide

    return offset


def draw_convulse(frame: int, frames: int, rng: random.Random) -> Callable:
    strips = [Strip(rng.randrange(0, 28), rng.randrange(3, 8), rng.randrange(-7, 8)) for _ in range(5)]
    slide = rng.choice((-1, 1)) * rng.uniform(2, 5)
    phase = rng.uniform(0, 2 * math.pi)

    def offset(x: int, y: int) -> tuple:
        sway = 3 * math.sin(2 * math.pi * y / 9 + phase)
        return sway + strips_shift(strips, y), (slide if x < SIZE // 2 else -slide) + 2 * math.sin(x + phase)

    return offset


STATES = (
    State("torn", 16, 0.12, draw_torn),
    State("convulse", 12, 0.06, draw_convulse),
)


def encode(value: float) -> int:
    return NEUTRAL + max(-127, min(127, round(value)))


def render(state: State) -> list:
    rng = random.Random(f"{SEED}-{state.name}")
    rows = -(-state.frames // COLUMNS)
    image = [[(NEUTRAL, NEUTRAL, NEUTRAL, 0)] * (COLUMNS * SIZE) for _ in range(rows * SIZE)]

    for frame in range(state.frames):
        offset = state.draw(frame, state.frames, rng)
        left, top = frame % COLUMNS * SIZE, frame // COLUMNS * SIZE
        for y in range(SIZE):
            for x in range(SIZE):
                right, below = offset(x, y)
                image[top + y][left + x] = (encode(right), encode(below), NEUTRAL, 255)

    return image


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--out", type=Path, default=RSI)
    out = parser.parse_args().out
    out.mkdir(parents=True, exist_ok=True)

    for state in STATES:
        write_png(out / f"{state.name}.png", render(state))

    meta = {
        "version": 1,
        "license": "CC-BY-SA-3.0",
        "copyright": "Made for Klovnstation 14 with Tools/_KS14/generate_warp_displacement.py",
        "size": {"x": SIZE, "y": SIZE},
        "load": {"srgb": False},
        "states": [{"name": state.name, "delays": [[state.delay] * state.frames]} for state in STATES],
    }
    (out / "meta.json").write_text(json.dumps(meta, indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    main()
