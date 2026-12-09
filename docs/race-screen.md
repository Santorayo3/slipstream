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
| `0x543DD` / `0x543DF` | word | the two players' object handles | front end |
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
`offset = d/2` scaled by `>>14` along the craft's −forward (the matrix row at `+0xC`), and a random
`0x2000` shake added afterwards.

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
| cockpit camera on the model's `head` node, craft rotation | implemented (`RaceCamera`, mode 3) |
| chase camera, `d = 0x5000 + speed>>4`, `offset = d/2 >> 14` | implemented (mode 4) |
| view keys `;` `<` and the chase ⇄ dropped cycle | implemented |
| rear / TV / external cameras | **not implemented** — the routines are read but their parameters are not (`0x44F64`, `0x45196`, `0x44FB4`, `0x45356`) |
| viewport rectangle, HUD anchors | implemented (§4) |
| clock, speed, lap number, rank, countdown, damage bars, turbo lamp | implemented (§6) |
| console sprites `CON<n>_TN1` / `CON<n>_BN1` / `CONS_EXT` | implemented (§5) |
| weapon sight, weapon value | **not implemented** (§7) |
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


