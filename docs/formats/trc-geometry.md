# `.TRC` geometry: the boxes' vertex pools and their panels

The `.TRC` is the track's second half.  [track.md](./track.md) covers the box table a slot indexes
(`slot+0x02`) and what the containment test reads; this page is the geometry **after** the bounds: the
vertices a box owns and the panels drawn in it - and the mesh the two of them become.

**Status: container, pools, both panel layouts, the panel's material index, the two gate bits of the
flag byte (0x01 shell, 0x04 wall/lid) and the door bit (0x20) are decoded and proved; one panel word
(`+0x09`), the rest of the flag bits and one panel of the shipped data are not** (measured, not
guessed - see "What is not decoded").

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
+0x06 u16  second panel list offset (0 = none: the box has no scenery - 0 on NORWAY's boxes)
+0x08 i16  x lo, x hi; y lo, y hi; z lo, z hi          the bounds FUN_00038524 tests
```
`+0x02` was read as a "next/sibling box" until the geometry was decoded.  It is not: the renderer's
vertex reader, `FUN_00038867`, is handed the **box** pointer and reads a vertex out of
`word[box+2] + [0x33D44]` as

```
+0x00 u16  count
+0x02      count x { i16 x, y, z }        shifted left 6, i.e. a value is 1/1024 of a world unit
```

and every panel corner indexes into that pool - **0 out of range over the ten tracks** (see
"What is proved").  A sibling chain would have had to be indexed as vertices; it is not.

### The panel list

```
+0x00 u16  count
+0x02      count panels, each 0x0C + n * (2 or 6) bytes
```

A panel:

```
+0x00 u16  kind: bit 0x8000 = wide (textured) corners; the low 15 bits = the corner count (3..13)
+0x02 i16  normal x  \
+0x04 i16  normal y   >  a unit vector in 1/16384 (0x4000 = 1.0); NORWAY panel 0 = (-16375, 475, -198)
+0x06 i16  normal z  /
+0x08 u8   flags      (0x01,0x02,0x04,0x08,0x0A,0x0C,0x1C,0x21,0x40,0x42,0x81,0x82,0x88 all occur;
                        bit 0x20 marks a moving door panel - see [doors.md](doors.md))
+0x09 u8   the fill mode (0x00 = the panel's own polygon, then the modes below: the strip family,
                        the girder, the ceiling lights and the wire/cage modes)
+0x0A u16  material:  the index of the track's .MAT record the panel is drawn with
+0x0C      count u16 vertex indices, then (wide only) count (i16 u, i16 v) texture coordinates
```

### The corner payload: indices first, then texture coordinates

The payload is `6 * count` bytes, and it is **not** `count` records of `(index, u, v)`.  It is two
parallel arrays: `count` `u16` vertex indices, then `count` pairs of `i16` in 1/16384 (`0x4000` = the
full texture width).  The earlier "three words per corner" reading put 568 of NORWAY's 600 first words
past the pool; read as two arrays, across the ten shipped tracks:

| measurement | result |
|---|---|
| panels / wide (textured) | 8 850 / 4 812 |
| wide corners | 17 389, every index inside its own box's pool (0 out of range) |
| texture coordinates outside `[0, 0x4000]` | 0 |
| four-corner panels whose UVs are the corners of a rectangle | 2 057 of 2 375 |
| corner counts | 3 Ã— 2 205, 4 Ã— 2 375, 5 Ã— 172, 6 Ã— 38, 7 Ã— 7, 8 Ã— 7, 9 Ã— 4, 10 Ã— 1, 11 Ã— 2, 13 Ã— 1 |

The 318 quads that are not rectangles carry a cropped texture (CHICAGO's `11901/3555`, TOKYO's
`8655/15273` on a five-corner panel), which is what makes them evidence rather than a pattern read into
the data: a generator that emitted quads would only ever produce rectangles.

A **flat** panel (bit 15 clear) carries indices and no texture coordinates - it is shaded with the
record's palette shade ramp (see below).  That is the wide/flat split: 4 793 of the 4 812 wide panels name a `.MAT` record whose
texture field is set, and the 19 that do not are the exception, not the rule.

### The second panel list (`box+0x06`)

A box names **two** panel lists of the same layout.  The slot draw `FUN_00039a6e` walks the first with
`FUN_0003948c` and, when `word[box+0x06] != 0`, the second with `FUN_0003872c` right after it:

| list | word | walker | gate |
| --- | --- | --- | --- |
| the route | `box+0x04` | `FUN_0003948c` (`0x394b8: TEST AL,0x5`) | `flags & 0x05 == 0` |
| the scenery | `box+0x06` | `FUN_0003872c` (`0x38736: TEST word[EDI+8],0x15`) | `flags & 0x15 == 0` |

`FUN_0003872c` is `FUN_0003948c` with one extra bit in the gate (bit 4) and one gate fewer; the panels
are the same records, index the same pool and carry the same `+0x0A` material.  What differs is what
they *are*: on NEWYORK the first list of the boxes holds the road (`TrackFloor1` 41 panels, `TrackWall1`
3, the `SDFloorLight` cage of the 0x8F cells 240, the `Refuel` signs), and the second list holds the
whole city - the 33 `Tower` panels (materials 11..37), the 33 `SkyLine` panels (38..42), the 34 `Water`
panels (45, `nyriv*.spr` - the river the track runs over), the two bridge decks (8, 9), the six
`Cage Inside`/`Cage Outside` stands (43, 44) and `land`/`land2`/`land3` (5..7).

The boxes themselves are reached through the .TRD's group table, not through the slot graph: see
[track.md](./track.md), "the scenery a group draws".  Both lists are drawn for every slot the renderer
draws, in that order - which is why a slot's *second* list panel is painted after its first list's.

### `+0x0A` is a key into the name table, remapped to the `.MAT` record at load

The panel word is **not** a `.MAT` index.  It is the id that selects a record in the `.TRC`'s own
name table (the record's `+0x10` word), and the loader remaps every panel from that name to the
track's `.MAT` library (`FUN_00038b31`, corrected 2026-12-15):

```
FUN_00038b31  loop over the box table (`TRC+0x06`), both panel lists of every box:
  FUN_00038b9f  panels: DX = word[panel+0x0A] & 0x7fff
                FUN_00038c03: scan name records for word[record+0x10] == DX
                if found: ESI = record name; DX = FUN_0001a024(name) (case-insensitive
                          lookup of the 16-byte name in the active .MAT runtime table)
                          if that lookup fails, set bit 15
                if no record: set bit 15
                store DX back into word[panel+0x0A]
  after the panels: for each name record, FUN_0001a024(record name) -> word[record+0x10]
                = the .MAT index (or left unchanged when the name is absent)
FUN_0003948c  when a panel word has bit 15 set (`TEST DX,0x8000; XOR EDX,EDX`) it uses
              material 0.
```

Names are the track's surfaces - NORWAY's records are `Dummy`, `Rock 1 Bottom`, `TrackFloor1`,
`TrackWall1`, `TrackRoof1`, `Tunnel1/2`, `Grass T`, ... - and the flat / wide split follows the
resolved record's texture field, exactly as the two layouts above require.  Nine of the ten tracks
happen to have `.TRC` keys equal to the `.MAT` indices; **HAWAII does not**: its name table has
`HAWVOLCANO3B` at key 31 (.MAT record 30) and `HAWVOLCANO3T` at key 32 (.MAT record 31), so 760 of
its 933 panels change material on the remap.  In particular box `0x32c6` panel 5 (offset `0x3497`)
holds key `31`, which resolves to `HawVolcano3B` (the rock wall, `hawvl3b*.spr`), not material 31
`hawVolcano3T` (the tree-line silhouette, `hawvl3T*.spr`).

**NEWYORK's box `0x125c`, panel 4** holds `0x8048` (32 840): bit 15 is masked, key `0x48` (72) has no
name-table record, so the loader sets bit 15 again and `FUN_0003948c` uses material 0.  The reader
records the raw word when no `.MAT` is supplied (the host test pins the outlier) and the resolved
index when one is.

The count is 3 or 4 on 7 712 of the 9 568 panels in the shipped tracks (triangles and quads), and the
culling walker uses the first four entry words as a quad's corners: it takes the centre as
`(v(a) + v(c)) / 2` and the two half extents from `v(a) - v(b)` and `v(a) - v(d)`
(`FUN_0003c324`, `0x3C48E`..`0x3C52A`).  That is why the reader keeps the indices in file order.

### The name table

The pool end (`+0x08`) starts the track's texture/scenery names:

```
+0x00 u16  count
+0x02      count x { char[16] name; u16 material key }       18 bytes each
```

The last word is the key a panel's `+0x0A` holds for that surface (the `+0x10` word the remap pass
above searches; an earlier reading called it zero).  `2 + 18 * count` accounts for **every byte** from
the pool end to EOF on all ten tracks (tail 0), which is the structural proof for both the header word
and the record stride.  NORWAY has 40 (`DUMMY`, `ROCK 2 BOTTOM`, `ROCK2TOP`, `ROCK 1 BOTTOM`, `ROCK1TOP`,
`WATER TRRF`, `TRACKWALL1`, ...), CAN 52, CHICAGO 32, TOKYO 76.

## A surface laid on another (the decals)

Some surfaces in the data lie **exactly** on other surfaces, with no gap at all.  Every track's water
does it: CAN's 37 up-facing water panels share their corners with `TRNCFloor1`/`TRNCFloor2` to the last
unit of 1/1024 and have the same height, AMAZON's 140 share with `TRNC Bank1`/`TRNC Bank2`, CAVE's and
NORWAY's with their own floors.  The water polygon is one panel over a *subdivided* floor - the classic
way to lay a decal on a surface.

Measured across the ten tracks (`build32/zfprobe`, a scratch tool: it counts panels of one box that lie
in one plane and share pool indices):

| track | coincident pairs (panel counts) |
|---|---|
| CAN | `TRNCFloor1` + `WaterTRRF` 43, `TRNCFloor2` + `WaterTRRF` 37 |
| AMAZON | `TRNC Bank1` + `WaterTRRF` 71, `TRNC Bank2` + `WaterTRRF` 69 |
| CAVE | `Water_D` + `Water_DD TRRF` 6 |
| NORWAY | water over its floor, plus `Rock1Top` + `Rock2Top` 2 |

The original has **no depth buffer** (it draws whole polygons; docs/race-screen.md's view routines never
touch a z value), so it resolves such a tie by *draw order*: the surface painted later wins.  Which of
the two is painted later is the panel's position in its box's panel list (see below); the flags at
panel `+0x08` - the one field that differs between the two layers (`0x82` for water, `0x42` for the
floor under it) - are still undecoded.

### Which of the two is the overlay

The two layers can be told apart by shape, and the test has to be asymmetric: a *tiled* floor shares
every corner with its neighbours, so "all my corners are shared" is true of the floor as well.  What is
not symmetric is **containment**: the coarse surface laid over a finer tiling contains the finer panels'
centres, and they do not contain its.  Measured on CAN's 1 166 panels (`FindOverlays` does exactly this):

| | panels whose polygon contains another coplanar panel's centre | whose centre is contained by another |
|---|---|---|
| `WaterTRRF` | **37** | 5 |
| `TRNCFloor1` | 1 | 45 |
| `TRNCFloor2` | 1 | 35 |
| other | 13 (a few rock, bank and wall panels, same situation) | â€” |

So the river is the overlay, the floor it lies on is what is covered, and the 37 water panels are the
ones that must win the tie.  (The two floor panels that also contain a centre are a floor laid over its
own twin where the river's floor is doubled - the same decal situation, and they get the same treatment.)

**What the port does with it**: `TrackMeshBuilder.FindLayers` finds the two relations over the whole track
(a river runs across several slots, so the test must see the whole track, not one box) and turns them into
a **rank** per material group, which sorts the submeshes:

* a record whose panels mostly drop onto other surfaces is an *overlay layer*, and the overlays follow the
  file's own record order - CAN's river is record 30, the bank that carries its sand fringe record 41;
* a *covered* surface draws after the layer over it, because the file paints it later.

**The picture is cut out, not the panel chosen by what lies on it.**  A family member that stores a
transparent index is drawn for *every* panel of the record: the shore's blue band is the river, so it is
water wherever the strip is drawn - the tree stands under the water, over it, or beside it, and the
picture does not change.  `TextureFamily.Resolve(registry, family, preferTransparent)` therefore always
asks for the member whose header `+0x08` names a transparent index (docs/formats/spr.md, the game's own
transparency rule), and `SpriteTexture` uploads those pixels with alpha 0; the track shader drops them
(`_Cutoff`).  CAN's `canfl1*` is the measurement: `canfl12` is the brown shore with the river as an
opaque blue band (1 559 px of index 169), `canfl13` is the same 320x20 picture with that band
transparent (1 572 px of index 0), so the cut-out member is what lets the water show through the shore.
An earlier build passed the cut-out member only for the panels a river panel happened to cover, which
left the strips along the water's edge - their centres fall outside the water polygon - drawn with the
opaque band: 23 of CAN's 85 shore panels, 17 488 px of one camera.

The rank a group gets from `FindLayers` is then only the *submesh* order, and it matters only as the
tie-breaker between panels of two different boxes: the tie inside a box is settled by each panel's own
index in the box's panel list (below).  A *covered* surface still draws after the layer over it, because
the file paints it later and its cut-out hole is what gives the river a ragged coast: the shore's alpha
cuts the water quad instead of the other way round.

**The tie inside a box is settled by the panel's own index in the box's panel list.**  A box draws its
panel list front to back in that order (`FUN_00039ACA`, which walks the list and hands each panel to the
drawer), so two coincident panels of one box are separated by *which of them comes later in the list* - a
per-panel fact, and the same material pair can be ordered both ways in different boxes (CAN's
`TRNCFloor1`/`TRNCFloor2` overlap 6 times one way and 5 the other; the bank lies before the floor in box
`0x4842` and after it in box `0x1134`).  So `TrackMeshBuilder` writes each panel's index into the mesh
(`TEXCOORD1.x`, `TrackMeshBuilder.PaintChannel`) and the track shaders subtract `index * LayerDepthBias`
from the fragment's interpolated view depth before projecting it to `SV_Depth`; the depth test then
resolves a coincident pair exactly as the file paints it.  The lean is in **world units**, not NDC:
one pool unit is 1/1024 = 0.0009766 world units, and `LayerDepthBias` is 0.001 so one paint step clears
a one-pool-unit discrepancy.  CAN box 0x4e06 panel 7 (`WaterTRRF`) has one corner one pool unit above the
bank (`TRNCBank`, panel 11, painted four steps later); the old 1e-6 NDC step happened to shrink below that
pool unit at close range and let the water clip triangular holes through the bank texture, while growing
to a much larger world offset at distance.  A world depth lean is fixed at every distance and stays
well below `SpanQuadsLean`.

The lean must be *towards* the camera, and on a reversed-Z target that means *adding* to the stored
depth - the first version subtracted and pushed the later panel behind the earlier one, which is what
hid CAN's sand bar (`TRNCBank`, the box's 10th panel) under the river (its 2nd).

**Two slots of one group place the same polygon.**  A box pair can carry the same wall twice: LONDON's
slot 0x50c2 (box 0xc) puts a wide panel 0 (`0x8004`, `lonbank*.spr`) where slot 0x5216 (box 0x8865) puts
a flat panel 0 (`0x0004`, RightBank's shade ramp with mode 0x07 spans) - the same four world corners and
normal (-190, 0, -16383).  The original draws both (no dedupe across slots - `FUN_0003a597` keys by slot
offset) and has no depth buffer, so the last one painted wins; the group's tree walk decides which
(`FUN_000273c8`, front side: child B, value, child A).  Their per-box panel index is 0 for both, so the
paint index cannot separate them and the depth test fought (and the flat panel's spans, leaned by
`SpanQuadsLean`, sat in front of the wide panel).  `TrackMeshBuilder.CoincidentRecesses` orders an
identical-polygon cluster inside one scenery group by `TrackScenery.SlotDrawRank` then panel index and
steps every earlier panel back by `DuplicatePanelRecess` (0.10 world units = `SpanQuadsLean` + 0.02) in
`TEXCOORD2.y` (`panel.y`); both track shaders add that world distance to the fragment's interpolated
view depth before writing its device depth (`SV_Depth`; `SlipTrackDepth` in `PaletteLit.shader`), so the
last-drawn panel wins deterministically and the earlier one's spans end 2 cm behind it.  Pairs that cross
groups keep the paint order (the port does not walk the `.TRK` group order).  Measured on the shipped
tracks: LONDON recesses 2 panels, TOKYO 16, CAVE 6, AMAZON
60; CHICAGO, CAN, EGYPT, HAWAII, NEWYORK and NORWAY none.

**A rank never moves a vertex.**  The original composes every corner as `(i16 pool value << 6) + slot
origin` in 16.16 (`FUN_00038709` adds `[0x33D70..78]`, which `FUN_00039ACA`/`FUN_00039E67` set from the
slot's `+0x12`/`+0x16`/`+0x1A`) and nothing else, so the river and the bank over it are coincident in the
running game as well.  An earlier build lifted each rank by 5 cm along its normal to separate the layers;
that displaced the mesh the user drives through - the river floated up to 45 cm above the canyon floor -
and it was not what the original does at all.

Measured, not assumed:

| what | measurement |
|---|---|
| the tie is exact | the vertical stack at CAN's bank panel (54.22, 93.03) is two surfaces, both at y = 16.000: `WaterTRRF` and `TRNCBank` - and the running game computes 16.000 for both (`0x38709` traced on an Arizona lap: the river's corners are 1 048 576 and the pool behind the dam 1 094 784 = 16.000 and 16.705, exactly the file's `slot.origin + pool vertex`, with no rank in either) |
| a raster offset cannot fix it | at `Offset 0,-4` (the bank) against `0,-1` (the river) the bank painted **0 px** of the frame; only `0,-1000` made it visible (a 3 181 px patch) - and where the two surfaces are a fraction of a unit apart (`WaterTRRF` spans y 16.0..16.7 across the track) a unit offset never wins.  The `Offset` properties are gone |
| the paint index is the file's order | CAN box `0x4842` lists `WaterTRRF` 2nd, `TRNCBank` 10th and `TRNCFloor2` 11th/12th; box `0x1134` lists `TRNCFloor1`/`2` 10th/11th and `TRNCBank` 12th |
| the paint index is what restores the bar | from a camera over that panel the sand bar paints only when the later panel leans towards the camera: with the lean flipped it is 0 px and the river's own dark edge shows instead |
| the draw order fixes it | from a camera over that panel the bank paints **5 657 px** on its own; with the panels leaning by their paint index the sand strip sits on the river with the water showing through its holes, and the river keeps its winding shore - reference frames in `build32/reference/` |

An earlier reading of this section claimed the offset reproduced the painter's result.  That was wrong:
the river was visible *because the floor under it used the cut-out family member* (see "the texture
pass"), not because the offset worked - and the bank, which has no cut-out twin under it, was never
drawn at all.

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
3. **Every box every slot names parses**, on all ten tracks: 8 850 panels, every corner index inside
   its own pool (17 931 flat + 17 389 wide).  `TrackTests.EveryBoxesPanelsIndexTheirOwnVertexPool`,
   `...TheWideCornerPayloadIsIndicesThenTextureCoordinates`,
   `...ThePanelMaterialIndexNamesARecordInTheTracksOwnMaterialLibrary`.
4. **One box, concretely** (NORWAY `0x50CA`, the box of the first lap slot): pool at `0x50E4`, 12
   vertices, the first `(-2130, -1910, 1445)` = `(-2.080, -1.865, 1.411)` world; 14 panels, the first
   `kind=6`, normal `(-16375, 475, -198)`, flags `0x01`, material 28 (`TrackFloor1`), indices
   `10,9,8,7,6,5`.
5. **One wide panel, concretely** (NORWAY `0x6873`, panel 2): `kind=0x8004`, pool of 12, indices
   `10,4,5,11` and texture coordinates `(0,0) (8192,0) (8192,16384) (0,16384)` - half the texture
   width, the full height, in corner order.
6. **The panels are planar**, which is what makes them polygons at all: 0 of 8 850 corners sits more
   than 1/16 world unit off the plane through its first corner along the stored normal.

## The mesh

`TrackMeshBuilder` (in `Slipstream.Game`, the Unity side) turns the two files into one `Mesh`:

* **Placement is the game's own composition.**  The culling walker reads the slot's 16.16 origin
  (`ESI+0x12`) and adds it to the panel centre it built out of the pool (`0x3C518`..`0x3C52A`), so a
  corner is `slot.origin + pool vertex`, with the pool value in 1/1024 of a world unit.  The graph
  reaches 814 slots over the ten tracks and every one of them names its own box, so a track mesh is
  "every reachable slot's box, placed at that slot's origin" - 8 850 panels, 35 320 corners.
* **The vertices stay in the game's own axes** (`x, y, z`, `+Y` up).  The simulation's positions - slot
  origins, entity records - live in that frame, so a track mesh and a placed craft share one coordinate
  system.  The `.SHP`/`.ART` builders use the same frame and no correction (the model's `+Z` is its
  nose, the third column of the entity matrix - see [shp.md](./shp.md), "The Unity side").
* **Triangulation is ear clipping in the panel's plane**, not a fan: 158 of the 8 850 panels are
  concave (a fan would cover area outside them) and 303 have a collinear corner (a fan emits a sliver
  there).  Each triangle is wound to agree with the stored normal - the file does not say which side is
  front, and the palette material draws both.
* **One submesh per `.MAT` record** the panels name, in the order the course first names them; a
  flat panel samples the track's own `.PAL` LUT at an index **inside the record's shade ramp**, which is
  what its three bytes really are - see "a flat panel is a shade, not a colour" below.  A panel whose
  material word is not an index (NEWYORK's one panel) uses record 0.
  The textures themselves are a later pass ([tier-b-plan.md](./tier-b-plan.md)): the UVs are in the mesh
  and the record names its `.SPR`.
* **A textured surface is its picture, cut out where the picture says so.**  The `.SPR` header names a
  transparent palette index (`0xFFFF` = opaque; docs/formats/spr.md), and the original's blitter skips
  those pixels (`FUN_000328e8`).  `SpriteTexture.Build` uploads them with alpha 0 and
  `PaletteTexturedLit` drops them (`clip(tex.a - _Cutoff)`), which is what makes the river's edges work:
  CAN's bank strips (`TRNCBank` â†’ `cansnd3.spr`, `TRNCDarkBank` â†’ `canbkd2/3.spr`, both 280x105 / 54x20
  with index 0 transparent) and the floor's cut-out variants (`canfl13`, `canfl23`) are *supposed* to
  show the water through their holes.  Without the cut-out they painted a solid blue slab across the
  river, because an opaque material ignores alpha.  Measured on the race scene's frozen camera: turning
  the cutoff off changes 484 of 64 000 pixels, all inside the river band.
  The record's three bytes do **not** tint a textured surface either - they are the shade ramp of a
  *flat* one (CAN's water record is (166,170,9) while its picture is blue), and the panel's V counts down
  from the picture's top row, so `TrackMeshBuilder.TextureCoordinate` flips it for Unity's bottom-up
  sampling.  Track pictures are sampled with `TextureWrapMode.Clamp`: every wide panel's UVs lie inside
  `[0, 1]`, and `Repeat` made interpolation at a shared panel edge wrap to the opposite edge of the
  picture - hairline seams along NORWAY's snow-cap / rock / floor boundaries, removed by clamping each
  panel edge to its own texel.
* **A flat panel is a shade, not a colour.**  A `.MAT` record's bytes at +0x10/+0x11 are the two ends of
  a ramp of *palette indices*, and the renderer paints an untextured panel with an index inside it:
  `FUN_0001a290` / `FUN_0001A1C8` do `EAX = mat[+0x14] - mat[+0x10]; MUL BP; SHRD AX,DX,0xe; ADD EAX,mat[+0x10]`
  (`0x1a313`..`0x1a321`).  `BP` is a shade in 2.14 computed **per slot** from the slot's `+0x20`
  light flag (`FUN_00039ACA` loads it at `0x39ADA` and calls `FUN_00039427`): ambient = `0x1000 * flag >> 14`
  and diffuse = `0x4000 * flag >> 14`, published through `FUN_00019560`/`FUN_00019571` whose `FUN_0001958F`
  renormalises the pair to 0x4000.  A full-light slot (`0x4000`) settles at ambient **3128 (0xC38)** /
  diffuse **13255 (0x33C7)**; a dark slot (`0x0000`) is 0/0.  A flat fill takes `FUN_0001C4B6`: `Factor16`
  is a fixed shade, all-zero factors return ambient + diffuse, otherwise `Factor18` scales ambient and
  `Factor1A` scales the diffuse term from the panel normal against the light (the light is straight up
  at `[0x181F8]+0x18..20 = (0, 0xC000, 0)`, a signed -1.0, and the dot is negated, so the term is
  `max(0, n.y)`); `Factor1C`'s third term is zero on this path.  A high mode's passes/spans use only the
  slot's diffuse shade (`FUN_0001A1C8`); a low mode's spans step the flat-fill index by ±1
  (`FUN_0001A98C`) and return the record's B byte (+0x12, runtime +0x50) when they fall below the ramp's
  base.  `TrackShading` holds the integer arithmetic, `TrackMeshBuilder` bakes flat and diffuse shades
  into `TEXCOORD3` (mesh.uv4 x/y), and `TheFlatSurfaceTakesItsColourFromTheRecordsShadeRamp` /
  `TheSlotLightAndMaterialFactorsSetTheBakedBrightness` pin it.
* **The walker's own fill is one palette index (mode 4 adds procedural noise).**  `+0x09 < 0x80` is the
  *low* half of the mode dispatch (`0x39510`/`0x395A8`): the walker projects and clips the panel and
  fills it through `FUN_00019DD8` -> `FUN_0001DFA8`.  For an untextured record the path calls
  `FUN_0001CCE9` once (its flat shade from `FUN_0001C4B6` plus the slot light), stores the single index in
  `[0x18218]` and fills the polygon solid with `FUN_0002D1CF`; only a material shift turns that into fill
  mode 4 (`FUN_000312D4` adds a masked LCG draw in 0..`(1<<shift)-1` per pixel), and only the
  `0x4000` branch of `FUN_0001DFA8` builds per-corner colours through `FUN_0001CE38`.  A *high* mode
  (0x86..0x8F) paints its passes at the slot's diffuse shade instead, so the two fills are two material
  groups (`TrackMeshGroup.IsShadedFill`/`UsesFlatFillShade`, `_UseBakedShade`/`_FlatShadeSource` in
  `PaletteLit.shader`).  CAN's `TrackOuter1` has all four factors zero, so both the pitched deck and the
  vertical mode-0x07 girder plane take ambient + diffuse and paint at the top of the 9..22 ramp (the
  measured 20..22 / 8-bit 105, 109, 117), not the old constant 0x1000.
* **A flat panel is drawn as three polygons plus a six-row span pattern.**  `FUN_0001a1c8` returns the shade and
  its two neighbours (`0x1a27b`/`0x1a27c`), and the mode's routine fills the panel body, then a loop over
  the mode's own table (`0x410b8` for mode 9, `0x40bbc` for 6, `0x4124c` for 0x0A, `0x40dd8` for 0x87/0x88)
  calls `0x19f48` with colour+1 or colour-1 per record - a procedural stipple mapped onto the panel's
  corners by `FUN_0001ab34`/`FUN_0001ac5d`, never a `.SPR`.  Two further passes use a **second material**
  (`[0x3f034]`, measured 15 = `SDYellow`) and draw the yellow edges of the road.  All of that is
  transcribed for the six strip modes `0x86`..`0x8B` (see "The strip pattern" below); mode `0x8B` is the
  one that has no stipple.
* **Which member of a texture family a panel uses is decided by what lies on it.**  A surface with another
  layer laid over it draws the family's *cut-out* member, a bare one the ordinary member
  (`TextureFamily.Resolve(registry, name, prefer)`; the predicate is "this sprite's header names a
  transparent index", `TrackMeshHydrator.TransparentMember`).  The data proves the pair exists for exactly
  this reason: CAN's tunnel floor family `canfl1*` holds `canfl12` (the shore picture with an **opaque**
  blue water band) and `canfl13` (the same picture with that band **transparent**), and `canfl2*` holds
  `canfl22`/`canfl23` the same way.  CAN's 74 covered floor panels draw `canfl13`, its 21 bare ones
  `canfl12` - two groups, since they resolve to different pictures.  A family whose members resolve alike
  stays one group (`TrackMeshBuilder.Build` keys the groups by the resolved picture, not the raw family).

Measured on NORWAY: 82 slots, 976 panels, 3 852 corners, 40 material slots, bounds
`(63.16, 7.33, 79.62)` world units.  The scene is `Assets/Scenes/35_TrackPreview.unity` (opened by
`Slipstream.Editor.TrackPreview.Render`), the bake writes
`Assets/Generated/Meshes/norway.trd.asset` and `Assets/Generated/Tracks/norway.trd.prefab`, and the
player rebuilds the same mesh from the archive through `TrackMeshHydrator` - which
`AssetPipelineTests.TheBakedTrackEqualsTheRuntimeBuild` compares field by field.

## The strip pattern: `+0x09` modes 0x86..0x8B

`+0x09` is the *fill mode*: `FUN_0003F2C8` (`0x3F2DF`: `AND EBX,0xFF`) indexes the table at `0x3F10C`
(modes >= 0x80) or `0x3F080` (below) and calls the mode's routine.  Most modes fill the panel's own
polygon; the six strip modes fill **three slot polygons and a list of spans out of a block of
vertices** the mode builds from the panel first.  This is what draws the tunnel floor and the start
line, and it is why they have no texture: the mode never blits a picture, it fills shapes.

**Wide panels with a picture never reach the mode dispatch.**  In `FUN_0003948c` (and the scenery
walker `FUN_0003872c`) a panel whose kind has bit 15 set and whose material record names a picture takes
the texture path through `FUN_00019e0d` (the sprite blit) and returns before `FUN_0003F2c8` is called;
its `+0x09` value is ignored.  Only a flat panel (or a wide panel whose record names no picture, which
falls back to the walker fill) runs the fill mode.  Measured in the shipped data: 4 561 wide panels
carry `+0x09` 0x00, while 468 of them still hold 0x02, 115 0x03, 15 0x04, 84 0x05, 84 0x06 and 26 each
of the strip modes 0x86..0x88 - those mode words are not drawn; the picture is what the renderer shows
(CHICAGO's `Light Wall A` at box `0x6526` panel 2 and `redarrows_d` at box `0x428e` panel 3 are both
wide `+0x09` 0x02 and both draw their family's sprite).  `TrackMeshBuilder.PatternFor`/`LightFor`
therefore return null for a wide panel whose record has a texture name, and `Group` only attaches a
texture id when the panel is wide (`panel.HasWideEntries`); a flat panel with a textured record draws
the record's flat ramp, as `FUN_00019e0d` does when bit 15 is clear.

The block (`FUN_0003F32A`): the panel's own corners are projected and stored in the first slots
(`FUN_00019750` writes `+0x14 = 1`, the projected `+0x00/+0x04/+0x08`, slot = the panel's index
order), then `FUN_0001DCF7` fills the rest from a word table in the code segment.  **Every generated
slot is the midpoint of two earlier slots** (`FUN_0003F4F2` projects both and halves the sum), so the
block is a dyadic subdivision of the panel: the records are 64 bytes, `+0x14` is the projected flag,
`+0x00/+0x04/+0x08` the projected position and `+0x24/+0x28` the two parent slots.  Measured on CAN's
tunnel floor (slot `0x87A`, box `0x6543`, panel 9, `+0x09` = `0x89`) in the running game: slot 3 is
`midpoint(0, 1)` and the record's projected x was `(-59164 + 62864)/2 = 1850 = 0x073A`, exactly the
value; slots 4, 5, 10 and 11 check out the same way.

The mode routine then fills, in order, `FUN_0003F53B` per pass and `FUN_00019F48` per span:

| mode | routine | block | passes | spans |
|---|---|---|---|---|
| `0x86` | `FUN_00040AB8` | `0x40C18`: 4 corners, 44 slots | `0x40BA4` (0,1,11,6), `0x40BAC` (8,13,2,3), `0x40BB4` (6,11,13,8) | `0x40BBC`, 15 records |
| `0x87` | `FUN_00040CCC` | `0x40DFE`: 3 corners, 29 slots | `0x40DC2` (1,12,7,0), `0x40DCA` (2,5,14), `0x40DD0` (7,12,14,5) | `0x40DD8`, 6 records |
| `0x88` | `FUN_00040E76` | the same `0x40DFE` | `0x40F6C`, `0x40F74`, `0x40F7A` - the same three lists | `0x40F84`, the same 6 records |
| `0x89` | `FUN_00040FAA` | `0x410DE`: 3 corners, 29 slots | `0x410A0` (12,2,0,7), `0x410A8` (1,14,5,5), `0x410AE` (5,14,12,7) | `0x410B8`, 6 records |
| `0x8A` | `FUN_00041156` | the same `0x410DE` | `0x4124C`, `0x41254`, `0x4125A` - a copy of `0x89`'s | `0x41264`, the same 6 records |
| `0x8B` | `FUN_0004128A` | `0x41356`: 4 corners, 14 slots | `0x4133E` (0,1,11,6), `0x41346` (8,13,2,3), `0x4134E` (6,11,13,8) | none - the routine never calls `FUN_00019F48` |

Every pass record is **four words**: the listing at `0x40BA4`..`0x40BC0` holds `0,1,11,6`,
`8,13,2,3`, `6,11,13,8`, and `0x410A0`..`0x410B6` holds `12,2,0,7`, `1,14,5,5`, `5,14,12,7`.  The
3-corner mode writes its middle pass as a quad with its third slot repeated (`5, 5`), which is the
triangle that panel needs; the 4-corner mode's middle pass is a genuine quad, and its fourth slot is
the **far-left corner (slot 3)** - read as three slots it leaves a triangular hole along one long edge
of the panel (measured: 190 of 3600 samples of box `0xac66` panel 2 uncovered, widest at the far edge,
which in perspective is a crack that widens towards the camera), which the three passes then close
exactly.

The first two passes take the block's **second material** and the third the panel's.  The second
material is looked up by name: `FUN_0001A05F` compares four dwords of each 0x54-byte runtime entry
against a constant, and on every strip panel of a CAN race the index it stores in `[0x3F034]` is
**15 = "SDYellow"** (ramp 80..92: diffuse shade 13255 gives palette 89, flat ambient+diffuse gives 91).
The spans alternate the panel colour `+1` and `-1` (`[0x3F06C]`/`[0x3F068]`, measured 8 and 6 around
TrackFloor1's 7 in the old fill probe; with the slot light the flat fill index is 17 and the spans step
to 16/18 or fall to record B when the base is crossed).

A span is painted **over** the surface it belongs to - the walker fills the panel or its passes first
and the mode's `FUN_00019F48` loop draws the lines afterwards - and the original has no depth buffer, so
a span always overwrites.  In the port the two are coincident geometry, and half a paint step (a span's
`TEXCOORD1.x` is `panelIndex + 0.5`) is 5e-7 of NDC, which is inside one quantum of a 24-bit depth
buffer at any track distance: that is why the bridge's struts fought their own background.  The span
groups therefore lean towards the camera by `TrackMeshBuilder.SpanQuadsLean` (0.05 **world** units, the
same unit and value the ceiling lights use) - the measured warp being 0.00118 units at worst over 3 816
span quads of the seven shipped tracks that have them - and the body underneath is not leaned
(`TrackMeshTests.TheStrutsLeanOverThePanelTheySitOn`).

For the 3-corner mode the six spans come out at constant barycentric `lambda0` = 1/8 .. 6/8, each
running from `lambda1` = 1/8 to the edge `lambda0 + lambda1 = 1`; the three passes are the bands
`lambda1 <= 1/8` (border, 15/64 of the panel), `lambda1 >= 7/8` (border, 1/64) and the trapezoid
between them (body, 48/64) - areas measured from the emitted mesh, so the transcription is checked
against the panel it replaces, not against a picture.  The 4-corner mode tiles the same way once the
middle pass has its fourth slot: the bands `v <= 1/8` and `v >= 7/8` (12.5% each, borders) and the body
between them (75%), so every point of the panel's quad is inside one of the three
(`TrackMeshTests.TheFourCornerStripTilesItsPanel`).

Beyond a projected depth of `0x29B300` (~41.7 units) the mode takes its far branch (`0x41080`) and
fills the panel flat with the panel material's ramp instead; the port always draws the near form,
because the port's own resolution keeps the bands visible further out (a documented choice, not a
rule).

`0x87` and `0x88` are the **same fill**: their routines and both table sets are word for word identical
(the border colour is parked in `0x40DC0` in one and `0x40F6A` in the other), so one transcription serves
both, exactly as with `0x89`/`0x8A`.  `0x8B` is `0x86`'s three passes over a **14-slot** block (its
descriptor holds only the first ten midpoint pairs of `0x40C18`'s block) and draws no spans at all, so
that strip is the two bands and the body without the ramp dashes.

Every transcribed mode's three passes tile the panel they replace, and
`TrackMeshTests.EveryStripModesPassesTileThePanel` samples each mode's own table to hold that: the panel
is the block's first `CornerCount` slots, so a pass is a set of points of that square or triangle and a
gap shows up as an uncovered sample.

## The bridge: `+0x09` mode `0x07` (girder lines over a flat fill)

The low table at `0x3F080` dispatches modes below `0x80` (`0x3F2ED`: `SHL EBX,2; CALL [EBX+0x3F080]`), and
its entry 7 is `FUN_00040523`.  It builds the block from the descriptor at `0x405E2` (4 corners, 44 slots,
words from `0x405E6`; a *different* subdivision from mode `0x86`'s `0x40C18`) and then loops over the 16
records at `0x40580`, calling `FUN_00019F48` for each and never calling `FUN_0003F53B` at all - so *the mode
itself* draws only lines.

What makes the surface **solid** is the walker, not the mode: for every mode below `0x80` it calls
`FUN_00019DD8` *before* dispatching (`0x395B2`, reached from `0x39514`'s `CMP byte ptr [EDI+9],0`), and that
path fills the panel's own polygon - `FUN_0001BA7D` sets `[0x1820F] = 0` (the flat-polygon draw of
`FUN_0001AE47`) and `[0x18217] = FUN_0001CCE9()`, the record's ramp shade.  The same `[0x18217]` is what the
mode then steps `+1`/`-1` from (`FUN_0001A98C`), i.e. the girder lines are drawn **on** the panel's fill.  A
*high* mode (`0x86`..`0x8B`) has no such base: the walker calls `FUN_0001995B` there (`0x39640`), which only
projects and clips, and the mode's passes are the whole fill - which is why those passes have to tile the
panel.

The records close four elongated quadrilaterals of four segments each, and inside a group the first two
segments carry the flag word `0` and the last two carry `1`, i.e. the two long edges take different shades
and the pattern reads as relief:

| outline | segments (slots) | shades |
|---|---|---|
| 1 | 24→23, 23→42, 42→43, 43→24 | +1, +1, −1, −1 |
| 2 | 21→20, 20→39, 39→40, 40→21 | +1, +1, −1, −1 |
| 3 | 17→16, 16→35, 35→36, 36→17 | +1, +1, −1, −1 |
| 4 | 14→13, 13→32, 32→33, 33→14 | +1, +1, −1, −1 |

The colour is the current ramp entry `+1`/`-1` (`FUN_0001a98c` with `EBX = +1` then `-1`), the same pair of
steps the strip modes' spans use - on CAN's `TrackOuter1` (ramp 9..22, filled at 12) that is 13 and 11.

Only CAN uses the mode, on 12 panels: the eight `TrackOuter1` panels of the bridge (boxes `0x2E40` and
`0x2B7A`) and the four `DamSide` panels of the dam (`0x04AE`).  Measured on `0x2E40` panel 9 (slot `0xF28`),
the four outlines come out as four vertical struts side by side across the panel's face, 0.28 world units
wide and 0.45..0.57 tall - the bridge's girder.

`FUN_0003F32A` projects exactly the **descriptor's** corner count (4) and never looks at the panel's own
count, so `0x2E40` panel 11 - which has five corners - draws the same four-corner pattern with its fifth
corner ignored (its *body*, though, is filled from all five, because `FUN_0001BA7D` takes the panel's own
count).  The port does the same (`TrackMeshBuilder.PatternFor` accepts a panel with more corners; a panel
with *fewer* keeps the flat fill, because the original would project past the end of its list), and the mesh
carries **32 span triangles per panel in the `+1`/`-1` groups plus the panel's own polygon in its plain
group** - two triangles, three for the five-corner panel: measured on CAN, the bridge is eight `TrackOuter1`
panels drawn that way (boxes `0x2E40` and `0x2B7A`).

## The ceiling lights: `+0x09` mode `0x01`

The other procedural fill: mode `0x01` (`FUN_0003F5BE`, `0x3F080[1]`) never fills the panel either.  It
builds a block of **146 slots** from the panel's four corners (`FUN_0003F3C4` with the descriptor at
`0x3F810`: four corners, `0x92` slots, then the midpoint pairs - the same dyadic rule, but the slots are
*not* in dependency order: `0x8E..0x91` are the 1/32 inner corners and slots 81, 129, ... reference
them, so a slot's weights have to be resolved recursively, which the block allows - no cycles) and fills
**24 quads** out of it:

* four states of two quads, pointers `0x3F6C0` -> `0x3F7C0/0x3F7CA`, `0x3F7D4/0x3F7DE`, `0x3F7E8/0x3F7F2`,
  `0x3F7FC/0x3F806`;
* and, when `FUN_0001ABCB` returns 3 (measured 3 on CAN's roof panels), eight states of two quads,
  pointers `0x3F6E0` -> `0x3F720/0x3F770`, `0x3F72A/0x3F77A`, ... `0x3F766/0x3F7B6`.

Every quad is filled in `[0x3EFD6]` and the ones whose state is the current phase in `[0x3EFDA]`; both are
resolved at load from the hard-coded name table at `0x3EFC0` ("SDOrangeLight" and its siblings, the same
search `FUN_0001A05F` does for SDYellow), and measured **18** (base) and **47** (lit) on CAN.  The phase is

```
EBX = [0x3F078] & 0x1FFF          ; the renderer copies a clock into 0x3F078 once per frame
EBX = EBX ^ 0x1FFF
phase = EBX >> 11                 ; 0..3, counting down over each 0x2000 window
```

so the lit light moves one step every `0x800` units; the clock advances about 1 150 units per frame,
which is a 1/16 ms clock (16 000 units a second), i.e. a 128 ms step and a 512 ms cycle.  The
eighth-state group compares `state & 3`, so two of its quads are lit at a time.  The mode paints nothing
but the quads, so what shows behind them in the original is the cleared screen - black - which is why the
port draws the panel itself in its own material too (`TrackRoof1`'s ramp 2..8 at the measured shade is
index 3) rather than letting its skybox through.  Beyond a projected depth of `0x20C380` the mode draws nothing at all (`CMP EAX,0x20C380; JG 0x3F6BD`), so the lights
disappear with distance; the port draws them at every distance (a documented choice).

A quad is a **bilinear point of the panel's four corners** (its slots are the block's, and every slot's
weights are over the corners), while the panel itself is drawn as a triangle fan of those same corners:
the two surfaces are coplanar only up to that warp.  Measured over the eight shipped tracks (96 light
panels, 2 472 quads; CAN alone has 25 panels and 600 quads), a quad's corner is at most **0.0079 world
units** off the panel's triangles, and the port leans the quads towards the camera by that gap to win the
depth tie (`TrackMeshBuilder.LightQuadsLean`, 0.05 units, applied by `_ViewDepthBias` in
`PaletteLit.shader`).  The lean is a *world* distance on purpose: the paint-order step every other
coincident surface uses is an NDC offset, and the same NDC offset is a world distance that grows with the
square of the depth - 1 000 of those steps (what this lean first was) is 9 cm at 3 units and 16 units at
40, which drew the lights *over* walls that stood metres in front of them.

## The low-mode patterns: `+0x09` `0x02`..`0x06` and `0x1E`

Five more low modes run the same block machinery over the walker's shaded body fill (`FUN_0003F32A`
builds the block, `FUN_00019F48` draws six-byte span records `{u16 from, u16 to, u16 flag}` with the
colour taken from `[0x3F06C]` (+1 step) when `flag == 0` and `[0x3F068]` (-1 step) otherwise):

| mode | routine | block (corners, slots) | spans |
|---|---|---|---|
| `0x02` | `FUN_0003FD2C` | `0x3FDF2`: 4, 44 (identical to 0x07's `0x405E2`) | `0x3FD90`, 16 records (identical to 0x07's `0x40580`) |
| `0x03` | `FUN_0003FEA6` | `0x3FFB0`: 3, 15 | `0x3FF0C`, 5: (14,11)+1 (11,5)+1 (14,6)-1 (9,13)-1 (13,8)-1 |
| `0x04` | `FUN_0003FF2C` | same `0x3FFB0` | `0x3FF90`, the same 5 records as 0x03 |
| `0x05` | `FUN_0003FFF0` | `0x400F8`: 3, 15 | `0x40054`, 5: (14,11)+1 (11,5)+1 (6,14)-1 (9,13)+1 (13,8)+1 |
| `0x06` | `FUN_00040074` | same `0x400F8` | `0x400D8`, 5: (14,11)-1 (11,5)-1 (6,14)+1 (9,13)-1 (13,8)-1 |
| `0x1E` | `FUN_00040865` | `0x4097C`: 4, 78 (the first 78 slots of mode 0x01's 146-slot block) | none - eight 4-slot polygon fills |

The two 15-slot blocks are:

```
0x3FFB0: slot 3=mid(0,2) 4=mid(0,3) 5=mid(0,4) 6=mid(3,4) 7=mid(2,3) 8=mid(3,7) 9=mid(2,7)
         10=mid(3,1) 11=mid(10,1) 12=mid(1,2) 13=mid(7,12) 14=mid(10,12)
0x400F8: slot 3=mid(0,1) 4=mid(0,3) 5=mid(0,4) 6=mid(3,4) 7=mid(1,3) 8=mid(3,7) 9=mid(1,7)
         10=mid(3,2) 11=mid(2,10) 12=mid(1,2) 13=mid(7,12) 14=mid(10,12)
```

Mode `0x1E` fills eight quads - the polygon lists at `0x4092C`, `0x40936`, `0x40940`, `0x4094A`,
`0x40954`, `0x4095E`, `0x40968`, `0x40972`, each `u16 count 4` plus four slot words - through
`FUN_00019F0A` in `[0x3F004]`.  That value is recomputed every frame by `FUN_0003F26E`: the same
`[0x3F078]` clock masked to `0x3FFF`, folded at `0x2000`, halved and offset by `0x2000` (a triangle
wave over 0x2000..0x3000), then walked over the ramp of the record looked up by the name **"SDBlueLight"**
(`0x3F20C`; `FUN_0001A024`/`FUN_0001A165` give base and top, CHICAGO's 64..79) - so the eight quads
pulse through palette indices 71..75 on CHICAGO.  No track without `SDBlueLight` uses mode 0x1E.

Measured across the ten tracks (panel counts): CHICAGO `0x02` 171, `0x03` 30, `0x04` 4, `0x05` 48,
`0x06` 48, `0x1E` 12; LONDON 197/93/7/24/24/12; HAWAII 142/46/12/63/63/21; EGYPT 52/34/2/25/23/0;
TOKYO 90/26/2/0/0/14; CAN 7/4/0/13/13/0; NEWYORK 9/2/0/0/0/10; AMAZON 7/0/0/0/0/0; CAVE 1/0/0/0/0/0;
NORWAY 4/29/3/1/1/0.

**The port.**  `TrackPatternTable` carries the five span tables (0x02's identical to 0x07's) and
`TrackMeshBuilder` emits their spans the way it emits the strip modes'; `TrackLightTable.Refuel` carries
mode 0x1E's block, the eight quads and the `SDBlueLight` name, and `PaletteLit.shader`'s `_UseLightPulse`
pulses the record's ramp with the same 16 000-units-per-second clock (`_Time.y`).  The original's
mode-0x1E polygon fill goes through `FUN_00019F0A` (`FUN_0001BA18`/`FUN_0001C0A1`/`FUN_0001AE47`); the
port samples the ramp entry directly, the same tier-B simplification as the other flat fills.  As the
section above records, these low modes only run on panels that take the flat/textureless path: a wide
panel whose record names a picture is its sprite (the `0x02` count on CHICAGO's walls is not a drawn
pattern) - `TrackMeshBuilder.PatternFor` and `LightFor` return null for those panels, and the body
corners carry the panel's texture coordinates.

## The wire modes: `+0x09` `0x80`, `0x81`, `0x82`, `0x84`, `0x85`, `0x8C`, `0x8D`, `0x91`–`0x93` (the cage of lines)

Ten high modes are one twenty-instruction routine: check the panel's depth (`CMP EAX,0x129DA00 / JG`
returns for all of them), build the block from the descriptor (`FUN_0003F3C4`), take the panel's own
ink (`FUN_0001A1C8`) and draw the records through `FUN_00019F48`.  None of them calls
`FUN_0003F53B`, and as *high* modes they get no fill from the walker either - so each draws **lines
and nothing else**, and whatever lies behind the panel shows between them.  Mode `0x8D`
(`FUN_000401C6`) is TOKYO's cage over the street:

```
000401c6  3d 00da2901    CMP EAX,0x129DA00      ; the panel's projected depth (FUN_00019354)
000401cb  7f 3a          JG 0x40207             ; beyond it, nothing at all
000401cd  bf 1e020400    MOV EDI,0x4021E        ; the block descriptor (4 corners, 6 slots)
000401d2  e8 edf1ffff    CALL FUN_0003F3C4      ; project the corners and the midpoints, or give up
000401d7  72 2e          JC 0x40207             ; clipped away
000401d9  8b 1561f00300  MOV EDX,[0x3F061]      ; the material index (FUN_0003F2C8 stored it)
000401df  a1 7cf00300    MOV EAX,[0x3F07C]      ; the depth the ink is fogged by (the fog is off in a race)
000401e4  e8 df9ffdff    CALL FUN_0001A1C8      ; the record's ink at the mode's shade: base + (top - base)/4
000401e9  8b d0          MOV EDX,EAX            ; one colour for every line
000401eb  be 08020400    MOV ESI,0x40208        ; the span table
000401f0  66 8b0e        MOV CX,[ESI]           ; 5 records
000401f3  83 c602        ADD ESI,2
000401f6  e8 4d9dfdff    CALL FUN_00019F48      ; one line between the two slots a record names
000401fb  83 c604        ADD ESI,4
000401fe  66 49          DEC CX
00040200  75 f4          JNZ 0x401F6
00040202  e8 d9f2ffff    CALL FUN_0003F4E0      ; release the block
```

The ten tables (the block words are the descriptors verbatim, two per slot; a corner's own entry is
`0xFFFF`, and a slot after the corners is the midpoint of the two it names):

| mode | routine | block | lines |
|---|---|---|---|
| `0x80` / `0x8C` | `0x40138` / `0x4030A` (the two are word for word) | `0x4019A`: 4 corners, 10 slots - `s5=mid(0,1)`, `s8=mid(2,3)`, then the quarters `s4=mid(0,5)`, `s6=mid(1,5)`, `s7=mid(3,8)`, `s9=mid(2,8)` | `0x4017C`, 7: the border `(0,1)(1,2)(2,3)(3,0)` and three rungs `(6,9)(5,8)(4,7)` |
| `0x81` | `0x40422` | `0x4047A`: 3 corners, 9 slots - `s4=mid(0,1)`, `s7=mid(0,2)`, the quarters `s3,s5` on the 0-1 edge and `s6,s8` on 0-2 | `0x40464`, 5: `(0,1)(1,2)` and the rungs `(3,6)(4,7)(5,8)` |
| `0x82` | `0x404A2` (0x81's block) | as `0x81` | `0x404E4`, 5: `(0,2)(1,2)` and the same three rungs |
| `0x84` | `0x4023A` | `0x4028A`: 3 corners, 5 slots - `s3=mid(0,1)`, `s4=mid(0,2)` | `0x4027C`, 3: `(0,1)(1,2)(3,4)` |
| `0x85` | `0x402A2` (0x84's block) | as `0x84` | `0x402E4`, 3: `(0,2)(1,2)(3,4)` |
| `0x8D` | `0x401C6` | `0x4021E`: 4 corners, 6 slots - `s4=mid(0,1)`, `s5=mid(2,3)` | `0x40208`, 5: the border `(0,1)(1,2)(2,3)(3,0)` and the bar `(4,5)` |
| `0x91` | `0x41690` | `0x416E6`: 4 corners, 4 slots (words from `0x416EA`: eight `0xFFFF`) | `0x416D4`, 4: `(0,1)(1,2)(2,3)(3,0)` - LONDON's `SDCage` edge quads |
| `0x92` | `0x416FA` | `0x41746`: 3 corners, 3 slots (words from `0x4174A`: six `0xFFFF`) | `0x4173C`, 2: `(0,1)(1,2)` - LONDON's `SDCage` triangle |
| `0x93` | `0x41756` | `0x417A2`: 3 corners, 3 slots (words from `0x417A6`: six `0xFFFF`) | `0x41798`, 2: `(0,2)(1,2)` - LONDON's other `SDCage` triangle edge pair |

Modes `0x80`/`0x81` name *later* slots as parents (`s4=mid(0,5)`).  The block allows it because a slot
is projected on demand from its parents (`FUN_0001D039`), the same recursive order the ceiling lights'
block needs.

**Where they are.**  Mode `0x8D` is the common one: TOKYO 30 panels (record 19 `Cage`, ramp 173..173 =
`(43,34,27)` - the brown struts over the sky), NEWYORK 122 (`Cage Inside`), HAWAII 18
(`SDBLUELIGHT`), LONDON 12 and EGYPT 8 (`SDCage`).  `0x84`/`0x85` are the triangular versions
(NEWYORK 39+34, HAWAII 5+3, EGYPT 4, TOKYO 2, CAVE 2), `0x80` is AMAZON 8 and EGYPT 7, `0x8C` EGYPT 2
and `0x82` HAWAII 2; no shipped track uses `0x81`, which is in the code all the same.

**The port.**  `TrackPatternTable.Mode8D`/`Mode84`/`Mode85`/`Mode80`/`Mode81`/`Mode82`/`Mode91`/`Mode92`/`Mode93`
transcribe those tables (`0x8C` as `0x80`'s copy) and `Lambda` resolves the forward references
(cycle-checked).  A high mode already got no body from `TrackMeshBuilder` (`+0x09 >= 0x80` skips the
panel's own polygon); each span becomes a thin quad in the panel's plane, exactly like the strip modes'
dashes and with the same presentation thickness (`TrackPatternTable.SpanThickness`), in the record's
unshaded ink (`Group(material, covered, 0)`), so `Cage` is palette 173 and reads as brown bars with the
towers and the sky between them.  The far branch is not reproduced: as with the strip modes, the port
draws the near form at every distance (a documented choice).
`TrackMeshTests.TheWireModesDrawTheirLinesAndNoFill` pins every table's slots and lines and checks that
TOKYO's `Cage` reaches the mesh as span quads only, never as the panel's polygon.  In LONDON the
`SDCage` wire panels are 17 of `0x91` (16 vertices = four spans), 1 of `0x92` and 4 of `0x93` (8
vertices each); the other 1 of the 18 `0x91` panels is skipped by the gate.

Still unread in this family: `0x8E` (`0x40396`, TOKYO's 51 road-light strips).

## The road panel: `+0x09` mode `0x90` (`FUN_0004147E`)

LONDON's 25 road panels (material 39 `TrackFloor1`, `+0x09` 0x90) run a *high* mode with five passes
out of a 56-slot block - it never calls `FUN_00019F48` and has no spans.  (TOKYO's 51 panels also carry
`+0x09` 0x90, but all 51 are wide panels whose records resolve textures, so the walker blits the sprite
and never reaches the mode dispatch.)

```
0004147e  3d c0561600    CMP EAX,0x1656C0          ; beyond this projected depth the far branch fills
00041483  7f ...         JG  ...                   ; the panel flat in the panel's own ramp:
                                                  ; FUN_0001A290 + FUN_00019F0A with EBP = 4
...
MOV EDI,0x415AC         ; descriptor: 4 corners, 56 slots (words from 0x415B0)
CALL FUN_0003F3C4       ; project the block, or give up
MOV EDX,[0x3F061]       ; the panel's material index
MOV EAX,[0x3F07C]       ; the depth the ink is fogged by
CALL FUN_0001A1C8       ; EAX = panel colour, EBX = EAX - 1, ECX = EAX + 1
MOV [0x3F070],AX        ; pass 1's colour
MOV [0x3F068],BX        ; pass 2's colour (the panel's ramp one step lower)
MOV EDX,[0x3EFB0]       ; the named record "SDRoadLine" (FUN_0003F15C at 0x3F17A)
CALL FUN_0001A1C8       ; passes 3-5 take this colour; its +0x50 byte is [0x3EFBF]
MOV [0x41582],AX
```

The five passes (all with `EBP = 4` slots; each is followed by `FUN_0003F5A7` to finish its stipple):

| pass | pass table | slots | material | colour |
|---:|---|---|---|---|
| 1 | `0x4159C` | `(0,4,9,3)` | panel material (`[0x3F061]`) | `FUN_0001A1C8` EAX (constant shade 0.25) |
| 2 | `0x415A4` | `(4,1,2,9)` | panel material | EAX - 1 (`EBX`, clamped to the record's +0x50 byte below the base) |
| 3 | `0x41584` | `(19,30,35,24)` | `SDRoadLine` (`[0x3EFB0]`) | `FUN_0001A1C8` of `SDRoadLine`; its +0x50 byte goes to `FUN_0003F53B` as stipple base |
| 4 | `0x4158C` | `(40,45,26,15)` | `SDRoadLine` | as pass 3 |
| 5 | `0x41594` | `(20,31,55,50)` | `SDRoadLine` | as pass 3 |

The descriptor at `0x415AC` is 4 corners and 56 slots (words at `0x415B0`..`0x4168F`, transcribed
verbatim in `TrackPatternTable.Mode90`); the five passes tile the quad (sampled in
`TrackMeshTests.EveryStripModesPassesTileThePanel`).  They *overlap* where the original relies on paint
order: pass 2's road-line strip (`v = 0.484..0.516`, `x = 0.125..0.875`) lies over the two panel halves
(passes 0 and 1, `x <= 0.5` and `x >= 0.5`), 3.4% of the quad.  `FUN_0003F15C` stores the named materials'
indices in globals initialised to 0 before its `FUN_0001A024` lookup, so a library without the name
draws in record 0; LONDON.MAT holds it at record 47 (`SDRoadLine`).

**The port.**  `TrackPatternTable.Mode90` holds the block and the five passes with their material name
and ramp step (`TrackPatternPass.MaterialName`/`Offset`): passes 1-2 in the panel's record (offset 0 and
-1), passes 3-5 in `SDRoadLine`, which `TrackMeshBuilder` resolves by name (`PassMaterial`, falling
back to record 0 as the original does).  The far branch is not reproduced - the near form is baked at
every distance like the other strip modes.  In LONDON's mesh each of the 25 mode-0x90 panels emits 20
vertices (5 passes x 4 slots) in three groups: `TrackFloor1` offset 0, `TrackFloor1` offset -1 and
`SDRoadLine` offset 0 (`TrackMeshTests.TheLondonRoadPanelModeDrawsItsPassesInThePanelAndRoadLineMaterials`).
Because the passes overlap, the later passes are leaned towards the camera by pass index
(`TrackMeshBuilder.PassQuadsLean`, 0.01 world units per pass: pass 1 = 0.01, the road-line group =
4 x 0.01), while spans keep their larger `SpanQuadsLean`; that reproduces the original's painter order
without moving a vertex (the earlier attempt used the span lean on pass 1 and fought the road line).

The lean is applied **per fragment** to the interpolated view depth and written as `SV_Depth`
(`SlipTrackDepth` in `PaletteLit.shader` and `PaletteTexturedLit.shader`).  The earlier vertex-shader
version scaled the view-space position along its own ray, but skipped a vertex behind the eye: the three
mode-0x90 road-line passes of a panel under the camera have one end behind the eye (their depth range is
about -0.2 to +1.5), so near the eye they lost their lean and were cut off behind the panel half they
cross (the half's own pass 1 is leaned 0.01).  The fragment path gives every visible fragment the same
world lean, keeps the rasterized screen shape unchanged (no position is scaled), and also makes the
duplicate-panel recess exact where a polygon crosses the camera plane.  Measured on the paused LONDON
camera standing on slot 0x1a90 (box 0x7afe panel 2, `TrackFloor1`, mode 0x90): before the change the
near halves of the lane stripes stopped at the panel's pass-0/pass-1 diagonal; after it they run the
full dash.

## The procedural noise fill: walker fill mode 4 (`shift != 0`)

A flat record whose `shift` (+0x1E / runtime +0x2C) is non-zero is not painted one palette index: the
walker's `FUN_0001BA7D` sets `[0x18210] = 4` at 0x1BBC1, `FUN_0001AE47` dispatches mode 4 to
`FUN_000312D4`, and `FUN_000313CC` writes `FUN_0001CCE9`'s truncated ramp index plus
`(LCG & ((1 << shift) - 1))` per pixel (see [mat.md](./mat.md), "`shift` is also the procedural noise
mask").  This applies to every flat panel on such a record - including a flat panel whose record also
names a texture, because the texture path needs the panel's bit 15 - and to a **low mode's body**; the
high modes' constant-colour passes (`FUN_00019F0A`) do not take it.  LONDON's `ground` (shift 2, mask 3,
12 panels) is the one that surfaced the gap; TOKYO's 93 `Pavement` panels (shift 1), EGYPT's 36 `stone`
(shift 2), LONDON's 23 `Branch Wall`, CAN's `TrackOuter1`/`DamSide`, HAWAII's `Concrete`/`TrackOuter1`
and others use it too.

**The port.**  `TrackMeshBuilder.Group` sets `TrackMeshGroup.NoiseMask = (1 << shift) - 1` for a flat
shaded group whose record has a shift; `TrackMaterialBuilder` writes it to `PaletteLit._NoiseMask`, and
the shader computes `floor(ramp) + floor(hash * (mask + 1))` - the same base index and uniform range,
clamped to the palette rather than to the ramp (the loader already subtracted the mask from the top).
The verifier checks it as `ProceduralNoiseFill` (group mask and built `_NoiseMask`) on every track and
notes the shift in the material table; `TrackMeshTests.AFlatRecordWithAShiftGetsTheProceduralNoiseFill`
pins LONDON's mask 3 and TOKYO's mask 1.

## The road cells: `+0x09` mode `0x8F` (`FUN_0003FA5C`)

The other state-driven fill, and the one NEWYORK's whole drivable surface is made of: the track has only
421 panels in its `.TRC`, and 93 of them run this mode - the 41 `TrackFloor1` road panels, 3 `TrackWall1`
walls, 45 `Cage Inside` panels and 3 `Dummy`.  Like the ceiling lights it is a *high* mode
(`0x3F10C[15]`), so the walker fills nothing for it; the routine itself does two things:

```
0003fa5c  CMP EAX,0x1a0fe0      ; the projected depth: beyond it, nothing is drawn
0003fa61  JG  0x3faf7
0003fa67  MOV EDI,0x3fbe0       ; block descriptor
0003fa6c  CALL FUN_0003F3C4     ; project the corners and the midpoints, or give up
0003fa71  JC  0x3faf7
0003fa77  MOV ESI,0x3faf8       ; (the ESI/EBP are overwritten by the callee's -1 path)
0003fa7c  MOV EBP,0x4
0003fa81  MOV EAX,0x0
0003fa86  MOV EDX,-1
0003fa8b  CALL FUN_0003F53B     ; EDX = -1: FUN_0001A711 -> FUN_0001BA7D, the shaded body fill
0003fa90  CALL FUN_0003F5A7     ; finish it: FUN_0001ABB5, the error-diffused stipple
0003fa95  MOV EBX,[0x3f078]     ; the clock
0003fa9b  AND EBX,0x1fff
0003faa1  XOR EBX,0x1fff
0003faa7  SHR EBX,0xb           ; phase 0..3
0003faac  MOV ESI,0x3fb00       ; eight state pairs of quad pointers
loop      8 times (ECX = 0..7):
  MOV EDX,[0x3eff1]             ; SDFloorLight's +0x10 (base)
  CMP EBX,ECX&3 ; if equal -> MOV EDX,[0x3eff5]  ; SDFloorLight's +0x14 (lit)
  fill the two quads [ESI] and [ESI+4] with EDX (FUN_00019F0A)
0003faf2  CALL FUN_0003F4E0     ; release the block
```

* **The body.**  `FUN_0003F53B` with `EDX = -1` is the same code path the low modes use: it runs
  `FUN_0001A711`/`FUN_0001BA7D`'s flat fill (`FUN_0001CCE9`: slot light and material factors, same as an
  ordinary panel's fill).  So a 0x8F panel is *a normal flat-filled panel with 16 quads painted on it* -
  the road is solid, not sky.
* **The colours** are the two ends of the record `FUN_0001A024` finds by the name **"SDFloorLight"**
  (`0x3EFE4`; `FUN_0001A165` reads its runtime `+0x10`/`+0x14` at load into `0x3EFF1`/`0x3EFF5`):
  NEWYORK.MAT record 1, ramp 132..143 = `(23,14,2)` dark brown to `(45,31,15)` orange - the dashed
  amber line along the road in the original's view.
* **The block** (`0x3FBE0`): 4 corners, `0x52` = 82 slots (slots 0..3 are the corners, 4..81 are
  midpoints of two earlier or later slots, resolved exactly like the ceiling lights' block).
* **The quads** (`0x3FB00`, 16 pointers, 2 per state): state `s` fills four slots from `0x3FB40 + 10*s`
  (the first list) and four from the second list:

| state | quad A | quad B |
|---|---|---|
| 0 | `0, 0x11, 0x20, 0x08` | `0x2f, 0x51, 0x37, 0x03` |
| 1 | `0x10, 0x12, 0x21, 0x1f` | `0x45, 0x47, 0x38, 0x36` |
| 2 | `0x0f, 0x14, 0x23, 0x1e` | `0x44, 0x48, 0x3a, 0x35` |
| 3 | `0x13, 0x15, 0x24, 0x22` | `0x46, 0x49, 0x3b, 0x39` |
| 4 | `0x0e, 0x18, 0x27, 0x1d` | `0x43, 0x4c, 0x3e, 0x34` |
| 5 | `0x17, 0x19, 0x28, 0x26` | `0x4b, 0x4d, 0x3f, 0x3d` |
| 6 | `0x16, 0x1b, 0x2a, 0x25` | `0x4a, 0x4f, 0x41, 0x3c` |
| 7 | `0x1a, 0x1c, 0x2b, 0x29` | `0x4e, 0x50, 0x42, 0x40` |

  (`0x3FB40` holds 0, 0x11, 0x20, 0x08; `0x3FB90` holds 0x2f, 0x51, 0x37, 0x03; ... `0x3FBD6` holds
  0x4e, 0x50, 0x42, 0x40 - every list is a count word `4` then four slots.)
* **The phase** is the ceiling lights' (`(([0x3F078] & 0x1FFF) ^ 0x1FFF) >> 11`) and the test is
  `state & 3 == phase` (`0x3FAB3`..`0x3FAC0`), so states 0 and 4, 1 and 5, ... light together.

**The port.**  `TrackLightTable.For(0x8F)` (the `Floor` table) carries the block and the 16 quads and
names `"SDFloorLight"`; `TrackMeshBuilder` looks that record up in the track's `.MAT` and gives the
light group the record's own base and top (`PaletteIndex`/`PaletteTop`, so NEWYORK's cells are 132/143
and the ceiling lights' base is no longer the hard-coded CAN value 18), paints the body in the panel's
material as the walker's flat fill (`TrackLightTable.ShadedBody`, `UsesFlatFillShade` with the slot
light baked into `TEXCOORD3`) and puts
each quad's state in `TEXCOORD1.y` for the same `_UseLightBlink` path in `PaletteLit.shader`.  The
far branch is not reproduced (the port draws the near form at every distance, like the other modes).
`TrackMeshTests.TheRoadCellsAreSixteenQuadsOfTheBlockOverTheShadedBody` pins the block, the 16 states,
NEWYORK's group colours and the shaded body.

## The draw mask and the underwater fog

The box record carries a visibility word at `box+0x16`, just past its six bounds.  `FUN_00039c58`
first sets the frame mask `[0x33EF0] = 0xFFFF`; `FUN_00039d5a` then takes the box of the slot the eye
is in (`FUN_000383f8`/`FUN_00038524`: bounds plus the panel plane test) and replaces it with
`word[box+0x16] & 0x5F` when a slot is found.  If **no** slot contains the eye, `FUN_000383f8`
returns 0 and `39c58` takes its early exit; the non-underwater branch of `FUN_0003aa60` then calls
`FUN_000375e3` a second time with the default `FUN_00039a6e`/`FUN_00037931` callbacks, so the mask
stays `0xFFFF` and every box and scenery object passes.  That is what exposes HAWAII's tunnel boxes
`0x89b5`/`0x8AA4` (`word 0x9`) from the surface tunnel entrance: the cockpit-height eye falls outside
box `0x87FF`'s `SDCage` plane test even though the bounds contain it.  With a slot found, the track
drawer gates:

* a slot's box on `FUN_00039a6e`: `(boxWord & mask) != 0` **and** not
  `((mask & 0x08) == 0 && (boxWord & 0x08) != 0)` (`TrackVisibility.IsVisible`);
* a scenery object on `FUN_00037931`: `word[obj+0x36] & mask != 0`
  (`TrackVisibility.IsObjectVisible`, `TrackSceneryVisibility`).

Only HAWAII has more than one layer: its route boxes move through the surface mask `0x01` and the
underwater sequence `0x09`, `0x08`, `0x18`, `0x10`, `0x14`, `0x1C`, and its `hawship.shp` object has
`0x10` while its palms and stand have `0x01`.  Every other track's reachable boxes carry a single bit
that every mask there sets.

### Portals (`FUN_00039e67`)

The mask gate is not the only way a slot box is drawn.  Before the scenery pass `FUN_00039c58` calls
`FUN_00039e67` for the current slot.  That routine draws the current slot's box and walks its three
neighbours: each slot stores, beside the neighbour offset, the offset of a **portal panel** in its own
box (`slot+0x06/+0x0A/+0x0E`; the panel has `flags & 1` and `material 0`, `Dummy`, e.g. HAWAII slot
`0x1BCC`'s portals are `0x8879` to `0xC86` and `0x8865` to `0x1BAA`).  When a portal panel is in front
of the camera and not clipped away, `39e67` recursively calls itself for the neighbour, without testing
that neighbour's box visibility word against the mask, clipping the recursion to the portal's screen
rectangle and skipping the immediate parent slot.  This is how HAWAII's tunnel boxes `0x89B5`/`0x8AA4`
(`word 0x9`) are drawn from the surface approach slot `0x1BCC` (`mask 0x1`): the chain is reached through
the portal panels, not through the box gate.  `FUN_00039a6e`/`FUN_0003a491` still gate the other slots
with the mask.

`TrackModel` builds these portal links (`TrackPortal`, `PortalsFrom`) with the world quad of each portal
panel, and `RaceAtmosphere` follows them per camera from the current slot through the clipped portal
screen rectangles (`TryPortalRect`), marking the reached slots visible in the panel data texture in
addition to the usual mask test.

### The underwater branch (`FUN_0003aa60`)

When the mask is **exactly** `0x10`, the track draw callback takes its underwater branch:

* the viewport is filled with the base palette index of the track's `UnderSea` `.MAT` record
  (`FUN_0003984e` -> `FUN_0001a165` -> `FUN_0002cc14`); on HAWAII that record is index 164, whose
  palette colour is raw `(1,16,28)` = 8-bit `(4,65,113)`;
* the sky/cloud callback is replaced by that fill;
* the far clip is set with `FUN_00018ad9(0xEE480)` = `14.892578125` world units, and
  `FUN_0003a491` saves/restores the clip and fog around each object;
* the fog is set with `FUN_000195f1(0x3B920, 0x8EF80, 0)`: start `3.72265625`, end `8.935546875`
  (both 16.16 world units), target shade `0`.

`FUN_0001c57e(depth)` turns a projected view depth into a factor in `0..0x4000`: 0 up to the start,
`(depth - start) * 0x4000 / (end - start)` between, `0x4000` from the end on.  `FUN_0001a290`,
`FUN_0001a1c8`, `FUN_0001cce9` and `FUN_0001c4b6` blend the shade towards the target with
`shade += ((target - shade) * factor) >> 14`, then walk the `.MAT` record's ramp; the distance is the
**minimum projected depth over the panel's or face's corners** (`FUN_00019354`, cached per vertex;
`FUN_0003f2c8` stores the panel result at `[0x3F07C]` and draws the panel through the mode callback).
A shape face takes its own min-corner depth once per face (`FUN_0001cce9`).  Textured fills never
call a fog routine, so they keep their picture, but the far clip and the mask still clip them.

No other call site of `FUN_000195f1` enables fog: every race/menu caller passes `EAX = 0` (start = 0,
which turns `FUN_0001c57e` off).  The Unity port therefore has no Unity fog and no invented per-track
fog: it reproduces this one rule for any track that has an underwater layer.

### The port

`TrackVisibility` and `UnderwaterFog` (`Content/TrackVisibility.cs`) hold the decoded tests and
constants.  `TrackMeshBuilder` places each panel instance with a `TrackPanelInstance` (box visibility
and world corners) and writes its id into the mesh's `uv3` (shader `TEXCOORD2.x`).  `TrackModel`
implements `FUN_00038524`'s bounds plus panel-plane containment, `FindSlotAt` returns 0 when no box
contains the eye, and `RaceAtmosphere` starts each frame with `TrackVisibility.NoSlotMask` (0xFFFF):
a found slot replaces it with the slot box word `& 0x5F`, while no slot keeps every layer visible.
`RaceAtmosphere` also toggles `TrackSceneryVisibility`, the `UnderSea` clear colour and the far
clip, and writes one `RGBAFloat` 1D texture consumed by the track shaders:

* `PaletteLit` / `PaletteTexturedLit` sample the panel's **visibility** (G) and `clip` hidden panels;
* flat fills in `PaletteLit` multiply the shade by `(1 - fog)` before the ramp, with the fog factor
  taken at the panel's minimum corner view depth; `PaletteTexturedLit` clips visibility but never
  fogs the texture;
* `ShpMeshBuilder` writes each drawn face's id into `uv3`; `RaceAtmosphere` fills a second texture
  with each face's min-corner fog factor and passes it per renderer with a `MaterialPropertyBlock`
  (`_UseShapeFog`, `_SlipShapeOffset`), which `PaletteLit`'s `_ShipLit` branch samples; meshes without
  face ids keep a per-fragment depth fallback;
* `RaceAtmosphere.OnCameraPreRender` recomputes both data textures for the main view and for
  `RaceMirror`'s camera so the mirror fogs by its own eye, and `RaceMirror` copies the clear mode,
  background and far clip from the view camera every frame.

## What is *not* decoded

Written down rather than guessed - each of these was a plausible reading that the data refuted:

* **`+0x08`** and the meaning of its flag bits (which bits say what); `+0x09` is the fill mode (above).
* **the header word at `+0x0A`** and the box word at `+0x14` (the box's visibility word at `+0x16`
  is decoded above: `FUN_00039a6e` tests it against the frame mask `[0x33EF0]`).
* **NEWYORK's one panel word** (`0x8048` at box `0x125c` panel 4, above).
* **the entry order inside a panel list**: the walker keys panels by their file offset, not their
  order, so the reader keeps file order and claims nothing about draw order.
* **the panel's texture** is a name in the `.MAT` record with a `*` in it (`nrtri*.spr`).  **Decoded
  2026-12-15:** `FUN_0001E2F3` resolves the 12-byte field at load into four LOD slots (`+0x40..+0x4C`):
  an exact name fills all four; `prefix*.ext` (the `*` must be followed by NUL or `.`, 0x1E365) tries
  `prefix0.ext`..`prefix3.ext`, each member filling its own and higher slots, then `prefix.ext` fills
  the rest; `FUN_0001A342` picks `[+0x40 + 4 * detail]` with the detail word `[0x33CCA]` (0..3,
  initialised to 3 at `0x492F2`).  The port's `TextureFamily.Resolve` still picks a member by loose
  prefix match instead of the slot rule (wrong on NORWAY's `nrriv*.spr` and CAN's `canbkd*.spr`) —
  [../track-verifier.md](../track-verifier.md) checks every panel against the slot rule.  **Still
  open:** how the four factor words in the record apply to a textured panel.

## Reader

```csharp
var graph = TrackSlotGraph.Parse(trd).Value;
var geometry = TrackGeometry.Parse(trc, CollectBoxes(graph), "NORWAY.TRC").Value;
geometry.Names                      // 40 names
var box = geometry.Boxes[0x50CA];   // pool + panels
box.Pool.Vertices[0].WorldX         // -2.080
box.Panels[0].Indices               // 10,9,8,7,6,5
box.Panels[0].MaterialIndex         // 28, "TrackFloor1" in NORWAY.MAT
box.Panels[3].HasWideEntries        // true: Indices plus one TrackTexCoord each
box.Panels[3].TextureCoordinates[0].TextureU   // 0.0
box.SceneryPanels                   // the second list (box+0x06): empty on NORWAY, the city on NEWYORK
```

`TrackGeometry` needs the box offsets because the box pool is **not** a flat array of fixed records -
each box is followed by its own pool and panel lists - so the only way in is the slots the renderer
draws (`TrackMeshBuilder.BoxOffsets(graph, scenery)`: the scenery groups' slots plus the driving
graph's); a box is parsed once and a structure that does not fit is a named `ContentError` (`TooShort`,
`SizeMismatch`, `BoxOutOfRange`, `ValueOutOfRange`), never a clamped read.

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
