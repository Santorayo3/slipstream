# The vehicle selection screen

`FUN_000458C8` (2460 bytes) is the screen the race-type menu opens: a **showroom**, not a list.  The
whole 320x200 picture is one image (`CH_TEAM.SPR`), the ten crafts are small sprites drawn over their
own places in it, the pointer is tested against a zone map rather than against rectangles, and picking
a craft fades the screen to grey and *zooms* a panel out of the craft into place.

This is the design of record for `VehicleScreen`, `VehicleArt` and `MenuGrey.shader`.  Every number
below is a literal from the code or a byte from the data; the section "What is owed" lists what is
still missing.

## 1. Where it sits

```
One Player → Race Type ("OP11".."OP13") → Single Race → this screen → Accept → race set-up (not built)
```

`FUN_0004CD6B` is the menu tree that walks the two list screens ([mainmenu.md](./mainmenu.md)).
The call into `FUN_000458C8` is indirect (the tree's next-screen slot), so the *transition* into this
screen is not read yet; the port uses the same 70-frame dissolve the list widget uses and then shows
this canvas.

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
  What the screen is entered with is set by the caller, which is not read yet.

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

The static draw (`0x45f43`) is the background patch, then the portrait at `(27,10)`.  The panel's
hit list is `FUN_0005B84E` over four records with the pointer moved by `-(27,10)` (`0x4603c`):

| record | rectangle | answer |
|---|---|---|
| 1 | `(208,138)` 50x10 | Accept |
| 2 | `(208,150)` 50x10 | Cancel |
| 3 | `(208,162)` 50x10 | View |
| 4 | `(0,0)` - unused | - |
| 0 | the selected craft's rectangle from the table at `0x469BE`, moved by `-(27,10)` | Accept |

`FUN_0005B84E` answers 1 + index, and the handler compares with 2 (Cancel, `0x4610e`) and 3 (View,
`0x4610e` → `FUN_00046A94`); everything else is Accept.  Only the record under the pointer draws its
own lit picture over the portrait (`0x46052`).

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

`VehicleScreen` (one uGUI Canvas, `11_Menus.unity` → `Vehicle Select`):

* the showroom: `CH_TEAM.SPR`, the `TITL` / `PLY1` / `PLY2` title at `(0,10)` in ink `0x90`, ten
  crafts at their header rectangles, the `.ZON` hover, the 100 ms frame cycle, the ink-`0xFF` labels;
* the grey fade of the showroom (`MenuGrey.shader`), the sixteen-frame zoom out of the craft's centre,
  the panel in colour with the portrait and the lit pictures composed into it, the four-record hit
  list, Cancel (mouse or Escape) reversing it all;
* `MenuController`: One Player → Race Type → **Single Race** now opens it (Practice and Championship
  still only record the mode word, because their next screen is not read).

Verified: `VehicleTests` pins the `.ZON` format and two measured zones, the ten craft rectangles and
their four frames, the one-ink title, the labels landing in the panel's slots and button pictures, the
composed frame of every zone (each lit picture changing pixels *inside its own slot only*), the zoom's
two end points and its monotonic growth, the frame cycle and the palette ramp.  In Play Mode the probe
drove the whole path: hover zone 1 → frames 1, 2, 4 (stopped), rewind to 3; confirm → level 9 → 729 →
0x4000; zoom 0x400 → 0x4000 with the portrait growing `(16,11)` → `(265,178)` at `(27,-10)`; hovering
Cancel and View lighting exactly those slots in colour; Cancel → zoom-out → level 0 in the showroom.

## 9. What is owed

* **Accept and View.**  Accept returns the zone to the race set-up (the caller's write of
  `[0x543F0]` and the vehicle word) and View opens `FUN_00046A94`, which is not read.
* **The transition in.**  The tree's next-screen slot calls `FUN_000458C8` indirectly; the caller and
  its screen change are not read, so the port reuses the list widget's dissolve.
* **The samples.**  `0x45842` names one `.SMP` per craft and the block at `0x460b3` plays it; audio is
  not wired here yet ([smp.md](./smp.md) has the format).
* **`CAR<n>P1.SPR` and `[0x457F4]`.**  The picture the screen is *entered* with (its position table is
  `0x47128`), and the "you already have that craft" exclusion built on the same word, are implemented
  as `VehicleScreen.ReservedZone` and left at 0: the caller that sets the word is not read.
* **The table at `0x469BE`.**  Ten 8-byte rectangles that the panel copies into hit record 0 for the
  selected zone (`0x45ef4`).  Their values are `(96,34)-(140,84)`, `(173,41)-(218,84)`,
  `(89,25)-(131,72)`, `(85,45)-(132,85)`, `(112,49)-(146,85)`, `(106,28)-(152,81)`,
  `(98,29)-(147,80)`, `(109,29)-(143,61)`, `(136,42)-(175,76)`, `(141,34)-(188,76)`; what draws them
  is not established - the port uses the craft's sprite rectangle instead, which is what the record
  answers (Accept) and never visible.
* **The DAC order.**  The panel uploads the portrait's palette and then the background's (`0x45e9a`,
  `0x45ea6`), and the same pair again after View (`0x46117`, `0x46123`).  Whatever the two uploads do
  to entries they share, the *measured* content of the DAC at that moment is the table in §5b (ramp +
  portrait block + tail), and the port draws exactly that - so the question no longer has to be
  answered from the listing alone.
* **Languages.**  `CH_TEAM.ST1` (French) and `CH_TEAM.ST2` (German) are the same tags; the port reads
  `ST0` only, like the rest of the front end so far.
* **The idle timeout** (`0x3E8` ms at `[0x46A90]`, which walks the hit list with the pointer hidden,
  `0x45a8a`..`0x45acf`) is not implemented.
