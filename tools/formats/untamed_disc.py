#!/usr/bin/env python3
"""Read-only inventory of an MX vs ATV Untamed (Xbox 360) disc: the disc image (.iso, XDVDFS) or a folder the disc was extracted into.

The reference for the client's Untamed disc check (Unity/Reflex/Assets/Scripts/Content/UntamedImport/UntamedImporter.cs, plan:
core/plan/UNTAMED_TRACKS.md): prints the title id from default.xex and, for each supported track, the sizes of its level's
four Database/<level>.xenon.{level,database,package,scene} files and of its AI/<level>-<mode>.tdf07 race line (-nat1 for a national's B line),
with the SHA-256 of the files the converter reads (database, scene, tdf07; --package also hashes the .package, about 1.3 GB for the 28 levels),
then the disc's other stadium and world levels. --csharp prints the rows of UntamedImporter.KnownTracks: another revision of the disc is
supported by adding its rows after the ones there (the check takes the first row of a track whose files match). Standard library only;
nothing is written.
"""
from __future__ import annotations

import argparse
import hashlib
from pathlib import Path
import struct
import sys

SECTOR = 2048
# (name, game partition offset): the order DiscVolume (AliveContainers.cs) tries
PARTITIONS = (("XGD2", 0x0FD90000), ("XGD3", 0x02080000), ("XGD1", 0x18300000), ("game partition", 0))
MAGIC = b"MICROSOFT*XBOX*MEDIA"
SUFFIXES = ("level", "database", "package", "scene")

# (level, short name, mode, race line = AI/<file>, the menu name). The 10 supercross, 2 EnduroCross and 2 Minimoto stadiums and the 4 freestyle
# arenas (free ride; their tdf07 holds Untamed's AI freestyle lines; names: MX07Tables' Free Ride names of the locations), then the 12 outdoor
# nationals (mode nat: the *_WORLD levels' national race line; names: MX07Tables' National locations) the Python Untamed converter (the
# reference) builds. Crawley Creek and Split Oak have a second race line (-nat1, the B Track): its own row with the same level files and its own
# short name. Then the 4 outdoor freestyle worlds (mode fmx on a *_WORLD level: the national's level files, the -fmx.tdf07 freestyle lines, their
# own short name <national short>-fmx). The disc's other *_STADIUM and *_WORLD levels are listed as not supported.
TRACKS = (
    ("Norton_STADIUM", "norton", "sx", "Norton_STADIUM-sx.tdf07", "Norton Coliseum"),
    ("Capital_City_STADIUM", "capitalcity", "sx", "Capital_City_STADIUM-sx.tdf07", "Capital City Stadium"),
    ("Columbus_STADIUM", "columbus", "sx", "Columbus_STADIUM-sx.tdf07", "Columbus Stadium"),
    ("Denton_STADIUM", "denton", "sx", "Denton_STADIUM-sx.tdf07", "Denton Stadium"),
    ("HarrisPark_STADIUM", "harrispark", "sx", "HarrisPark_STADIUM-sx.tdf07", "Harris Park Stadium"),
    ("Foothills_STADIUM", "foothills", "sx", "Foothills_STADIUM-sx.tdf07", "Foothills Stadium"),
    ("WestStone_STADIUM", "weststone", "sx", "WestStone_STADIUM-sx.tdf07", "West Stone Gardens Stadium"),
    ("Jefferson_STADIUM", "jefferson", "sx", "Jefferson_STADIUM-sx.tdf07", "Jefferson Stadium"),
    ("Wilford_STADIUM", "wilford", "sx", "Wilford_STADIUM-sx.tdf07", "Wilford Stadium"),
    ("BridgePort_STADIUM", "bridgeport", "sx", "BridgePort_STADIUM-sx.tdf07", "Bridgeport Stadium"),
    ("Fairview_STADIUM", "fairview", "ec", "Fairview_STADIUM-ec.tdf07", "Fairview Arena"),
    ("Lincoln_STADIUM", "lincoln", "ec", "Lincoln_STADIUM-ec.tdf07", "Lincoln Memorial Arena"),
    ("Dyson_STADIUM", "dyson", "mm", "Dyson_STADIUM-mm.tdf07", "Specter Arena"),
    ("Edgewater_STADIUM", "edgewater", "mm", "Edgewater_STADIUM-mm.tdf07", "Edgewater Arena"),
    ("RBWCenter_STADIUM", "rbwcenter", "fmx", "RBWCenter_STADIUM-fmx.tdf07", "RBW Center Arena"),
    ("Southbend_STADIUM", "southbend", "fmx", "Southbend_STADIUM-fmx.tdf07", "Southbend Arena"),
    ("THQSpectrum_STADIUM", "thqspectrum", "fmx", "THQSpectrum_STADIUM-fmx.tdf07", "THQ Spectrum Arena"),
    ("WestLake_STADIUM", "westlake", "fmx", "WestLake_STADIUM-fmx.tdf07", "West Lake Arena"),
    # the nationals
    ("Sutherlin_Valley_WORLD", "sutherlin", "nat", "Sutherlin_Valley_WORLD-nat.tdf07", "Sutherlin Valley"),
    ("Clearwater_WORLD", "clearwater", "nat", "Clearwater_WORLD-nat.tdf07", "Clearwater"),
    ("CoyoteRidge_WORLD", "coyoteridge", "nat", "CoyoteRidge_WORLD-nat.tdf07", "Copper Valley"),
    ("Crawley_Creek_WORLD", "crawley", "nat", "Crawley_Creek_WORLD-nat.tdf07", "Crawley Creek"),
    ("Crawley_Creek_WORLD", "crawleyb", "nat", "Crawley_Creek_WORLD-nat1.tdf07", "Crawley Creek B"),
    ("DelSol_World", "delsol", "nat", "DelSol_World-nat.tdf07", "Del Sol"),
    ("Greenfield_WORLD", "greenfield", "nat", "Greenfield_WORLD-nat.tdf07", "Greenfield"),
    ("Kittery_Point_WORLD", "kittery", "nat", "Kittery_Point_WORLD-nat.tdf07", "Kittery Point"),
    ("Lakewood_WORLD", "lakewood", "nat", "Lakewood_WORLD-nat.tdf07", "Lakewood"),
    ("PineLakes_WORLD", "pinelakes", "nat", "PineLakes_WORLD-nat.tdf07", "Pine Lakes"),
    ("Split_Oak_WORLD", "splitoak", "nat", "Split_Oak_WORLD-nat.tdf07", "Split Oak"),
    ("Split_Oak_WORLD", "splitoakb", "nat", "Split_Oak_WORLD-nat1.tdf07", "Split Oak B"),
    # the outdoor freestyle worlds (free ride on the national's world; their tdf07 holds Untamed's AI freestyle lines; their own short name)
    ("Sutherlin_Valley_WORLD", "sutherlin-fmx", "fmx", "Sutherlin_Valley_WORLD-fmx.tdf07", "Sutherlin Valley Freestyle"),
    ("Clearwater_WORLD", "clearwater-fmx", "fmx", "Clearwater_WORLD-fmx.tdf07", "Clearwater Freestyle"),
    ("DelSol_World", "delsol-fmx", "fmx", "DelSol_World-fmx.tdf07", "Del Sol Freestyle"),
    ("CoyoteRidge_WORLD", "coyoteridge-fmx", "fmx", "CoyoteRidge_WORLD-fmx.tdf07", "Copper Valley Freestyle"),
    # the loading compound (UI_Indoor, the hall Untamed is ridden in while an event loads): free ride only, no race line (None)
    ("UI_Indoor", "compound", "ui", None, "Loading Compound"),
    # the extra tracks: built on a level above, each with its own race line (or, for an authored track, the disc race line its own is made
    # from: UxAuthored's template) and its own short name; the 7th field is the converter's row (UxCommon.Level) when it is not the short
    # name. The free ride maps (mode fr: the whole *_WORLD as one free-ride track) also read the world's event race lines (EXTRA_TDF_MODES)
    ("DelSol_World", "delsol-fr", "fr", "DelSol_World-fr.tdf07", "Del Sol Free Ride", "delsol-fr-ruts"),
    ("Sutherlin_Valley_WORLD", "sutherlin-fr", "fr", "Sutherlin_Valley_WORLD-fr.tdf07", "Sutherlin Valley Free Ride"),
    ("Clearwater_WORLD", "clearwater-fr", "fr", "Clearwater_WORLD-fr.tdf07", "Clearwater Free Ride"),
    ("CoyoteRidge_WORLD", "coyoteridge-fr", "fr", "CoyoteRidge_WORLD-fr.tdf07", "Copper Valley Free Ride"),
    ("Crawley_Creek_WORLD", "crawley-fr", "fr", "Crawley_Creek_WORLD-fr.tdf07", "Crawley Creek Free Ride"),
    ("Greenfield_WORLD", "greenfield-fr", "fr", "Greenfield_WORLD-fr.tdf07", "Greenfield Free Ride"),
    ("Kittery_Point_WORLD", "kittery-fr", "fr", "Kittery_Point_WORLD-fr.tdf07", "Kittery Point Free Ride"),
    ("Lakewood_WORLD", "lakewood-fr", "fr", "Lakewood_WORLD-fr.tdf07", "Lakewood Free Ride"),
    ("PineLakes_WORLD", "pinelakes-fr", "fr", "PineLakes_WORLD-fr.tdf07", "Pine Lakes Free Ride"),
    ("Split_Oak_WORLD", "splitoak-fr", "fr", "Split_Oak_WORLD-fr.tdf07", "Split Oak Free Ride"),
    # the supermoto courses (mode sm: Untamed's -sm race line, raced as a National)
    ("DelSol_World", "delsol-sm", "sm", "DelSol_World-sm.tdf07", "Del Sol Supermoto"),
    ("Clearwater_WORLD", "clearwater-sm", "sm", "Clearwater_WORLD-sm.tdf07", "Clearwater Supermoto"),
    ("Crawley_Creek_WORLD", "crawley-sm", "sm", "Crawley_Creek_WORLD-sm.tdf07", "Crawley Creek Supermoto"),
    ("Greenfield_WORLD", "greenfield-sm", "sm", "Greenfield_WORLD-sm.tdf07", "Greenfield Supermoto"),
    ("PineLakes_WORLD", "pinelakes-sm", "sm", "PineLakes_WORLD-sm.tdf07", "Pine Lakes Supermoto"),
    ("Split_Oak_WORLD", "splitoak-sm", "sm", "Split_Oak_WORLD-sm.tdf07", "Split Oak Supermoto"),
    # the opencross courses (mode opx: Untamed's -opx / -opx1 race line, raced as a National)
    ("CoyoteRidge_WORLD", "coyoteridge-opx", "opx", "CoyoteRidge_WORLD-opx.tdf07", "Copper Valley Opencross"),
    ("Sutherlin_Valley_WORLD", "sutherlin-opx", "opx", "Sutherlin_Valley_WORLD-opx.tdf07", "Sutherlin Valley Opencross"),
    ("Kittery_Point_WORLD", "kittery-opx", "opx", "Kittery_Point_WORLD-opx.tdf07", "Kittery Point Opencross"),
    ("Lakewood_WORLD", "lakewood-opx", "opx", "Lakewood_WORLD-opx.tdf07", "Lakewood Opencross"),
    ("Lakewood_WORLD", "lakewood-opx1", "opx", "Lakewood_WORLD-opx1.tdf07", "Lakewood Opencross B"),
    ("PineLakes_WORLD", "pinelakes-opx", "opx", "PineLakes_WORLD-opx.tdf07", "Pine Lakes Opencross"),
    # the waypoint races (mode wp: Untamed's five -wp race lines, then the authored point-to-point runs, each from its template line)
    ("Kittery_Point_WORLD", "kittery-wp", "wp", "Kittery_Point_WORLD-wp.tdf07", "Kittery Point Waypoint Race"),
    ("DelSol_World", "delsol-wp", "wp", "DelSol_World-wp.tdf07", "Del Sol Waypoint Race"),
    ("Sutherlin_Valley_WORLD", "sutherlin-wp", "wp", "Sutherlin_Valley_WORLD-wp.tdf07", "Sutherlin Valley Waypoint Race"),
    ("Greenfield_WORLD", "greenfield-wp", "wp", "Greenfield_WORLD-wp.tdf07", "Greenfield Waypoint Race"),
    ("Split_Oak_WORLD", "splitoak-wp", "wp", "Split_Oak_WORLD-wp.tdf07", "Split Oak Waypoint Race"),
    ("PineLakes_WORLD", "pinelakes-road", "wp", "PineLakes_WORLD-sm.tdf07", "Pine Lakes Mountain Road"),
    ("PineLakes_WORLD", "pinelakes-road-down", "wp", "PineLakes_WORLD-sm.tdf07", "Pine Lakes Mountain Road Downhill"),
    ("PineLakes_WORLD", "pinelakes-lake", "wp", "PineLakes_WORLD-sm.tdf07", "Pine Lakes Lake Road (left)"),
    ("PineLakes_WORLD", "pinelakes-lake-right", "wp", "PineLakes_WORLD-sm.tdf07", "Pine Lakes Lake Road (right)"),
    ("Split_Oak_WORLD", "splitoak-road-right", "wp", "Split_Oak_WORLD-sm.tdf07", "Split Oak Outer Road (right)"),
    ("Split_Oak_WORLD", "splitoak-road-left", "wp", "Split_Oak_WORLD-sm.tdf07", "Split Oak Outer Road (left)"),
    ("Greenfield_WORLD", "greenfield-trail-wp", "wp", "Greenfield_WORLD-sm.tdf07", "Greenfield Trail Run"),
    # the authored laps (mode oval: raced as a National; mode race: the compound's race, raced as a Supercross), each from its template line
    ("Clearwater_WORLD", "clearwater-oval", "oval", "Clearwater_WORLD-sm.tdf07", "Clearwater Oval"),
    ("Crawley_Creek_WORLD", "crawley-oval", "oval", "Crawley_Creek_WORLD-sm.tdf07", "Crawley Creek Speedway"),
    ("UI_Indoor", "compound-race", "race", "Fairview_STADIUM-ec.tdf07", "Loading Compound Race"),
)
# The other race lines of its world a free ride map reads (UxFrLines.Events: each one the disc has; UxWater.CoursePoints: the national's).
EXTRA_TDF_MODES = ("nat", "nat1", "sm", "opx", "opx1", "wp")


class Disc:
    """An XDVDFS image: files by '/'-separated path (case kept), read in place."""

    def __init__(self, path: Path):
        self.f = open(path, "rb")
        size = path.stat().st_size
        self.base, self.layout = -1, None
        for name, off in PARTITIONS:
            if off + 33 * SECTOR > size:
                continue
            self.f.seek(off + 32 * SECTOR)
            head = self.f.read(SECTOR)
            if head.startswith(MAGIC) and head[0x7EC:0x7EC + len(MAGIC)] == MAGIC:
                self.base, self.layout = off, name
                break
        if self.base < 0:
            raise SystemExit(f"{path}: not an Xbox 360 game disc image (no XDVDFS volume descriptor)")
        root, root_size = struct.unpack_from("<II", head, 20)
        self.files: dict[str, tuple[int, int]] = {}
        self._walk(root, root_size, "", 0)

    def _walk(self, sector: int, size: int, prefix: str, depth: int) -> None:
        if size == 0 or depth > 64:
            return
        self.f.seek(self.base + sector * SECTOR)
        data = self.f.read(size)
        stack, seen = [0], set()
        while stack:
            off = stack.pop()
            if off in seen or off + 14 > len(data):
                continue
            seen.add(off)
            left, right, first, length, attr, nl = struct.unpack_from("<HHIIBB", data, off)
            if left == 0xFFFF and right == 0xFFFF:
                continue
            name = data[off + 14:off + 14 + nl].decode("ascii")
            if right:
                stack.append(right * 4)
            if left:
                stack.append(left * 4)
            if attr & 0x10:
                self._walk(first, length, prefix + name + "/", depth + 1)
            else:
                self.files[prefix + name] = (first, length)

    def size(self, path: str) -> int | None:
        hit = self._find(path)
        return None if hit is None else self.files[hit][1]

    def read(self, path: str, limit: int | None = None) -> bytes:
        first, length = self.files[self._find(path)]
        self.f.seek(self.base + first * SECTOR)
        return self.f.read(length if limit is None else min(limit, length))

    def _find(self, path: str) -> str | None:
        low = path.lower()
        return next((p for p in self.files if p.lower() == low), None)


class Folder:
    """An extracted disc folder (the one holding Database and AI)."""

    def __init__(self, path: Path):
        self.root, self.layout = path, "folder"

    def _file(self, path: str) -> Path | None:
        p = self.root
        for part in path.split("/"):
            hit = next((c for c in p.iterdir() if c.name.lower() == part.lower()), None) if p.is_dir() else None
            if hit is None:
                return None
            p = hit
        return p

    @property
    def files(self) -> dict[str, None]:
        """The Database folder's files (the other stadiums are listed from them)."""
        db = self._file("Database")
        return {} if db is None or not db.is_dir() else {f"Database/{c.name}": None for c in db.iterdir() if c.is_file()}

    def size(self, path: str) -> int | None:
        p = self._file(path)
        return None if p is None or not p.is_file() else p.stat().st_size

    def read(self, path: str, limit: int | None = None) -> bytes:
        with open(self._file(path), "rb") as f:
            return f.read() if limit is None else f.read(limit)


def title_id(src) -> int | None:
    """default.xex: the title id of the execution info optional header (key 0x00040006)."""
    if src.size("default.xex") is None:
        return None
    xex = src.read("default.xex", 0x10000)
    if xex[:4] != b"XEX2":
        return None
    count = struct.unpack_from(">I", xex, 0x14)[0]
    for i in range(min(count, 64)):
        key, value = struct.unpack_from(">II", xex, 0x18 + i * 8)
        if key == 0x00040006 and value + 16 <= len(xex):
            return struct.unpack_from(">I", xex, value + 12)[0]
    return None


def sha256(src, path: str) -> str:
    return hashlib.sha256(src.read(path)).hexdigest()


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("source", type=Path, help="the disc image (.iso) or the extracted disc folder")
    ap.add_argument("--package", action="store_true", help="also hash each level's .package")
    ap.add_argument("--csharp", action="store_true", help="print UntamedImporter.KnownTracks rows (implies --package)")
    a = ap.parse_args()
    src = Folder(a.source) if a.source.is_dir() else Disc(a.source)
    tid = title_id(src)
    print(f"// {a.source.name}: layout {src.layout}, title {tid:08X}" if tid is not None else f"// {a.source.name}: layout {src.layout}, no default.xex")
    missing = 0
    for level, short, mode, tdf_name, name, *build in TRACKS:
        paths = [f"Database/{level}.xenon.{s}" for s in SUFFIXES]
        files = paths + ([f"AI/{tdf_name}"] if tdf_name else [])          # the loading compound has no race line
        sizes = [src.size(p) for p in files]
        if any(s is None for s in sizes):
            print(f"// {level}: missing " + ", ".join(p for p, s in zip(files, sizes) if s is None))
            missing += 1
            continue
        if not tdf_name:
            sizes.append(0)
        db, scene = sha256(src, paths[1]), sha256(src, paths[3])
        tdf_sha = sha256(src, files[4]) if tdf_name else None
        pkg = sha256(src, paths[2]) if a.package or a.csharp else None
        also = []
        if mode == "fr":
            for m in EXTRA_TDF_MODES:
                p = f"AI/{level}-{m}.tdf07"
                if src.size(p) is not None:
                    also.append((p[3:], src.size(p), sha256(src, p)))
        if a.csharp:
            q = lambda v: "null" if v is None else f'"{v}"'
            more = ""
            if build:
                more += f', build: "{build[0]}"'
            if also:
                more += ", also: new[] {\n" + "".join(f'                    ("{f}", {n}L, "{h}"),\n' for f, n, h in also) + "                }"
            print(f'            new UntamedKnown("{level}", "{short}", "{mode}", "{name}", {q(tdf_name)}, {sizes[0]}, {sizes[1]}, {sizes[2]}, {sizes[3]}, {sizes[4]},\n'
                  f'                "{db}", "{scene}", {q(tdf_sha)}, "{pkg}"{more}),')
        else:
            print(f"{level} {short} {mode} {tdf_name} sizes {' '.join(map(str, sizes))} database {db} scene {scene} tdf07 {tdf_sha}" + (f" package {pkg}" if pkg else "")
                  + (f" build {build[0]}" if build else "") + "".join(f" also {f} {n} {h}" for f, n, h in also))
    others = sorted({p.split("/")[-1].split(".")[0] for p in src.files
                     if p.lower().startswith("database/") and p.lower().endswith(("_stadium.xenon.level", "_world.xenon.level"))} - {t[0] for t in TRACKS})
    if others:
        print("// not supported: " + ", ".join(others))
    return 1 if missing else 0


if __name__ == "__main__":
    sys.exit(main())
