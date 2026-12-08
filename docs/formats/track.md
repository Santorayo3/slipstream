# The track: `.TRD` (slot graph) + `.TRC` (boxes) + the rest of the per-track set

Each of the ten tracks is seven entries in the archive, all sharing the track's name:

| entry | what it is | state |
|---|---|---|
| `NAME.TRD` | the slot graph: `0x22`-byte slot records, the lap's `first`/`last` slot | **decoded below**, Tier A |
| `NAME.TRC` | the box table (`slot+0x02` indexes it) followed by the geometry | box table **decoded**, geometry Tier B |
| `NAME.TRK` | 0x638-0x1c28 bytes, starts with a count word (`0x002B` on NORWAY) | not decoded |
| `NAME.CAM` | 0x2d0 bytes: 16.16 points (a camera path) | shape only |
| `NAME.MAT` | 0x700-0x1538: materials | not decoded |
| `NAME.ANN` | 0x9c-0x110: annotations (absent on CAN) | not decoded |
| `NAME.PAL` | 0x2ec: a palette (768 bytes would be a full 256-colour VGA palette) | not decoded |

| track | `.TRD` | `.TRC` | `.TRK` | `.CAM` | `.MAT` | `.ANN` | `.PAL` |
|---|---|---|---|---|---|---|---|
| LONDON | `0x6448` | `0xc6f5` | `0xb48` | `0x2d0` | `0x1538` | `0xd0` | `0x2ec` |
| NORWAY | `0x2faa` | `0x90f7` | `0x658` | `0x2d0` | `0x900` | `0xf6` | `0x2ec` |
| AMAZON | `0x2ea8` | `0xb84a` | `0x638` | `0x2d0` | `0x706` | `0x110` | `0x2ec` |
| EGYPT | `0x42e6` | `0x889b` | `0xe70` | `0x2d0` | `0xa42` | `0x10c` | `0x2ec` |
| TOKYO | `0x39fa` | `0x9303` | `0x638` | `0x2d0` | `0x11ce` | `0xde` | `0x2ec` |
| HAWAII | `0x3ece` | `0xbbde` | `0x8f8` | `0x2d0` | `0xe08` | `0xac` | `0x2ec` |
| CAVE | `0x340e` | `0xca22` | `0x7f0` | `0x2d0` | `0x9e6` | `0xd8` | `0x2ec` |
| CHICAGO | `0x4966` | `0x7426` | `0xad0` | `0x2d0` | `0xdda` | `0x9c` | `0x2ec` |
| CAN | `0x2e66` | `0xb9b6` | `0x8b0` | `0x2d0` | `0xacc` | - | `0x2ec` |
| NEWYORK | `0x5344` | `0x8fa3` | `0x1c28` | `0x2d0` | `0xcf4` | `0xac` | `0x2ec` |

The game loads `.TRD` to **`0x947C50`** and `.TRC` to **`0x94AAD8`**, and stores those two addresses
in `[0x33D40]` (slot array) and `[0x33D44]` (box table).  Both blobs are used **from the file's own
offsets** - nothing is relocated:

* a slot offset (`first`, `last`, the neighbours) is relative to `[0x33D40]`;
* a box offset (`slot+0x02`) is relative to `[0x33D44]`.

## `.TRD` - the slot graph

```
+0x00 u16  size (== the entry size)
+0x02 u16  format = 0x000A          (constant on all ten tracks)
+0x04 u16  first slot offset        (the start/finish slot)
+0x06 u16  last slot offset         (the slot before the line)
+0x08 u16  pool end
+0x0A u16  \  four words, values differ per track, not decoded.  They look like a bounding box
+0x0C u16   > in 1/1024 units (x0<x1, y0<y1 on 8 of the 10) and a repeat of the first offset, but
+0x0E u16   > not on LONDON and CHICAGO, so the meaning is still open.
+0x10 u16  /
```

The header does **not** say where the slot pool starts, and it does not need to: slots are reached
only through the graph, and the first slot of a track is at `0x0C`, `0x12` or `0x14` depending on
the track.  A slot record:

```
+0x00 u16  type (0..31 seen across the ten tracks; NORWAY uses 0..13, LONDON up to 31)
+0x02 u16  box offset - relative to [0x33D44], the .TRC blob
+0x04 u16  neighbour 0 slot offset (0 = none)
+0x06 u16  neighbour 0 mesh offset
+0x08 u16  neighbour 1 slot offset
+0x0A u16  neighbour 1 mesh offset
+0x0C u16  neighbour 2 slot offset
+0x0E u16  neighbour 2 mesh offset
+0x10 u16  zero
+0x12 i32  origin x, 16.16
+0x16 i32  origin y, 16.16
+0x1A i32  origin z, 16.16
+0x1E u16  0x1E..0x1F range - a mesh/box offset, not decoded
+0x20 u16  flags (0x1000 or 0x4000 seen)
```

The two forward neighbours are stored in a **geometric order, not as prev/next**: on NORWAY the
route through `0x067A -> 0x1F1E -> 0x1EFC -> ...` uses `+0x04` on some slots and `+0x08` on others,
and near `0x1E5E` the track forks into two drivable continuations.  `FUN_0005A4EC` counts a lap on
`last -> first` and sets a backwards flag on `first -> last` (see
[../../tools/README.md](../../tools/README.md), "The course, the lap counter and the Practice mode").

## `.TRC` - the box table and the geometry

```
+0x00 u16  size (== the entry size)
+0x02 u16  0
+0x04 u16  0
+0x06 u16  format - 0x000A on nine tracks, 0x2EEA on HAWAII (see below)
+0x08 u16  end of the box pool; the track's texture name table starts there
+0x0A u16  not decoded (0x54 NORWAY, 0x52 CAN, 0x70 TOKYO)
```

The header is **0x0C bytes**: the box table starts at `0x0C`, where a slot can point (NORWAY slot
`0x2C88` names box `0x0C`, and read from there the box's pool at `0x26` and panels at `0x70` are
consistent with every other box).  An earlier reading made the header 0x12 bytes and called the first
box's id, pool and panel words "four undecoded header words" - see
[trc-geometry.md](./trc-geometry.md), which also decodes the geometry itself.

Measured on all ten tracks with the reader in
[TrackData.cs](../../Slipstream%205000/Assets/Scripts/Content/TrackData.cs):

* the word at `+0x06` is **not** a format gate: HAWAII's `.TRC` carries `0x2EEA` and its boxes parse
  with the same layout as the other nine.  The reader records the word and validates the structure
  instead;
* the name table after the pool end is `u16 count` + count x 18-byte names, and it accounts for
  **every byte** from the pool end to EOF on all ten tracks.

Box record (offsets relative to `[0x33D44]`):

```
+0x00 u16  id
+0x02 u16  vertex pool offset   (the pool this box's panels index into - NOT a sibling link)
+0x04 u16  panel list offset    (0 = no geometry: the slot cannot be entered)
+0x06 u16  ?
+0x08 i16  x lo        +0x0A i16 x hi
+0x0C i16  y lo        +0x0E i16 y hi
+0x10 i16  z lo        +0x12 i16 z hi          all six in 1/64 of a 1/1024 world unit, so a world
+                                               bound is `value * 64 / 65536`
```

`FUN_00038524` tests a position against those six bounds after subtracting the slot's origin; the
harness's own slot walker in `tools/recomp32/runtime32.c` (`slots_dump`, `auto_in_slot`) reads
exactly these fields, which is why the same numbers appear in the driver's route dump.

`+0x02` and `+0x04` were both read as "next box / mesh offset" until the geometry was decoded.  They
are a **vertex pool** (`u16 count` + `count` x 6-byte `i16 x,y,z` in 1/1024 units) and a **panel
list** (`u16 count` + panels): the vertex reader `FUN_00038867` takes the box pointer and reads a
vertex out of `word[box+2]`, and every 2-byte panel entry indexes that pool - 0 out of range on all
ten tracks.  The full byte map, the panel records and the measured limits are in
[trc-geometry.md](./trc-geometry.md).

What culls those boxes is the `.TRK`: a binary tree of lattice boxes whose leaves name what to draw -
[trk.md](./trk.md) has the byte map and the proof.

## Proof

1. **`.TRC` is what the game holds.** An attract race on NORWAY leaves the entry at `0x8A8DA4`;
   `--dump-mem 8a8da4:90f7` against `NORWAY.TRC` matches for **37 102 of 37 111 bytes**, the nine
   differing bytes starting at `0x7587` (runtime scratch, the same tail `.TRD` shows).  An
   earlier note cited `0x94aad8` with 0 differing bytes in an older build; the base is a DPMI
   allocation, so locate it per run by the header or by the `DUMMY` name at the pool end.
2. **`.TRD` is what the game holds.** `CAN.TRD` against `--dump-mem 947c50:2e66`: identical up to
   `0x1EC1`; the only later differences are five words the game writes while racing.
3. **The file alone reproduces the lap the game walks.** `tools/formats/track-read.ps1 -Track NORWAY
   -Route` prints

   ```
   067a,1f1e,1efc,1e3c,1e5e,1d5a,1d7c,1d9e,04cc,04ee,0510,03b2,0418,03d4,03f6,01c8,01ea,020c,
   0294,0272,0250,022e,137a,139c,13be,1b56,1b34,1b12,1af0,1ace,1a8a,1aac,12d0,12f2,1314,1358,
   1098,10ba,0fb6,0fd8,0ffa,0e72,0e94,0eb6,0ed8,0ccc,0cee,0d10,0a92,0ab4,0ad6,0af8,0b1a,0882,
   081c,083e,0860,0658,069c
   ```

   which is `tools/recomp32/routes/course-1.slots` - the route the harness walked out of the
   **running game's memory** in step 1 - character for character.  On CAN the same walk ends at
   `0x10CE`, the leaf the harness documents.
4. **The slot and the position agree.** The driver record's `+0x28` (slot) was `0x0836` when the
   entity record's position was `(74.969, 17.270, 78.822)`; slot `0x0836`'s origin in `CAN.TRD` is
   `(75.348, 17.125, 78.318)`, i.e. the same place.

## Reader

```powershell
tools\formats\track-read.ps1 -Track NORWAY          # header, first 14 slots of the lap, the route
tools\formats\track-read.ps1 -Track CAN -Route      # just the route line
```

The shipped reader is `TrackSlotGraph` / `TrackBoxTable` in
[TrackData.cs](../../Slipstream%205000/Assets/Scripts/Content/TrackData.cs).  `tools/contenttests`
holds it to the same numbers: NORWAY's walk equals the route above character for character, CAN's
walk ends at `0x10CE`, slot `0x067A` decodes to type 1, box `0x50CA`, neighbours `0x069C/0x1F1E/0`
and origin `(34.080, 1.865, 75.775)`, and every box the ten tracks reference parses.

Decoded NORWAY lap (first rows):

```
== NORWAY.TRD  12202 bytes
   size 0x2faa  format 0xa  first 0x67a  last 0x69c  pool end 0x1f40
== NORWAY.TRC  37111 bytes  format 0xa  box pool end 0x8e25
== the lap: 59 slot(s), closed
  # slot   type box            origin (x,y,z)   n0/n1/n2 box bounds x / y / z
  0 0x067a 1    0x50ca ( 34.080,  1.865, 75.775) 1692/1f1e/0000 [-2.08..2.08] [-1.87..1.87] [-2.09..2.09]
  1 0x1f1e 1    0x72c3 ( 27.468,  1.857, 75.840) 1658/1efc/0000 [-4.53..4.53] [-1.86..1.86] [-2.48..2.48]
  2 0x1efc 0    0x000c ( 22.288,  1.857, 76.679) 7740/1e3c/1f1e [-5.63..5.63] [-1.86..1.86] [-3.32..3.32]
  ...
```
