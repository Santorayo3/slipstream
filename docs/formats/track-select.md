# The Choose Track screen

`FUN_0005AD44` (1369 bytes, entered indirectly - the tree's next-screen slot) is the track list the
vehicle panel's **Accept** leads to.  It is three layers: a starfield picture, a **3D globe** that turns
to the hovered row's track, and ten rows with the track names stamped into them.

This is the design of record for `TrackSelect`, `TrackSelectArt`, `TrackSelectGlobe` and
`TrackSelectScreen`.  Every number below is a literal from the code or a byte from the data; the section
"What is owed" lists what is still missing, and it is not small - the globe draws, but it does not yet
land where and how the original puts it.

## 1. Where it sits

```
One Player â†’ Race Type â†’ Single Race â†’ vehicle selection â†’ Accept (0x46134) â†’ this screen â†’ race set-up (not built)
```

The screen answers with the chosen row's track id, `byte[0x54E10 + row]`.

## 2. The resources it loads

| what | id | site |
|---|---|---|
| globe materials | `GLOBE.MAT` - 7 records (Dummy, Earth1..4 â†’ `EARTH1..4.SPR`, Flagpole, Flag â†’ `eartflag.spr`) | `0x18d0f`, `0x19067` |
| globe mesh | `GLOBE.SHP`, header `0x0C` objects, radius 31.234375 mesh units | `0x5b027` |
| flag mesh | `FLAG.SHP`, 60 vertices, slots FLAG / FLAGPOLE | `0x5b04e` |
| starfield | `STARS.SPR`, 320Ã—200 opaque at (0,0), **248-entry palette at +0xfa10** | `0x5b00b` |
| title bar | `CH_TRACK.SPR`, 176Ã—15 at (72,3) | `0x5ae5c` |
| string table | `CHTRACK.ST0`, tag `TITL` = "Choose Track" | `0x5ae2f`, `0x5ae89` |
| rows | `TRKBT_0..9.SPR` / `TRKBTH0..9.SPR`, 132Ã—15 at (182, 25+17n) | `0x5aec7`..`0x5af4a` |
| font | `STARFONT.FNT`, 18Ã—12 cells, codes 0x20..0x99 | `0x5ae14` |

The row names are **not** in the archive as pictures: the loader builds the name `TRKBT??.SPR` in a
template at `0x5b467`, patches `_`+digit at `0x5b46c`/`0x5b46d`, and when the digit wraps from `:` it
writes `H` instead of `_` and rewinds the digit and the rectangle pointer (`0x5af29`).  So the second
ten are `TRKBTH0..9`, the hovered row's lit set.

**The screen's palette is STARS.SPR's own block** (248 entries from index 0) over the 64-step ramp plus
the system tail: `0x32c9f` uploads it before the globe is drawn, the ten `TRKBT` sprites carry no palette
of their own (header +0x0E = 0), and the frame's DAC measured on a reference run equals exactly that -
which is why the earth's ramps (0x01..0x7f), the rows' golds and STARFONT's glyph indices all resolve
through it.

## 3. The layout (measured on a reference frame)

| element | where |
|---|---|
| starfield | (0,0), 320Ã—200, blitted **solid** every frame (`0x5b2a1`, `CX = DX = 0`) |
| title bar | (72,3), 176Ã—15; the title text's ink at x 35..139 of the bar, pen row 3 |
| rows | x 182..313, row *i* y 25+17(i-1) .. 39+17(i-1) |
| row names | centred in the 132-pixel bitmap, pen row 3 |
| globe window | centre (0x5b, 0x6d) = (91, 109), focal `[0x18108]` = 0x100 |

Row 1's "Arizona" was measured at x 36..95, y 3..12 of its bitmap; 36 = (132 - STARFONT's 60-pixel
measure) / 2.  The title's "Choose Track" measures 106, so its pen starts at (176 - 106) / 2 = 35.

The starfield picture **already contains a dark blue planet** at the globe's place (radius ~84 pixels
about (91,109)); the earth is drawn over it.  That disc is not the globe - a frame rendered with the
globe's mesh disabled still shows it.

## 4. The rows

`FUN_0005B84E(rects, x, y)` walks the count word at `0x5b360` and the records the loader filled at
`0x5b362` (`x1, y1, x2, y2`, inclusive), answering the 1-based row or 0.  The records are the sprites'
own headers, so the ten rectangles are the table in `constants.md` Â§10.

| row | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 10 |
|---|---|---|---|---|---|---|---|---|---|---|
| track id (`0x54e10`) | 6 | 1 | 7 | 8 | 4 | 9 | 5 | 2 | 3 | 10 |
| label (`0x54e21` by track) | Arizona | Chicago | Amazon | London | Norway | Egypt | France | Hawaii | Tokyo | New York |

The frame loop (`0x5b0b5`) hit-tests only while nothing has been chosen (`0x5b100`), and a change of
the hovered row (`[0x5b35e]`) resets the globe's level (`0x5b128`).

Drawing (`0x5b29d`): starfield solid, the globe, `CH_TRACK.SPR` at its own header, then each row through
`FUN_0003259e` at level `[0x5b35a]` - except the chosen row (`[0x5b358]`), which is blitted solid.  The
hovered row is the `TRKBTH` picture even while it dissolves.

## 5. The dissolve, and the level

* The screen's own tween: `FUN_00029b02(0x46, 1)` + `FUN_00029ba8(0, 0xffff, 0x46, 0)` - level
  `[0x5b35a]` runs 0 â†’ 0xffff over 70 frames (`0x5b08e`..`0x5b0b0`).
* The globe's level `[0x5b4d0]`: starts 0, `+= (0x3000 * delta) >> 14` per frame, clamped at 0x4000
  (`0x5b0d9`).  `delta` is milliseconds (`FUN_00012f15` returns the frame time), so one full ramp is
  0x4000 / 0.75 = **21 845 ms** - not a quick flick.

## 6. The globe

`FUN_0005B4D2(track, level)` is the screen's 3D pass: `EAX` = the hovered row's track id, `BX` =
`[0x5b4d0]` (the level), `EDI` = `0x5b4be` (the identity matrix); `FUN_0005B29D` sets all three at
`0x5b2c0`..`0x5b2d9`.  With no row hovered it draws one object at `(0, 0, 0x1964)`
(`0x5b4d7`..`0x5b4f4`); with a row hovered it draws at the site, then the same object at
`(0, 0, 0x1964)`, then at the site again (`0x5b556`..`0x5b590`).  The two site passes differ only in
`[0x5b6ac]` (0, then -1), which is XORed into a sign test on the site's depth (`0x5b5c2`..`0x5b5ce`:
continue only while `z - 0x157c` keeps the sign the mask expects), so exactly **one** of the two site
draws happens per frame - the near hemisphere for the first, the far one for the second.

Both draws go through the same three calls, which is worth knowing before reading any of the numbers
below.  `FUN_00025D5C` *patches six dwords into the code* at `0x25c28`/`0x25c2c`/`0x25c30`/`0x25c34`/
`0x25c38`/`0x25c3c` (the position `x, y, z` plus three more); `FUN_00025D80` reads them back and calls
`FUN_00026216` = `FUN_000228A0` (**copy the 18-byte 2.14 matrix in `EDI`** into the view record
`[0x181f8] + 0x24`) + `FUN_0001DC1A` (write the position to `+0x0c`/`+0x10`/`+0x14`), then the texture
path (`0x265ef`).  So the matrix a draw uses is the one `EDI` holds at the `0x25d80` call, nothing else.

The geometry, from the code:

* the globe's centre is **0x1964 = 6500 distance units** down the view axis (`0x5b5c2`, and the
  no-track branch passes exactly `(0, 0, 0x1964)`) - at the assembler's 64:1 that is 101.5625 mesh
  units, and `GLOBE.SHP`'s own radius 31.234375 puts its edge 2000 units out, so its disc projects to
  ~83 pixels at the focal 0x100 - which matches the starfield's planet disc to a pixel;
* the site's direction on the mesh is `(sin(pitch)cos(yaw), cos(pitch), sin(pitch)sin(yaw))` scaled by
  **0x7d0 = 2000**, i.e. the sphere's radius: that is where the flag stands (`0x5b714`..`0x5b772`);
* `yaw = ((lon + 0xb4) * 0x10000 / 0x168 - 0x4000 + 0x600) & 0xffff` and
  `pitch = ((0x5a - lat) * 0x10000 / 0x168)` (`0x5b6d6`), one turn being 0x10000;
* the site per track is the (longitude, latitude) pair reached through the pointer table at `0x54fdc`
  (records at `0x55008`): Chicago (-90,43), Hawaii (-160,25), Tokyo (152,44), Norway (14,66),
  France (5,54), Arizona (-105,39), Amazon (-59,1), London (0,59), Egypt (22,33), New York (-76,43).
  London's two words were measured in guest RAM: 0x4600 and 0x160b;
* while the level ramps the flag is pushed out of the surface by `level * 0x280 >> 14` units along
  **row 1 of the composed matrix**: `[0x5b6b0] = (0x4000 - level) * 0x280 >> 14` (`0x5b4fa`..`0x5b50d`)
  times the words at `0x5b6c4 + 6`, `+ 8`, `+ 0xa` (`0x5b62d`..`0x5b669`, at most `0x280` = 640),
  subtracted from the position's x, y, z - so it settles onto the surface as the turn finishes;
* the flag's own matrix is `0x5b6c4 = basis(site) x Rot(0xc000) x EDI`: `FUN_0002260A` builds the basis
  at `0x5b6b2` from the site direction, `FUN_00022B40` rotates it by `0xc000` (`0x5b5ec`, -90 degrees) and
  `FUN_000228E5` composes that with the caller's `EDI` (`0x5b5f8`..`0x5b5fd`).  With `EDI` = the identity
  this is just the rotated basis, i.e. the flag stands in the site's own frame and rides the globe rather
  than facing the camera - which is why the two angle words alone place and orient it.

**The turn itself.**  The two angles are recomputed from the new row every frame, so the *angles* change
at once; the *picture* does not.  Measured on the reference run (frames dumped every 40 000 polls, the
pointer moved from row 8 to row 4): the land's centre of mass sweeps from (124, 94) to (93, 112) and back
to (106, 114), still moving at level 0x3709, and settles exactly when the level reaches 0x4000.  So the
visible orientation is spread over the level; the port slerps from the orientation the globe had to the
new site's, the per-frame fraction being the level's own step over 0x4000 (3.9 % at level 0).  **That law
is measured, not read**: which accumulator the original interpolates is not yet identified.

**With no row hovered the globe turns by itself** - the object's own tick, one turn per 16 384 ms, the
same `(0x4000 * delta) >> 14` step the View panel's model uses.  Hovering a row takes over from wherever
the idle turn had got to.

### The materials, and the light

`GLOBE.SHP`'s four slots name `GLOBE.MAT`'s Earth1..4 records, and those records carry a *picture*
(`EARTH1..4.SPR`); `FLAG.SHP`'s Flag slot carries `eartflag.spr`.  A `.SHP` face carries the texture
coordinates for exactly that case (bit 15 of the flags word, `docs/formats/shp.md`), so
`ShipMeshHydrator.BuildMaterials` now gives a slot whose record names a picture a
`Slipstream/PaletteTexturedLit` surface and leaves the rest as flat shade ramps - the path every ship
material takes, unchanged.

That shader is a **ForwardBase** pass reading `_WorldSpaceLightPos0`, so the 3D pass has to light itself:
`TrackGlobeView` puts a directional light in its own hierarchy (it is detached from the canvas, so the
light reaches nothing else).  Without it the earth's materials render black - the whole sphere
disappears, which is what "the globe is missing" looked like before the light was added.  A textured
face takes no shade of its own: the picture's own palette indices are what the original writes into the
framebuffer (measured below), so the globe's textured materials run with `_Ambient` = 1.

### What the four pictures cover, and how a word becomes a texel (2026-12-13)

`GLOBE.SHP`'s four material slots are not four quarters of one image: each carries a **whole** 200x200
picture, stretched over one quarter of the sphere.  The mesh's own words say which quarter and in which
direction (measured over all 128 faces):

* material 1 = the quarter with x >= 0 and y >= 0, 2 = x <= 0 y >= 0, 3 = x >= 0 y <= 0, 4 = x <= 0
  y <= 0 (every vertex of every face a material names lies in that sign quadrant);
* every quarter uses the **whole** u range 0..0x4000 and the whole v range, but the *longitude* is
  mirrored between the +X and -X halves: on +X, u runs 0x4000 at the +Z meridian down to 0 at -Z (through
  +X); on -X it runs 0 at +Z up to 0x4000 at -Z (through -X).  So each hemisphere carries a continuous
  360-degree strip of two pictures that meet at both meridians, and the two strips are the north
  (`EARTH1` = America's half, `EARTH2` = Europe/Asia's) and the south (`EARTH3`, `EARTH4`);
* v = 0 is the quarter's pole and 0x4000 its equator, on both hemispheres.

The original's filler turns a word into a texel in `FUN_0002D99C`: it multiplies the word by
`((size - 1) << 16) | 0xFFFF` and shifts the 64-bit product right by 14, i.e. for a nonzero word
`word * size * 4 - 1`, a 16.16 coordinate whose integer part the span routine samples.  `FUN_0002D91A`
builds the row table from the picture's own rows, first row first, so row 0 is the top of the file and
the last word lands on the last texel - never one past it.  The port implements exactly that
(`ShpMeshBuilder.TexelCoordinate16` / `PictureCoordinate`, applied per group by
`ShipMeshHydrator.ProjectPicture`), with V flipped for `SpriteTexture`'s bottom-up upload and the picture
**clamped**, not repeated: sampling the word as a plain 0..1 UV with Repeat put the picture's *first*
column where its last one belongs, which is the one-texel line the earth showed at the +Z meridian.

The mapping is confirmed against machine state: run the reference harness to a settled London hover
(`[0x5b4d0] = 0x4000`, `[0x5b77b] = 0x4600`, `[0x5b77d] = 0x160b`), then ray-cast the framebuffer's
globe disc through the known geometry with this mapping.  The best-fitting orientation reproduces the
frame's own mean colour to within 3/255 (100,123,112 against 101,123,109) and its texel indices agree
apart from a one-to-three-texel scatter over the cloud detail.

**What that fit also shows** is that the globe is *not* turned to put the hovered site at the centre of
the disc: at the settled London hover the site (and the flag that stands on it) is about 69 degrees
up-and-left of the centre, and the globe's own orientation is yaw ~201 degrees, pitch ~36 degrees in the
mesh's axes.  The port's current site-to-the-eye rotation (`TrackGlobeView.SiteRotation`) is therefore
not the original's rule; see the owed list.

### The orientation: what the listing says, and what it leaves open (2026-12-13, sixth pass)

The globe is drawn with the **identity matrix**.  `FUN_0005B29D` loads `EDI = 0x5b4be` (`0x5b2ad`) and
hands it to `FUN_0005B4D2`, which saves it, draws, restores it and passes it on as `EDI` to
`FUN_00025D80` (`0x5b4ec`..`0x5b4ef`, again at `0x5b57a`..`0x5b57d`).  The 18 bytes at `0x5b4be` are
`0x4000, 0, 0 | 0, 0x4000, 0 | 0, 0, 0x4000` - the identity in 2.14 - and nothing writes them: the only
two references in the whole listing are those two `MOV EDI,0x5b4be` (the garage's 3D pass uses the same
block, `0x5b13b`).  So the screen code does **not** rotate the globe's mesh.  Its position is fixed at
`(0, 0, 6500)`, its matrix is the identity, and the only thing the site angles move is the flag.

That cannot be the whole story, because the earth's picture *does* change with the hover.  The settled
London and settled Arizona frames disagree in 99 % of the disc's pixels, in every quadrant of the disc
(measured on the reference run's own framebuffers, not on a screenshot), and the fit above needs yaw
~205 for London against ~128 for Arizona.  So the turn is applied **downstream of the object matrix** -
in the projection or in the span fill - and the two angle words are recomputed on every hovered frame
before the branch that needs them.  Reading order for the next pass:

1. `FUN_00022734`, the first call inside `0x5b597`, taken before the basis is built - it may store the
   site direction in a global the filler reads;
2. the projection `FUN_0001A816` / the clip box `FUN_0001A732`, and the view record's remaining fields
   (`FUN_0001DC1A` also writes `+0x18`/`+0x1c`/`+0x20` when `[0x1825b] != 0`);
3. the span filler's use of the face u,v words (already read for the mapping, but not for a per-frame
   rotation).

Until one of those is read, `TrackGlobeView.SiteRotation` stays a labelled `Prototype` and is not tuned.

## 7. What is owed

1. **The globe's orientation.**  The draw path is now read (see the subsection above): the globe's
   matrix is the identity at `0x5b4be`, never written, and its position is `(0, 0, 6500)`, so the *mesh*
   is not rotated by the screen code at all - while the earth's picture demonstrably turns with the
   hover (99 % of the disc's pixels differ between the settled London and Arizona frames, in every
   quadrant).  The turn therefore lives in the projection or the span fill, and the measured orientation
   of the settled London frame (site ~69 degrees up-and-left of the centre, mesh yaw ~205, pitch ~36) is
   what the missing rule has to reproduce.  `FUN_00022734`, `FUN_0001A816`/`FUN_0001A732` and the view
   record's other fields are the unread sites.  `TrackGlobeView.SiteRotation` carries a `Prototype` note
   and must not be tuned.
2. **The turn's interpolation law.**  The two angles are recomputed from the new row every frame, so the
   *angles* change at once while the *picture* turns over the level.  Measured on the reference run
   (frames every 40 000 polls, the pointer moved from row 8 to row 4): the land's centre of mass sweeps
   from (124, 94) to (93, 112) and back to (106, 114), still moving at level 0x3709, settling exactly at
   0x4000.  The port reproduces that with a slerp whose per-frame fraction is the level's own step
   `(0x4000 - level) * 0x280 >> 14` over 0x4000; which accumulator the original interpolates is not yet
   identified (and if item 1 turns out not to be a matrix rotation, it may not be an interpolation of an
   orientation at all).
3. **The flag's stand.**  Read: the flag is its own object (`FLAG.SHP`, handle 0x1b: `handles.bin` at
   `0x800020`), drawn at `site x 2000` with `z + 6500`, in the *site's* frame - `0x5b6c4 = basis(site) x
   Rot(0xc000) x EDI` - and lifted along row 1 of that frame by `level * 0x280 >> 14` (at most 640).  The
   port builds the mesh but stands it in the wrong frame, so the checkered flag lies against the sphere
   instead of on its pole; the frame the code describes above is what it has to use.  The `0x18cf4` call
   between the composed matrix and the lift (`0x5b621`) is not read yet.
4. **The `CHTRACKB.SPR` setup pass.**  `0x5af4c`..`0x5afa0` blits the 132x15 `CHTRACKB.SPR` at (0,0)
   nine times while the gate answers 1; it never survives a frame, so it is not drawn here and what it is
   for is not read.
5. **The confirm gate.**  `0x5b1ad` asks `FUN_0005b339` (`[0x543f4] ? 10 : FUN_00049a23()`) and only
   confirms the *hovered* row; `FUN_00049a23` answers `[0x54008]`, which the front end leaves at 1, so
   from the menus only row 1 can be confirmed.  The port takes any row (`AllowedRow` = 0) until the race
   set-up that writes `[0x543f4]` is translated.
6. **The screen after.**  The race set-up behind the answer is not built, so a confirmed pick logs the
   track id and returns to the picker.
7. **The margins outside the 4:3 frame.**  The 320x200 frame matches the original, but the letterboxed
   strip either side of it shows earth-texture blocks, so one of the screen's images is drawn wider than
   the frame.  The screen rect's own size is right (`MenuScreen.ScreenWidth`, stretched by 1/PixelAspect);
   which element escapes it is not yet found.

## 8. What is verified

`TrackSelectTests` pins the ten rectangles and their inclusivity, the row-to-track permutation, the ten
labels, London's measured angles, the angle formula for all ten tracks, the site riding the unit sphere,
the level's rate and clamp, the window centre, the palette's 248 entries at index 0, the title's text and
pen, every row's stamped name at the measured place (36..95 x 3..12 for "Arizona"), the texture mapping
(`word * size * 4 - 1`, the last texel at 0x4000, V flipped for the upload), the four quarters of
`GLOBE.SHP` (one whole picture each, u and v spanning the whole range, the x/y sign per material) and the
seam meridian (EARTH1's last word at +Z against EARTH2's first).

Also read out of the listing (2026-12-13): the 3D pass's call chain `FUN_0005B29D` -> `FUN_0005B4D2` ->
`FUN_00025D5C` (the six patched dwords) -> `FUN_00025D80` -> `FUN_00026216` = `0x228A0` + `0x1DC1A`; the
globe's fixed position `(0, 0, 6500)` and its **identity** matrix at `0x5b4be` (referenced twice, never
written); the two complementary site draws and their depth gate on `z - 0x157c` XOR `[0x5b6ac]`; the
flag's frame `0x5b6c4 = basis(site) x Rot(0xc000) x EDI` and its lift along row 1 of that frame; and the
`(0x4000 - level) * 0x280 >> 14` step that drives both the level and the lift.