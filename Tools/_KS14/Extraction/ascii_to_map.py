#!/usr/bin/env python3
"""Turn ASCII layouts plus a legend into an SS14 map YAML (format 7), and optionally dungeonRoom prototypes.

Usage (from anywhere; paths in a source file are relative to the repository root):
    python3 ascii_to_map.py                  # every *.ascii next to this script
    python3 ascii_to_map.py ssx04.ascii      # one source

The hub (Resources/Maps/_KsModule/Extraction/hub.yml) is no longer generated: it is a hand-mapped file. The
`@map grid` mode is kept for anyone who wants to rough out another station map.
    python3 ascii_to_map.py --no-check ...   # skip the self-check

Source format (one tile per character, top row first, origin bottom-left; lines starting with ';' are comments):

    @map grid | atlas          grid: one map+grid entity (a station map). atlas: a room atlas (map+grid, no station)
    @output <path>             the map file to write
    @pending <id> ...          prototype ids that other people create; the id check reports them, it doesn't fail
    @legend                    following lines: <char> <tile> [<entity>[@<degrees>] ...]
                               tile is a tile prototype id, '~' for empty space, or '*' for "the block's floor" (atlas)
                               the character '~' in a layout is always empty space
  grid only:
    @name <text>               MetaData name of the root entity
    @station <id>              BecomesStation id
    @ambient <#RRGGBBAA>       MapLight colour
    @layout                    following lines are the layout (placed with its bottom-left tile at 0,0)
  atlas only:
    @atlas <ResPath>           path the dungeonRoom prototypes use for this file
    @rooms <path>              the dungeonRoom prototype file to write
    @roomtag <TagId>           tag put on every room (the tag prototype is emitted too)
    @gap <n>                   empty tiles between rooms in the atlas
    @room <ProtoId> <floor> [tag=<TagId>[,<TagId>...]]
                               one room; following lines are its layout. Size comes from the layout.
                               Rooms are packed in rows by size, so every offset is computed, never typed.
                               tag= replaces @roomtag for this room; every distinct tag gets a Tag prototype.
    @connector <ProtoId> <floor> [tag=...]
                               a connector room for a structural core (KsCoreDunGen): its two doors are fixed.
                               In its layout 'O' marks the edge tile behind the outer door (out of the core) and
                               'I' the edge tile behind the inner door; both are drawn as the room's floor. Emits
                               the dungeonRoom and a ksDungeonConnectorRoom with each door's side and offset.
                               'O' and 'I' are reserved: never in @legend, never in an @room.
    @special <ProtoId> <floor> [tag=...] [fill=none] [turns=0,1,2,3]
                               a special raid room (one a theme asks for by id): its doors are fixed, as a
                               connector's, but there may be several. In its layout 'D' marks each edge tile behind
                               a door (one or more, never a corner), drawn as the room's floor. Emits the
                               dungeonRoom with ksDoors (side and offset on the room as drawn), ksFill with every
                               part off for fill=none, and ksTurns if given. The edge-middles-open check is skipped.
                               'D' is reserved: never in @legend, never in an @room or @connector.

The self-check decodes every chunk of the written map back into tile names and compares it with the layout, compares
the entity list, checks prototype ids against Resources/Prototypes, and (atlas) checks that the middle tile of each
room edge is open and that the four edge middles are connected, since that is where the dungeon puts entrances;
for a connector, that it has one 'O' and one 'I' on different sides, neither on a corner, joined by open tiles;
for a special room, that each 'D' is on an edge, not a corner, and every 'D' is joined to the others by open tiles.
"""
import base64
import math
import re
import struct
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[2]  # Tools/_KS14/Extraction -> repo root
CHUNK = 16
TILE_BYTES = 7  # format 7: int32 tile id, flags, variant, rotation/mirroring
DOOR_MARKS = ("O", "I")  # connector door marks: outer, inner
SPECIAL_MARK = "D"  # special room door mark: any number
ALL_MARKS = DOOR_MARKS + (SPECIAL_MARK,)

# Entities that block walking, for the connectivity check only. Matched against the start of the id.
SOLID_PREFIXES = (
    "Wall", "Table", "Rack", "Crate", "Locker", "Closet", "Computer", "Protolathe", "Autolathe", "CircuitImprinter",
    "Grille", "ReinforcedWindow", "Window", "GeneratorRTG", "Barricade", "filingCabinet", "PottedPlant",
    "KsRaidSellHatch", "KsRaidFenceTrader", "Bed",
)


class Source:
    def __init__(self, path):
        self.path = path
        self.opts = {}
        self.pending = set()
        self.legend = {}  # char -> (tile or None or '*', [(proto, degrees)])
        self.layout = None  # grid: list of strings
        self.rooms = []  # atlas: (id, floor, lines, tags or None, kind: room|connector|special, options)


def parse(path):
    src = Source(path)
    mode = None  # 'legend' | 'layout' | 'room'
    cur = None
    for lineno, raw in enumerate(path.read_text().splitlines(), 1):
        line = raw.rstrip("\n")
        if line.startswith(";"):
            continue
        if line.startswith("@"):
            parts = line.split()
            key = parts[0][1:]
            args = parts[1:]
            mode = None
            if key == "legend":
                mode = "legend"
            elif key == "layout":
                mode = "layout"
                src.layout = []
            elif key in ("room", "connector", "special"):
                mode = "room"
                tags = None
                options = {}
                for extra in args[2:]:
                    name, _, value = extra.partition("=")
                    if name == "tag" and value:
                        tags = value.split(",")
                    elif key == "special" and name == "fill" and value == "none":
                        options["fill"] = "none"
                    elif key == "special" and name == "turns" and value:
                        options["turns"] = [int(t) for t in value.split(",")]
                    else:
                        raise SystemExit(f"{path}:{lineno}: unknown {key} option {extra!r}")
                cur = (args[0], args[1], [], tags, key, options)
                src.rooms.append(cur)
            elif key == "pending":
                src.pending.update(args)
            elif key in ("name", "ambient", "station", "output", "atlas", "rooms", "roomtag", "gap", "map"):
                src.opts[key] = " ".join(args)
            else:
                raise SystemExit(f"{path}:{lineno}: unknown directive {parts[0]}")
            continue
        if not line.strip():
            continue
        if mode == "legend":
            parts = line.split()
            if len(parts) < 2 or len(parts[0]) != 1:
                raise SystemExit(f"{path}:{lineno}: bad legend line {line!r}")
            if parts[0] in ALL_MARKS:
                raise SystemExit(f"{path}:{lineno}: {parts[0]!r} is reserved for room doors")
            ents = []
            for e in parts[2:]:
                name, _, deg = e.partition("@")
                ents.append((name, float(deg) if deg else 0.0))
            tile = parts[1]
            src.legend[parts[0]] = (None if tile == "~" else tile, ents)
        elif mode == "layout":
            src.layout.append(line)
        elif mode == "room":
            cur[2].append(line)
        else:
            raise SystemExit(f"{path}:{lineno}: text outside a block: {line!r}")
    return src


MARKS_OF_KIND = {"room": (), "connector": DOOR_MARKS, "special": (SPECIAL_MARK,)}


def check_rect(name, lines):
    w = {len(l) for l in lines}
    if len(w) != 1:
        raise SystemExit(f"{name}: rows have different widths {sorted(w)}")
    return w.pop(), len(lines)


class Placed:
    """tiles: {(x,y): tile name}; ents: [(proto, x, y, degrees)] in tile coordinates, y up."""

    def __init__(self):
        self.tiles = {}
        self.ents = []

    def put_block(self, name, lines, legend, ox, oy, floor=None, marks=()):
        w, h = check_rect(name, lines)
        for row, text in enumerate(lines):
            y = oy + (h - 1 - row)
            for col, ch in enumerate(text):
                x = ox + col
                if ch == "~":
                    continue
                if ch in ALL_MARKS:
                    if ch not in marks:
                        raise SystemExit(f"{name}: {ch!r} at column {col}, row {row} marks a door, and this room's kind does not use it")
                    self.tiles[(x, y)] = floor
                    continue
                if ch not in legend:
                    raise SystemExit(f"{name}: character {ch!r} at column {col}, row {row} is not in the legend")
                tile, ents = legend[ch]
                if tile == "*":
                    if floor is None:
                        raise SystemExit(f"{name}: legend uses '*' but there is no room floor")
                    tile = floor
                if tile is not None:
                    self.tiles[(x, y)] = tile
                for proto, deg in ents:
                    self.ents.append((proto, x, y, deg))


def tile_ids(placed):
    names = ["Space"] + sorted({t for t in placed.tiles.values() if t != "Space"})
    return {n: i for i, n in enumerate(names)}


def chunk_yaml(placed, ids):
    chunks = {}
    for (x, y), name in placed.tiles.items():
        cx, cy = x // CHUNK, y // CHUNK
        buf = chunks.setdefault((cx, cy), bytearray(CHUNK * CHUNK * TILE_BYTES))  # zeros = Space (id 0)
        i = (y - cy * CHUNK) * CHUNK + (x - cx * CHUNK)
        struct.pack_into("<iBBB", buf, i * TILE_BYTES, ids[name], 0, 0, 0)
    out = []
    for (cx, cy) in sorted(chunks):
        out.append(f"        {cx},{cy}:")
        out.append(f"          ind: {cx},{cy}")
        out.append(f"          tiles: {base64.b64encode(bytes(chunks[(cx, cy)])).decode()}")
        out.append("          version: 7")
    return out


def fmt_rot(deg):
    return repr(math.radians(deg))


def entity_yaml(placed):
    by_proto = {}
    for proto, x, y, deg in placed.ents:
        by_proto.setdefault(proto, []).append((x, y, deg))
    out = []
    uid = 2
    for proto in sorted(by_proto):
        out.append(f"- proto: {proto}")
        out.append("  entities:")
        for x, y, deg in sorted(by_proto[proto]):
            out.append(f"  - uid: {uid}")
            out.append("    components:")
            out.append("    - type: Transform")
            if deg:
                out.append(f"      rot: {fmt_rot(deg)} rad")
            out.append("      parent: 1")
            out.append(f"      pos: {x + 0.5},{y + 0.5}")
            uid += 1
    return out, uid - 2


def header(entity_count):
    return [
        "meta:",
        "  format: 7",
        "  category: Map",
        "  engineVersion: 295.0.1",
        '  forkId: ""',
        '  forkVersion: ""',
        f"  entityCount: {entity_count + 1}",
        "maps:",
        "- 1",
        "grids:",
        "- 1",
        "orphans: []",
        "nullspace: []",
    ]


def write_map(src, placed):
    ids = tile_ids(placed)
    ents, n = entity_yaml(placed)
    lines = header(n)
    lines.append("tilemap:")
    for name, i in ids.items():
        lines.append(f"  {i}: {name}")
    lines += ["entities:", '- proto: ""', "  entities:", "  - uid: 1", "    components:"]
    kind = src.opts["map"]
    if kind == "grid":
        lines += [
            "    - type: MetaData",
            f"      name: {src.opts['name']}",
            "    - type: Transform",
            "    - type: Map",
            "      mapPaused: True",
            "    - type: GridTree",
            "    - type: Broadphase",
            "    - type: OccluderTree",
            "    - type: BecomesStation",
            f"      id: {src.opts['station']}",
        ]
    else:
        lines += ["    - type: MetaData", "    - type: Transform", "    - type: Map",
                  "    - type: Broadphase", "    - type: OccluderTree"]
    lines.append("    - type: MapGrid")
    lines.append("      chunks:")
    lines += chunk_yaml(placed, ids)
    if kind == "grid":
        lines += [
            "    - type: SpreaderGrid",
            "    - type: GridPathfinding",
            "    - type: Gravity",
            "      inherent: True",
            "      gravityShakeSound: !type:SoundPathSpecifier",
            "        path: /Audio/Effects/alert.ogg",
            "      enabled: True",
            "    - type: MapLight",
            f"      ambientLightColor: '{src.opts['ambient']}'",
            "    - type: MapAtmosphere",
            "      space: False",
            "      mixture:",
            "        temperature: 293.15",
            "        volume: 2500",
            "        moles:",
            "          Oxygen: 21.82478",
            "          Nitrogen: 82.10312",
            "        immutable: True",
            "    - type: RadiationGridResistance",
            "    - type: ExplosionAirtightGrid",
        ]
    lines += ents
    out = ROOT / src.opts["output"]
    out.parent.mkdir(parents=True, exist_ok=True)
    out.write_text("\n".join(lines) + "\n")
    return out


def layout_atlas(src):
    """Pack rooms in rows by size. Returns Placed and [(id, (w,h), (ox,oy))]."""
    gap = int(src.opts.get("gap", 2))
    sized = []
    for rid, floor, lines, _, kind, _ in src.rooms:
        w, h = check_rect(rid, lines)
        sized.append((rid, floor, lines, w, h, kind))
    groups = {}
    for r in sized:
        groups.setdefault((r[3], r[4]), []).append(r)
    placed = Placed()
    offsets = []
    oy = 0
    for size in sorted(groups):
        ox = 0
        for rid, floor, lines, w, h, kind in groups[size]:
            placed.put_block(rid, lines, src.legend, ox, oy, floor, MARKS_OF_KIND[kind])
            offsets.append((rid, (w, h), (ox, oy)))
            ox += w + gap
        oy += size[1] + gap
    return placed, offsets


def room_tags(src, rid):
    tags = next(r[3] for r in src.rooms if r[0] == rid)
    return tags if tags is not None else [src.opts["roomtag"]]


def door_marks(rid, lines):
    """{mark: (side, offset)} for a connector's 'O' and 'I', on the room as drawn (y up)."""
    w, h = len(lines[0]), len(lines)
    marks = {}
    for row, text in enumerate(lines):
        for col, ch in enumerate(text):
            if ch not in DOOR_MARKS:
                continue
            if ch in marks:
                raise SystemExit(f"{rid}: more than one {ch!r}")
            y = h - 1 - row
            sides = []
            if y == h - 1:
                sides.append(("North", col))
            if y == 0:
                sides.append(("South", col))
            if col == 0:
                sides.append(("West", y))
            if col == w - 1:
                sides.append(("East", y))
            if len(sides) != 1:
                raise SystemExit(f"{rid}: {ch!r} at column {col}, row {row} must be on exactly one edge, not a corner or inside")
            marks[ch] = (sides[0], (col, y))
    for ch in DOOR_MARKS:
        if ch not in marks:
            raise SystemExit(f"{rid}: no {ch!r}: a connector needs one outer ('O') and one inner ('I') door mark")
    if marks["O"][0][0] == marks["I"][0][0]:
        raise SystemExit(f"{rid}: 'O' and 'I' are on the same side")
    return marks


def special_doors(rid, lines):
    """[((side, offset), (x, y))] for each 'D' of a special room, on the room as drawn (y up)."""
    w, h = len(lines[0]), len(lines)
    doors = []
    for row, text in enumerate(lines):
        for col, ch in enumerate(text):
            if ch != SPECIAL_MARK:
                continue
            y = h - 1 - row
            sides = []
            if y == h - 1:
                sides.append(("North", col))
            if y == 0:
                sides.append(("South", col))
            if col == 0:
                sides.append(("West", y))
            if col == w - 1:
                sides.append(("East", y))
            if len(sides) != 1:
                raise SystemExit(f"{rid}: 'D' at column {col}, row {row} must be on exactly one edge, not a corner or inside")
            doors.append((sides[0], (col, y)))
    if not doors:
        raise SystemExit(f"{rid}: a special room needs at least one 'D' door mark")
    return doors


def special_rules(src, rid):
    """The ksDoors, ksFill and ksTurns lines of a special room's dungeonRoom; none for other rooms."""
    _, _, lines, _, kind, options = next(r for r in src.rooms if r[0] == rid)
    if kind != "special":
        return []
    out = ["  ksDoors:"]
    for (side, offset), _ in special_doors(rid, lines):
        out += [f"  - side: {side}", f"    offset: {offset}"]
    if options.get("fill") == "none":
        out.append("  ksFill:")
        out += [f"    {part}: false" for part in ("npcs", "loot", "lights", "hazards", "points")]
    if "turns" in options:
        out.append("  ksTurns: [ " + ", ".join(str(t) for t in options["turns"]) + " ]")
    return out


def write_rooms(src, offsets):
    default_tag = src.opts["roomtag"]
    lines = [f"# Generated by Tools/_KS14/Extraction/ascii_to_map.py from {src.path.name}. Do not edit by hand.",
             "- type: Tag # Used on DungeonRoom prototypes.",
             f"  id: {default_tag} # Dungeon configs whitelist this atlas's rooms by tag.",
             ""]
    extra_tags = []
    for rid, _, _ in offsets:
        for tag in room_tags(src, rid):
            if tag != default_tag and tag not in extra_tags:
                extra_tags.append(tag)
    for tag in extra_tags:
        lines += ["- type: Tag # Used on DungeonRoom prototypes.", f"  id: {tag}", ""]
    for rid, (w, h), (ox, oy) in offsets:
        lines += ["- type: dungeonRoom", f"  id: {rid}", f"  size: {w},{h}", f"  atlas: {src.opts['atlas']}",
                  f"  offset: {ox},{oy}", "  tags:"]
        lines += [f"  - {tag}" for tag in room_tags(src, rid)]
        lines += special_rules(src, rid)
        lines.append("")
    for rid, floor, room_lines, _, kind, _ in src.rooms:
        if kind != "connector":
            continue
        marks = door_marks(rid, room_lines)
        lines += ["- type: ksDungeonConnectorRoom", f"  id: {rid}", f"  room: {rid}"]
        for key, ch in (("outer", "O"), ("inner", "I")):
            (side, offset), _ = marks[ch]
            lines += [f"  {key}:", f"    side: {side}", f"    offset: {offset}"]
        lines.append("")
    out = ROOT / src.opts["rooms"]
    out.parent.mkdir(parents=True, exist_ok=True)
    out.write_text("\n".join(lines).rstrip("\n") + "\n")
    return out


# ---------------------------------------------------------------- self-check

def read_back(path):
    """Parse our own output: tile names per tile, and (proto, x, y, rot-radians) entities."""
    text = path.read_text()
    head, _, rest = text.partition("entities:\n")
    tilemap = {int(a): b for a, b in re.findall(r"^  (\d+): (\w+)$", head.split("tilemap:")[1], re.M)}
    tiles = {}
    for m in re.finditer(r"ind: (-?\d+),(-?\d+)\n\s+tiles: (\S+)\n\s+version: (\d+)", rest):
        assert m[4] == "7"
        cx, cy = int(m[1]), int(m[2])
        data = base64.b64decode(m[3])
        assert len(data) == CHUNK * CHUNK * TILE_BYTES, "chunk has the wrong byte length"
        for i in range(CHUNK * CHUNK):
            tid, flags, variant, rm = struct.unpack_from("<iBBB", data, i * TILE_BYTES)
            name = tilemap[tid]
            if name != "Space":
                tiles[(cx * CHUNK + i % CHUNK, cy * CHUNK + i // CHUNK)] = name
    ents = []
    for m in re.finditer(r"^- proto: (\S+)\n  entities:\n(.*?)(?=^- proto|\Z)", rest, re.M | re.S):
        if m[1] == '""':
            continue
        for e in re.finditer(r"type: Transform\n(?:\s+rot: (\S+) rad\n)?\s+parent: 1\n\s+pos: (\S+),(\S+)\n", m[2]):
            ents.append((m[1], float(e[2]) - 0.5, float(e[3]) - 0.5, float(e[1] or 0)))
    return tiles, ents


def flood(passable, start):
    seen = {start}
    stack = [start]
    while stack:
        x, y = stack.pop()
        for n in ((x + 1, y), (x - 1, y), (x, y + 1), (x, y - 1)):
            if n in passable and n not in seen:
                seen.add(n)
                stack.append(n)
    return seen


def is_solid(proto):
    return proto.startswith(SOLID_PREFIXES)


def collect_proto_ids():
    """Entity ids (abstract ones marked) and tile ids defined under Resources/Prototypes, submodules included."""
    ents, tiles = {}, set()
    for p in (ROOT / "Resources" / "Prototypes").rglob("*.yml"):
        try:
            text = p.read_text()
        except OSError:
            continue
        for block in re.split(r"^- type: ", text, flags=re.M)[1:]:
            kind = block.split("\n", 1)[0].split("#")[0].strip()
            m = re.search(r"^  id: (\S+)", block, re.M)
            if not m:
                continue
            if kind == "entity":
                ents[m[1]] = bool(re.search(r"^  abstract: true", block, re.M))
            elif kind == "tile":
                tiles.add(m[1])
    return ents, tiles


def self_check(src, placed, out, rooms=None):
    problems = []
    tiles, ents = read_back(out)
    if tiles != placed.tiles:
        diff = [k for k in set(tiles) | set(placed.tiles) if tiles.get(k) != placed.tiles.get(k)]
        problems.append(f"{out.name}: {len(diff)} tiles differ after decoding, e.g. {sorted(diff)[:3]}")
    want = sorted((p, x, y, round(math.radians(d), 6)) for p, x, y, d in placed.ents)
    got = sorted((p, round(x), round(y), round(r, 6)) for p, x, y, r in ents)
    if want != got:
        problems.append(f"{out.name}: entity list differs after reading back ({len(want)} vs {len(got)})")

    # ASCII layout vs decoded tiles, independent of Placed (re-derive from the source text).
    def expect(lines, legend, ox, oy, floor=None):
        h = len(lines)
        for row, text in enumerate(lines):
            for col, ch in enumerate(text):
                t = None if ch == "~" else "*" if ch in ALL_MARKS else legend[ch][0]
                if t == "*":
                    t = floor
                if tiles.get((ox + col, oy + h - 1 - row)) != t:
                    problems.append(f"{out.name}: tile mismatch at {(ox + col, oy + h - 1 - row)} for {ch!r}")
                    return

    if src.opts["map"] == "grid":
        expect(src.layout, src.legend, 0, 0)
        solid = {(x, y) for p, x, y, _ in placed.ents if is_solid(p)}
        floor = {k for k in placed.tiles} - solid
        at = {}
        for p, x, y, _ in placed.ents:
            at.setdefault(p, []).append((x, y))
        spawn = at.get("SpawnPointKsContractor", [None])[0]
        reach = flood(floor, spawn) if spawn else set()
        for p in ("SpawnPointLateJoinKsContractor", "SpawnPointObserver", "KsRaidDeployPad", "KsRaidReturnPoint"):
            for t in at.get(p, []):
                if t not in reach:
                    problems.append(f"hub: {p} at {t} is not reachable from the contractor spawn")
        for p in ("KsRaidSellHatch", "KsRaidFenceTrader", "KsRaidTallyBoard"):
            for x, y in at.get(p, []):
                if not any(n in reach for n in ((x + 1, y), (x - 1, y), (x, y + 1), (x, y - 1))):
                    problems.append(f"hub: {p} at {(x, y)} has no reachable neighbour")
        for need in ("SpawnPointKsContractor", "SpawnPointLateJoinKsContractor", "SpawnPointObserver",
                     "KsRaidDeployPad", "KsRaidReturnPoint", "KsRaidSellHatch", "KsRaidFenceTrader",
                     "KsRaidTallyBoard"):
            if need not in at:
                problems.append(f"hub: no {need}")
    else:
        for rid, (w, h), (ox, oy) in rooms:
            _, floor, lines, _, kind, _ = next(r for r in src.rooms if r[0] == rid)
            expect(lines, src.legend, ox, oy, floor)
            solid = {(x - ox, y - oy) for p, x, y, _ in placed.ents
                     if is_solid(p) and ox <= x < ox + w and oy <= y < oy + h}
            free = {(x, y) for x in range(w) for y in range(h)} - solid
            if kind == "connector":
                marks = door_marks(rid, lines)
                outer, inner = marks["O"][1], marks["I"][1]
                if outer not in free or inner not in free or inner not in flood(free, outer):
                    problems.append(f"{rid}: its 'O' and 'I' are not joined by open tiles")
                continue
            if kind == "special":
                doors = [cell for _, cell in special_doors(rid, lines)]
                if not set(doors) <= free or not set(doors) <= flood(free, doors[0]):
                    problems.append(f"{rid}: its 'D' door tiles are not all open and joined by open tiles")
                continue
            mids = [(w // 2, 0), (w // 2, h - 1), (0, h // 2), (w - 1, h // 2)]
            for m in mids:
                if m not in free:
                    problems.append(f"{rid}: edge middle {m} is blocked")
            if all(m in free for m in mids) and not set(mids) <= flood(free, mids[0]):
                problems.append(f"{rid}: the four edge middles are not connected")

    # Prototype ids.
    ent_ids, tile_set = collect_proto_ids()
    used_ents = {p for p, *_ in placed.ents}
    used_tiles = set(placed.tiles.values())
    pending = []
    for e in sorted(used_ents):
        if e in ent_ids:
            if ent_ids[e]:
                problems.append(f"entity {e} is abstract")
        elif e in src.pending:
            pending.append(e)
        else:
            problems.append(f"entity {e} does not exist in Resources/Prototypes")
    for t in sorted(used_tiles):
        if t not in tile_set:
            problems.append(f"tile {t} does not exist in Resources/Prototypes")
    if src.opts["map"] == "grid":
        # Pending ids that now exist are good news; ones listed but unused are a typo.
        pass
    return problems, pending


def main(argv):
    check = "--no-check" not in argv
    names = [a for a in argv if not a.startswith("--")]
    sources = [HERE / n for n in names] if names else sorted(HERE.glob("*.ascii"))
    failed = False
    for path in sources:
        src = parse(path)
        rooms = None
        if src.opts.get("map") == "atlas":
            placed, rooms = layout_atlas(src)
            rooms_out = write_rooms(src, rooms)
            print(f"wrote {rooms_out.relative_to(ROOT)} ({len(rooms)} rooms)")
        else:
            placed = Placed()
            placed.put_block(path.name, src.layout, src.legend, 0, 0)
        out = write_map(src, placed)
        print(f"wrote {out.relative_to(ROOT)} ({len(placed.tiles)} tiles, {len(placed.ents)} entities)")
        if check:
            problems, pending = self_check(src, placed, out, rooms)
            if pending:
                print(f"  not yet defined (to be created by others): {', '.join(pending)}")
            for p in problems:
                print(f"  CHECK FAILED: {p}")
            failed |= bool(problems)
            if not problems:
                print("  self-check passed")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
