"""Read the local Action Squad missions into a compact static minimap index.

The game stores pixel positions relative to the top left. Actor positions are
at their feet. Only starting positions are available here. Moving objects,
scripted reinforcements and random choices are resolved by the game at runtime.
"""
import argparse
from collections import Counter
from pathlib import Path
import struct
from xml.etree import ElementTree


class Reader:
    """Little-endian .dkas reader. Strings carry a one-byte length prefix."""

    def __init__(self, data):
        self.data = data
        self.pos = 0

    def skip(self, n):
        if n < 0 or self.pos + n > len(self.data):
            raise ValueError(f"truncated section at byte {self.pos}")
        self.pos += n

    def values(self, fmt):
        start = self.pos
        self.skip(struct.calcsize("<" + fmt))
        return struct.unpack_from("<" + fmt, self.data, start)

    def string(self):
        length, = self.values("B")
        self.skip(length)
        return self.data[self.pos - length:self.pos].decode("latin1")

    def records(self, sprite=None):
        if sprite and self.string().lower() != sprite:
            raise ValueError(f"expected {sprite} near byte {self.pos}")
        count, = self.values("I")
        return range(count)

    def actions(self):
        action, ai = self.string(), self.string()
        count, = self.values("B")
        return action, ai, {self.string(): self.string() for _ in range(count)}


def spawn_type(name, params, classes):
    if name == "ACTOR_RANDOM_ENEMY":
        candidates = [v for k, v in params.items() if k.startswith("strTemplate")]
        if not candidates:
            return "possible"
    else:
        candidates = [name]
    teams = {classes.get(tag) for tag in candidates}
    if teams == {"HOSTAGE"}:
        return "hostage"
    if teams <= {"HUMAN", "ZOMBIE"}:
        return "enemy"
    if teams & {"HUMAN", "ZOMBIE"}:
        return "possible"
    return None


def parse(data, classes):
    r = Reader(data)
    version, = r.values("I")
    if version not in (1014, 1015):
        raise ValueError(f"unsupported map version {version}")
    r.skip(37)
    r.string()  # tileset name
    tw, th, _, cols, rows = r.values("BBHHH")
    width, height = tw * cols, th * rows
    if width <= 0 or height <= 0:
        raise ValueError("empty grid")
    r.skip(4 + cols * rows * 12)
    for _ in r.records("lights.bsx"):
        r.skip(25)
        r.string()
        r.skip(34)
        r.actions()

    rects = []
    for _ in r.records():
        _, x, y, w, h, kind = r.values("5iB")
        r.skip(11)
        _, ai, _ = r.actions()
        if kind == 0 and not ai:
            label = "floor" if w >= h else "wall"
        elif ai == "AI_COLL_BREAKABLE_DOOR":
            label = "door"
        elif ai == "AI_COLL_BREAKABLE_WINDOW":
            label = "window"
        elif kind == 3:
            label = "ladder"
        elif kind == 10:
            label = "platform"
        else:
            continue  # triggers, particles, animated collision and scenery
        # The editor allows objects outside the grid, e.g. mission 05_08.
        right, bottom = min(x + w, width), min(y + h, height)
        x, y = max(x, 0), max(y, 0)
        if x < right and y < bottom:
            rects.append(("R", x, y, right - x, bottom - y, label))

    points = []
    for _ in r.records("actives.bsx"):
        r.skip(5)
        x, y = r.values("ii")
        r.string()
        r.skip(16)
        action, ai, params = r.actions()
        if ai == "AI_ACTIVE_CHECKPOINT" and params.get("n_isFirst") == "1":
            label = "start"
        elif action in ("PLAYER_SOLO_TELEPORT", "PLAYER_SOLO_TELEPORT_ELEVATOR",
                        "ACTIVE_TEAM_TELEPORTER_2FRAMES"):
            label = "portal"
        else:
            continue
        if 0 <= x < width and 0 <= y < height:
            points.append(("S", x, y, label))

    for _ in r.records("actors.bsx"):
        r.skip(4)
        x, y = r.values("ii")
        r.skip(3)
        name = r.string()
        r.string()  # initial animation
        r.skip(13)
        _, _, params = r.actions()
        label = spawn_type(name, params, classes)
        if label and 0 <= x < width and 0 <= y < height:
            points.append(("S", x, y, label))
    return width, height, rects + points


def index(game, extras=False):
    levels = game / "media" / "levels"
    missions = levels / "missions"
    classes = {node.tag: node.get("class") for node in
               ElementTree.parse(levels / "data" / "actors_data.xml").getroot()}
    playlist = ElementTree.parse(missions / "missions.xml")
    paths = [missions / m.attrib["sFilename"] for m in playlist.iter("Mission")]
    if extras:
        paths.extend(sorted(set(levels.rglob("*.dkas")) - set(paths)))
    if not paths:
        raise ValueError("no missions in missions.xml")
    for path in paths:
        try:
            w, h, entries = parse(path.read_bytes(), classes)
        except ValueError as exc:
            raise ValueError(f"{path.name}: {exc}") from exc
        yield "M", path.name.lower(), w, h
        yield from entries


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("game", type=Path, help="Door Kickers - Action Squad game folder")
    cli.add_argument("-o", "--output", type=Path, default=Path(__file__).with_name("maps.tsv"))
    cli.add_argument("--extras", action="store_true", help="also parse editor, showcase and lobby maps")
    args = cli.parse_args()
    records = list(index(args.game, args.extras))
    with args.output.open("w", encoding="utf-8", newline="\n") as out:
        for row in records:
            print(*row, sep="\t", file=out)
    stats = Counter("maps" if row[0] == "M" else row[-1] for row in records)
    print(", ".join(f"{key}={value}" for key, value in stats.items()))


if __name__ == "__main__":
    main()
