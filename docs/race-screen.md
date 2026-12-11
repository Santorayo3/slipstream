# The race screen, read out of the original

Everything here is transcribed from the shipped program (`res/game/SLIPSTRM.EXE`), at the site named
in each row.  The listing is `re/disasm/slipstrm.asm`, the data dump `re/disasm/slipstrm.data.txt`, and
the raw image `re/import/slipstrm.img`; the addresses are guest offsets from `tools/README.md`.
Nothing in this document comes from a screenshot or a play session.

This is the source the Unity race screen is written from (`RaceHud`, `RaceCamera`, `RaceViewMode`).
Where a rule is not read yet it says so and the port leaves it out.

## 1. The screen's state (what the draw code reads)

The race screen keeps its own globals; they are *not* the race model's (`Sim/Race`).  The game copies
what it needs out of the entity and driver records each frame.

| Global | Type | Meaning | Set by |
|---|---|---|---|
| `0x43233` | dword | screen flags, bit 0 = "no text HUD" (attract/demo); also gates the POS sprite load | `FUN_00043B4A` arg EBX (`0x43B4F`) |
| `0x42DAE` | word | view mode, player 1 | `0x43BEB` (0), key handler `0x43ED8`, `0x44072`, `0x441A2` (1), `0x44211` (2) |
| `0x42DB0` | word | view mode, player 2 | same, second player's keys |
| `0x42E04` / `0x42E06` | word | view-name message timer, P1/P2 (set to `0x1770`) | `0x446B7`, `0x44079`, `0x43EDF` |
| `0x43217` / `0x43223` | dword | console frame index, P1/P2 = **player index** (1 or 2) | `0x446AF` |
| `0x4321B` / `0x43227` | dword | console redraw timer, P1/P2 (2 frames on change) | `0x446B5`, `0x440E8` |
| `0x4321F` / `0x4322B` | dword | console y = viewport `y1 + 1` | `0x446AC` |
| `0x42DB4` / `0x42DB8` | dword | chase-camera distance, P1/P2, 16.16 (init `0xE000`) | `0x43C31`, `0x43C3B`, `0x44C11` |
| `0x42DFC` / `0x42DFE` | word | "game over" / no-message flag, P1/P2 | `0x43DAC`, `0x43DB5`, `0x441CF`, `0x44167` |
| `0x43239` | dword | TV-camera dwell (init `0x4E20`, wrap `0x3A98`) | `0x43DBE` |
| `0x43237` | word | current *message* id drawn big in the middle | `0x43C45`, `0x43E92` |
| `0x54408` | word | countdown digit; 0 = no countdown | race setup `FUN_00057A79` |
| `0x543F8` | word | selected vehicle, **1..10** (the select screen cycles 1..10 at `0x5587A`) | `0x5588E` |
| `0x543F4` | dword | 1 = two players | front end |
| `0x543DD` / `0x543DF` | word | **driver-record pointer** of player 1 / player 2 (the race loader stores the record address at `0x588C3`/`0x588D7`; the vehicle update compares the entity's own record pointer with it) | front end, `0x51B0A` |
| `0x492FC` | word | 1 = cockpit overlay (toggled at `0x49E6F`) | `0x49E6F` |
| `0x492DE` | word | 1 = imperial units (miles) | configuration |
| `0x53FF0` | dword | debug FPS line | configuration |

The two per-player structures the camera and the consoles use are `0x42DB4`+ … (see above) and the
camera state blocks `0x42DD8` (P1) / `0x42DEA` (P2), 18 bytes: `+0..+8` position, `+0xC..+0x10`
forward vector.

## 2. Per-frame order

`FUN_000586F2` (race loop) calls, every frame:

1. `FUN_00044654(player)` — the **view dispatcher** (§3) — which itself calls
   `FUN_00044812` (viewport, §4), then the mode's routine from the table in §3, then draws the
   view-mode name for two frames, then counts the view-name timers down.
2. `FUN_0004429D(ESI)` — the **console compositor** (§5).
3. `FUN_000453B8(player)` — the **HUD text and bars** (§6); called from the end of each view routine.

## 3. Views (the 9-entry table at `0x42CAB`)

`0x42CA9` holds the count (9); the entries are 20 bytes:
`+0x00` name string, `+0x04` player-1 key, `+0x06` player-2 key, `+0x08` update routine,
`+0x10` activate routine (mostly 0).

| # | name | key P1 / P2 | routine | what it is |
|---|---|---|---|---|
| 0 | *(empty)* | – | `0x44B85` | chase camera, distance `0x42DB4/8` shrinking with speed from `0xE000` to `0x1CCC`; when it clamps the view **auto-switches** to cockpit (`;`) or TV (`>`) |
| 1 | *(empty)* | – | `0x44DCC` → `0x44FB4` | external camera |
| 2 | *(empty)* | – | `0x44CCC` | second chase variant (uses `FUN_00051F85`) |
| 3 | `Cockpit View` | `;` / `@` | `0x44AF6` | first person, camera on the model node `head` of model `main`, then the cockpit overlay sprite |
| 4 | `Chase Camera` | `<` / `A` | `0x44DFE` (activate `0x44DD2`) | chase: `d = 0x5000 + speed/16`, offset `d/2 >> 14` along −forward, plus a random shake |
| 5 | `Rear View` | `=` / `B` | `0x44F64` | the scene rendered mirrored in the mirror box, labelled `Rear` (`0x44AF1`, drawn by `0x44A25`) |
| 6 | `TV Camera` | `>` / `C` | `0x45196` (activate `0x45181`) | track camera stations (`0x42E1C`, 0x2D0 bytes loaded from `<track>.CAM`) |
| 7 | `External Camera` | `?` / `D` | `0x44FB4` | outside the craft |
| 8 | `Camera Dropped` | `<` / `A` | `0x45356` | `<` toggles 4 ⇄ 8 |

Key handling: `FUN_00043EA3` (poll) and `FUN_00044054(mode)` (select).  Selecting a mode writes
`[0x42DAE]`/`[0x42DB0]` = the table index, resets the `0x1770` message timer, and calls the entry's
activate routine.  `<` cycles because the loop skips the entry whose index is already current.

**Cockpit (mode 3), from `0x44AF6`:**

```
FUN_00026A75                     begin view
EDI = FUN_0002723A               the craft's rotation matrix
EAX,EBX,ECX = FUN_00011D36('head','main')   node 'head' of model 'main', in world space
FUN_000270ED(0, EAX,EBX,ECX)     camera position
FUN_00027152                     camera rotation = the craft's
FUN_00044906                     render (3D scene + the track's own callback)
SI = [0x43205 + (FUN_0003526C() < 0x2000 ? 2 : 0)]   CON<n>_TN1 or TN2
EBP = sprite height - 1
CALL 0x18BFA                          viewport: EAX,EBX = x0,y0, ECX,EDX = x1,y1
CX = EAX (left edge); DX = EDX - EBP  → the overlay's **bottom** sits on the viewport's bottom
CALL 0x32748                          blit the overlay
FUN_000522C0                          weapon sight
```

`FUN_00011D36` (`0x11D36`) walks the model's node table at `[model+0x110]` (0x10 bytes per node:
4-character name at `+0`, 16.16 offset at `+4/+8/+0xC`), rotates the node's offset by the model matrix
and adds it to the model's centre — so the eye is the *node*, not a hand-tuned constant.

The player's own craft is not drawn from inside the cockpit: the view routine renders the *scene*
(`FUN_00044906` → the per-track callback in `0x42C40`), never the player's model.

**Chase (mode 4), from `0x44DFE`:** `d = 0x5000 + (speed >> 16 … >> 4)`, clamped by `FUN_00034CED`,
`offset = d/2` scaled by `>>14` along the craft's −forward (the matrix's third column at `+0xC`, which
is the image of the model's local `+Z` - [formats/shp.md](./formats/shp.md) "The Unity side"), and a
random `0x2000` shake added afterwards.

## 4. The viewport (`FUN_00044812`, `FUN_00018B71`)

`FUN_00018B71(x0, x1, y0, y1, centreX, centreY)` stores the rectangle and the projection centre;
`FUN_00018BAD` returns it (EAX, EBX, ECX, EDX = x0, y0, x1, y1, EBP, EDI = centre) and `FUN_00018BFA`
the first four.  The blitter `FUN_00032748(SI sprite, CX x, DX y)` clips to the rectangle set by
`FUN_0002A631`.

| players/view | x0 | x1 | y0 | y1 | centre |
|---|---|---|---|---|---|
| 1 player, not cockpit | 4 | 0x13B | 8 | 0xA6 | 0xA0, 0x57 |
| 1 player, cockpit | 4 | 0x13B | 0x20 | 0xA6 | 0xA0, 0x63 |
| 2 players, P1 | 4 | 0x13B | 0 | 0x57 | 0xA0, 0x2B |
| 2 players, P2 | 4 | 0x13B | 0x65 | 0xBB | 0xA0, 0x90 |

`0x42DBC`/`0x42DBE` jitter the centre by ±3 pixels (damage / speed shake) when non-zero.

## 5. The console (`FUN_0004429D`)

Assets, loaded by `FUN_00043B4A` (templates patched at run time, `0x43CF8`):

| slot | template | file |
|---|---|---|
| `0x43189` (+2 each) | `POS*.SPR` | `POS0` … `POS9`, ten entries |
| `0x43205`, `0x43207` | `CON?_T?*.SPR` | `CON<n>_TN1`, `CON<n>_TN2` — top of the cockpit dashboard |
| `0x43209`, `0x4320B` | `CON?_B?*.SPR` | `CON<n>_BN1`, `CON<n>_BN2` — bottom of the dashboard |
| `0x4320D` | `CONS_EXT.SPR` | status strip used when there is no console |
| `0x4320F` | `TURBO_?.SPR` | `TURBO_N` (1 player) / `TURBO_H` (2 players) |
| `0x43211`, `0x43213` | `TSIGHT*.SPR` | two gun sights |
| `0x43215` | `NSIGHT.SPR` | weapon sight |
| `0x4319D` | `TIME.FNT` | clock / lap font |
| `0x4319F` | `SPD.FNT` | speed font |

The `?` in `CON?_` is `'0' + [0x543F8]` — wait, `[0x543F8]` is 1..10 and the code does
`AL = [0x543F8] + 0x2F`, so `1 → '0'`, `10 → '9'`: **console = `CON([0x543F8] - 1)`**.  For two players
both `?` become `'S'`, the `N` becomes `H`, and `CONS_EXT` becomes `CONS_EX1` (`0x43D16`).

Then, per player with `idx = [0x43217]` (the player index, so 1 → frame 1):

* `idx ≥ 1`: blit `CON<n>_BN<idx>` at `(4, [0x4321F])` = `(4, y1+1)`; the shutter/frame bits
  (`0x42DFC`) and the split-screen divider (`0x4322F`) are drawn after it.
* `idx = 0`: a black bar plus `CONS_EXT.SPR` at `(4, y1+2)` (the view without a dashboard).

The `0x42DFC == 0` guard then draws the gauges (§7) and, when `0x43233` bit 0 is clear, the HUD text of
§6 for player 1; player 2's half is the same block at `0x43223`/`0x4322B`.

## 6. HUD text and bars (`FUN_000453B8`)

Returns immediately when `0x43233` bit 0 is set (attract mode).  All coordinates are 320×200 pixels,
y down; `x0,y0,x1,y1` are the viewport of §4 and the rows below use `x0 + dx`, `x1 + dx`, `y0 + dy`.

| element | asset | colour | position | value |
|---|---|---|---|---|
| rank | `POS<rank-1>.SPR` | – | `(x1 - 0x1A, y0 + 4)` | `FUN_00051F85` AX & 0x7FFF = driver record `+0x24`; 0 = not drawn |
| lap clock | `TIME.FNT` | `0xFE` | `(x1 - 0x3C, y0 + 6)` | driver record `+0x0E`, ms (§6.1) |
| best lap | `TIME.FNT` | `0xFE` | `(x1 - 0x3C, y0 + 0x18)` | `0x456BC`, drawn only when not `-1` |
| lap number | `TIME.FNT` | `0xFE` | clip `x 0xFD..0x123`, `y0 + 0xF` | driver record `+0x20`, format `=%2ld` (the `=` glyph of TIME.FNT is a 23-pixel blank, so it only indents) |
| speed | `SPD.FNT` | `0xFC` | `(x0 + 0xA, y0 + 6)` | `FUN_00052014` = the object's `+0x2C`, divided by 715 (metric) or 444 (imperial, `0x49EF3`), printed as `%d` followed by the glyph `:` or `;` |
| "=%2ld" | `TIME.FNT` | `0xFE` | `(…, y0 + 0xF)` | `FUN_00051F85` EBX (driver record `+0x20`) |
| FPS | `0x54382` font | – | | only when `0x53FF0` is set |
| countdown | `TIME.FNT` | `0xFE` | centred, `y0 + 5` | `"Prepare to Race " + ('0'+[0x54408])` → `0x4569B` is the `?` of the template at `0x4568B` |

### 6.1 The clock format (`FUN_00017DB4` → `FUN_00017D4D`)

The template at `0x17E26` is `"HH:MM:SS:hh"`.  `FUN_00017D4D(ms)` splits by 3 600 000, 60 000, 1000
and 10 into hours, minutes, seconds and hundredths; each is written as two digits over the group's
placeholder, so the buffer becomes e.g. `01:17:57:30`.  The string is then printed **from `buffer+4`**
(the top digit of the minutes is dropped) with `buffer[5] = ':'` and `buffer[8] = ';'`, i.e. the
minutes' second digit, the glyph `:`, the two second digits, the glyph `;` and the two hundredths:
`0'17"57` on screen, because TIME.FNT's `:` and `;` are the minute/second marks.

### 6.2 The bars (`FUN_00044557` → `FUN_000572F2`)

Two horizontal bars, `FUN_000572F2(x0, y0, x1, y1, percent)` fills `(x1-x0+1)*percent/100` pixels from
x0 to the right and outlines the row pair:

| bar | x0 | x1 | y0 / y1 | value |
|---|---|---|---|---|
| engine damage | 0x18 | 0x43 | 0xB8 / 0xBA | driver record `+0x2A` >> 16 (0x640000 = 100) |
| control damage | 0xFC | 0x127 | 0xB8 / 0xBA | driver record `+0x2E` >> 16 |

The `y` pair is `0xB9/0xBB` when the console index `0x43217` is 0.

## 7. The gauges (`FUN_000521E4`, `FUN_000522C0`, `0x5C12D`, `0x5BE65`)

* turbo lamp `TURBO_N/H` at `(x0 + 0xBE, 2)` (console index ≠ 0) or `(…, 7)`, drawn when the driver
  record's `+0x2E`/`+0x34` words are non-zero;
* the selected weapon's sprite and its value, chosen by the record's `+0x14` type, through
  `0x5C12D` (types 0..2) or `0x5BE65` (type 3);
* the sight: `FUN_000522C0` picks the sprite id from the vehicle record (`[record+0x32]`,
  `[+0x36]`) and calls `FUN_0005C234`, which draws `TSIGHT*` at `(hit - 6, hit - 6)` when something is
  in the sight (`0x5C25B`) and `NSIGHT` at `(centre - 0xE, centre - 0xB)` otherwise (`0x5C28B`).

**Not read yet:** which weapon sprite each type uses, what `0x5BE65`/`0x5C12D` print, and the record
layout their callers assume (the same `FUN_00026F95` pointer is read as a word at `+0x20` by
`FUN_00051F85` and as a dword at `+0x20` by `FUN_00051FC7`; one of the two reads a field the port has
not identified).  The port draws the turbo lamp and both bars, and leaves the weapon/sight layer out.

## 8. What the Unity port implements

| item | state |
|---|---|
| cockpit camera on the model's `head` node, craft rotation **and bank** | implemented (`RaceCamera`, mode 3) |

The camera takes the craft's **own attitude matrix**, verbatim: `FUN_0002723a` copies the nine words at
entity `+0x48` into the static buffer `0x27254` (leaving `EDI` pointing at it) and `FUN_00027152` copies
those 18 bytes into the view entity's own `+0x48`, which is what the 3D renderer reads.  The matrix is
three basis rows - right, up, forward - and its **up row is the bank**: the vehicle update rolls it
(`FUN_0002708f` rotates the matrix about its own axes by up to four physics angles - `FUN_00022d61` is
the one about the forward axis, i.e. the roll - and `FUN_00023003` re-orthonormalises the basis).  That
is why the original's horizon tilts into a corner, and why a port that rebuilds the rotation from the
direction vector with the world's up looks level.

**The camera has no bank timing of its own**, and that is the whole timing rule.  The player's car
entity is the one `FUN_000593a6` builds at race start (its handle is stored at `0x543DD`; the race loop
loads it into `SI` before `CALL [view + 0x8]`, `0x57CA8`/`0x58B3F`), so `FUN_0002723a` copies the
**car's** matrix and `FUN_00027152` writes it straight back - the view matrix *is* the physics matrix of
that frame.  The bank therefore advances at the vehicle update's own rate and not one frame otherwise:

* the roll's **target** is `[0x51EC0] >> 1` (`0x51B0A`), `[0x51EC0]` being the sticky stick's first axis
  (the steering axis, `FUN_00059904`/`FUN_00059A05`), so full deflection asks for `0x2000` = 45°;
* the **step** is `[0x51EBC] * (target - roll)`, and `[0x51EBC]` is `[0x12D70]`, the frame's delta scale
  (`FUN_000134bc`/`0x12F15`: `((delta>>2) << 16) / 1000`), with the emitter's `SAR 12` packing giving
  `4 * delta_ms / 1000` per frame - a first-order lag with **tau ~ 250 ms whatever the frame rate**;
* the stick itself ramps `4 * [0x12D70]` per frame (`FUN_00059A05`), so it is full after ~3 frames.

Measured on the machine with `SLIP_SIM_FRAME=1` and the left key held (one record per race frame,
`d` = 71-114 ms): roll `0, 5.1, 18.6, 29.2, 35.5, 39.3, 41.2, 42.9, 43.6, 44.1, 44.4 ... 45` degrees
over ~1.8 s, the steepest part ~100 °/s; the matrix's forward row and the direction at `+0x5A..+0x5E`
stay equal to within one unit throughout.  The port reads the matrix
([formats/records.md](./formats/records.md) `+0x48`) and turns the craft and the camera with
`Quaternion.LookRotation(forward row, up row)`, so the lean is the physics' own; measured in Play Mode
on the same race the presented view follows that curve and reaches 45° in ~1.5 s, about 1.3 original
frames behind the machine (the presentation's delay, Step 4).  A higher render rate only makes that
curve *smoother* - the original holds one frame for 71-114 ms - it cannot make the bank start or finish
earlier, because the value shown at any moment is the matrix the original's own camera would have read.
No model-space yaw is involved: the
assemblies' local `+Z` is the nose (the axis the entity matrix's third column maps the direction onto,
[formats/shp.md](./formats/shp.md) "The Unity side"), so a craft root's rotation is its whole attitude.
The earlier `ModelYawOffset` stand-in (direction to the `head` mount) is gone; with it the cockpit
camera pointed 180 degrees away from the direction the craft was flying in, which is how that
correction was caught.
| chase camera, `d = 0x5000 + speed>>4`, `offset = d/2 >> 14` | implemented (mode 4) |
| view keys `;` `<` and the chase ⇄ dropped cycle | implemented |
| rear / TV / external cameras | **not implemented** — the routines are read but their parameters are not (`0x44F64`, `0x45196`, `0x44FB4`, `0x45356`) |
| viewport rectangle, HUD anchors | implemented (§4) |
| clock, speed, lap number, rank, countdown, damage bars, turbo lamp | implemented (§6) |
| console sprites `CON<n>_TN1` / `CON<n>_BN1` / `CONS_EXT` | implemented (§5) |
| weapon sight, weapon value | **not implemented** (§7) |
| the pickups: `BONUS*.SPR` billboards on the track table | implemented (§12) |
| rear-view mirror box | **not implemented** (§3, mode 5) |

## 9. The renderer's gate on a panel (the `Dummy` shells and the cell lids)

Every track's `.MAT` library starts with the record `Dummy` (CAN: rgb 250,250,0, no texture name, flags
1/1/0).  The panels that close each track segment's box name it: 181 of CAN's 1166 panels (169 carrying
flag `0x01`, 12 carrying `0x0C`) and 623 of NORWAY's 976.  They are the collision shells -
`FUN_00038524` tests the box, not the panels - and the original's own race screen shows no 250,250,0
surface at all.

**The gate is read.**  `FUN_0003948C` walks a box's panel list and skips a panel by its flag byte
`+0x08`:

```
000394b8  8a4708        MOV AL,byte ptr [EDI + 0x8]     ; AL = panel.flags
000394bb  a805          TEST AL,0x5                     ; bit 0 (shell) or bit 2 (wall / lid)
000394bd  0f85e4010000  JNZ 0x000396a7                  ; -> the panel is not drawn
```

so `flags & 0x05` is the whole rule, and the material record plays no part in it.  The bits group the
data exactly as the pictures show: bit 0 is the collision shell (`Dummy`), bit 2 is the collision wall
(`TrackWall1`, `0x04`) and the sky lid (`TrackRoof1` at y = 18.25, `0x0C`), and everything the renderer
draws carries neither - water `0x82`, floors `0x42`, rock `0x02`/`0x08`, CAN's tunnel walls `Dark Wall
1A` `0x00` and its **tunnel roofs `TrackRoof1` `0x00`**.

That is what separates the two untextured, downward-facing populations of CAN's mesh (180 panels, all at
the same pair of materials):

| what | flag | count | drawn |
|---|---|---|---|
| the sky lid over an open canyon (`TrackRoof1`, y = 18.25) | `0x0C` | 37 | **no** - bit 2 |
| the collision wall beside it (`TrackRoof1`, y = 18.25) | `0x04` | 4 | **no** - bit 2 |
| the collision shell (`Dummy`) | `0x01` | 5 | **no** - bit 0 |
| the tunnel roof, over the start area and the covered sections (`TrackRoof1`, y = 15.0..18.0) | `0x00` | 134 | **yes** |

A *textured* roof such as CAN's `CanRoof` (`canrof1.spr`) carries `0x00` too and is scenery, like every
other drawn panel.

`TrackMeshBuilder.IsDrawn` is that test and nothing else, with one addition: it also drops the `Dummy`
*record* by name, because five tracks flag some of its panels without bit 0 (AMAZON 10, CAVE 2, HAWAII 3,
NEWYORK 4, TOKYO 1) and the original's screen never shows their 250,250,0 colour.  Earlier versions
instead guessed "a downward-facing panel with no texture is the sky" - which also removed the tunnel
roofs and the start area's, and left the port's cockpit view without a ceiling just after the start.



## 10. The sky billboards (the clouds)

The clouds are not a sky texture and not scene geometry: they are **six small .SPR pictures on a
dome**, placed by two angles each and turned by a slow accumulator.  Everything below is in
`SLIPSTRM.EXE`, so the table is part of the program, not of the archive.

**The records.**  CAN's init routine at `0x4329E` loads `cancld*A.spr`, `cancld*B.spr` and
`cancld*C.spr` with two pictures each (`FUN_00024B98`, the wildcard's `*` taking 1 and 2), then calls
`FUN_0001298E` with the table at `0x43274` and the speed `0x10`.  The table is a count word followed by
six-byte records: `u16 sprite index` (into the six loaded handles), `u16 azimuth`, `u16 elevation` -
both 16-bit binary angles, `0x10000` = one turn:

| # | picture | size | azimuth | elevation | (x, y, z) 2.14 in the running game |
|---|---|---|---|---|---|
| 0 | `CANCLD1A` | 158x56 | `0x0000` | `0x0B00` | (0, 4369, 15790) |
| 1 | `CANCLD2A` | 142x47 | `0x3000` | `0x0A80` | (14635, 4175, 6061) |
| 2 | `CANCLD1B` | 148x57 | `0x5300` | `0x0B20` | (14091, 4418, -7094) |
| 3 | `CANCLD2B` | 142x53 | `0x9000` | `0x0A00` | (-6081, 3980, -14682) |
| 4 | `CANCLD1C` | 140x35 | `0xB800` | `0x0A20` | (-15575, 4029, -3098) |
| 5 | `CANCLD2C` | 146x36 | `0xE000` | `0x0980` | (-11272, 3785, 11271) |

The vectors were dumped from the billboard block of a running Arizona race (`--dump-mem`), and the
direction they encode is `(sin az cos el, sin el, cos az cos el)` - the row `FUN_00022BD9` builds.
The six picture sizes are the six sprites' `+0x00`/`+0x02` words, in the loader's order, which is what
fixes the index mapping.  The pictures are **opaque** (`+0x08` = `0xFFFF`): their background is palette
index `0x90` = 144, the base of CAN.MAT's `Sky` record (record 29), so they are rectangles of *sky with
a cloud in them*, and the original's own sky is painted in that index.

**The drift.**  `FUN_00012B8E` runs once per race-loop frame (called at `0x57D30` and `0x59170`):

```
00012b8f  CALL 0x12F15            ; EBX = [0x12D70], the frame's 16.16 delta scale
00012b94  MOV AX,[0x1295E]        ; the speed the init stored (0x10 on CAN)
00012b9a  IMUL BX                 ; the 16-bit product is what is kept
00012ba2  SHL EAX,2               ; near step = ((speed * scale) & 0xFFFF) << 2
00012ba5  ADD [0x12956],EAX       ; near accumulator (16.16 angle)
00012bab  SAR EAX,3
00012bae  ADD [0x1295A],EAX       ; far accumulator: an eighth of the step
```

The renderer (`0x12BF8`) rotates every record's direction about Y by the accumulator's **whole part**
(`0x12958` / `0x1295C`), transforms it by the camera matrix (`0x2723A`, `0x22175`), and draws the .SPR
at the point the projection gives (`0x1CB9B`):

```
screenX = centreX + x * K / z      screenY = centreY - y * K / z
```

with `K = [0x18108]` = `0x100` (256 pixels per tangent unit) on the race screen and the viewport centre
`[0x1814C]/[0x18150]` (160, 87 for one player outside the cockpit).  The list is painted in table
order after the track, and the six pictures are the only sky content; `[0x492F4]` gates the pass (1 by
default).  A direction more than 86.6 degrees off the axis fails the near bound `[0x18144]` = 976/16384.

The other tracks use the same mechanic: HAWAII (`0x4345A`, speed `0x80`, `hawcld*A/B/C`), LONDON
(`0x435D4`, speed `0x10`, `loncld*A/B/C` and a second list), AMAZON (`0x4394A`, speed `0x60`,
`Amacld*A/B/C`), and the static horizon lists of NORWAY (`0x437A7`, `norhill*`), EGYPT (`0x4372E`,
`eghill*`) and NEWYORK (`0x43AAA`, `NYcl**`).  CHICAGO, TOKYO and CAVE have no sky list (the init slots
are the `0x42C98` stub).  The draw-callback slot `[0x42C40]` points at `0x43321` on CAN.

**What the Unity port implements.**  `TrackSky` transcribes CAN's table and the drift rule;
`RaceSession.Step` advances the accumulators with the frame's `DeltaScale`; `RaceClouds` puts each
picture on a dome at the record's direction and turns the dome by the whole-part angle.  The pictures
are drawn at the pixel size the race screen gives them (a pixel subtends `R/256`) and with the blit
rectangle's bottom-centre on the projected point, exactly as `0x1A421` builds it, so their angular
size and anchor are the original's; the port's field of view is its own (Tier B), so the composition on
screen differs.
A Unity camera has a real depth buffer, so a cloud behind a mountain is hidden here although the
original paints it over.  The one presentation choice inside the picture: the original's rectangle is
opaque and its background (`0x90`) is the sky's own last band (section 11), which the port paints too,
so `SpriteTexture.Build(..., backgroundIndex)` keys that index out and the pictures read over the
lighter bands as well.  The cloud shape itself is unchanged.
The second list and the horizon layer are not drawn because no CAN record uses them; the addresses are
above for the tracks that do.

## 11. The sky fill (the ramp behind the billboards)

The sky the clouds sit in is **not a texture either**: the same draw callback that paints the
billboards first fills the sky with a gradient of the track palette in bands parallel to the horizon.

**The call.**  CAN's callback `0x43321` sets up one fill and calls the generic gradient routine:

```
0004330f  MOV EAX,0x3120388     ; the fixed-point scale of the horizon line's anchor (cancels out)
00043315  SUB EBX,0x1DC900      ; the eye's height over the track's ground plane
0004331b  MOV CX,[0x42C9C]      ; material record 29, "Sky"
00043321  MOV DL,0x10           ; 16 levels
00043326  MOV DH,0x1            ; one layer
0004332b  MOV EBP,0x600         ; the shade the band geometry is scaled by
00043330  MOV SI,[0x42C9A]      ; 0x30
00043334  CALL 0x1A40F          ; FUN_0001D242 -> FUN_0001D6F7, then FUN_0001D3B6's band fills
```

`FUN_0001D242` reads the record's two indices (`+0x10` base, `+0x14` top), and `FUN_0001D6F7` builds
the level table; `FUN_0001D665` computes the horizon line each band is offset from, `FUN_0001D3B6`'s
loop fills one band per level along it, and `FUN_0001D3F8` - with `DH = 1` it takes its single-layer
path at `0x1D524` - fills the sky above the last band with the record's base index.

**The record and the ramp.**  `CAN.MAT`'s 29th record is `Sky`: `+0x10 = 144`, `+0x14 = 159`.  Those
are not two colours, they are the two ends of the palette's own 16-entry day-sky ramp - `CAN.PAL`
entries `0x90..0x9F`, `(23,30,56)` at `0x90` to `(38,45,63)` at `0x9F` (6-bit DAC values), and
`0xA0` starts a brown ramp, so the record's two indices span exactly that ramp:

| index | `0x90` | `0x91` | `0x92` | `0x93` | `0x94` | `0x95` | `0x96` | `0x97` |
|---|---|---|---|---|---|---|---|---|
| RGB (6-bit) | 23,30,56 | 24,31,57 | 25,32,58 | 26,33,59 | 27,34,60 | 28,35,61 | 29,36,62 | 30,37,63 |

| index | `0x98` | `0x99` | `0x9A` | `0x9B` | `0x9C` | `0x9D` | `0x9E` | `0x9F` |
|---|---|---|---|---|---|---|---|---|
| RGB (6-bit) | 31,38,63 | 32,39,63 | 33,40,63 | 34,41,63 | 35,42,63 | 36,43,63 | 37,44,63 | 38,45,63 |

`0x9F` is the **horizon** and `0x90` is the top of the sky: the original's sky is a light rim that
darkens upward, and it is dark blue everywhere above the rim.

**The level table (`FUN_0001D6F7`).**  For level `k = 0..15`:

```
0001d7b7  MOV AX,0x2000  /  DIV word [0x1D95A]   ; the level's angle step: 0x2000/16 = 0x200
0001d7da  MOV AX,[0x1D88A]                        ; k * 0x200, added each pass
0001d7e0  CALL 0x23231                           ; r = tan(angle) in 2.14 (0x4000 = 1.0)
0001d7e5  IMUL AX                                ; r * r
0001d7e8  SHRD AX,DX,0xe                         ; >> 14, still 2.14
0001d7ed  MUL word [0x1D948]                     ; * the projection constant [0x18108] = 0x100
0001d7f4  SHRD AX,DX,0xe
0001d7f9  NEG AX                                    ; the offset is measured up from the horizon
0001d7fc  IMUL word [0x1D886]                    ; * 2 * EBP = 0xC00
0001d803  SHRD AX,DX,0xe                         ; = 0x100 * 0xC00 / 0x4000 * tan^2 = 48 * tan^2(angle)
0001d808  MOV [ESI+2],AX                         ; the level's screen offset, V_k
```

so the sine table's quadrant (`0x4000` = 90 degrees, `FUN_00024226`) makes one level
`0x200` = **45/16 = 2.8125 degrees**, and

```
V_k = 48 * tan^2(k * 2.8125 deg)   pixels, perpendicular to the horizon
    = 0, 0, 0, 1, 1, 3, 4, 6, 8, 10, 13, 17, 21, 26, 32, 39
```

The colour walk is a 16.16 accumulator starting at `top` and stepping `(base - top) / (levels - 1)`
(`0x1D73D`..`0x1D751`), so level `k` is index `159 - k`.  The levels whose `V` rounds to the same whole
pixel are *merged* (`0x1D80D` compares with the previous `V` and only advances the emitted list when it
changes), which is why the first nine levels never appear on a 200-line screen: the drawn sky starts at
`0x9D` right at the horizon.

**Measured.**  In a canyon frame of the running game the sky's eight bands cross the corner of the
screen along **exactly 45 degrees** (a least-squares fit of every colour change gives slope -1.000,
rms 0.00 - the camera was rolled 45 degrees at that point), changing colour on the lines
`x + y = 224, 220, 214, 208, 202, 194, 184` for the bands `0x97` down to `0x90`.  Fitted to those
eight boundaries the horizon is the line `x + y = 239.5` - within a few pixels of the screen's
principal point - and the perpendicular distance of each boundary from it is the table's `V_k` above
to within the original's own one-pixel quantisation (39.24 vs 39.43, 32.17 vs 32.33, 26.52 vs 26.40,
22.27 vs 21.43, 18.24 vs 17.24, 13.79 vs 13.71, 10.96 vs 10.74).  That fit is what fixes the mapping
as `tan^2` and not `tan`: a plain perspective gradient would have put the last band 4.5 times further
up the screen.

**Why the offsets become elevations.**  The offsets are *screen* distances because the fill is drawn in
the race screen's own projection, and a pinhole camera puts a ray at elevation `e` at `V = K * tan e`
from the horizon.  Dividing by `K` leaves

```
tan(elevation_k) = V_k / K = 2 * EBP / 0x4000 * tan^2(k * 2.8125 deg) = 0.1875 * tan^2(...)
```

which is what a port with another field of view, another resolution and another aspect can apply: the
band a pixel is in depends only on the **world elevation** of the ray through it, so the bands stay
parallel to the horizon and roll with the camera.  The ramp covers 0 to 8.76 degrees of elevation - the
whole original gradient lives in the first 39 of the screen's 200 lines - and everything above it is
`0x90`.  That is also why the cloud rectangles' background works: every cloud elevation is above
8.76 degrees, so their `0x90` background is the exact colour the sky already is there.

**What the Unity port implements.**  `SkyRamp` transcribes the record's indices, the level count, the
shade, the `V_k` / `tan(elevation_k)` table and the colour walk, and
[Rendering/Resources/PaletteSky.shader](../Slipstream%205000/Assets/Scripts/Game/Rendering/Resources/PaletteSky.shader)
is the same rule in a skybox: it takes the world elevation of each pixel's ray, finds its level and
reads that palette index out of the track's own 256x1 LUT.  `RaceSky` builds the LUT and the material
from the track palette once `RaceSession` has loaded the track (the palette is content, so it cannot be
a scene asset) and hands it to `RenderSettings`.  Verified in Play Mode: with the camera level the
first level boundary lands one pixel above the screen's centre line and the last one 82 px above it in
a 790-line Game view - the analytic positions for 68 degrees' field of view - and with the camera
rolled 28 degrees the bands roll with the world horizon.  SceneBuilder no longer creates a
`Skybox/Procedural` sky; a Tier B sky is the wrong colour depth behind these pictures.

Still open: the other nine tracks' `Sky` records and callbacks (their material entry and `EBP` are not
read, so `SkyRamp.ForTrack` answers for CAN only and the other tracks keep the scene's sky), the exact
anchor `FUN_0001D665` builds from the camera matrix (the measured line is within five pixels of the
principal point, which is where a pinhole camera's horizon is, so the port uses the true horizon), and
what the original shows *below* the horizon (it paints no sky there - the track covers it; the port's
fill continues the horizon band, `0x9F`).


## 12. The pickups (the flying bonus icons)

Six `.SPR` pictures float over the track and the player collects them by flying through them.  The
whole rule is in the program, not in the archive's naming.

**The pictures.**  `FUN_00042A67` (called once from the race body `FUN_000586F2`, at `0x587E9`) loads
`BONUS*.SPR` with the wildcard loader `FUN_00024B98`: `ESI` = the pattern string at `0x42A50`, `EDI` =
the handle array at `0x42A5B`, `ECX` = 6, `EAX` = the first index 0.  The six archive entries are all
65x63 with transparent index 0.  The wildcard matches **numerically**, not in archive order (the
archive holds `BONUS4` before `BONUS3`): a dump of the six loaded entries proved the handle at
`0x42A5B + 2 * type` is `BONUS<type>` - `0x13F` is BONUS0, `0x144` is BONUS5.

| type | picture | what the collect handler does (`RaceSlotControl`, `0x506FF`+) |
|---|---|---|
| 0 | `BONUS0` "REPAIR" (engine) | clears the driver record's engine damage (`+0x2A`) |
| 1 | `BONUS1` "REPAIR" (controls) | clears its control damage (`+0x2E`) |
| 2 | `BONUS2` "TURBO" | sets `+0x32` (the turbo word) to `0x4000` |
| 3 | `BONUS3` (weapon) | the weapon pick-up branch |
| 4 | `BONUS4` "$" | cash - **Championship only**, see the type substitution below |
| 5 | `BONUS5` "BOOST" | the boost branch |

**The placement.**  The race body walks the track's own table at `[0x5502C + 4 * track]`, a count word
followed by 16-byte records `{i32 x, i32 y, i32 z, i32 type}`, and calls `FUN_00042A9A` for each
(`0x58A9C`..`0x58AC8`).  The pointer table is 1-based on the track id: track 6 (CAN, the screen's
*Arizona*) is `0x55058` with 14 records; the other nine are `0x5513C` (1), `0x555A8` (2), `0x55244`
(3), `0x553BC` (4), `0x55504` (5), `0x551B0` (7), `0x552F8` (8), `0x55440` (9) and `0x5562C` (10), and
entry 0 of the table (`0x2BFFB4`) is never used.  Arizona's first record is
`(4364242, 1086182, 6066072, 2)`; measured at poll 60 M of a Single Race, entity records 11..24 hold
exactly those fourteen positions.  The coordinates are raw 16.16 in the entity records' own units.

**The type the constructor stores.**  `FUN_00042A9A` writes the type into the object and substitutes
two cases:

* a type of `-1` (Arizona uses it on nine of its fourteen) is replaced by a **random** entry from the
  tables at `0x42A1C` (`[5, 0,1,3,2,5]`) or `0x42A34` (`[6, 0,1,3,2,4,5]`, used when `[0x543F0]` is
  `0x13`, the Championship), indexed by `FUN_000242C0(count - 1)`;
* **type 4 becomes 2** when `[0x543F0] != 0x13` (outside a Championship the cash pick-up is a turbo),
  and in a two-player race (`[0x543F4] != 0`) **types 0 and 1 become 2** as well.

**The object.**  Each pick-up is an entity record (see [formats/records.md](./formats/records.md)):

| field | value on a pick-up |
|---|---|
| `+0x00` | the live word, 1 |
| `+0x14`/`+0x18`/`+0x1C` | the table's x, y, z |
| `+0x30` | the picture handle, `word[0x42A5B + 2 * type]` |
| `+0x34` | **0x1C98** (7320) - the square's half-size |
| `+0x38` | `0x42BD5`, the per-frame body (the lifetime countdown) |
| `+0x3C` | **`0x42B99`**, the draw body |
| `+0x48`..`+0x59` | the identity basis (`0x4000, 0, 0, 0, 0x4000, 0, 0, 0, 0x4000`) |
| `+0x60` | the type after the substitutions above |
| `+0x64` | the lifetime: `-1` from the loader, `0x3A98` for the one the weapon-hit message `0x4A3B2` spawns |

The per-frame body `0x42BD5` takes message `0x104` (tick), subtracts `FUN_00012F03` from `+0x64` and
frees the record when it goes negative (`-1` = never); message `0x106` frees it outright.

**The picture.**  The scene's draw pass (`0x46CE7`, inside the track render callback, `FUN_00026BA1`)
calls every live record's `+0x3C`.  `0x42B99` projects the position with `FUN_0002701E` (the
camera-space transform, cached at `+0x20..+0x28`), reads the half-size with `FUN_00027273` (`+0x34`)
and the picture with `FUN_00027266` (`+0x30`), then calls `FUN_00019ACC(x, y, z, r, picture)`.  That
routine culls by `z ± r` against the near/far bounds, builds a **camera-space square at ±r** around the
point and stretches the whole picture into it - the four-corner path's uv table is
`(0,0x4000) (0,0) (0x4000,0) (0x4000,0x4000)` over `(x±r, y±r)`, i.e. the whole image upright, and the
two-point path builds the same rectangle from `(x-r, y+r)` to `(x+r, y-r)`.  So a pick-up is

* **centred** on the record's position,
* a square of side **2r = 14640 / 65536 = 0.2234 world units** (a touch larger than a craft, which
  measures 0.21 x 0.14 x 0.22 in the same units),
* **facing the camera** - its axes are the camera's, not the world's, so it does not stand up from the
  ground, and
* the 65x63 picture **stretched** to fill the square, so its two axes differ by 3%.

The pixels are 8-bit indices into the race's DAC, which holds the **track's `.PAL`**, so the icons are
drawn through the same palette as the track's own surfaces.

**What the Unity port implements.**  `RacePickups` presents every live record whose `+0x3C` is
`0x42B99`: the six `BONUS*.SPR` from the content store through the track palette, a camera-facing
`SpriteRenderer` centred on `+0x14..+0x1C / 65536`, scaled so the picture fills `2 * (+0x34) / 65536`
world units.  The records come from the parked machine's whole entity pool (`[0x26628]`, `[0x26632]`
slots), because the simulation contract's twenty records stop at a ten-car Single Race's record 19 and
the fourteen Arizona pick-ups live in records 11..24; a trace without a machine falls back to the
contract's twenty.  Verified in Play Mode: 14 billboards on Arizona, each at the table's position
(`66.59, 16.57, 92.56` for the first), the type's picture (`BONUS2` for type 2) and a world side of
0.2234.  The port's camera has a real depth buffer, so a pick-up behind a wall is hidden here where the
original paints the sprite over the track (the same Tier B difference as the clouds).

Still open: the pick-up **effect** is the original's own code and runs inside the machine, so the port
draws nothing for it, and the icons are drawn from the track palette without the race-start DAC fade
the original runs.
