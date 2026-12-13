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

`FUN_0005B4D2(track, level)` draws the flag, then the globe, then the flag again (`0x5b556`..`0x5b590`);
the two flag passes are the far and near hemispheres (`[0x5b6ac]` = 0 and -1 XORed into the depth test).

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
* while the level ramps the flag is pushed toward the eye by `(0x4000 - level) * 0x280 >> 14` units
  (`[0x5b6b0]`, used at `0x5b639`..`0x5b669`), so it settles onto the surface as the turn finishes.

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
disappears, which is what "the globe is missing" looked like before the light was added.

## 7. What is owed

1. **The vertical seam on the globe.**  The earth is four textures on four quadrants of the sphere
   (`GLOBE.MAT`'s Earth1..4, each 200Ã—200), and where two of them meet a one-texel column of the picture
   shows through (visible on the reference render as a line through the Atlantic).  The quadrant UV
   ranges the original's renderer uses - whether each picture covers a half of the map, whether the second
   half is mirrored - are not read yet.
2. **The margins outside the 4:3 frame.**  The 320Ã—200 frame matches the original, but the letterboxed
   strip either side of it shows earth-texture blocks, so one of the screen's images is drawn wider than
   the frame.  The screen rect's own size is right (`MenuScreen.ScreenWidth`, stretched by 1/PixelAspect);
   which element escapes it is not yet found.
3. **The turn's law.**  The two angles are recomputed from the new row every frame, so the *angles*
   change at once while the *picture* turns over the level.  Measured on the reference run (frames every
   40 000 polls, the pointer moved from row 8 to row 4): the land's centre of mass sweeps from (124, 94)
   to (93, 112) and back to (106, 114), still moving at level 0x3709, settling exactly at 0x4000.  The
   port reproduces that with a slerp whose per-frame fraction is the level's own step
   `(0x4000 - level) * 0x280 >> 14` over 0x4000; which accumulator the original interpolates is not yet
   identified.
4. **The flag's stand.**  The checkered flag is `eartflag.spr` on `FLAG.SHP`'s Flag slot and it rides the
   site, rising out of the surface as the level runs (measured: the object is pushed by
   `(0x4000 - level) * 0x280 >> 14` units).  Its pole (`FLAGPOLE`, a flat ramp) is built but the flag
   lies against the sphere instead of standing on the pole, so the mesh's own orientation is not right
   yet.
5. **The `CHTRACKB.SPR` setup pass.**  `0x5af4c`..`0x5afa0` blits the 132Ã—15 `CHTRACKB.SPR` at (0,0)
   nine times while the gate answers 1; it never survives a frame, so it is not drawn here and what it is
   for is not read.
6. **The confirm gate.**  `0x5b1ad` asks `FUN_0005b339` (`[0x543f4] ? 10 : FUN_00049a23()`) and only
   confirms the *hovered* row; `FUN_00049a23` answers `[0x54008]`, which the front end leaves at 1, so
   from the menus only row 1 can be confirmed.  The port takes any row (`AllowedRow` = 0) until the race
   set-up that writes `[0x543f4]` is translated.
7. **The screen after.**  The race set-up behind the answer is not built, so a confirmed pick logs the
   track id and returns to the picker.

## 8. What is verified

`TrackSelectTests` pins the ten rectangles and their inclusivity, the row-to-track permutation, the ten
labels, London's measured angles, the angle formula for all ten tracks, the site riding the unit sphere,
the level's rate and clamp, the window centre, the palette's 248 entries at index 0, the title's text and
pen, and every row's stamped name at the measured place (36..95 Ã— 3..12 for "Arizona").
