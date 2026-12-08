# `.TRC` geometry: the boxes' vertex pools and their panels

The `.TRC` is the track's second half.  [track.md](./track.md) covers the box table a slot indexes
(`slot+0x02`) and what the containment test reads; this page is the geometry **after** the bounds: the
vertices a box owns and the panels drawn in it.

**Status: container, pools and 2-byte panel entries decoded and proved; the 6-byte panel entries and
two panel fields are not** (measured, not guessed - see "What is not decoded").

## Where it starts: the header is 0x0A bytes, the word at +0x06 points at the box table

```
+0x00 u16  size (== the entry size)
+0x02 u16  0
+0x04 u16  0
+0x06 u16  offset of the box table's count word (0x000A on nine tracks, 0x2EEA on HAWAII)
+0x08 u16  end of the box pool; the name table starts there
```

`+0x06` was read as a "format" (it happens to be `0x000A` = the header size on nine tracks) until
HAWAII's `0x2EEA` was followed: word `0x2EEA` of `HAWAII.TRC` is a **count** (114), and the records
after it walk to HAWAII's own pool end exactly.  The same holds on the other nine tracks, where the
count sits at `0x0A`: the box records are **variable-size**, each starting with its own size word, and
they tile `[count + 2, pool end)` with nothing left over - 1 211 boxes in all:

| track | count at | boxes | track | count at | boxes |
|---|---|---|---|---|---|
| CHICAGO | `0x0A` | 86 | CAN | `0x0A` | 82 |
| NEWYORK | `0x0A` | 205 | AMAZON | `0x0A` | 84 |
| EGYPT | `0x0A` | 141 | LONDON | `0x0A` | 210 |
| NORWAY | `0x0A` | 84 | HAWAII | `0x2EEA` | 114 |
| TOKYO | `0x0A` | 112 | CAVE | `0x0A` | 93 |

That is also why a slot can name box `0x0C` (NORWAY slot `0x2C88`): `0x0C` is the first record of the
table on the nine tracks that put it right after the header.  The earlier reading made the header
0x12 bytes and called the first box's size, pool and panel words "four undecoded header words"; one of
them is the record's own length.  See [trc-geometry.md](./trc-geometry.md), which also decodes the
geometry itself, and [trk.md](./trk.md) for the tree that walks these boxes.

## A box names two structures

Box record (at the offset a slot's `+0x02` gives, relative to the .TRC; the first word is the record's
size, so a box may be longer than `0x14` when it carries its pool and panel list inline):

```
+0x00 u16  the record's size (the next record is this far on)
+0x02 u16  vertex pool offset      <- the pool this box's panels index into
+0x04 u16  panel list offset       (0 = the box has no geometry: the slot cannot be entered)
+0x06 u16  ?                       (0 on NORWAY; not decoded)
+0x08 i16  x lo, x hi; y lo, y hi; z lo, z hi          the bounds FUN_00038524 tests
```

`+0x02` was read as a "next/sibling box" until the geometry was decoded.  It is not: the renderer's
vertex reader, `FUN_00038867`, is handed the **box** pointer and reads a vertex out of
`word[box+2] + [0x33D44]` as

```
+0x00 u16  count
+0x02      count x { i16 x, y, z }        shifted left 6, i.e. a value is 1/1024 of a world unit
```

and every 2-byte panel entry indexes into that pool - **0 out of range over the ten tracks** (see
"What is proved").  A sibling chain would have had to be indexed as vertices; it is not.

### The panel list

```
+0x00 u16  count
+0x02      count panels, each 0x0C + n * (2 or 6) bytes
```

A panel:

```
+0x00 u16  kind: bit 0x8000 = 6-byte entries; the low 15 bits = the entry count
+0x02 i16  normal x  \
+0x04 i16  normal y   >  a unit vector in 1/16384 (0x4000 = 1.0); NORWAY panel 0 = (-16375, 475, -198)
+0x06 i16  normal z  /
+0x08 u8   flags      (0x01,0x02,0x04,0x08,0x0A,0x0C,0x1C,0x21,0x40,0x42,0x81,0x82,0x88 all occur)
+0x09 u8   ?          (0x00..0x07 and 0x80..0x93 occur - two clusters, meaning not decoded)
+0x0A u16  ?          (not decoded; a "texture name index" is refuted, see below)
+0x0C      count x entry
```

* **2-byte entries are vertex indices into the box's pool.**  Measured over the ten tracks: every
  entry of every 2-byte panel is below its pool's count.
* **6-byte entries are not indices.**  Measured on NORWAY: 568 of 600 first words are *past* the pool
  count, and all three words stay inside the 1/16384 range - so they are kept verbatim (`Entries`) and
  nothing is claimed about them.

The count is 3 or 4 on 7 712 of the 9 568 panels in the shipped tracks (triangles and quads), and the
culling walker uses the first four entry words as a quad's corners: it takes the centre as
`(v(a) + v(c)) / 2` and the two half extents from `v(a) - v(b)` and `v(a) - v(d)`
(`FUN_0003c324`, `0x3C48E`..`0x3C52A`).  That is why a 2-byte panel's entries are read in groups of
four and why the reader keeps `Indices` in file order.

### The name table

The pool end (`+0x08`) starts the track's texture/scenery names:

```
+0x00 u16  count
+0x02      count x { char[16] name; u16 0 }       18 bytes each
```

`2 + 18 * count` accounts for **every byte** from the pool end to EOF on all ten tracks (tail 0), which
is the structural proof for both the header word and the record stride.  NORWAY has 40 (`DUMMY`,
`ROCK 2 BOTTOM`, `ROCK2TOP`, `ROCK 1 BOTTOM`, `ROCK1TOP`, `WATER TRRF`, `TRACKWALL1`, ...), CAN 52,
CHICAGO 32, TOKYO 76.

## What is proved

1. **The entry is loaded verbatim.**  An attract race on NORWAY keeps the .TRC at `0x8A8DA4`;
   `--dump-mem 8a8da4:90f7` against the file is identical for **37 102 of 37 111 bytes**, the nine
   differing bytes starting at `0x7587` - the same runtime scratch the .TRD dump shows.  The reader's
   offsets are therefore offsets into exactly the bytes the game reads.
2. **The pools and panels are the game's own structures.**  With the .TRC at `0x8A8DA4` (box `0x50CA`
   -> geometry `0x8ADED2`), `GUEST_WATCH_READ=8adcd0:400` logs `FUN_0003c324` (the culling walker)
   reading the panel kind words at `+0x02`, `+0x1A`, `+0x2C`, `+0x3E`, `+0x50` and each panel's flag
   byte at `+0x08` - the strides the reader computes from the kinds (`6 -> 0x0C + 2*6`, `3 -> 0x12`,
   `0x8003 -> 0x1E`) land exactly on those addresses.
3. **Every box every slot names parses**, on all ten tracks: 8 850 panels, and every 2-byte entry
   inside its pool (`TrackTests.EveryBoxesPanelsIndexTheirOwnVertexPool`).
4. **One box, concretely** (NORWAY `0x50CA`, the box of the first lap slot): pool at `0x50E4`, 12
   vertices, the first `(-2130, -1910, 1445)` = `(-2.080, -1.865, 1.411)` world; 14 panels, the first
   `kind=6`, normal `(-16375, 475, -198)`, flags `0x01`, indices `10,9,8,7,6,5`.

## What is *not* decoded

Written down rather than guessed - each of these was a plausible reading that the data refuted:

* **the 6-byte entries.**  Not indices (568/600 out of range on NORWAY) and not `(index, u, v)`
  (the third word of `kind 0x8004` panels is a vertex count-sized number, but the next panel's is
  `0x4000`).  Kept verbatim.  A mesh cannot be built from a wide panel until this is settled.
* **`+0x0A`.**  A texture-name index would have to be below the name count; CHICAGO's panels carry
  45..59 with 32 names, so it is not one.  Kept verbatim.
* **`+0x09`** and the meaning of the flag bits in `+0x08` (which bits say what).
* **`box+0x06`** (0 on NORWAY's boxes) and the header word at `+0x0A`.
* **the entry order inside a panel list**: the walker keys panels by their file offset, not their
  order, so the reader keeps file order and claims nothing about draw order.

## Reader

```csharp
var graph = TrackSlotGraph.Parse(trd).Value;
var geometry = TrackGeometry.Parse(trc, CollectBoxes(graph), "NORWAY.TRC").Value;
geometry.Names                      // 40 names
var box = geometry.Boxes[0x50CA];   // pool + panels
box.Pool.Vertices[0].WorldX         // -2.080
box.Panels[0].Indices               // 10,9,8,7,6,5
box.Panels[3].HasWideEntries        // true: Entries only, no Indices
```

`TrackGeometry` needs the box offsets because the box pool is **not** a flat array of fixed records -
each box is followed by its own pool and panel lists - so the only way in is the slot graph; a box is
parsed once and a structure that does not fit is a named `ContentError` (`TooShort`, `SizeMismatch`,
`BoxOutOfRange`, `ValueOutOfRange`), never a clamped read.

## Reproducing

```powershell
cd build32
$env:SLIP_RES='..\res\game'
$env:SLIP_PRESS='400000:1c:100000,600000:39:100000,800000:1c:100000'   # attract race, NORWAY
.\slipstrm32.exe ..\re\import\slipstrm.img --polls 50000000 --dump-mem 8a8da4:90f7:track\trc_ram.bin
$env:GUEST_WATCH_READ='8adcd0:400'; $env:SLIP_WATCH_MAX='40'
.\slipstrm32.exe ..\re\import\slipstrm.img --polls 50000000
```

The base `0x8A8DA4` is where this run's DPMI allocation put the entry; find it in any run by its
header, or by the `DUMMY` name at the pool end (`TRACKWALL` also works).
