# `.TRK`: the scenery tree the renderer culls with

The `.TRK` is the track's fourth file, next to the slot graph (`.TRD`), the box table and its geometry
(`.TRC`) and the camera (`.CAM`).  It is **not** a mesh: it is the binary tree over the scenery the
renderer walks every frame - each node is a lattice box, each leaf names what to draw, and the tree is
tested corner by corner before it is descended.

The reader is `TrackTree` in
[TrackTree.cs](../../Slipstream%205000/Assets/Scripts/Content/TrackTree.cs).

**Status: header, starting grid, start line, tree, boxes and vertices decoded and proved; six header
words and the 32 bytes at `0x90` are not** (measured, not guessed - see "What is not decoded").

Ten entries, **1 592 .. 7 208 bytes** (`0x638 .. 0x1C28`), 650 nodes (330 leaves, 320 branches) and
1 140 vertex records in all.

## Byte map

Every one of the ten entries has its box table at `0x13C`, so the header is `0x13C` bytes:

```
+0x00 u16  size (== the entry size)
+0x02 u16  0x002B on all ten tracks - not decoded
+0x04 u16  0xFFFF on all ten tracks - read as a non-zero gate (0x3B083) before the .TRD pass
+0x06 u16  0        - not decoded
+0x08 u16  0        - not decoded
+0x0A u16  0        - not decoded
+0x0C u16  offset of the box table:    u16 count, then count x 24-byte records
+0x0E u16  offset of the vertex table: u16 count, then count x 8-byte records
+0x10 u16  0xFFFF on all ten tracks - not decoded
+0x12 i16  facing x, +0x14 i16 facing y, +0x16 i16 facing z   (a unit vector in 1/16384)
+0x18      10 x 12-byte 16.16 positions: the starting grid, two staggered rows of five
+0x90      32 bytes not decoded (NORWAY: 12 zeros, then 0x00010000, 0xFFFF0000, 0xFFFFD9E0, 0,
           0x7FFFFFFF; CHICAGO and TOKYO differ in the first and last of those)
+0xB0      2 x 12-byte 16.16 positions: the start-line segment
+0x13C     the box table
```

Both table offsets are **inside** the header on purpose: the vertex table follows the box table
exactly (`vertexOffset == boxOffset + 2 + nodes*24`), and after it comes nothing - `vertexOffset + 2 +
vertices*8 == size` on all ten entries.  That arithmetic is in [TrackTreeTests.cs](../../tools/contenttests/TrackTreeTests.cs)
and is what makes "the two tables tile the entry" a measured fact.

### A node: 24 bytes

```
+0x00 i16  kind: -1 = a leaf, anything else a branch
+0x02 u16  first child  (a record offset in this entry, 0 = none)
+0x04 u16  second child (a record offset, 0 = none)
+0x06 u16  what a leaf draws: an offset into [0x33D40] (the .TRD) - one of the group records
           of the .TRD's group table, and every leaf's value is a group start (docs/formats/track.md)
+0x08      8 x u16  the box's 8 corners, as vertex-record offsets (0 = none)
```

The tree is **full and disjoint**: from the first record every record is reached exactly once, 0 shared
and 0 unreachable, and each track has one more leaf than branches (330 / 320 over the ten).  A
repeated or unreached record is a named `BoxOutOfRange` failure in the reader, because the game's own
visibility test would then draw a piece twice or never.

### A vertex: 8 bytes

```
+0x00 u16  lattice x, +0x02 u16 lattice y, +0x04 u16 lattice z
+0x06 u8   per-frame flags: 0 at the start of a frame, 0xFF once this corner was tested
+0x07 u8   the result that test stored for this corner
```

The three words are **not** coordinates: `FUN_00037712` resolves each one through a table at
`[0x33DB4]` (12-byte entries, one axis per lookup) and adds the renderer's origin
`[0x33D98..0xA0]`.  In the file they are small lattice indices - on NORWAY `{12, 36, 60}` on x,
`{156, 168}` on y and `{264, 276, 288, 324}` on z - and the eight corners of a node use exactly two
values per axis, i.e. a 2 x 2 x 2 box.  A position-unit reading is refuted by that: the same value
appears as an index on one axis and never as a length, and a 1/16 reading would make a NORWAY node
0.75 world units deep when the slots are 5..10 apart.

## What the game does with it

```
FUN_000375e3   once per frame: FUN_000375c1 clears +0x06 of every vertex record, then descends the
               tree from the box table's first record
FUN_00037601   for a node: resolve its 8 corners (FUN_00037712 + FUN_000198b5) and AND their results -
               if all eight are outside, the whole node is skipped
               a branch: FUN_00037702 decides which child is visited first (it returns a sign read
               out of a table at [0x33DC8]) and recurses (+0x02, then +0x04, or the other way round);
               a leaf: emit the entry at +0x06 + [0x33D40]
FUN_00037819   the leaf's draw: the three dwords at +0x0A/+0x0E/+0x12 of the record it names, then the
               record's +0x02 and +0x06 tables
FUN_000593a6   places the ten racers: FUN_00034c4c(index) reads the grid (base + 0x18 + 12*index),
               FUN_00034c6c reads the start line (base + 0xB0 + 12*index), FUN_00034c95 reads the
               facing (+0x12/+0x14/+0x16) into the matrix builder FUN_0002260a
```

`FUN_000593a6` takes its grid index from a word LUT at `0x556D4`: **`0, 5, 1, 6, 2, 7, 3, 8, 4, 9`** - a
permutation of 0..9.  That is what says the ten positions at `+0x18` are the racers' grid and not, say,
ten texture anchors: racer *i* starts on grid slot `LUT[i]`, which interleaves the two rows.

## Proof

1. **The `.TRK` is what the game holds.**  In an attract race on NORWAY `[0x33D3C]` is `0x008A5760` and
   the 1 624 bytes there equal `NORWAY.TRK` (the dump `--dump-mem 8a5760:658` against the archive entry)
   except **87 bytes**, all in `+0x06`/`+0x07` of the vertex records from `0x48E` on - the per-frame
   scratch the walker writes.  The pointers are adjacent:
   `[0x33D3C]` = `.TRK`, `[0x33D40]` = `.TRD`, `[0x33D44]` = `.TRC`.
2. **The tables are walked by the game's own code, at these offsets.**  `GUEST_WATCH=8a5760:658` names
   `FUN_000375c1` writing byte `+0x06` of every 8-byte record from `word[base+0x0E]`; the reader's
   arithmetic then predicts the file's own tiling, and it holds on all ten entries.
3. **The tree spans every record.**  A walk from the first record reaches all 650 nodes once; the file
   holds 650 records.
4. **Every node is a 2 x 2 x 2 lattice box.**  All 650 nodes' eight corners use exactly two lattice
   values per axis and eight distinct triples - 650 of 650, 0 exceptions.  (Branches too: they are the
   bounding boxes the cull test uses.)
5. **The grid is a starting grid.**  Two staggered rows of five at one height, ten distinct slots, and
   the LUT above maps the ten racers onto them; NORWAY's slot 0 is `(37.092, 2.929, 76.401)`.
6. **The facing is a unit vector.**  `sqrt(x²+y²+z²)` is `16 383.3 .. 16 384.4` against a unit of
   `16 384` on all ten tracks - the same 1/16384 the `.TRC` panel normals use.
7. **The start line ends on grid slot 0.**  On all ten tracks `+0xBC` is *exactly* grid slot 0 and
   `+0xB0` is `0.298` world units before it.

## What is not decoded

* `+0x02` (`0x2B` on all ten), `+0x06`, `+0x08`, `+0x0A`, `+0x10` (`0xFFFF`): the loader reads `+0x02`
  and `+0x04` at poll 40 453 843, and `+0x04` is a non-zero gate, but what the words mean is not
  established.  They are kept verbatim and are **not** used to gate anything in the reader.
* the 32 bytes at `+0x90`.  NORWAY has 12 zeros, then `0x00010000`, `0xFFFF0000`, `0xFFFFD9E0`, `0`,
  `0x7FFFFFFF`; CHICAGO and TOKYO differ in two of those words.  A "scale, rotation, limit" reading was
  checked against the tracks and does not hold, so it is not claimed.
* the meaning of a group record's `+0x02`/`+0x06`/`+0x08` words (see the group table in
  [track.md](./track.md)) - since 2026-12-15 the leaf's draw *is* decoded (`FUN_00037819`: a scenery
  tree at `+0x06`, a `.SHP` object at `+0x08`, a single slot at `+0x04`, read by `TrackScenery`), and
  since 2026-12-16 the `.SHP` objects' own record and draw are too (`FUN_00037931`,
  [track.md](./track.md) "the scenery objects") - only the clipped re-draw `FUN_0003A491` remains open.
* the resolved positions themselves need the renderer's table at `[0x33DB4]`, which is built per frame -
  so a `.TRK` cannot produce world positions on its own.  That is why **nothing is baked from `.TRK`**:
  the geometry it culls lives in the `.TRC`, whose panels and their texture coordinates are decoded
  ([trc-geometry.md](./trc-geometry.md))
  ([trc-geometry.md](./trc-geometry.md)).  A tree of boxes with no polygons would be a picture of the
  index, not of the track.

## Reproducing it

```powershell
cd tools\contenttests ; dotnet test --filter "FullyQualifiedName~TrackTreeTests"

# the game's own copy, in an attract race on NORWAY (SLIP_PRESS='400000:1c:100000,600000:39:100000,800000:1c:100000')
cd build32
$env:SLIP_RES='..\res\game'
.\slipstrm32.exe ..\re\import\slipstrm.img --polls 50000000 --dump-mem 8a5760:658:..\NorwayTRK.bin
.\slipstrm32.exe ..\re\import\slipstrm.img --polls 50000000 --dump-mem 30000:20000:..\statics.bin
# [0x33D3C] in statics.bin is the .TRK, [0x33D40] the .TRD, [0x33D44] the .TRC

# who touches it
$env:GUEST_WATCH='8a5760:658'      # writes: FUN_000375c1 clearing the per-frame flags
$env:GUEST_WATCH_READ='8a5760:20'  # reads: the facing, the grid, the tables' offsets
```

The harness's `caller=` values are host addresses; resolve them with `build32\slipstrm32.map`
(a line `0001:xxxxxxxx _fn_000375c1 00000000`).
