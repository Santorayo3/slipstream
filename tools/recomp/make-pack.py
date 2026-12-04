#!/usr/bin/env python3
"""Packs the game's files into a data archive for a distribution build.

The archive is what src/recomp/pack.c reads; tools/recomp/make-dist.ps1 writes two of
them next to the executable:

  <exe stem>.dat         category "install": the original data tree (assets/install),
                         category "image":   the recompiled program images and their
                                             layouts (re/import)
  <exe stem> Music.dat   category "music":   the remastered soundtrack (assets/music)

Layout (little endian):

  char   magic[8]   "TWCPACK1"
  uint32 count
  count records:    uint8 cat_len, uint8 name_len, uint16 reserved,
                    uint64 offset, uint64 size, char category[cat_len],
                    char name[name_len]
  data

Usage:
  make-pack.py --out FILE [-install DIR] [-image DIR] [-music DIR]
"""

import argparse
import os
import struct
import sys

MAGIC = b"TWCPACK1"
MAX_ENTRIES = 2048


def files_under(directory):
    for base, dirs, names in os.walk(directory):
        dirs.sort()
        for name in sorted(names):
            full = os.path.join(base, name)
            rel = os.path.relpath(full, directory).replace(os.sep, "/")
            yield rel, full


def collect(args):
    entries = []
    if args.install:
        for rel, full in files_under(args.install):
            entries.append(("install", rel, full))
    if args.image:
        for rel, full in files_under(args.image):
            if rel.lower().endswith((".img", ".txt")):
                entries.append(("image", os.path.basename(rel), full))
    if args.music:
        for rel, full in files_under(args.music):
            if rel.lower().endswith(".ogg"):
                entries.append(("music", os.path.basename(rel), full))
    return entries


def main():
    ap = argparse.ArgumentParser(description="Build a Tubular Worlds data archive.")
    ap.add_argument("--out", required=True, help="the archive to write")
    ap.add_argument("--install", help="the original data tree (assets/install)")
    ap.add_argument("--image", help="the recompiled program images (re/import)")
    ap.add_argument("--music", help="the remastered soundtrack (assets/music)")
    args = ap.parse_args()

    entries = collect(args)
    if not entries:
        sys.exit("make-pack: nothing to pack - give --install, --image and/or --music")
    if len(entries) > MAX_ENTRIES:
        sys.exit("make-pack: %d entries, the archive holds at most %d"
                 % (len(entries), MAX_ENTRIES))

    records, payload, offset = [], bytearray(), 0
    for category, name, path in entries:
        cat, nm = category.encode("ascii"), name.encode("ascii")
        if len(cat) >= 32 or len(nm) >= 256:
            sys.exit("make-pack: name too long: %s/%s" % (category, name))
        with open(path, "rb") as f:
            data = f.read()
        records.append((cat, nm, offset, len(data)))
        payload += data
        offset += len(data)

    index_size = 12 + sum(20 + len(cat) + len(nm) for cat, nm, _, _ in records)
    out_dir = os.path.dirname(os.path.abspath(args.out))
    os.makedirs(out_dir, exist_ok=True)
    with open(args.out, "wb") as out:
        out.write(MAGIC)
        out.write(struct.pack("<I", len(records)))
        for cat, nm, off, size in records:
            out.write(struct.pack("<BBHQQ", len(cat), len(nm), 0, index_size + off, size))
            out.write(cat)
            out.write(nm)
        out.write(payload)

    total = index_size + len(payload)
    print("make-pack: %s (%d entries, %.1f MB)" % (args.out, len(records), total / 1048576.0))


if __name__ == "__main__":
    main()
