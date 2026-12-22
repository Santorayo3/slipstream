# The vehicle selection screen

`FUN_000458C8` (2460 bytes) is the screen the race-type menu opens: a **showroom**, not a list.  The
whole 320x200 picture is one image (`CH_TEAM.SPR`), the ten crafts are small sprites drawn over their
own places in it, the pointer is tested against a zone map rather than against rectangles, and picking
a craft fades the screen to grey and *zooms* a panel out of the craft into place.

This is the design of record for `VehicleScreen`, `VehicleArt` and `MenuGrey.shader`.  Every number
below is a literal from the code or a byte from the data; the section "What is owed (status
2026-12-20)" lists what is still missing.

## 1. Where it sits

```
One Player → Race Type → Practice ─────────────────┐
One Player → Race Type → Single Race ──────────────┤
Two Players → LNK1 (Split Screen) → OP21..OP22 ────┴→ this screen → Accept → Choose Track → garage (not Practice)
```

`FUN_0004CD6B` is the menu tree that walks the list screens ([mainmenu.md](./mainmenu.md)).
The mode branch of the front-end loop `FUN_000557B6` calls this screen for all three one-player
modes (`0x55A22` Practice, `0x55AE9` Single Race, `0x55C13` Championship; AX = `[0x53FDC]` = 0,
result stored to `[0x543F8]`).  On the split-screen path (`[0x543F4] == 1`) it is called a second
time for player 2 (`0x55B11`), with player 1's vehicle in AX (saved to `[0x457F4]` and
`[0x543FA]`).  Accept answers the zone in AX; Practice and Single Race continue to the track list
`FUN_0005AD44` (`0x55A6A`/`0x55B33`), while the Championship branch (`0x55C09`) turns the round
into the track (`byte[0x54e0f + [0x543fe]]`) and calls the track introduction `FUN_000573b7`
([track-intro.md](./track-intro.md)).  Single Race and Championship continue to the garage
`FUN_0004BAEE` (`0x55B72`/`0x55B85`, `0x55CEA`); Practice has no garage and calls `FUN_00058448`
and the race loop (`0x55AAA`..`0x55AD0`) with one record.  The port uses the list widget's
70-frame dissolve to enter this canvas.

## 2. The screen's own state

Five states, in the order the code reaches them:

| state | what runs | level |
|---|---|---|
| showroom | `FUN_0004706E` redraw, `.ZON` hit test, `FUN_00047150` animation | palette level `[0x462E0]` = 0 (colour) |
| fading | `0x45b7a`..`0x45c98`: build the grey palette, blend, ramp | 0 → 0x4000 |
| zooming | `0x45f80`..`0x45fb7`: `FUN_0005BA9C` per frame | 0 → 0x4000 (its own counter) |
| panel | `0x45fc3`..`: static draw, then the hit list at `0x46032` | 0x4000 |
| un-zooming | `0x46187`..`0x461c9`, then back to `0x45a36` | 0x4000 → 0 → back to the showroom |

Escape (scancode `0x01`) leaves the panel; the mouse button is posted as key `0x80` by the driver's
`INT 33h` handler (`0x1FED6`), and `FUN_000204F5` is the "test and clear this key" primitive the loop
uses.

## 3. Resources

| id | role | loaded at |
|---|---|---|
| `CH_TEAM.SPR` | the whole background, 320x200, own palette (248 entries) | `0x459b4` |
| `CH_TEAMZ.ZON` | the hover map, 200 rows | `0x4596b` |
| `CAR<0..9>_FR<1..4>.SPR` | four animation frames per craft, name built at `0x46A4E` | `0x45926` |
| `CH_TEAM.ST0` + `TEAMFONT.FNT` | the string table and the title's font (loaded as a pair) | `0x46FE4` |
| `SMALL.FNT` | the font the **labels** are stamped with (`[0x54382]`, loaded at `0x55751`) | current font at `0x470db` |
| `DRIVER<0..9>.SPR` | the panel's portrait, 265x178 at (27,10), own palette (first 64, 185 entries) | `0x45d61` |
| `DRIVER<0..9>A/B/C.SPR` | the lit Accept / Cancel / View pictures, 50x10 | `0x45dad` |
| `EM47.SMP`, `EM50.SMP`, ... | one sample per craft, table at `0x45842` | `0x45d87` |

Craft `n` is zone `n + 1`: the digit is `0x2F + zone` (`0x45996`, `0x45d49`).

## 4. The showroom

**Redraw** (`FUN_0004706E`, 186 bytes) blits the background, selects `TEAMFONT`, sets the text box to
`0..0x13F` and the ink to `0x90`, draws the string table's `TITL` at `(0, 10)`, then selects
`SMALL.FNT` and sets the ten animation timers.

* `TITL` = "SELECT YOUR VEHICLE".  Every 1500 ms (`0x5DC` at `[0x457D0]`) it alternates with `PLY1` /
  `PLY2` ("PLAYER ONE" / "PLAYER TWO"), chosen by `[0x457F4]` at `0x47176`.  `TEAMFONT` covers
  characters **32..90** only, which is why every one of those strings is upper case.
* `[0x457F4]` is also the number in `CAR<n>P1.SPR` (`0x45991`), drawn at the table `0x47128`
  (`(109,116)` for 1, `(13,107)` for 2) when it is not 0 - the car the screen was *entered* with.
  The caller sets it from AX at `0x458CE`: player 1 enters with `[0x53FDC]` (0 in the shipped
  config), player 2 with player 1's vehicle (`0x55B11`).  The title's `TITL`/`PLY1`/`PLY2`
  alternation only runs when `[0x543F4] == 1` (`0x47151`) - the split-screen path - so single-player
  keeps `TITL`.

**The crafts** are ten `CAR<n>_FR1..4` sprites.  Their place comes from the FR1 header - `FUN_0005B87F`
(`0x45949`) reads `+0x04/+0x06` (x, y) and `+0x00/+0x02` (w, h) - and the frames are drawn with the
blitter's "use the sprite's own position" code (`CX = 0x7FFF`, `0x45b30`).  Measured headers:

| zone | craft | rect (x, y, w, h) | zone | craft | rect |
|---|---|---|---|---|---|
| 1 | `CAR0` | 145,136 16x31 | 6 | `CAR5` | 112,79 26x23 |
| 2 | `CAR1` | 47,120 23x23 | 7 | `CAR6` | 24,82 21x25 |
| 3 | `CAR2` | 262,141 25x36 | 8 | `CAR7` | 196,71 23x31 |
| 4 | `CAR3` | 282,93 20x23 | 9 | `CAR8` | 143,50 18x16 |
| 5 | `CAR4` | 227,50 14x22 | 10 | `CAR9` | 84,53 15x16 |

`CH_TEAM.SPR` already shows every craft; a frame is only drawn while the craft is animating, and
frame 0 means "erase back to the background" (`0x45b3d` redraws the background patch over the FR1
rect).  So the port hides a craft's `Image` at frame 0 instead of blitting a patch.

**Hover** is `FUN_0005B801(zoneMap, x, y)` with the *screen* mouse position (`FUN_0002011E` returns
`[0x1FBBA]`, `[0x1FBBE]`).  The map is a row run-length table:

```
u16 rowCount; u16 offset[row];  row: u8 default; { u16 x; u8 zone }*; u16 0xFFFF
```

The lookup takes the row's default and then the last transition whose `x` the cursor has reached
(`0x5b82e`).  Two points measured in the original: `(145,136)` (inside `CAR0_FR1`) is zone 1 and
`(45,95)` is zone 7.  A zone equal to `[0x457F4]` is answered 0 (`0x45add`) - the craft you already
have is not selectable.

**The animation** (`FUN_00047150`) runs on the millisecond clock (`FUN_00012F03`, `[0x457EA]`): every
100 ms the craft under the pointer advances one frame and stops at the fourth (`0x471cf` compares
with 4), and every other craft rewinds one frame toward 0.  Each change also sets that craft's
"needs redraw" byte to 2 (`0x457D7`), which is what makes the loop erase and redraw it.

## 5. The fade to grey

Confirming a craft sets `[0x462E4] = 1` and the level target `[0x462E2] = 0x4000` (`0x45d02`).
While the level differs from the target the loop rebuilds the palette every frame (`0x45b99`):

1. copy the screen picture's palette (`CH_TEAM`'s, `+0x0E` in the sprite header) to two buffers;
2. replace every colour of the second with its own average, in six bits:
   `grey = (r*0x55 >> 8) + (g*0x55 >> 8) + (b*0x55 >> 8)`;
3. blend the first toward the second at the level (`FUN_0005B9ED`):
   `result = colour + (grey - colour) * level / 16384`, so level 0 is the picture and 0x4000 is grey;
4. upload the result as the DAC (`FUN_00032C5C`).

The ramp step is *twice the current level* (`0x45c4a`: `AX = (0x8000 * level) >> 14`), so the level
triples and the fade takes about ten frames.  The original's level is 0 in the showroom, where that
step is 0; the port takes one unit as the first step so the ramp leaves 0 (`VehicleScreen.Ramp`).

In a Unity sprite the palette is already resolved, so the same fade is done per pixel: the colour is
mixed toward its own mean with *equal* weights (`MenuGrey.shader`, `_Grey` = level / 0x4000).

**Only the showroom fades.**  The panel's pictures are drawn after the panel's own palette uploads
(`0x45e9a`, `0x45ea6`, and again after View at `0x46117`), so the popup is in colour - and the
background behind it stays grey because it is drawn from the *grey-pixel copy*, whose average values
land in the picture palette's own grey ramp (entries 0..47 are `0,0,0` .. `63,63,63`).  In the port
the fade material is therefore bound to the background, the title and the crafts only; the portrait
and the lit button pictures keep the plain UI material.

## 5b. Which palette a panel picture resolves through

A `.SPR`'s palette block is **not** the whole DAC: `DRIVER<n>.SPR` carries 185 entries starting at
index **64**, and the button pictures carry none at all - their art is drawn in indices 21, 50 and 56.
Measured in guest RAM at `0x2B2B4` (the current palette, `docs/formats/pal.md`) with the panel up:

| entries | what the DAC holds |
|---|---|
| 0..63 | a **64-step grey ramp**, `0,0,0` .. `63,63,63` |
| 64..248 | `DRIVER<n>.SPR`'s own block |
| 249..255 | the system tail (`docs/formats/pal.md`) |

So the portrait, the button frames and the `0xFF` label ink (the tail's white) all resolve through
that one image, which is `MenuArt.PaletteOverRamp` (`PaletteFile.ToDacImageOverRamp`).  Reading the low
indices through `CH_TEAM.SPR`'s palette instead gives red blotches in the portrait's sky; leaving them
unresolved gives the black holes the baked `driver3.spr` had.  The same ramp rule is what
`SpriteFile.ToRgb` applies to those indices everywhere else, so the export and the screen agree
(`docs/formats/spr.md`, "a block need not start at entry 0").

## 6. The panel

Once the level reaches 0x4000 (`0x45d1f`) the screen loads the art for the chosen zone:

* `DRIVER<zone-1>.SPR` becomes `[0x468F2]`;
* a sample name comes from the table at `0x45842` (`[0x46A38]`, played while the picture shows - the
  `0x460b3`..`0x461cb` block, which is not built);
* `DRIVER<zone-1>A/B/C.SPR` become `[0x468F4]`, `[0x468F6]`, `[0x468F8]`;
* each button picture gets its `.ST0` label stamped at `(0, 1)` in ink `0xFF` (`0x45df8`, `FUN_0005B9A4`);
* the portrait gets `OPT1`..`OPT3` stamped into its own slots, ink `0xFF`, one row below each slot's
  top, centred in the slot's width (`0x45e40`, the slot rectangles are the hit list's records 1..3,
  `(208,138)`, `(208,150)`, `(208,162)`, 50x10 each, panel-relative).

**The port draws those labels as TMP lines, not into the pictures.**  `FUN_0005B9A4` is the variant
blitter: it fills the glyph mask with one ink index (`0xFF`) instead of the font's own, which is why
the labels are plain white.  `VehicleArt` therefore leaves `DRIVER<n>A/B/C.SPR` and the portrait as
the archive's own pixels and exposes `VehiclePanelArt.Labels` + `LabelInk`; the scene-authored
`Slot 1`..`Slot 3` TMP labels are children of the portrait and `VehicleScreen` fills their text,
ink and measured slot boxes (`solidInk`), so the zoom and the panel's hide take them along.  The
title is the scene-authored `Title` TMP label (`TextOf` + ink `0x90` through the showroom's palette).
Both pictures therefore differ from the DOS frames in exactly the label pixels - those are the
label's, not the picture's.

The static draw (`0x45f43`) is the background patch, then the portrait at `(27,10)`.  The panel's
hit list is `FUN_0005B84E` over four records with the pointer moved by `-(27,10)` (`0x4603c`):

| record | rectangle | answer |
|---|---|---|
| 0 | `(208,138)` 50x10 | Accept |
| 1 | `(208,150)` 50x10 | Cancel |
| 2 | `(208,162)` 50x10 | View |
| 3 | the selected craft's rectangle from the table at `0x469BE`, moved by `-(27,10)` | Accept |

`FUN_0005B84E` answers 1 + index, so Accept is 1, Cancel 2, View 3 and the craft's record 4, and the
handler compares with 2 (Cancel, `0x4610e`) and 3 (View, `0x4610e` → `FUN_00046A94`); everything
else is Accept.  Only the record under the pointer draws its own lit picture over the portrait
(`0x46052`) - the craft's own record is skipped (`0x4604d` compares the answer with 4), so it never
lights a button, and the mouse button on it plays the craft's sample instead (`0x460b3`).  Both
edges of every record are inclusive: `FUN_0005B84E` rejects a point only below `x1`, above `x2`,
below `y1` or above `y2`.

**Where the lit picture lands.**  `0x4605a` blits it with `CX = 0x7FFF`, the blitter's "use the
sprite's own header" case: `DRIVER<n>A/B/C.SPR` are 50x10 at `(235,148)`, `(235,160)` and `(235,172)`.
Those are *screen* positions - the slot rectangles above are panel-relative and ten rows high, so the
two differ by the panel's origin and by one row.  Drawing the picture at the slot rectangle instead of
at its own header is what put the highlight over the driver in the first build.

The port composes each frame instead of stacking images: `VehiclePanelArt.Panels[0]` is the portrait,
and `Panels[1..3]` are the portrait with that button's picture blitted in at its header offset
(`VehicleArt.Blit`), which is exactly the frame `0x46052` produces and cannot be mis-ordered by the
canvas.

## 7. The zoom

`FUN_0005BA9C(level, fromX = 27, fromY = 10, toX = craftCentreX, toY = craftCentreY, picture)`
interpolates the destination rectangle and blits the picture scaled into it (`FUN_00032234`):

```
result = to + (from - to) * level / 16384
from   = (27, 10, 27 + width - 1, 10 + height - 1)      the portrait's own place
to     = (cx, cy, cx, cy)                               the selected craft's centre
```

so level 0 is a single pixel on the craft and 0x4000 is the panel.  The loop at `0x45f80` starts at
0 and adds `0x400` per frame until it passes 0x4000 - sixteen frames of ~14 ms.  Cancel runs the same
loop backwards from 0x4000 (`0x461c5` subtracts), frees the panel art and lets the palette ramp back
to colour.

The craft centre is `(x + w / 2, y + h / 2)` of the FR1 rectangle (`0x45ec6`).

## 8. What is implemented

`VehicleScreen` (one uGUI Canvas, `11_Menus.unity` → `Vehicle Select`; all its images and TMP lines
are scene-authored children referenced by the component - `Background`, `Craft 1..10`, `Reserved`,
`Arrow`, `Title`, `Portrait`/`Slot 1..3`, `Model`, `Description 1..5`; `Vehicle Model View` lives under
`Menu Flow`):

* the showroom: `CH_TEAM.SPR`, the `TITL` / `PLY1` / `PLY2` title at `(0,10)` in ink `0x90`, ten
  crafts at their header rectangles, the `.ZON` hover, the 100 ms frame cycle, the ink-`0xFF` labels;
  the port's gamepad selection marker is the `Arrow` image (`arrow.png`) centred above the hovered
  craft and bobbing up and down endlessly, instead of the other screens' highlight boxes;
* the grey fade of the showroom (`MenuGrey.shader`), the sixteen-frame zoom out of the craft's centre,
  the panel in colour with the portrait and the lit pictures composed into it, the four-record hit
  list, Cancel (mouse or Escape) reversing it all;
* `MenuController`: One Player → Race Type → **Single Race** opens it (Practice and Championship);
  Championship's Accept leads to the round's track introduction ([track-intro.md](./track-intro.md))
  instead of the track list; Two Players →
  **Split Screen** → OP21/OP22 opens it once for player 1 and again for player 2 (with player 1's
  vehicle reserved, `CAR<n>P1.SPR` drawn at the `0x47128` position, and the split-screen title
  alternation);
* the **View panel** (§8b): `viewcar<n>.spr` in the portrait's place, the description stamped from
  `viewdesc.fnt` / `viewcar.st0` by the three layout rules into five scene-authored `Description`
  TMP lines (`VehicleView.MaxLines`, the largest wrapped count across all languages), the `.ART`
  assembly turning in the window `(31,14)-(287,183)` through the original's off-centre projection
  (`VehicleModelView` writes the projection matrix: focal 256, centre `(159, 98 + rowOffset)`), the
  material ramps resolved through the picture's own palette
  (`ShipAssemblyHydrator.PaletteOverride`), and the voice line played from sound bank 2;
* the **craft theme** ([hmp.md](./hmp.md), "The craft themes"): the panel's opening (`0x45D37`) names
  the craft's theme branch (`FUN_00055EFC(zone)` → table `0x55F24`, `VehicleThemes`) and Cancel
  (`0x46172`) names the default one (`0x3F`); the driver jumps `INTRO.HMP` to that branch at its next
  controller 119 trigger, so the ten craft themes and the default are the eleven sections of one entry;
* **languages**: `VehicleArt` reads `ch_team.st<0|1|2>` and `viewcar.st<0|1|2>`; `VehicleScreen`
  listens to `ConfigurationSettings.Changed` and updates the title, the panel slot labels (while the
  panel is up) and the open View description's wrapped lines in place.

Verified: `VehicleTests` pins the `.ZON` format and two measured zones, the ten craft rectangles and
their four frames, the one-ink title, the labels landing in the panel's slots and button pictures, the
composed frame of every zone (each lit picture changing pixels *inside its own slot only*), the zoom's
two end points and its monotonic growth, the frame cycle and the palette ramp.  In Play Mode the probe
drove the whole path: hover zone 1 → frames 1, 2, 4 (stopped), rewind to 3; confirm → level 9 → 729 →
0x4000; zoom 0x400 → 0x4000 with the portrait growing `(16,11)` → `(265,178)` at `(27,-10)`; hovering
Cancel and View lighting exactly those slots in colour; Cancel → zoom-out → level 0 in the showroom.

`VehicleViewTests` pins the View panel the same way: the picture's 265x178 at `(27,10)` with its block at
64, the three wrapped lines and their exact widths (186 / 246 / 146), the layout landing on the ink
positions the original's framebuffer has (`x = 66, 36, 86`, `y = 140, 150, 160`, ink `141..168`), the
per-craft table and the voices, craft 7's 16.875° tilt against the matrix measured at `0x46faa`, the
one-turn-per-16.384-s tick and the projection's two end points.  `VehicleViewPlayModeTests` drives the
panel to the view, checks that the ship reached the render texture (98 000 of its pixels), that it turns
at the original's rate and that a click closes it again.

## 8b. The View panel (`FUN_00046a94`)

The panel's third record (View, `0x46101`) does not start a new screen: it *replaces* the panel for as
long as the player looks at it.  Everything below was read from the code and measured in guest RAM and
on the framebuffer, with craft 7 ("Cobra") up.

| resource | what it is | site |
|---|---|---|
| `VIEWCAR` archive | opened first; the picture, the font and the text all come from it | `0x46ae1` |
| `VIEWDESC.FNT` | the description's font, 6x9, ink indices **3..43** - the grey ramp | `0x46af2` |
| `VIEWCAR<n>.SPR` | the panel's picture: 265x178 at **(27,10)**, own palette of 185 entries from **64** | `0x46b6b` |
| `VIEW<n>.MAT` | the model's material library ("VIEW?.MAT" at `0x46f33`) | `0x46b87` |
| `RACER<n>.ART` | the model, one object of it | `0x46be9` |
| sound bank 2 | ten samples (`0x52470`); `FUN_000530b8` plays record `zone - 1` | `0x46be4`, `0x46c95` |

The picture has the portrait's own rectangle and *already carries the driver's name*: the only string
the screen draws is the description, so the name in the panel's header is part of the artwork.

**The description's layout** is the front end's text engine (`FUN_00029df4`), and three of its rules
are what the port reproduces:

1. the box is `(left, right) = (0x21, 0x11d)` = `(33, 285)` with justify 2 (`0x2a631` at `0x46d02`);
   the pen starts at `left` (`0x29e18`);
2. a line breaks when the pen plus the next glyph's advance reaches `right` (`0x2a297`, the last word
   moves down) - measured on craft 7: `186 + 4 + 60 + 4 = 254` past the box's 252 puts "intimidating"
   on the second line even though the first line is only 186 wide; each line is then centred in the
   box, `left + (right - left + 1 - width) / 2` (`0x2a4be`), and the pitch is the font's cell height
   + 1 (`FUN_0002a66a`);
3. `FUN_00029ea8`'s two arguments (`0x82`, `0xb3` at `0x46d2b`) are the **top and bottom of a band**,
   not a pen position: the block is centred in it, `top + (bottom - top + 1 - lines * pitch) / 2`
   (`0x29ec9`), which is row 140 for the three lines of 130..179.

Measured on the original's framebuffer: the ink starts at **y = 141, 151, 161** and at
**x = 66, 36, 86**, ending at `x = 281` and `y = 168` (the last line's descenders) - the same numbers
`VehicleView.Layout` produces.

**The DAC** with the panel up (measured at `0x2B2B4`) is the picture's own block over the 64-step ramp:
entries 0..63 are `0,0,0`..`63,63,63`, 64..248 are `VIEWCAR<n>.SPR`'s 185 entries byte for byte,
249..255 the system tail - the same arrangement §5b measured for the portrait, which is why the picture,
the description's ramp greys and the model's material ramps all resolve through one image.

**The model** is drawn into the window `(31,14)-(287,183)` (`FUN_00018b71` at `0x46c42`), whose centre is
`(159, 98 + rowOffset)` - the record's `-17..-20` rows lift the ship above the window's own middle.  The
projection is the library's hook `0x1cb9b`: `screen = centre ± v * focal / depth` with the focal at
`[0x18108]` = **256** pixels (measured, `0x100`).  The per-craft numbers are ten 8-byte records at
`0x457f6`, `{ i32 distance; i16 pitch; i16 rowOffset }`:

| zone | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 10 |
|---|---|---|---|---|---|---|---|---|---|---|
| distance | 14640 | 14152 | 15128 | 13664 | 15616 | 13176 | **17080** | 15616 | 17568 | 12200 |
| pitch | -0x1000 | × | × | × | × | × | **-0xC00** | × | × | × |
| row offset | -17 | × | × | × | × | × | **-18** | -20 | × | × |

The pitch's unit is `0x10000` per turn (`FUN_000233ad` converts it to radians as
`value * pi/2 / 0x4000`), so `-0x1000` is a 22.5° look-down and craft 7's `-0xC00` is 16.875° - and
`FUN_00046e7e`'s matrix at `0x46faa` was measured at exactly that (cos `0x3d3e` = 0.9569,
sin `0x1294` = 0.2903).

**The rotation is the model's, not the camera's.**  The camera's matrix is set once per frame from the
pitch (`0x46e7e`); the object then turns about its own Y: its tick (`FUN_00046eb9`, registered at
`0x46c14`) adds `(0x4000 * delta) >> 14` on message `0x104`.  The `delta` is not milliseconds: it is
the 3D library's own frame delta, `FUN_00012f15`'s `EBX = [0x12D70]`, which `FUN_00012f2c` fills by
halving the ms delta twice and dividing by 1000 as 16.16 (`((delta >> 2) << 16) / 1000`, 0x4000 for a
1000 ms frame) - so the step is **0x4000 a second, one turn (0x10000) in 4 s**, 90° a second (at the original's fixed
70 Hz the 14 ms delta halves twice to 3, so the original itself runs a little slower, ~75°).  The
port applies the same rate continuously (`VehicleView.FrameDelta`): the integer form steps in 4 ms
chunks - nothing below 4 ms and double at 8 ms - which is invisible at a fixed 70 Hz frame and
stutters at a variable frame rate.  Measured on the object's record
(pool entry `0x00ae`, at `0x3f96426`): a pure Y rotation, cos `0x3edf` / sin `0x0bf4` at one sample
and cos `0xc022` / sin `0x0416` at another.  The engine's positive angle (its matrix's rows are the
images of the local axes, `FUN_000221ed`: `result = x*row0 + y*row1 + z*row2`) turns the craft's right
side (+X) toward its -Z; the port's camera looks along `+Z` at a model placed at `+distance` where the
engine's looks along `-Z` at one at `-distance`, so the same angle is the *negative* yaw in Unity
(`VehicleModelView.Tick`).

**The fans and the jet pods** (`FUN_00046dd1`, called at `0x46ca9`) use the same `delta`:

* `[0x46fa2]` = `(0x7fff * delta) >> 14` (the fans' step, a rotor turns 0x10000 in about 2 s) and
  `[0x46fa4]` = that step halved (the ping-pong's);
* the ping-pong angle `[0x46f9e]` runs 0 → `0x4000` → 0, its direction `[0x46fa0]` 0 rising and 1
  falling, clamping at both ends and turning over there (`0x46e01..0x46e36`);
* `fan1`..`fan4` get the accumulating step on their node angle word (`+0x10a`, 16-bit, stored by
  `FUN_00011e06`), `jet1`..`jet4` the ping-pong angle itself;
* the axis is the node's own class word (`+0x0c`, copied to the record's `+0xe0` and dispatched
  through the table at `0x11cc6`): **4 turns about X** (`FUN_00022b40`), **8 about Z** (`FUN_00022d61`),
  **12 about Y** (`FUN_00022c11`), 0 does nothing.  In the `.ART` files the jets are class 4 and the
  fans class 8 - except RACER0 and RACER2, whose single fan is class 12.  Each routine is a plain
  right-handed rotation of the node's three axis rows in the angle unit (`0x4000` = 90°).

**The model is a shape like any other**, so the View panel draws it the way the race does: the faces the
original culls are the ones whose stored normal points away from the eye (`FUN_000193FF`; for a craft the
sort tree's node normals are the face records' and it draws a node's face only on the eye side,
`FUN_000264B0`), and the ones it draws are the rest.  What that means on these models: the dark `INTAKES`
and `DUMMY` linings sit a fraction of a pool word *outside* the hull skin with their normals pointing
into it, so they are never drawn (a two-sided draw showed them as black plates on RACER0, RACER2 and
RACER4), the cockpit interior (`COCKPIT 0`, ramp 0..0) is drawn and is black, and the canopy glass - which
these models author with its normals pointing into the cockpit - is only drawn from inside it.  See
[shp.md](./shp.md), "What the code says" and "The Unity side".

The panel is left by **any** key: scancodes `0x1c` (Enter), `0x80` (the posted mouse button) and `0x01`
(Escape) are tested with `FUN_000204f5`, which *clears* the key - so the click that opened the panel
cannot close it again.  The caller then re-uploads the portrait's and the background's palettes
(`0x46117`, `0x46123`) and the panel draws again.

## 9. What is owed (status 2026-12-26)

Implemented: **Accept** (the mode branch stores the zone in `[0x543F8]`/`[0x543FA]` and opens the
track list), **`CAR<n>P1.SPR` / `[0x457F4]`** (`VehicleScreen.ReservedZone`,
`VehicleArt.TryBuildReserved`), **Languages** (`Localisation`), the View panel's model and its voice
line (sound bank 2), **the panel's own sample** (`VehicleView.PanelSample`, `0x45842`, played
Speech-gated by `FrontEndAudio` on a mouse click of the craft silhouette - `0x460B3` - while
Enter/gamepad on it still Accepts), **the `0x469BE` table** (the panel's craft record,
`VehicleArt.PanelCraftRects`), **the fan/jet-pod animation** (`VehicleView.NodeRotation`,
`VehicleModelView.Tick`) and **the 1000 ms idle script** (`VehicleScreen.IdleWords`).  The two things
that remain are the transition-in dissolve (a presentation choice) and a question that was settled as
*moot* rather than fixed:

* **The model's mesh chain - settled, no change (2026-12-26).**  The View registers the object with
  the bank-1 draw body (`0x11E2F`, `0x46c1e`) and the port draws bank 1 slot 0 from the `.ART`
  assembly, like the race.  The port's silhouette in the window measured **135 x 89** at the 10.72°
  yaw the original was measured at and the original's **142 x 79**; the second chain
  (`FUN_00011EEC`, bank 2: `RACER<n>S/SS/SD`) is the vehicle shadow chain
  ([../race-screen.md](../race-screen.md) section 18) and `0x26CC5` - the registration `0x46C1E`
  calls - never sets the shadow body at `+0x40` (only `0x26F03` → `0x11EEC` does, for race cars and
  drones), so bank 1 is the right chain and the bounding-box difference stays a measurement
  artefact.  Left as it is: the View looks right in the port.
* **Accept.**  Accept returns the zone in AX; the mode branch stores it to `[0x543F8]` (player 1)
  or `[0x543FA]` (player 2) and calls `FUN_0005AD44` (track list) next, then `FUN_00058448` and the
  garages (`0x55ADF..0x55B85`).
* **The fans and the jet pods** - implemented from `FUN_00046dd1` (see section 8): the step and the
  ping-pong off the library's frame delta `[0x12D70]`, `fan1..4` accumulating on `+0x10a`, `jet1..4`
  the ping-pong angle, and the class word (4 = X, 8 = Z, 12 = Y) picking the axis.
* **The table at `0x469BE`** - implemented: the ten rectangles are
  `VehicleArt.PanelCraftRects`, they are the panel's hit record 3 (moved by the panel origin,
  inclusive on both edges), and `VehicleScreen.Point` answers them as the original does - Accept,
  with no lit button picture (`0x4604d`), the craft's sample on the mouse button (`0x460b3`).
* **The idle timeout** - implemented as the scripted sequence the pointer at `[0x46A8C]` names
  (`VehicleScreen.IdleWords`): word 0 is the showroom zone the pointer moves to after 1000 ms, the
  words after it are the panel's answers a second apart (0 accepts, non-zero cancels), and while a
  script is set the screen reads no pointer or key at all except Escape.  All six call sites of
  `FUN_000458C8` pass `EBX = 0`, so the hook is only reachable from a script.
* **The transition in.**  The mode branch of `FUN_000557B6` calls the screen directly at `0x55AE9` /
  `0x55B11` (no dissolve of its own); the port reuses the list widget's dissolve to enter the canvas.
* **`CAR<n>P1.SPR` and `[0x457F4]`.**  The picture the screen is *entered* with (its position table is
  `0x47128`), and the "you already have that craft" exclusion built on the same word, are implemented
  as `VehicleScreen.ReservedZone` / `VehicleArt.TryBuildReserved` and drawn by the showroom's
  `Reserved` image; `MenuController` enters player 2's screen with player 1's vehicle (0x55B11).
* **Languages.**  `CH_TEAM.ST1`/`ST2` (French/German) and `VIEWCAR.ST1`/`ST2` are implemented
  through `Localisation` (the title, panel labels and view descriptions switch live).
