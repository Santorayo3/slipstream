# The track: `.TRD` (slot graph) + `.TRC` (boxes) + the rest of the per-track set

Each of the ten tracks is seven entries in the archive, all sharing the track's name:

| entry | what it is | state |
|---|---|---|
| `NAME.TRD` | the slot graph: `0x22`-byte slot records, the lap's `first`/`last` slot | **decoded below**, Tier A |
| `NAME.TRC` | the box table (`slot+0x02` indexes it) followed by the geometry | box table **decoded**, geometry **decoded and meshed** ([trc-geometry.md](./trc-geometry.md)) |
| `NAME.TRK` | the scenery tree the renderer culls with - [trk.md](./trk.md) | **decoded** |
| `NAME.CAM` | 60 camera stations of three 16.16 positions - [cam.md](./cam.md) | **decoded** |
| `NAME.MAT` | the materials - [mat.md](./mat.md) | **decoded** |
| `NAME.ANN` | a screen caption script (absent on CAN) - [ann.md](./ann.md) | **records decoded** |
| `NAME.PAL` | the track palette - [pal.md](./pal.md) | **decoded** |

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
+0x02 u16  offset of the group table's count word (0x000A on all ten tracks - see below)
+0x04 u16  first slot offset        (the start/finish slot)
+0x06 u16  last slot offset         (the slot before the line)
+0x08 u16  pool end                (the group table ends here; the .TRC-style name data follows)
+0x0A      the group table, when +0x02 points here: u16 count, then count variable-size records
```

`+0x02` was read as a "format word" (`0x000A`) until the group table was found; it is an **offset**.
`FUN_00036e06` does exactly `ESI = .TRD; ESI += word[ESI+2]`, reads the count there and walks the
records that follow, and `FUN_000344db` (the loader) does the same - so the word is a pointer that
happens to equal the header size on all ten tracks.

### The group table

Each record starts with its own size word, which is why the table tiles
`[countOffset + 2, pool end)` with nothing left over - on all ten tracks:

```
+0x00 u16  size (the next record starts this far on)
+0x02 u16  an offset to the group's point table: u16 count, then count x 8-byte points
+0x04 u16  an offset to a slot run: u16 count, then count x 0x22-byte slot records
+0x06 u16  an offset to the group's scenery tree (0 = none)
+0x08 u16  an offset to a .SHP object record (0 = none)
+0x0A i32  \  the group's own origin, 16.16: FUN_00037819 loads all three into
+0x0E i32   >  [0x33D64..6C] before it draws, and the resolver FUN_000377f4 adds
+0x12 i32  /  them to the point table (`(i16) << 6 + origin`)
```

**The table is the scenery list of the `.TRK`, group by group.**  The count equals the number of
leaves in the track's `.TRK` on all ten tracks (34, 24, 92, 17, 49, 34, 18, 25, 16, 21 over
`CHICAGO, CAN, NEWYORK, AMAZON, EGYPT, LONDON, NORWAY, HAWAII, TOKYO, CAVE`), and every leaf's `+0x06`
entry offset is *exactly* a group start - so a `.TRK` leaf names the group it draws, and the group
names the run of slots that group covers.  330 groups and 1 206 slot records in all, pinned in
[TrackTests.cs](../../tools/contenttests/TrackTests.cs).

### The scenery a group draws (`FUN_00037819`)

`FUN_00037819(group)` is the whole of a group's draw.  It sets the group origin from
`+0x0A/+0x0E/+0x12`, resolves the point table at `+0x02` through `FUN_0001dcf7`/`FUN_000377f4`
(`(i16) << 6 + origin`), and then draws **one** of three ways:

| group word | draw |
| --- | --- |
| `+0x06 != 0` | `FUN_0002739c` walks the scenery **tree** at that offset; `FUN_000273c8` is the node walk |
| `+0x08 != 0` | `FUN_000378ad` draws that one `.SHP` object through `FUN_00037931` - the record at `+0x08 + 2` |
| `+0x04 != 0` | `FUN_000378ad` draws the one slot at `+0x04 + 2` through `FUN_00039a6e` |

The group `+0x04` slot run can contain more than the one slot the scenery drawer uses.  The moving
door scan `FUN_0003C324` visits **every** record in every group's run and scans each from its box;
the port's `TrackDoorTable` does the same ([doors.md](doors.md)).

A group whose `+0x02` is 0 draws nothing at all.  The tree:

```
+0x00 u16  count, then count x 0x18-byte nodes from +2; the root is the first node (+2)
node:
  +0x00 dword  child A offset, relative to the tree base (0 = none)
  +0x04 dword  child B offset, relative to the tree base (0 = none)
  +0x08 dword  value: a slot offset when the type is 2, an object offset otherwise
  +0x0C word   type: 2 = slot (`FUN_00039a6e`), anything else = object (`FUN_00037931`)
  +0x10 word   cull word: 0xFFFF marks a leaf - the node draws its value and stops
  +0x12 word   \  the cull box the branch is tested with (`FUN_000193ff`)
  +0x14 word    >
  +0x16 word   /
```

`FUN_000273c8` recurses into **both** children whatever the cull test answers - only the order
changes - so every node reachable from the root draws.  `FUN_000378f0` is the leaf call and
`FUN_0003a597` the "already drawn this frame" list it checks first: it compares the **offset**, so a
slot two groups name is drawn once.

The branch `FUN_000193ff` picks is the **front side** (`JNC 0x27427`): when the node's direction word
(+0x12..+0x16) faces the eye, the walk takes child B first, then the node's own value, then child A
(0x27427..0x27463); away from the eye it takes child A, value, child B (0x273e9..0x27426).  The
order matters when one group places the same polygon from two slots: LONDON's box 0xc panel 0 (slot
0x50c2, wide, `lonbank*.spr`) and box 0x8865 panel 0 (slot 0x5216, flat - the RightBank shade ramp
and mode 0x07 spans) are one wall in group 0x4bde at node 28, whose direction (-190, 0, -16383) is
that wall's normal; from the river side the test says "front" and the walk draws 0x5216 before
0x50c2, so the wide picture is painted last.  `TrackScenery.SlotDrawRank` records that front-side
order (see [trc-geometry.md](./trc-geometry.md), "two slots of one group place the same polygon").

The slot a group names is an ordinary 0x22-byte slot record, and what it draws is its box's two panel
lists - see [trc-geometry.md](./trc-geometry.md), "the second panel list".  `FUN_00039a6e` gates the
whole slot on `word[box+0x16] & word[0x33EF0]`, where `0x39d5a` sets `word[0x33EF0] = word[box+0x16] &
0x5F`; that word is `0x0001` or `0x0021` on every box NEWYORK's groups reach, so every one of them
draws.

Measured with `TrackScenery.Parse` (all ten tracks): the scenery names **1 206 slots** and the
driving graph (`TrackSlotGraph`, the neighbour walk) reaches 814 of them - on every track its slots are
a *subset* of the scenery's.  NEWYORK: 92 groups (49 trees, 43 single slots) name **205** slots, the
graph reaches 49, so 156 - the whole city - are only reachable through the groups.  LONDON adds 120,
EGYPT 49, HAWAII 33, TOKYO 31, CHICAGO 3; NORWAY, CAN, CAVE and AMAZON have none.

### The scenery objects (`FUN_00037931`)

The third thing a group draws is its `.SHP` objects: 0x46-byte records that a tree node of a type other
than 2 names directly, or that the list `+0x08` holds (`count` records from `+0x08 + 2`; `FUN_000378ad`
draws only the first, and `FUN_000347d3` is the loader that reads all `count` of them and loads each
shape by name).

```
record (0x46 bytes):
+0x00 char[12]  the .SHP entry ("nyboat1.shp")
+0x0C u16        the shape handle - a runtime word FUN_000347d3 fills in
+0x0E u16        the point index: which of the group's 8-byte points (FUN_0003775f) the object is
                 anchored on - `(i16) << 6 + group origin`, which is exactly +0x10..+0x18
+0x10 i32        \  the anchor, world 16.16
+0x14 i32         >
+0x18 i32        /
+0x1C i32        the cull radius - FUN_000347d3 copies the shape's own +0x1C here
+0x20 i32        the lift along world +Y - the loader writes minus the shape's yMin (header +0x28)
+0x24 9 x i16    the 3x3 rotation, 2.14 words, row-major: [cos,0,-sin; 0,1,0; sin,0,cos] on every
                 shipped object
+0x36 u16        a visibility bit, tested against the frame's word at 0x33EF0
+0x38 u16        non-zero turns the shape to face the eye (HAWAII's palms)
+0x3A .. +0x45   zero on every shipped object
```

`FUN_00037931` is the whole draw, and it goes through the crafts' own shape drawer:

1. `word[record+0x36] & word[0x33EF0]` must be non-zero or the object is skipped.  The port gates
   every scenery object this way (`TrackSceneryVisibility`, toggled by `TrackMeshHydrator.ApplyViewMask`
   from `RaceAtmosphere.ViewMask`): NEWYORK's four carry `0x0001` and the boxes there set
   `0x0001`/`0x0021`, while HAWAII's `hawship.shp` carries `0x10` and is therefore drawn only in the
   underwater layer; the palms and stand carry `0x01` and vanish when the mask becomes `0x10`.
2. The anchor is turned into camera space through the group's own lattice (`FUN_00019746`, the pool
   `FUN_0003775f` fills), and the object's screen radius (`FUN_0001a9a4`: `(cull radius << 8) / depth`,
   `0x7FFFFFFF` once the radius passes the depth) has to exceed `[0x33CF2]`.  That is a sub-pixel cull;
   the port does not repeat it - a scale constant that depends on the original's own screen units -
   so a boat far down the river stays in the port's scene.
3. The matrix: with `+0x38 == 0` the record's 3x3 is composed with the transposed camera matrix
   (`FUN_000228a0`/`FUN_000228e5`); with `+0x38 != 0` it is rebuilt from `FUN_000227c4(obj.x - camX,
   obj.z - camZ)`, a yaw billboard, and the product's last row and column are forced to the camera's
   own plane.
4. The shape's origin is the anchor plus `+0x20` along the object's up - world +Y for a yaw matrix - and
   `FUN_00025d80` draws the shape: `FUN_00026242` transforms a pool vertex as
   `v x M >> (14 - exponent)`, the shape's own header exponent (`+0x02`, i.e. the raw vertex at 2^exp),
   and adds the origin.  A face's material index is resolved **by name** against the track's `.MAT`
   (`FUN_00026167`) exactly as a craft's shape is, so `LIBERTY`, `CROWD`, `TOP`, `LAND`, `LAND3` and
   the rest read the track's own library (`CROWD` -> `gscrowd.spr`, `TOP` -> `cantop.spr` on NEWYORK).
   A record's texture is usually a wildcard family (`chctwhl*.spr` -> `CHCTWHL3.SPR` on CHICAGO's
   `TowerH_L`), and a face whose attribute word (`+0x0A`) has bit 2 is skipped by `FUN_000260FC`
   (CHICAGO's towers use it for their closing `Dummy` face) - [shp.md](./shp.md).
5. The world position is also handed to the clipped re-draw (`FUN_0003a491` walks the `[0x33E7C]`
   clip-rect list and draws the objects whose `+0x0C` word is set again) - the rear-view/mirror pass,
   which the port does not have.

Measured with `TrackScenery.Parse`: the ten tracks name **76** objects - NEWYORK 4 (three
`nyboat1.shp` on the river at y = 0 and one `libertx.shp`, the Statue of Liberty, on its island at
y = 0.29), LONDON 13, CHICAGO 46 (the bridge, some of them in tree-less groups of one record), HAWAII
11 (its ships and its billboarded palms), EGYPT 2 (the sphinx and a stand); NORWAY, CAN, TOKYO, CAVE and
AMAZON name none.  On every one of the 76 the record's `+0x1C` is the shape header's `+0x1C`, its `+0x20`
is minus the shape's `+0x28`, and its anchor is the group origin plus the point at `+0x0E`.

The header does **not** say where the slot pool starts, and it does not need to: slots are reached
only through the graph and through the groups' runs.  A slot record:

```
+0x00 u16  type (0..31 seen across the ten tracks; NORWAY uses 0..13, LONDON up to 31)
+0x02 u16  box offset - relative to [0x33D44], the .TRC blob
+0x04 u16  neighbour 0 slot offset (0 = none)
+0x06 u16  neighbour 0 portal panel offset (a panel in this slot's box)
+0x08 u16  neighbour 1 slot offset
+0x0A u16  neighbour 1 portal panel offset
+0x0C u16  neighbour 2 slot offset
+0x0E u16  neighbour 2 portal panel offset
+0x10 u16  zero
+0x12 i32  origin x, 16.16
+0x16 i32  origin y, 16.16
+0x1A i32  origin z, 16.16
+0x1E u16  0x1E..0x1F range - a mesh/box offset, not decoded
+0x20 u16  light factor (0x0000, 0x1000 or 0x4000 seen; `FUN_00039ACA` loads it and `FUN_00039427`
           scales the track's 0x1000 ambient and 0x4000 diffuse by it, renormalising the pair)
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
* the name table after the pool end is `u16 count` + count x 18-byte records (`char[16] name; u16
  material key`), and it accounts for **every byte** from the pool end to EOF on all ten tracks.  The
  key is what a panel's `+0x0A` holds; the loader remaps it by name to the `.MAT` index
  ([trc-geometry.md](./trc-geometry.md), "`+0x0A` is a key into the name table").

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

`FUN_00038524` tests a position against those six bounds after subtracting the slot's origin, then
against the planes of the box's first-list panels (`flags &amp; 0x40 == 0`: signed distance from the
first pool corner along the panel normal at least `-256`); the harness's own slot walker in
`tools/recomp32/runtime32.c` (`slots_dump`, `auto_in_slot`) reads the bounds fields, which is why the
same numbers appear in the driver's route dump.

The slot's box also carries the **visibility word** used by the frame's draw mask: `word[box+0x16]`
(see [trc-geometry.md](./trc-geometry.md), "The draw mask and the underwater fog", and
`TrackVisibility`).  It is read as a `u16` just past the six bounds and is **not** part of the 0x14
bytes the six-fields reader consumes; `FUN_00039c58` starts the frame's mask `[0x33EF0]` at
`0xFFFF`, `FUN_00039d5a` replaces it with the current slot's word `& 0x5F` when a slot is found, and
`FUN_00039a6e` draws a box only when

```
(boxWord & mask) != 0
and not ((mask & 0x08) == 0 and (boxWord & 0x08) != 0)
```

When `FUN_000383f8` finds no slot at the eye, the mask stays `0xFFFF` and the second track pass in
`FUN_0003aa60` draws every box and scenery object (this is why HAWAII's tunnel is visible at the
entrance even though its boxes carry `0x9`; see
[trc-geometry.md](./trc-geometry.md), "The draw mask and the underwater fog").

HAWAII is the only track with more than one layer: its route boxes carry the surface mask `0x01`
and the underwater sequence `0x09`/`0x08`/`0x18`/`0x10`/`0x14`/`0x1C`; all other shipped boxes carry
one layer bit (e.g. NEWYORK's `0x0001`/`0x0021`) and draw on every mask reachable there.

`+0x02` and `+0x04` were both read as "next box / mesh offset" until the geometry was decoded.  They
are a **vertex pool** (`u16 count` + `count` x 6-byte `i16 x,y,z` in 1/1024 units) and a **panel
list** (`u16 count` + panels): the vertex reader `FUN_00038867` takes the box pointer and reads a
vertex out of `word[box+2]`, and every panel corner indexes that pool - 0 out of range on all ten
tracks.  The full byte map, both panel layouts (indices then texture coordinates), the panel's
`.MAT` record and the mesh they build are in [trc-geometry.md](./trc-geometry.md).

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
