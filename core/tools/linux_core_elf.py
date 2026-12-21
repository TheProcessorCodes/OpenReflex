#!/usr/bin/env python3
"""linux_core_elf.py -- the ELF steps of core/tools/build_linux.sh, in plain Python (no binutils: the build also runs on Windows).

  linux_core_elf.py rename <object.o>...   isolate the core's writable statics: every .data* / .bss* section of the objects
                                           becomes rxdata / rxbss, in place (a second run changes nothing). The linker then gives
                                           __start_rxdata / __stop_rxdata / __start_rxbss / __stop_rxbss, which the session reset
                                           records and restores (src/rx_reset.c). Left alone: .data.rel.ro* (constants), thread
                                           locals, rxkeep (RX_RESET_KEEP) and every object not named here (zlib, libc).
  linux_core_elf.py check <librxcore.so> [max glibc, e.g. 2.31]
                                           the linked library: x86-64 shared object, holds rxdata and rxbss, exports
                                           rx_session_create, needs only glibc's own libraries and no glibc symbol newer than
                                           the given version. Prints a one-line summary; exit 1 with the reason otherwise.
"""
import re
import struct
import sys

SHT_PROGBITS, SHT_NOBITS, SHT_DYNSYM, SHT_DYNAMIC = 1, 8, 11, 6
SHF_WRITE, SHF_ALLOC, SHF_TLS = 1, 2, 0x400
ALLOWED_NEEDED = {"libc.so.6", "libm.so.6", "libpthread.so.0", "libdl.so.2", "ld-linux-x86-64.so.2"}


class Elf:
    def __init__(self, path):
        self.path = path
        self.b = bytearray(open(path, "rb").read())
        b = self.b
        if b[:4] != b"\x7fELF" or b[4] != 2 or b[5] != 1:
            raise SystemExit(path + ": not a little-endian ELF64 file")
        self.type, self.machine = struct.unpack_from("<HH", b, 0x10)
        self.shoff = struct.unpack_from("<Q", b, 0x28)[0]
        self.shentsize, self.shnum, self.shstrndx = struct.unpack_from("<HHH", b, 0x3A)
        if self.shentsize != 64 or not self.shnum:
            raise SystemExit(path + ": unexpected section header table")
        self.names_at, self.names_size = self.header(self.shstrndx)[4:6]

    def header(self, i):
        """(name, type, flags, addr, offset, size, link, info, align, entsize)"""
        return struct.unpack_from("<IIQQQQIIQQ", self.b, self.shoff + i * self.shentsize)

    def string(self, table_at, at):
        end = self.b.index(b"\0", table_at + at)
        return self.b[table_at + at:end].decode("utf-8", "replace")

    def name(self, i):
        return self.string(self.names_at, self.header(i)[0])

    def section(self, name):
        for i in range(self.shnum):
            if self.name(i) == name:
                return i
        return -1


def rename(path):
    e = Elf(path)
    add = b"rxdata\0rxbss\0"
    at = {"rxdata": e.names_size, "rxbss": e.names_size + 7}
    changed = 0
    for i in range(e.shnum):
        name, kind, flags = e.name(i), e.header(i)[1], e.header(i)[2]
        if flags & SHF_TLS or flags & (SHF_WRITE | SHF_ALLOC) != (SHF_WRITE | SHF_ALLOC):
            continue
        if kind == SHT_PROGBITS and (name == ".data" or (name.startswith(".data.") and not name.startswith(".data.rel.ro"))):
            target = "rxdata"
        elif kind == SHT_NOBITS and (name == ".bss" or name.startswith(".bss.")):
            target = "rxbss"
        else:
            continue
        struct.pack_into("<I", e.b, e.shoff + i * e.shentsize, at[target])
        changed += 1
    if not changed:
        return 0
    # the section name table grows by the two names: a new copy at the end of the file (nothing else moves)
    table = bytes(e.b[e.names_at:e.names_at + e.names_size]) + add
    new_at = len(e.b)
    e.b += table
    struct.pack_into("<QQ", e.b, e.shoff + e.shstrndx * e.shentsize + 24, new_at, len(table))
    with open(path, "wb") as f:
        f.write(e.b)
    return changed


def version_tuple(s):
    return tuple(int(x) for x in s.split("."))


def check(path, max_glibc):
    e = Elf(path)
    if e.type != 3 or e.machine != 62:
        raise SystemExit(path + ": not an x86-64 shared object")
    for name in ("rxdata", "rxbss"):
        i = e.section(name)
        if i < 0 or not e.header(i)[5]:
            raise SystemExit(path + ": no " + name + " section (the session reset would have nothing to record)")
    dyn = e.section(".dynamic")
    if dyn < 0:
        raise SystemExit(path + ": no .dynamic section")
    h = e.header(dyn)
    strtab_at = e.header(h[6])[4]
    needed = []
    for k in range(h[5] // 16):
        tag, value = struct.unpack_from("<qQ", e.b, h[4] + 16 * k)
        if tag == 1:
            needed.append(e.string(strtab_at, value))
    extra = [n for n in needed if n not in ALLOWED_NEEDED]
    if extra:
        raise SystemExit(path + ": unexpected library dependency: " + ", ".join(extra))
    exported = set()
    for i in range(e.shnum):
        h = e.header(i)
        if h[1] != SHT_DYNSYM:
            continue
        names_at = e.header(h[6])[4]
        for k in range(h[5] // 24):
            st_name, st_info, _, st_shndx = struct.unpack_from("<IBBH", e.b, h[4] + 24 * k)
            if st_shndx and st_info >> 4 in (1, 2):
                exported.add(e.string(names_at, st_name))
    if "rx_session_create" not in exported:
        raise SystemExit(path + ": rx_session_create is not exported")
    versions = sorted({m.decode() for m in re.findall(rb"GLIBC_(\d+(?:\.\d+)+)\0", bytes(e.b))}, key=version_tuple)
    newest = versions[-1] if versions else "none"
    if max_glibc and versions and version_tuple(newest) > version_tuple(max_glibc):
        raise SystemExit(path + ": needs glibc " + newest + ", newer than " + max_glibc)
    print("%s: x86-64 shared object, %d rx_* exports, needs %s, glibc %s or newer" % (
        path, sum(1 for n in exported if n.startswith("rx_")), " ".join(needed) or "nothing", newest))


def main():
    if len(sys.argv) >= 3 and sys.argv[1] == "rename":
        paths = []
        for a in sys.argv[2:]:   # @file: one path per line (a Windows command line is too short for the whole core)
            paths += [l.strip() for l in open(a[1:], encoding="utf-8") if l.strip()] if a.startswith("@") else [a]
        total = sum(rename(p) for p in paths)
        print("renamed %d section(s) in %d object(s)" % (total, len(paths)))
    elif len(sys.argv) >= 3 and sys.argv[1] == "check":
        check(sys.argv[2], sys.argv[3] if len(sys.argv) > 3 else None)
    else:
        raise SystemExit(__doc__)


if __name__ == "__main__":
    main()
