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
| `0x43233` | dword | screen flags, bit 0 = "no text HUD" (the preview passes 1; the race loop passes 0); also gates the POS sprite load | `FUN_00043B4A` arg EBX (`0x43B4F`) |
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

The two per-player structures the camera and the consoles use are `0x42DB4`+ â€¦ (see above) and the
camera state blocks `0x42DD8` (P1) / `0x42DEA` (P2), **18 bytes each**: the nine-word damped
basis matrix `FUN_000228A0` copies from the craft at mode-4 activation (`0x44DD2`) and later steps
towards the craft (`0x44EEF`..`0x44F37`).

## 2. Per-frame order

`FUN_000586F2` (race loop) calls, every frame:

1. `FUN_00044654(player)` â€” the **view dispatcher** (Â§3) â€” which itself calls
   `FUN_00044812` (viewport, Â§4), then the mode's routine from the table in Â§3, then - while the
   view-name timer is non-zero, subtracting this frame's delta from it - draws the mode's name
   string (see "The view name" under Â§3), then updates the console's frame index, redraw timer and
   row (`0x43217`..`0x4322B`).
2. `FUN_0004429D(ESI)` â€” the **console compositor** (Â§5).
3. `FUN_000453B8(player)` â€” the **HUD text and bars** (Â§6); called from the end of each view routine.

## 3. Views (the 9-entry table at `0x42CAB`)

`0x42CA9` holds the count (9); the entries are 20 bytes:
`+0x00` name string, `+0x04` player-1 key, `+0x06` player-2 key, `+0x08` update routine,
`+0x10` activate routine (mostly 0).

| # | name | key P1 / P2 (scan codes) | routine | what it is |
|---|---|---|---|---|
| 0 | *(empty)* | â€“ | `0x44B85` | chase camera, distance `0x42DB4/8` shrinking with speed from `0xE000` to `0x1CCC`; when it clamps the view **auto-switches** to cockpit (F1) or TV (F4) |
| 1 | *(empty)* | â€“ | `0x44DCC` â†’ `0x44FB4` | external camera |
| 2 | *(empty)* | â€“ | `0x44CCC` | **the finished-position camera** (`FUN_000441E2` sets it when the record's finished byte is written, `0x5A69A`): the camera sits at the track `.CAM` station nearest to the craft (`0x42E1C`, 60 records, `-1` empty) and aims at it — the basis is `FUN_0002260A`'s: column 2 = the direction craft − station, column 0 = the horizontal right `(z, 0, −x)` normalized (`FUN_00022826` on AX = z, BX = −x), column 1 = `dir × right` (`FUN_00022407` with BP = 0, then `FUN_00022314` / `FUN_00022734`); the constants at `0x22690` / `0x226a4` are the bases for a direction straight up / straight down. The view draws the yellow `"Finished Position %d"` line (string `0x44D9E`, argument `[0x44DCA]` = `FUN_00051F85` & 0x7FFF, TIME.FNT, ink `0xFE`) centred on columns `0..0x13F` at `y0 + 5`, and **does not call `FUN_000453B8`** — the HUD text is not drawn, only the console compositor (`FUN_0004429D`) and this line |
| 3 | `Cockpit View` | F1 / F6 | `0x44AF6` | first person, camera on the model node `head` of model `main`, then the cockpit overlay sprite |
| 4 | `Chase Camera` | F2 / F7 | `0x44DFE` (activate `0x44DD2`) | chase: damped basis `0x42DD8`/`0x42DEA` stepped by `0x44EEF`..`0x44F37`, turned by `0xFC00` (5.625 degrees down), `d = min(0x34CED, 0x5000 + speed>>4)`, camera `d/2` behind along -forward |
| 5 | `Rear View` | F3 / F8 | `0x44F64` | the whole screen from the `head` node looking back: `FUN_0002723A`'s matrix with its right and forward rows negated (0x44A6A's rule), then `FUN_00044906`; the boxed `Rear` mirror is a separate, always-available element (§14) |
| 6 | `TV Camera` | F4 / F9 | `0x45196` (activate `0x45181`) | track camera stations (`0x42E1C`, 0x2D0 bytes loaded from `<track>.CAM`) |
| 7 | `External Camera` | F5 / F10 | `0x44FB4` | outside the craft |
| 8 | `Camera Dropped` | F2 / F7 | `0x45356` | F2 toggles 4 â‡„ 8 |

The keys are **scan codes**, not characters: `0x3B..0x3F` are F1..F5 (player 1's column, `+0x04`) and
`0x40..0x44` are F6..F10 (player 2's, `+0x06`).  `FUN_00043EA3` tests a row's code with
`FUN_000204F5`, which **tests and clears** the guest's key table word `[[0x1FC0C] + scan]`
(`BTR word [EAX+EBX],0`), so the key has to arrive through the machine's keyboard path: the port
delivers a tap (`slip_tap_key`, the make at the next frame boundary and the break one frame later)
and the machine's own selector picks the row.  In a single-player race (`[0x543F4] != 1`) the player-2
column is never looked at.

Key handling: `FUN_00043EA3` (poll) and `FUN_00044054(mode)` (select).  Selecting a mode writes
`[0x42DAE]`/`[0x42DB0]` = the table index, resets the `0x1770` message timer, and calls the entry's
activate routine.  F2 cycles because the loop skips the entry whose index is already current.

**The view name.** While the timer `0x42E04` (player 1) / `0x42E06` (player 2) is non-zero,
`FUN_00044654` (0x446D0..0x44722) draws the current row's name string: `FUN_00012F03` reads the frame
delta, the timer is reduced by it (clamped at 0), the font is `[0x4319D]` = TIME.FNT (`0x2A5FD`), the
text state `0x2A631` is called with mode 2 = **centred on columns 0..0x13F** (the whole screen) and
`BX = 0xFFFF` (row height from the font), the ink is `0x2A62A` with `AX = 0xFF` (**white**), the pen
is restored from the viewport (`0x18BAD`) and the string (`row + 0x00`) is printed on the row
`y0 + 0x0E` - row 22 for the race screen's `y0 = 8`.  The handover to the finished-position camera
(`0x441A2`, `0x44211`) zeroes the timer, so no name is drawn for mode 2.

**Where each view's camera is.**  A view routine writes its camera into entity record 0 (`0x270ED`
position, `0x27152` matrix), but that record is **not** the view camera at the frame boundary: the
rear-view mirror (`0x44A25`) and the console pass write it after the render.  The pose the port
reads is the state each routine keeps for itself:

| mode | position | basis | written at |
|---|---|---|---|
| 3 Cockpit | the `head` node (`0x11D36`) | the craft's matrix | `0x2723A` -> `0x27254` |
| 4 Chase | `[0x42DC0]` / `[0x42DCC]` (craft + d/2 along the turned basis' -forward, d = min(`0x34CED`, `0x5000` + speed>>4)) | `[0x44F52]` (the damped state `0x42DD8`/`0x42DEA` copied and turned by `0x22B40`, `0x23003`) | `0x44EC7`..`0x44EE1` |
| 5 Rear | the `head` node | the craft's matrix with rows 0 and 2 negated | `0x44F7E`..`0x44F91` (the craft is not drawn: `0x26A75` sets its `+0x02` bit 1, and `0x44AF6`/`0x44F64` are that routine's only callers) |
| 6 TV | the chosen `.CAM` station | `0x2260A`'s basis from craft - station | `[0x430F4]` = the station `FUN_00045196` chose (nearest, cell test `FUN_00036669`, line-of-sight `0x140B2`, previous-station fallback, hysteresis `0x430EC`/`0x430F0`/`0x45340`) |
| 7 External | craft `[0x4515D]` + basis `[0x4516B]` * (0, 0, -d), d = `[0x4517D]` | `[0x4516B]` | `0x45024`..`0x45043` |
| 8 Dropped | the chase camera's last `[0x42DC0]` / `[0x42DCC]` | `[0x453A6]` (`0x21F5C` from craft - camera) | `0x4538C`..`0x4539E` |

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
CX = EAX (left edge); DX = EDX - EBP  â†’ the overlay's **bottom** sits on the viewport's bottom
CALL 0x32748                          blit the overlay
FUN_000522C0                          weapon sight
```

`FUN_00011D36` (`0x11D36`) walks the model's node table at `[model+0x110]` (0x10 bytes per node:
4-character name at `+0`, 16.16 offset at `+4/+8/+0xC`), rotates the node's offset by the model matrix
and adds it to the model's centre â€” so the eye is the *node*, not a hand-tuned constant.

The player's own craft is not drawn from inside the cockpit: the view routine renders the *scene*
(`FUN_00044906` â†’ the per-track callback in `0x42C40`), never the player's model.

**Chase (mode 4), from `0x44DFE`:** activation (`0x44DD2`) copies the craft matrix into the damped
state `0x42DD8`/`0x42DEA`.  Each frame copies that basis to `0x44F52`, turns it by `AX = 0xFC00`
through `FUN_00022B40` (a fixed **-0x400 = 5.625 degree down pitch** about the local right row;
`MOV AX,0xFC00` at `0x44E45`), and orthonormalises (`0x23003`).  The distance is
`d = 0x5000 + (speed >> 4)` clamped by the track-clearance ray `FUN_00034CED` along the **negated
turned forward row** (`0x44E5B..0x44E7E`), then halved (`SAR EAX,1`) and multiplied by `>>14` into
world 16.16, added to the craft position: `camera = craft + (d/2) * -forward`.  At the end of the
frame (`0x44EEF..0x44F37`) the damped basis takes one step towards the craft: forward row first
(`0x212F8`), then right row (`0x219AC`), each by at most the budget
`(0x2000 * [0x12D70]) >> 14` angle units (0x10000 = a full turn; `0x44EFC`..`0x44F0D`), then
`0x23003` orthonormalises keeping the forward row.  The `0x2000` is this **damping budget**, not a
random shake: `0x44DFE` has no random call at all; its only two `0x2428D` calls in the camera area
are the viewport jitter below.  The transform also copies the turned basis into the view entity
(`0x27152`, matrix `0x44F52`) and the camera position into `[0x42DC0]`/`[0x42DCC]` (`0x44EDC`).
The port keeps the damped basis per original frame keyed by the guest clock and blends the two
samples `RaceSession.PresentedFrameTimes` brackets: the craft is presented one frame behind the
newest machine frame, so using the newest basis pair directly would advance it a frame early and
snap it at every original-frame arrival.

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

`0x42DBC`/`0x42DBE` are the per-player **viewport-centre jitter timers** (milliseconds).
`FUN_000440F3` sets the active player's timer to `0x12C` (300 ms) on a contact/destroy path
(`0x50849`) and on the high-speed collision path at `0x50A9B` (speed > `0x22E98`); `FUN_00043EA3`
counts each down by the frame delta (`FUN_00044011`).  While a timer is non-zero, `FUN_000448E6`
replaces `(centreX, centreY)` by `(centreX + (rnd & 7) - 3, centreY + (rnd & 7) - 3)`, drawing X
then Y from `FUN_0002428D`.  The range is therefore `-3..+4` pixels on each axis, not symmetric;
the offsets shift the projection centre (and with it the 3D picture) while the viewport rectangle,
HUD and console anchors stay put.  The port reads the machine's timer each original frame, applies
the same two `(rnd & 7) - 3` offsets to `RaceCamera`'s projection matrix in the original 312-pixel
viewport's units, and resets the matrix when the timer is zero.

The original draws inside the rectangle only: in the machine's own framebuffer the columns 0..3 and
316..319 are palette index 0 on every row, and so are the rows 0x58..0x64 between the two split
views (the 20-row console art at each viewport's bottom covers rows 80..99 and 180..199 across all
312 columns).  The port's cameras ignore the rectangle and fill the screen - the whole screen in one
player, the upper and lower halves in the split screen (`RaceCamera.ViewportRect`) - while the HUD
keeps the table's rows and columns.  The split-screen frame art the original leaves around the
views (columns 0..3 / 0x13C..0x13F and row 0x64) is **deliberately not drawn** in the port: a
scene-authored version was removed again on 2026-12-22 because it looked bad.

The `0x20` row is the branch of the **cockpit-overlay flag**, not the state a race is drawn in:
`FUN_00044812` tests `FUN_00049E67`, which returns the word at `0x492FC` â€” zero in the image, and
written only by the pointer-table callback `0x49E6F` (a toggle).  Measured on the original's own
320Ã—200 framebuffer (`build32/frame-race-grey.png`, a race frame with the dashboard up): the clock's
ink starts on row 14 = y0 + 6 and the rank sprite's on row 12 = y0 + 4, so **y0 = 8**, and the port
uses 8 for the race screen.

## 5. The console (`FUN_0004429D`)

Assets, loaded by `FUN_00043B4A` (templates patched at run time, `0x43CF8`):

| slot | template | file |
|---|---|---|
| `0x43189` (+2 each) | `POS*.SPR` | `POS0` â€¦ `POS9`, ten entries |
| `0x43205`, `0x43207` | `CON?_T?*.SPR` | `CON<n>_TN1`, `CON<n>_TN2` â€” top of the cockpit dashboard |
| `0x43209`, `0x4320B` | `CON?_B?*.SPR` | `CON<n>_BN1`, `CON<n>_BN2` â€” bottom of the dashboard |
| `0x4320D` | `CONS_EXT.SPR` | status strip used when there is no console |
| `0x4320F` | `TURBO_?.SPR` | `TURBO_N` (1 player) / `TURBO_H` (2 players) |
| `0x43211`, `0x43213` | `TSIGHT*.SPR` | two gun sights |
| `0x43215` | `NSIGHT.SPR` | weapon sight |
| `0x4319D` | `TIME.FNT` | clock / lap font |
| `0x4319F` | `SPD.FNT` | speed font |

The `?` in `CON?_` is `'0' + [0x543F8]` â€” wait, `[0x543F8]` is 1..10 and the code does
`AL = [0x543F8] + 0x2F`, so `1 â†’ '0'`, `10 â†’ '9'`: **console = `CON([0x543F8] - 1)`**.  For two players
both `?` become `'S'`, the `N` becomes `H`, and `CONS_EXT` becomes `CONS_EX1` (`0x43D16`).

Then, per player with `idx = [0x43217]` (the player index, so 1 â†’ frame 1):

* `idx â‰¥ 1`: blit `CON<n>_BN<idx>` at `(4, [0x4321F])` = `(4, y1+1)`; the shutter/frame bits
  (`0x42DFC`) and the split-screen divider (`0x4322F`) are drawn after it.
* `idx = 0`: a black bar plus `CONS_EXT.SPR` at `(4, y1+2)` (the view without a dashboard).

The `0x42DFC == 0` guard then draws the gauges (Â§7) and, when `0x43233` bit 0 is clear, the HUD text of
Â§6 for player 1; player 2's half is the same block at `0x43223`/`0x4322B`.

## 6. HUD text and bars (`FUN_000453B8`)

Returns immediately when `0x43233` bit 0 is set (the no-text-HUD flag); `FUN_00044557` likewise
returns before its damage bars and `FUN_000521E4` weapon display.  `RaceSession.NoHud` reads the
bit from the machine and `RaceHud` hides the text HUD, bars, weapon display and turbo lamp while
keeping the console art, view name and comment.  **Correction (2026-12-21):** the preview
`FUN_00057a79` passes EBX=1 to `FUN_00043B4A` (so its flag is set), but the race loop
`FUN_000586f2` passes EBX=0 at `0x58947`; the attract race therefore draws the HUD and gauges like
any other race, and only the preview suppresses them.  All
coordinates are 320Ã—200 pixels,
y down; `x0,y0,x1,y1` are the viewport of Â§4 and the rows below use `x0 + dx`, `x1 + dx`, `y0 + dy`.

| element | asset | colour | position | value |
|---|---|---|---|---|
| rank | `POS<rank-1>.SPR` | â€“ | `(x1 - 0x1A, y0 + 4)` | `FUN_00051F85` AX & 0x7FFF = driver record `+0x24`; 0 = not drawn |
| lap clock | `TIME.FNT` | `0xFE` | `(x1 - 0x3C, y0 + 6)` | driver record `+0x0E`, ms (Â§6.1) |
| lap time flash | `TIME.FNT` | `0xFE` | `(x1 - 0x3C, y0 + 0x18)` | `0x456BC`, drawn only when not `-1`. `FUN_0004422D` (called at the lap crossing, `0x5A5FE`/`0x5A626`) latches the lap just completed (`[0x42E0C]` player 1, `[0x42E10]` player 2) and arms a 4 000 ms timer (`[0x42E08]`/`[0x42E0A]`), ticked by `FUN_00044011` (`0x43F87`); `FUN_000453B8` (`0x453F0`..`0x45420`) copies the latched value into `0x456BC` while the timer is non-zero, so the second clock is **the completed lap's time for 4 s**, not the record's best lap `+0x16` |
| lap number | `TIME.FNT` | `0xFE` | centred in clip `x 0xFD..0x123`, `y0 + 0xF` | driver record `+0x20`, format `=%2ld`; **not drawn while the lap is 0** (`CMP [0x456B4],0` at `0x4550E`) |
| speed | `SPD.FNT` | `0xFC` | `(x0 + 0xA, y0 + 6)` | `FUN_00052014` = the object's `+0x2C`, divided by 715 (metric) or 444 (imperial, `0x49EF3`), printed as `%d` followed by the glyph `:` or `;` |
| FPS | `0x54382` font | â€“ | | only when `0x53FF0` is set |
| countdown | `TIME.FNT` | `0xFE` | centred, `y0 + 5` | `"Prepare to Race " + ('0'+[0x54408])` â†’ `0x4569B` is the `?` of the template at `0x4568B` |

**Text alignment** (`FUN_0002A631` sets the mode, `FUN_0002A439` applies it to the accumulated line):
mode 0 and 1 keep the caller's `CX`, mode 2 **centres** the line in the clip rectangle
(`CX = [0x29CB8] + ([0x29CBA] - [0x29CB8] + 1 - [0x29D64]) / 2`, `0x2A4BE`..`0x2A4DE`, where
`0x29D64` is the line's advance width measured by `FUN_0002A408`), and mode 3 right-aligns it
(`CX = [0x29CBA] - width`, `0x2A4AC`).  So the lap row is **centred** in `0xFD..0x123`: "LAP  1"
advances 28 columns and starts at `0xFD + (39 - 28) / 2 = 258`, which is where the original's
framebuffer puts its ink.  The clock, the lap-time line and the speed are not text-mode calls at all -
they go through the blitter with an explicit column (`0x32B94` for the two clocks, `FUN_00029DF4`
in mode 0 for the speed), so those three stay left-aligned where the code points them.

The lap row's `=` is a **glyph, not a blank**: TIME.FNT's `=` cell is 23 pixels wide and its ink is
the letters *L-A-P*, so the row reads `LAP  1` on screen.

The ink values are palette **indices**, resolved through the DAC the game sets after loading a track
palette: the `.PAL` covers entries 0..247 and the game appends the eight system colours after them, so
`0xFC` (green), `0xFD` (red), `0xFE` (yellow) and `0xFF` (white) come from that tail
(`PaletteFile.SystemTail`).  A port must scale the six-bit DAC components to eight bits
(`v << 2 | v >> 4`); using them raw turns the yellow clock into dark olive and the red rank black,
which is exactly how the dim HUD was noticed.

### 6.1 The clock format (`FUN_00017DB4` â†’ `FUN_00017D4D`)

The template at `0x17E26` is `"HH:MM:SS:hh"`.  `FUN_00017D4D(ms)` splits by 3 600 000, 60 000, 1000
and 10 into hours, minutes, seconds and hundredths; each is written as two digits over the group's
placeholder, so the buffer becomes e.g. `01:17:57:30`.  The string is then printed **from `buffer+4`**
(the top digit of the minutes is dropped) with `buffer[5] = ':'` and `buffer[8] = ';'`, i.e. the
minutes' second digit, the glyph `:`, the two second digits, the glyph `;` and the two hundredths:
`0'17"57` on screen, because TIME.FNT's `:` and `;` are the minute/second marks.

### 6.2 The bars (`FUN_00044557` â†’ `FUN_000572F2`)

Two horizontal bars, `FUN_000572F2(x0, y0, x1, y1, percent)` fills `(x1-x0+1)*percent/100` pixels from
x0 to the right and outlines the row pair:

| bar | x0 | x1 | y0 / y1 | value |
|---|---|---|---|---|
| engine damage | 0x18 | 0x43 | 0xB8 / 0xBA | driver record `+0x2A` >> 16 (0x640000 = 100) |
| control damage | 0xFC | 0x127 | 0xB8 / 0xBA | driver record `+0x2E` >> 16 |

The `y` pair is `0xB9/0xBB` when the console index `0x43217` is 0.

## 7. The gauges (`FUN_000521E4`, `0x5C12D`, `0x5BE65`, `FUN_000522C0`)

`FUN_00044557` (the damage bars, Â§6.2) ends with `FUN_000521E4(EAX = [0x43217], EDX = 0)` for player 1
and the same call with `EDX = 1` from the two-player branch (`0x445EC`/`0x44639`).  `FUN_00026F95`
turns the player's *entity handle* into the **vehicle block** at `entity + 0x60` (the driver record's
entity word `+0x1A`; `0x6CC` is the player's car, entity 10), and everything below is read from it.

### 7.1 The turbo lamp

| what | value |
|---|---|
| sprite | `[0x4320F]`: `TURBO_N` one player, `TURBO_H` two (`0x4320F` is filled by `FUN_00043B4A`), 25x9 |
| drawn when | `word[vehicle + 0x2E] != 0` **or** `word[vehicle + 0x34] != 0` (entity `+0x8E` / `+0x94`) |
| position | `(x0 + 0xBE, y1 + 1 + (player ^ 1))`, i.e. `(194, 168)` for player 1; plus 5 rows when `[0x43217]`/`[0x43223]` is 0 |

Its sprite is opaque, so it covers the console art's own TURBO box while it is lit.

### 7.2 The weapon display

The type is `word[vehicle + 0x14]` (entity `+0x74`), and it picks the name, the upgrade digit and the
charge word:

| type | name | upgrade digit | charge |
|---|---|---|---|
| 0 | table record **0** | none (`-1`) | `word[vehicle + 0x16]` (entity `+0x76`) |
| 1 | table record `dword[driver + 0x32]` | `dword[driver + 0x3A]` | `word[vehicle + 0x18]` (`+0x78`) |
| 2 | table record `dword[driver + 0x36]` | `dword[driver + 0x3E]` | `word[vehicle + 0x1A]` (`+0x7A`) |
| 3 | the fixed string **`Turbo`** at `0x5BF29` | none | `word[vehicle + 0x32]` (`+0x92`) |

* **The name table** is at **`0x5D612`**, records of `0x38` bytes.  `FUN_0005C00F` multiplies the index
  by `0x38` and copies the NUL-terminated name at the record's start (`0x284A5`); when the upgrade
  digit is not `-1` it appends `BL + '0'` (`0x5C02F`).  Twelve records carry names: Blaster, Disrupter,
  Frag, Super Frag, Seeker, Super Seeker, Ambler, Scrambler, Hyper Neuro, Smoker, Bomber, Mini Mines
  (record 12 onwards is code/data, not a name).
* **Both texts** are drawn with **SMALLEST.FNT** (`[0x54386]`, loaded by the race screen at `0x5578F`:
  `MOV ESI,0x54375` = "SMALLEST.FNT"), and with the ink word `0xFFFF` - `FUN_0002A62A`'s *no recolour*
  sentinel, because the blitter compares it as a word (`CMP BP,-1` at `0x2A549`).  The glyphs keep the
  font's own two indices, 0x88 and 0x8D, which resolve through the active (track) palette to the
  orange ramp: `(146,85,56)` and `(186,125,69)` on CAN/NORWAY/CAVE/EGYPT/LONDON.
* **Player 1's layout** (`0x5C1B2`, and `0x5BEE1` for the type-3 path): both lines are drawn in
  text mode 2 with the clip rectangle `x 0x80..0xBF`, i.e. **centred** in it (`FUN_0002A439`:
  `CX = left + (right - left + 1 - width) / 2`).  "Blaster" advances 28 columns, so it starts at
  `0x80 + (0x40 - 28) / 2 = 146` - measured on the original's screen: the name's ink spans columns
  146..172 while the charge bar spans 0x89..0xB6, both centred on 159.5.  With an upgrade digit the
  name is at row `0xA8` and **`READY`** (`0x5C229`, when the charge word is exactly `0x4000`) or
  **`LOADING`** (`0x5C221`) follows at row `0xAE`; without one the name is at row `0xA9` and the
  **charge bar** takes the line's place.
* **The charge bar** (`FUN_0005733B`, x `0x89`..`0xB6`, rows `0xAF`..`0xB1`): the fill is
  `(0xB6 - 0x89 + 1) * value / 0x4000` pixels from `0x89`, drawn as two pieces of three rows each
  (`FUN_00057394`: the top and bottom rows in the piece's outline colour, the middle row in its fill):

  | piece | outline | fill |
  |---|---|---|
  | charged (from `0x89` to the fill edge) | `0x85` (`0x78` when the word is exactly `0x4000`) | `0xFC` (green) |
  | remainder (to `0xB6`) | `0x33` | `0x39` |

  A word of 0 draws only the empty piece.  Measured 8-bit colours on CAN: `0x33` = `(97,0,0)`,
  `0x39` = `(146,28,28)`, `0x78` = `(52,81,60)`, `0x85` = `(113,65,24)`, `0xFC` = `(0,255,0)`.
* The `+7`-row shifts guarded by `CMP [0x522BC],0` (`0x5C183`, `0x5C1C0`, `0x5BEB7`, `0x5BEF0`) are for
  a player slot that was never initialised: `[0x522BC]` is `[0x43217]` (1 for player 1, 2 for player
  2), so a played vehicle never takes them.

### 7.3 The sight

The cockpit view calls **`FUN_000522C0`** once per frame (`0x44AF6` at `0x44B22`).  It reads the
vehicle block's weapon type (`word[vehicle + 0x14]`, entity `+0x74`), picks the weapon id the same way
the weapon text does (type 0 â†’ record 0, type 1 â†’ `[+0x32]`, type 2 â†’ `[+0x36]`), and **returns
without drawing anything for type 3** - the turbo carries no sight.  Then `DI = word[vehicle + 0x1C]`
- the aim scan's target handle - and it calls **`FUN_0005C234`**, which

* returns if the weapon record's `+0x2C` is 0 - **the sight's cone half-angle**, so the two weapons
  that carry 0 (Smoker, Mini Mines) have no sight at all - otherwise
* draws **`FUN_0005C28B`**, the neutral sight `NSIGHT.SPR`: `FUN_00018BAD` hands it the projection
  centre `[0x1814C]/[0x18150]`, and the blit is at `(centre - 0xE, centre - 0xB)` (`0x5C294`/
  `0x5C297`), so the 29Ã—23 bitmap (`0x2AB` bytes = 16 + 29Ã—23) is centred on the point the view looks
  down: its ink straddles `(centre + 0.5, centre + 0.5)`, and
* when the target handle is not 0, draws **`FUN_0005C25B`**, the lock `TSIGHT0.SPR`/`TSIGHT1.SPR`
  (`0x43211`/`0x43213`, 13Ã—13 = `0xB9` bytes): `FUN_0002701E(target)` puts the target in the view's
  own frame (the shooter's position subtracted, the attitude matrix at `+0x48` applied), `FUN_0001A6BF`
  projects it and returns the pixel in `EAX`/`EBX` with **its carry set when the point is off screen**
  (`0x5C26C` returns on it), and the blit is at `(x - 6, y - 6)` - the sprite is centred on the
  target's own pixel.

The lock **blinks between the two sprites**: the race loop runs `XOR dword[0x5BFC1],1` every frame
(`0x58B1C`) and `FUN_0005C25B` indexes the pair with it (`word[[0x5BFC1]*2 + 0x43211]`, `0x5C278`).

**The target comes from the aim scan `FUN_000140BF`**, run by the vehicle update `fn_00050dd5`
(`0x51046`..`0x510C7`) with the craft's `head` node as the ray's origin:

* the arguments are `EAX = 0xEE480` (the largest **squared** distance, 988 units), `ECX = 0x988`
  (16.16 = the near limit), `DX/BP/DI` = the `head` node's direction, and `EBX` = the weapon record's
  `+0x2C` - the cone's half-angle - **doubled when `word[vehicle + 0x46]` has bit 1** (`0x51054`/
  `0x5105D`) and read as a 16-bit angle by `0x23270`/`0x2329D`, the fixed-point sine and cosine;
* it walks the entity list at `0x12F84`, keeps the nodes whose `word[+0x44]` has bit 2, skips the
  shooter (`word[+0x40]` against `SI`), rejects a candidate whose forward distance plus its size word
  (`+0x24`) is under the near limit (`0x1421F`), rejects it when it lies outside the cone those
  sine/cosine pairs describe (`0x14233`..`0x14299`), rejects a squared distance above `0xEE480`
  (`0x142BB`), and keeps the **nearest** survivor (`0x142C7`, `0x1435C`); the surviving handle goes to
  `word[vehicle + 0x1C]` (`0x510C7`) or 0 when the scan finds nothing (`0x5108C`).

**The record layout, measured in a CAN race** (a watch on `0x14340`..`0x14372`, and the table dumped
from the running image): the name occupies `+0x00`..`+0x0B`, `+0x28` is the **projectile handler's
address** (`0x5C3BF` Blaster, `0x5C66C` Disrupter, `0x5CE0A` Frag, â€¦), `+0x2C` is the **sight's
half-angle** - `0x145` = 325 = **1.79Â°** on the ten sighted weapons and **0** on Smoker and Mini
Mines - and `+0x30`/`+0x34` are `0x10000`.  The scan stored `0x3FC` and `0x3FE0` at
`0x1436E`/`0x14370`: sine and cosine in **14-bit** units (`0x4000` = 1.0, and `0x3FCÂ² + 0x3FE0Â²` is
exactly `0x4000Â²`), a half-angle of **3.57Â°** - `2 Ã— 0x145`, because that race's vehicle had the
doubling flag set.  So the sight is a narrow "would the shot hit" cone, not a half-space: an opponent
outside ~3.6Â° of the craft's forward axis is not a target.

**Who owns the decision.**  The word `word[vehicle + 0x1C]` is **gameplay state**: the vehicle update
writes it every frame, and the sim contract carries it verbatim at entity `+0x7C`.  The port therefore
does **not** repeat the scan in a presentation component - `RaceSight` reads
`EntityRecordTable.TargetHandle(playerEntity)`, maps the handle back to a record (a handle is the
record's byte offset, `FUN_00026F95`'s indexing) and draws the lock only while the word is non-zero.
An idle frame writes 0 and the red sprite disappears, exactly as in the original.  The target is not
always an opponent: the timer-spawned `DRONE` targets carry motion-node flags 7 (`0x4A349`, bit 2),
so the same scan returns them - in Practice (where the field holds only the player) a non-zero word
is a drone, which `RaceDrones` draws (section 7.5).

**The sight belongs to the cockpit view.**  `FUN_000522C0` has exactly one caller - `0x44B22` inside
the cockpit view routine `FUN_00044AF1` (the table's row 3).  The chase, TV, external, rear, spring
and finished-position routines never call it, so no other view draws the neutral sight or the lock.
The attract race therefore shows neither (docs/formats/mainmenu.md): its opening view 0
(`0x43BEB`) hands over to TV while `[0x54410]` is set (`0x44C2D`), and `FUN_00043EA3`'s dwell cycle
(`0x43FDE..0x4400A`, `0x4E20` then `0x3A98` ms) selects `0x3E` TV or `0x3F` external, never the
cockpit.

**What the port implements.**  `RaceSight` draws the scene-authored `Sight` image (`nsight.spr`,
29Ã—23) on the view's projection centre - the camera's own viewport centre, since the port renders the
view full screen - gated by the view (`RaceSight.ShowsSight`: cockpit only, read from the camera's
`RaceCamera.Mode`, i.e. the machine's `[0x42DAE]`/`[0x42DB0]`), by `RaceSight.WeaponId` (the
typeâ†’record mapping above; `-1` for the turbo)
and by the record's `+0x2C` being non-zero (read from the user's image with `RaceWeapons.
SightAngleAddress`, the same field the original tests).  The `Sight lock` image (`tsight0/1.spr`,
13Ã—13) is placed on the target's projected pixel, alternating the two sprites once per race frame
(`FrameDelta`) and hidden when the word is 0 or the target is behind the camera / outside the view.
The blit offsets, the sprite ids, the sizes, the blink and the turbo gate are the original's numbers.

**What the port implements.**  `RaceProjectiles` draws one tracer per shot record - from the
position the shot body stored for it last frame (the vehicle block's `+0xC/+0x10/+0x14`, entity
`+0x6C/+0x70/+0x74`) to where the record is now - as a **stripe of world geometry** in the view's own
plane.  The widths are `FUN_0003db46`'s own: the outer red quad is offset along
`row0 = normalize(viewForward x dir)` by `-/+0xA0` and the yellow core by `-/+0x3C` in 16.16 world
units (`OuterHalfWidth`/`CoreHalfWidth`), which makes the projected streak narrow with distance -
the original's distance-scaled streak; when `viewForward x dir` is zero the original's `0x211bc`
identity fallback uses the view's right axis.  The hit ink's role is read as the two inks of one
stripe (`0xFD` edges, `0xFE` core); the separate per-shot flag at `0x5C656`/`0x5C65C` is a temporary
in the shot body and is not in the record, so the port does not switch an ink on it.  Ends behind the
eye are clipped at the near plane.  It is drawn by `Slipstream/Tracer` - unlit, vertex-coloured,
two-sided (`Cull Off`), `ZTest LEqual`, no depth write - so the track occludes it like anything else
and a shot crossing the view is never seen edge-on; a 320x200 picture on the HUD canvas could be
neither sharp at native resolution nor hidden by a wall, which is why it is no longer one.  **Both
ends are blended on the render clock**: `RaceSession.PresentedFrames` hands over the same two
original frames the craft's pose is blended from (`FrameTimeline`), and the head and the tail are
lerped between them by its alpha, so the stripe slides at the render's frame rate instead of
stepping at the machine's 71-114 ms frame.  The record set is the pool itself: the sim contract now
carries **64** entity records, because a ten-car race uses about forty (head, ten cars, fourteen
pickups, shots, exhaust puffs) and the earlier 20-record window hid every shot - and five of the
pickups.  Measured after the change: `stateShots=8 guestShots=8`.  Tests:
`ProjectileTests` pins the fixed widths, the distance scaling, the right-axis fallback, the roll,
the occlusion and the frame blending.

### 7.4 The projectiles

A shot is an ordinary **entity record** whose per-frame body (`+0x38`) is **`0x5C481`**; its draw
body and picture are **0**, which is why the sprite pass `FUN_00026BA1` (it needs both) never draws
one.  Measured in the live pool right after a trigger pull:

```
r25 body=0x5c481 draw=0x0 pic=0x0 pos=(68.7,16.6,58.4)   (the player at 69.5,16.7,52.5)
```

The shot's body serves the race loop's **second pass**: `FUN_00026967` walks the entity list and
sends message **`0x105`** to every record that has a body, and the shot's `0x105` branch (`0x5C4BB`)
projects the record and queues a `0x1C`-byte entry in `FUN_0003D4B7`'s draw queue (`0x30` slots,
six dwords plus one word).  That word is **`0xFD00FE`**: palette index **0xFE** (yellow), or
**0xFD** (red) when the shot's hit/moved flag (`0x5C656`/`0x5C65C`) is set.  The two position
triples are where the shot was and where it is - the branch writes the record's world position back
into the vehicle block's `+0xC/+0x10/+0x14` (entity `+0x6C/+0x70/+0x74`) as it goes, so the next
frame's line starts there.  A shot is therefore a **tracer**, a one-pixel line in the view's own

### 7.5 The effects (impact, the vanish burst, debris, smoke)

An effect is an ordinary **entity record**, and its **draw body at `+0x3C` says which primitive draws
it**.  Three families exist, all reached by `FUN_00026BA1`'s sprite pass when the picture and the draw
body are non-zero:

| draw body | what it draws | read from |
|---|---|---|
| `0x1FB0C` | a **debris fragment**: the `.SHP` model at `+0x30`, in the record's own `+0x48` attitude, composed with the camera (`FUN_0002723A` -> `FUN_00026FDC` -> `FUN_0002298F`) and drawn by the model path (`FUN_00025D3F` -> `FUN_00025D80`, whose drawer `FUN_0001A732` takes the mesh header's `+0x20..+0x34` bounds) | `FUN_00027266` (+0x30), `FUN_0001FB0C` |
| `0x5C316` | **the same model draw**, reached from the weapon's own body `FUN_0005C2C6` (`FUN_000271B0` -> `0x2701E` -> `0x25D5C` -> `0x2723A` -> `0x26FDC` -> `0x27266` -> `0x25D3F` -> `0x25D80`): this is what carries the **impact model** - measured in the live pool, `pic=0x12e` = **`FRAG.SHP`** with half-size 0, side by side with a `SMKGRY1.SPR`/`FIRE2.SPR` pair, and `SEEKER.SHP` for the guided shot.  A record of this family is a fragment as far as drawing goes (this is the record that was missing before 2026-12-12) | measured, `0x5C316` |
| `0x27DB6` / `0x27DA2` | a **sprite square**: `FUN_00019ACC(x, y, z, r, picture)` - the same camera-space square at +/-r the pickups use, picture stretched into it.  `0x27DA2` is the queued form (`FUN_0002A85E`) | `FUN_00027266` (+0x30), `FUN_00027273` (+0x34), `FUN_00027DB6` |
| `0x28253` / `0x2823E` | **two crossed one-pixel lines** (not a filled quad): `FUN_00028253` computes the endpoints from the sine and cosine of `+0x30`'s **low** word (`FUN_00023270` / `0x2329D`, 0x4000 = a right angle) - `(cx - s sin, cy - s cos)` to `(cx + s sin, cy + s cos)` and `(cx + s cos, cy - s sin)` to `(cx - s cos, cy + s sin)` in screen rows-down pixels - and draws them with `FUN_0002CDA9`, the line rasteriser (`FUN_0002CDBE`), in the colour `BP`: the **high** word of `+0x30`, a palette index.  At turn 0 this is a `+`; positive turn rotates it to `(sin, cos)` / `(cos, -sin)` in screen x-right/y-down = **+turn about the camera's local +Z** in Unity.  Gated to a projected size of 2..`0x64` (`FUN_0001A9A4`); `FUN_000281B0` rewrites the turn every frame | `FUN_00028253`, `FUN_0002CDA9` |

**Measured in a Play Mode Single Race** (the machine's own pool, `[0x26628]`, 100 slots):

```
draw=0x1fb0c  body=0x4f9ec  pic=0x187  half=0     -> R2FRG50.SHP   (debris of car R2)
draw=0x27db6  body=(none)   pic=0x240  half=0xfa1 -> SMKBLK6.SPR, 0x03f8025b -> FIRE3.SPR
draw=0x28253  pic=0x00b50347 half=0x25e          -> ink 0xB5, turn 0x0347 (one burst, 22 records)
```

The **picture handle is not a constant**: it is a slot in the resource manager's table `[0x2433C]`
whose entry offset (`+0xC`) points into the decrypted directory at `[0x244CC]`
(`FUN_000248A5`; the entry is `u16 handle`, `u16 size`, ASCIIZ name).  The numbers are the load
order, so `0x4F` read `SPARK` in one session and `CAR4_FR1.SPR` in another (docs/formats/spr.md).

**Who spawns what** (read; the machine runs it, the port only presents it):

* **impact (a shot hits something)** - measured over fourteen blaster hits in a ten-car race: the
  hit's `0x202` message runs `FUN_0004F3A0` -> `FUN_0004F7DE` -> `FUN_0004F81F` -> `FUN_0001F72A`
  (`0x4F3A0` 14 entries, `0x4F7DE` 11, `0x4F81F` 23, `0x1F72A` 23 records), while every *sprite*
  spawner stayed at **0 entries** (`0x27F72`, `0x27C38`, `0x278ED`, `0x4FD93`, `0x4FF2E`) - the burst a
  player sees at the impact is a **model**, not a sprite: the weapon's own body `FUN_0005C2C6` draws
  the record `draw=0x5C316` (`FUN_00025D3F`/`FUN_00025D80`) whose `+0x30` resolves to **`FRAG.SHP`**.
  Measured live in the port's machine: `r29 'FRAG.SHP' draw=0x5c316 body=0x5d24b half=0x0` next to a
  `SMKGRY1.SPR`/`FIRE2.SPR` pair, and the same body carries `SEEKER.SHP` for the guided shot.  The
  debris path is the shot body's `0x202` (`0x5C599`) to the struck entity: the car handler (`0x50651`,
  inside the body `0x5047C`) asks `FUN_0004F3A0(3)` and the drone handler (`0x4A3FD`, body
  `0x4A3B2`) `FUN_0004F3A0(5)`; `FUN_0004F3A0` first clamps the request against the owed count
  `[0x4F39C]` - refilled to **4 every 1000 ms** by `FUN_0004F36C` - so at most four debris plates
  appear per second.  Each debris record's picture comes from the *struck* model's plate table, which
  is why a hit shows that car's own `R*FRG5x.SHP` pieces (measured `R3FRG50.SHP`, `R3FRG53.SHP` at the
  hit point).
* **impact (the craft itself hits the track)** - `FUN_0004FD93` bursts `0x20` = **32 particles**
  through `FUN_00027F72`, and the surface under the hit decides the picture: the material name
  `"WATE"` (`CMP EAX,0x45544157` at `0x4FE97`) takes `SPLASH` (`0x4F098`) with size 1, everything else
  `SPARK` (`0x4F094`) with size `0x3D0` (`0x4FEC8`, `0x4FF00`); `FUN_0004FF2E` adds `0x20` smoke
  puffs and `FUN_0004F3A0(6)` six debris plates.  All three are called together from the vehicle body
  at `0x50A64`, right after the position integration (`0x50A10`) and the collision test
  (`FUN_00051EC4`), and the crash sound is picked there too (`0x4B92A`, 8 for water).
* **the vanish burst / explosion** - the same `FUN_00027F72`, which creates its records with
  `EDX = 0x28253` (or `0x2823E` when `[0x27F08]` is set), sizes them 0x200..0x3b0 and fills them with
  one ink per burst;
* **debris** - a hit or a crash breaks pieces off: `FUN_0004F7DE` -> `FUN_0004F81F` ->
  `FUN_0001F72A` creates a record with draw body `0x1FB0C` and a picture picked by `FUN_00012183` from
  the emitter model's own table (`+0x5C`/`+0x5E`, or `+0x9E`/`+0xA0`; each entry is a word picture
  plus an x/y/z offset).  `FUN_0004F7DE` clamps its own count to 4 (`CMP` against 4 at `0x4F7F5`).  The
  body `0x4F9EC` then spins the fragment (`+0x2..+0x6` of its block), pulls it down at `0x3D50` per
  frame (clamped at `-0x6FB8`), frees it after `0x2711` ms or when `FUN_00034B97` says it has left the
  track (`0x4F9EC`, message `0x104`);
* **the timer-spawned `DRONE` target** - `FUN_0004A291` (called from the race loop at `0x59011`)
  ticks `[0x4A22C]`; while fewer than six are live (`[0x4A228]`, `0x4A29F`) it asks
  `FUN_00036282` for a track cell ten steps along and `FUN_0004A306` allocates a `DRONE` entity
  from `DRONE.ART` (`0x4A234`): `+0x38` = `0x4A3B2` (per-frame body, message `0x104` ->
  `FUN_0004A4CF`), `+0x3C` = `0x4A399` (`FUN_00011E2F`, the model-assembly draw) and `+0x40` =
  `FUN_00011EEC` (the shadow body).  The timer is reset to `0x2710` ms (or `0x3E8` ms when no cell
  was found).  The motion node is created with flags `7` (`0x4A349`), so bit 2 of `word[+0x44]`
  makes it a target for the aim scan `FUN_000140BF`; its `0x202` branch emits
  `FUN_0004F3A0(5)` debris and spawns a `0x3A98`-lifetime bonus at its position.  The global
  `FUN_0004F36C` called by the race loop (`0x57D49`, `0x5918A`) is not an entity: it accumulates
  the frame delta in `[0x4F398]` and refills the debris-owed count `[0x4F39C]` to 4 every 1000 ms.

**What the port implements.**  `RaceDrones` draws every live pool record whose draw body is
`0x4A399` with the `DRONE.ART` assembly on the craft path (`RaceSession.AttachModel`), at the
record's `+0x14/+0x18/+0x1C` position and `+0x48` attitude, with its bank-2 shadow when the content
is open.  The drone is therefore a visible target for the cockpit lock (section 7.3) - the original
spawns these in Practice too (`FUN_0004A291` has no mode test), and the port's missing draw body
was why the red `TSIGHT` marker could blink on what looked like empty space.

**What the port implements (effects).**  `RaceEffects` presents all three families from the pool's own records:
the fragment as a mesh (`ShpFile` -> `ShpMeshBuilder`, the race's `CARS.MAT` and track palette, the
record's position and `+0x48` basis) - **both** model draw bodies belong to this family, `0x1FB0C`
(debris) and `0x5C316` (the weapon's own model, i.e. the `FRAG.SHP` impact), because they run the same
draw path -, the sprite square as a camera-facing `SpriteRenderer` of side
`2 * (+0x34) / 65536` (the same geometry `RacePickups` uses - it is the same `FUN_00019ACC`), and the
burst as **two crossed camera-facing bars** - vertical and horizontal at turn 0, turned positively
about the camera's local +Z by `(low word) * 360/65536` degrees (`RaceEffects.BurstRotation`), each
one original row thick and with the chord length keeping the one-row visibility floor.
Every picture goes through `GameResourceTable.NameOf`, so a handle whose resource has been released
draws nothing - as the original's own blit does, since its data block is 0.  Measured in Play Mode on
the scene's Single Race: 5..15 fragments at a time (all `R*FRG5x.SHP`), a burst of 21 crossed-line records, and smoke
sprites (`SMKBLK*`, `SMKGRY*`, `FIRE*`) between them.

**Every primitive keeps one row of the original's view.**  These effects are *small*: a debris plate
is `0x9A`..`0x13D` pool words across (`0x281 / 64 / 1024` = 0.0098 world units for `R3FRG50.SHP`, a
44th of the craft), a spark `0x3D0` half-size (0.0298 across) and the effect squares `0x200`..`0x3b0`.
The original draws them into a **320x200** surface, where its span filler lights the pixel a polygon
touches, so an impact reads as one to three pixels; Unity's rasteriser instead *drops* anything smaller
than a pixel, so at 1080p the same world size would make the whole impact disappear.  `RaceEffects`
therefore lifts every effect primitive to at least **one original row** (1/200 of the view height,
`RowSize`) and leaves it at its measured size whenever that is already bigger - so a plate at two
units is drawn 0.0135 world units across instead of 0.0098, and a smoke puff 38 units away grows from
0.13 to the 0.26 that one row measures there.  Only the effects are lifted; the craft and the track are
drawn at their measured scale.

**Measured after the fix** (Play Mode, one race): 6 smoke sprites of `SMKBLK1/2/3/5.SPR` at 38..41
units, each exactly one row across (0.26), then 21 burst crosses, 3..15 debris plates - all four primitives of
the effect set, each at the share of the view the original gives it.

**Still owed.**

* the **DRONE target** is now drawn (`RaceDrones`, 2026-12-22) - the `0x4A3B2` entity is the
  timer-spawned `DRONE.ART` target, not a smoke emitter, and its `0x4A399` draw body is presented.
  The **impact bursts** remain the machine's own code, so the port draws whatever the records say
  and never spawns one itself (the burst's primitive and turn sense are now measured: two crossed
  one-pixel lines, positive turn about the camera +Z).  In a ten-car
  race the shot-hit path produces debris records only (measured above) plus the fire trace §7.6
  covers, which is not a pool record; the 32-`SPARK` burst needs a craft to touch the track, which
  the replay used for the measurements never does - the sprite square and crossed-line families were
  verified in Play Mode instead (`SMKBLK*` sprites and the burst crosses);
* the **one-row floor** is a presentation rule, not a measurement: the original's own minimum is "one
  pixel of a 320x200 screen", and the port reproduces that share of the view.  What is measured is the
  primitive's world size, the 200-row surface, and the fact that the effect set then reads;
* a fragment's `+0x34` is zero and the mesh path ignores it; the model's own `+0x02` scale exponent is
  0 on every fragment, so the port draws them at the craft's scale.  The three `.SPR` families the
  bursts use are drawn from the track palette without the race-start DAC fade the original runs.

### 7.6 The impact flash (the `Fire*.SPR` family)

The burst a shot leaves where it stops is a **fire sprite**, and the family has exactly one consumer
in the whole program.

**The family is loaded once per race** by `FUN_0004FB76`, at `0x4FC14`:

```
0x4FC14  MOV ESI,0x4F13F      ; "Fire*.SPR"
0x4FC19  MOV EDI,0x4F25E      ; the four handles
0x4FC1E  MOV CX,4
0x4FC22  MOV AX,1             ; the frames are FIRE1..FIRE4
0x4FC26  CALL 0x24B98         ; load each, store its handle at 0x4F25E + 2*i
```

(The family name table sits at `0x4F0E2`..`0x4F14A` beside `SPARK`, `SPLASH`, `FRAGBACK`, `Expl*.SPR`,
`ExplF*.SPR`, `SmkBlk*.SPR`, `SmkBlkF*.SPR`, `SmkGry*.SPR` and `SmkGryF*.SPR`, which is why the
particle handles and the fire handles are load-order slots, never constants.)

**It is registered** with the effect system at `0x4F2F2`: `MOV ESI,0x4F25A; CALL FUN_00035DE6`, where
the block at `0x4F25A` is `{word 4, word 0x0A, then the four handles at 0x4F25E}` and `FUN_00035DE6`
is one instruction - `MOV [0x35DED],ESI`.

**The only routine that draws one is `FUN_00035DF3`:**

```
0x35DF4  CMP dword [0x35DED],0     ; no family registered -> out
0x35DFD  PUSH EAX/EBX/ECX          ; the world point
0x35E00  MOV EBP,[0x35DED]
0x35E06  MOV BX,word [0x35DF1]     ; the shared frame index
0x35E0D  CALL 0x35E2B              ; -> AX = the handle of the next frame
0x35E15  MOV word [0x35DF1],SI     ; store the index back (all flashes share the cycle)
0x35E1F  MOV EDX,0xA00             ; the half-size FUN_00019ACC draws the square at
0x35E24  CALL 0x19ACC              ; the camera-facing sprite square (the pickups' primitive)
```

**Its only call site is `0x3DCDC`**, inside the 3D line draw `FUN_0003DB46` (queued through
`FUN_0002A85E` at `0x37C54`), guarded by

```
0x3DCB6  CMP dword [0x3E208],0     ; [0x3E208] = bit 31 of the line entry's +0x2C, stored at 0x3DB90
0x3DCBF  MOV ESI,[0x3E1F8]         ; the line entry being drawn
0x3DCC5  CMP dword [ESI+0x30],0    ; only when the entry's +0x30 is zero (unclipped segment)
0x3DCCB  EAX/EBX/ECX = [0x3E218..0x3E220]   ; the line's second endpoint, in view space
0x3DCDC  CALL 0x35DF3
```

**The record is identified:** it is the **shot tracer's 0x34-byte queued line entry**, not an entity
pool record.  The shot body `FUN_0005C481` (player 1) / the matching body at `0x5C6BA` queues the
segment through `FUN_0003D4B7` (`0x5C587` / `0x5C847`) with the ink word `0xFD00FE` (or `0x40004F`
for the other player); `0x5C581` ORs bit 31 into `+0x2C` when the shot hit (`[0x5C656]`) or moved
(`[0x5C65C]`), then `FUN_0003E26C` clips the segment to the track and copies the ink and second
endpoint into the draw entry, setting `+0x30 = 0` for the unclipped same-slot case (`0x3E3F2`).
So the flame is the head of the shot's own tracer segment, drawn at the segment's **second endpoint**
(`+0x1C..+0x24`, view-space `[0x3E218..0x3E220]`, the shot/hit position).  The secondary check on
`+0x30 == 0` skips clipped segments; the 0x34-byte entry is born and drawn in the same frame.

**Measured, not inferred.**  In the machine's own framebuffer a blaster hit paints a 4x5-pixel blob at
the aim point that is gone on the next frame; its palette indices are `5A 5B 5C 5D 5E A0 A1 A2 A3 2E
2F`, which is exactly `FIRE1.SPR`'s index set (white `2F`, bright `2E`, the cream-to-tan ramp
`5A..5E`, `A0..A3`).  The same race run with and without the trigger held:

```
FUN_00035DF3  (the fire draw)    28 entries   vs   8
FUN_00019ACC  (the sprite square) 212 entries  vs 192
FUN_0003DB46  (the draw body)     124 entries  vs  24
FUN_0005C481  (the shot body)     153 entries  vs  30
```

one fire sprite per impact.  The record that carries the flash exists only inside the frame that draws
it: sampling the whole entity pool after every frame shows the hit's debris (`draw 0x1FB0C`) and no
sprite record at all, which is why a presenter that only reads the pool can never show it.

**What the port does** (`RaceProjectiles`): the flash is drawn where a shot record ends its flight -
the shot body frees the record on the frame it reports the hit (`0x5C599` -> `0x26D98`), so the record
that was live on the previous draw and is gone on this one stopped at the position it then had.  The
sprite is a camera-facing `FIRE<n>.SPR` square of side `2 * 0xA00 / 65536` world units (lifted to one
row of the original's view by the same floor as the other effects), and the frame index advances by
one per flash, as `0x35DF1` does.

**The duration is a presentation choice.**  The original paints the flash into exactly one 70 Hz frame
(14.3 ms) and never into a second one, which at a modern frame rate reads as a single flicker.  The
port draws the *same* picture (`FIRE<n>.SPR` chosen by the family's shared index, at the family's own
half-size) but keeps it on screen for a third of a second - `RaceProjectiles.DefaultFlashSeconds`,
overridable per instance (`flashSeconds`).  A flash is never dropped in the pass that created it, so
at any frame rate it is seen at least once (`RaceProjectiles.FlashExpired`).  Orientation, position,
size, frame order and the one-per-impact count are the original's; only the time it stays is the
port's.

**It is loaded before the first hit.**  The four pictures are decoded and the first two pooled
renderers are built on the race's first drawn frames, not inside the frame that reports a hit, so the
impact's own frame pays no sprite decode and no first use of the sprite shader.

**Still owed.**  The four frames' relative timing inside one burst is the family's own order, not a
measured per-impact schedule.  The flash position is the segment's second endpoint; the port fires it
where the shot record ends its flight (the frame after the last live draw), so the endpoint matches.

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
  (the steering axis, `FUN_00059904`/`FUN_00059A05`), so full deflection asks for `0x2000` = 45Â°;
* the **step** is `[0x51EBC] * (target - roll)`, and `[0x51EBC]` is `[0x12D70]`, the frame's delta scale
  (`FUN_000134bc`/`0x12F15`: `((delta>>2) << 16) / 1000`), with the emitter's `SAR 12` packing giving
  `4 * delta_ms / 1000` per frame - a first-order lag with **tau ~ 250 ms whatever the frame rate**;
* the stick itself ramps `4 * [0x12D70]` per frame (`FUN_00059A05`), so it is full after ~3 frames.

Measured on the machine with `SLIP_SIM_FRAME=1` and the left key held (one record per race frame,
`d` = 71-114 ms): roll `0, 5.1, 18.6, 29.2, 35.5, 39.3, 41.2, 42.9, 43.6, 44.1, 44.4 ... 45` degrees
over ~1.8 s, the steepest part ~100 Â°/s; the matrix's forward row and the direction at `+0x5A..+0x5E`
stay equal to within one unit throughout.  The port reads the matrix
([formats/records.md](./formats/records.md) `+0x48`) and turns the craft and the camera with
`Quaternion.LookRotation(forward row, up row)`, so the lean is the physics' own; measured in Play Mode
on the same race the presented view follows that curve and reaches 45Â° in ~1.5 s, about 1.3 original
frames behind the machine (the presentation's delay, Step 4).  A higher render rate only makes that
curve *smoother* - the original holds one frame for 71-114 ms - it cannot make the bank start or finish
earlier, because the value shown at any moment is the matrix the original's own camera would have read.
No model-space yaw is involved: the
assemblies' local `+Z` is the nose (the axis the entity matrix's third column maps the direction onto,
[formats/shp.md](./formats/shp.md) "The Unity side"), so a craft root's rotation is its whole attitude.
The earlier `ModelYawOffset` stand-in (direction to the `head` mount) is gone; with it the cockpit
camera pointed 180 degrees away from the direction the craft was flying in, which is how that
correction was caught.
| chase camera (mode 4) | implemented 2026-12-20 - `RaceCamera` keeps the per-player damped basis (`0x42DD8`/`0x42DEA`; `0x44DD2` activation copies the craft attitude, `0x44EEF`..`0x44F37` steps forward then right rows by the `(0x2000 * [0x12D70]) >> 14` angle budget, `0x23003` orthonormalises), turns it by the fixed `0xFC00` (-5.625 degree) down pitch (`0x22B40`), clamps `d = 0x5000 + speed>>4` by `TrackModel.ChaseClearance` (`0x34CED`) and places the camera `d/2` behind along the turned basis's `-forward` (`0x44E84`..`0x44EC2`).  The basis is sampled per original frame and blended over the same presented frame bracket as the craft (`RaceSession.PresentedFrameTimes`), so it does not jump when a new machine frame arrives.  There is no random shake in `0x44DFE`: the `0x2000` is the damping budget; the only random camera offsets are the viewport-centre jitter below (`0x42DBC`/`0x42DBE`).  The port reads the machine's jitter timers each frame and shifts the projection matrix in the original viewport's pixel units (§4) |
| finished-position camera (mode 2, `0x44CCC`) and its line | implemented 2026-12-18 — `RaceCamera` reads the machine's view index (`[0x42DAE]` player 1, `[0x42DB0]` player 2) once per original frame; while it is 2 the finished camera wins over the port's own keys: the station is `CameraFile.Nearest` of the presented craft's 16.16 position (from the track's own `.CAM` entry loaded beside `.TRD`/`.TRC` as `RaceSession.Cameras` — the original copies the same 720 bytes to `0x42E1C`, `docs/formats/cam.md`), the basis is `FUN_0002260A`'s (`dir`, horizontal right `(z, 0, −x)`, `dir × right`, and the `0x22690`/`0x226a4` constants straight up/down), and the player's craft is drawn (the station looks at it; the original draws every car through its assembly body). `RaceHud` hides the HUD text (`clock`, `bestLap`, `lap`, `speed`, rank sprite, `countdown`), keeps the console compositor's art, bars and gauges, and shows the scene-authored `Finished Position` TMP label on each canvas (`HUD`, `HUD 2`) at `y0 + 5` in TIME.FNT ink `0xFE`: `"Finished Position " + (rank & 0x7FFF)`. Per player in the split screen. Tests: `RaceFinishCameraTests` (EditMode), `RaceSceneFinishCameraPlayModeTests` (PlayMode: the original's finish block writes 2, the camera/line/HUD follow and the results screen appears after the 5 s run-out) |
| view keys F1..F5 (player 1) / F6..F10 (player 2) | implemented 2026-12-19 - the ten keys are actions of the input asset (`ViewCockpit`..`ViewExternal`, `P2ViewCockpit`..`P2ViewExternal`), delivered to the machine as taps (`slip_tap_key`, make at the next frame boundary and break one frame later) so the original selector `FUN_00043EA3`/`FUN_00044054` picks the row: the 4 <-> 8 toggle of F2, the activate routines and the `0x1770` name timer are the machine's.  `RaceCamera` reads `[0x42DAE]`/`[0x42DB0]` and `[0x42E04]`/`[0x42E06]` once per original frame |
| rear / TV / external / dropped cameras | implemented 2026-12-19 - Rear (5, `0x44F64`) = the cockpit eye turned 180 degrees about its up axis (the craft matrix with rows 0 and 2 negated), with the player's own craft not drawn (`0x26A75`, whose only callers are `0x44AF6` and `0x44F64`); TV (6, `0x45196`) = the `.CAM` station the machine chose, read from `[0x430F4]` (the cell test `FUN_00036669`, the line-of-sight callback `0x140B2` -> `FUN_00035642`, the previous-station fallback and the `0x430EC`/`0x430F0`/`0x45340` hysteresis are the machine's own; its `JETPASS1` station-change sound at `0x45276` therefore plays from the machine too).  The original keeps `[0x430F4]` for the whole machine, so in the split screen it holds the last TV caller (player 2 when both players are in TV view), and player 1 falls back to the nearest station.  The station aims at the craft with `0x2260A`'s basis; External (7, `0x44FB4`) = the craft position `[0x4515D]` plus the basis `[0x4516B]` applied to `(0, 0, -[0x4517D])`; Dropped (8, `0x45356`) = the chase camera's last position with the aim basis `[0x453A6]`.  Chase, External and Dropped blend between the last two original frames (`RaceSession.PresentedFrames`) |
| free-camera movement keys (mode 7, `FUN_00044FB4`) | implemented 2026-12-20 - numpad + / - (zoom `0x4517D` in and out, clamped `0x2250`..`0xBEA0`), Insert / Delete (turn the basis `0x4516B` about its up row, `0x22EB1`), Page Up / Down (pitch it, `0x22B40`) and left Shift (what the code calls the fine step: it selects the `0x400` angle step instead of `0x4000`) are actions of the input asset (`FreeZoomIn`..`FreeFast`).  `FUN_00020514` tests **bit 1** of the guest key table, so they are delivered as held keys (`OriginalMachine.HoldKey` -> `slip_hold_key`, make at the next frame boundary, break on release) and the machine's own `0x44FB4` does the zoom, the clearance clamp (`0x34CED` at `0x45001`..`0x45019`) and the basis turn |
| viewport rectangle, HUD anchors | implemented (Â§4) â€” the elements are **scene content**: they live on the `HUD` canvas in `20_Race.unity`, anchored to the screen's top-left (speed), top-right (rank, clock, lap, best lap) and bottom centre (console + bars), each text's `localScale.x` set to the original column aspect (5/6) so the glyphs keep the shape they had on the 4:3 screen; `RaceHud` only feeds them values (the view-name label, when the scene has none, is a runtime copy of the finished-position line) |
| clock, speed, lap number, rank, countdown, damage bars | implemented (Â§6) â€” the ink comes from the palette's system tail and is scaled six-bit â†’ eight-bit |
| turbo lamp, weapon name, READY/LOADING, weapon charge bar | implemented (Â§7) â€” the lamp's flags come from the entity's vehicle block, the names/READY/LOADING strings are read from the user's image (`0x5D612`, `0x5BF29`, `0x5C221`/`0x5C229`), and the bar is `FUN_0005733B`'s two three-row pieces |
| console sprites `CON<n>_TN1` / `CON<n>_BN1` / `CONS_EXT` | implemented (Â§5) |
| minimap | implemented (Â§13) â€” `RaceMinimap` reads the `.TRD` cell table and draws the outline, the finish square and one marker per racer into a 320x200 texture on the `HUD` canvas (transparent until a race starts, so the Editor shows the UI unobstructed); the projection, the per-track centre/distance and the marker shape are the original's, and `MinimapTests` projects the CAN centreline of a recorded frame onto the original's own ink (>= 90 % of it lands there).  Opponent markers come from the driver records' entity handles, not the `+0xA0` flag - that flag lives in the entity list the sim contract does not carry (Â§13.4).  Gated live by the General Track map setting (Â§14) |
| weapon sight (neutral `NSIGHT`, blinking `TSIGHT*` lock) | implemented (Â§7.3) - both sprites, the blit offsets, the turbo and `+0x2C` weapon gates and the blink; the lock follows the machine's own target word at entity `+0x7C`, so it shows exactly when the original's aim scan would hit something.  Drawn in the cockpit view only (`FUN_000522C0`'s one caller, `FUN_00044AF1`), so the chase / TV / external / rear views and the attract race draw neither sprite |
| the weapons' projectiles (a shot = record body `0x5C481`, drawn as a tracer) and its impact flash | implemented (§7.4, §7.6) - `RaceProjectiles` draws a **stripe of world geometry** per shot from the position its body stored last frame to its live position: red above and below a yellow core (both bytes of the ink word `0xFD00FE`), offset along `row0 = normalize(viewForward x dir)` by the original's fixed 16.16 half-widths `0xA0` and `0x3C` so it narrows with distance, two-sided and depth-tested by `Slipstream/Tracer`, so the track hides a shot behind it and a shot crossing the view is never edge-on; both ends are blended between the two original frames around the render moment (`RaceSession.PresentedFrames`, `FrameTimeline`), so the bolt slides at the render's frame rate instead of stepping at the machine's; the sim contract now carries 64 entity records so shots (and all 14 pickups) are in the state.  **The impact flashes the `Fire*.SPR` family** (`FUN_00035DF3`, the family's only consumer, half-size `0xA00`, frame index `0x35DF1`) at the point a shot record ends its flight, for a presentation duration of a third of a second and never dropped in the pass that created it (the original paints one 70 Hz frame).  Measured: `FUN_00035DF3` 28 vs 8 entries with and without the trigger, and the hit frame's blob in the machine's framebuffer carries `FIRE1.SPR`'s own palette indices. |
| the weapons' effects: the impact, the crash burst, debris and smoke | implemented (§7.5, §7.6) - `RaceEffects` draws the three primitives the draw body names: the `.SHP` debris fragments in the record's own attitude (**both** model draw bodies: `0x1FB0C` for debris and `0x5C316` for the weapon's own model, i.e. the `FRAG.SHP` impact - that one was missing until 2026-12-12), the camera-facing sprite square (smoke, `SPARK`/`SPLASH`, `EXPL*`), and the **two crossed camera-facing bars** the vanish bursts are (`0x28253`, turned positively about the camera's local +Z by the low word of `+0x30`, coloured by the high word); every picture is resolved through the machine's own resource table (`GameResourceTable`) because a handle is a load-order slot.  The impact's *flash* is the `Fire*.SPR` sprite §7.6 describes - identified as the head of the shot's own queued tracer segment (`0x3DB46`), drawn at its second endpoint.  Measured: a shot hit creates debris (`R*FRG5x.SHP`) plus the `FRAG.SHP` model, and the craft's own track impact bursts 32 `SPARK` (or `SPLASH` on `"WATE"`) + 32 smoke + 6 debris at `0x50A64`.  Every primitive is lifted to at least one row of the original's 320x200 view, otherwise Unity's rasteriser drops it entirely.  Measured live after the fix: 3..15 fragments, burst crosses, 6 smoke sprites each exactly one row across, and `FRAG.SHP presented=True` |
| the pickups: `BONUS*.SPR` billboards on the track table | implemented (Â§12) |
| the refuel tunnel's lightning | implemented (§19) — `TrackModel.RefuelSlot` (`FUN_0003d568`, the group-run slot whose first panel list names `REFUEL 3`) and `RaceRefuelEffect` (`FUN_0003d8c0`/`FUN_00035aae`/`FUN_0003db46`): eight bolts per craft in the slot from the `lasr`/`lasl` mounts, 14.8926 units long, clipped to the slot, eight zigzag quads each in the palette's `0x40..0x4F` inks, with a local copy of the `FUN_0003667b` LFSR.  The `0x40` half-width is floored to one original row and the quads keep the Tracer shader's depth test.  The slot's draw also pulses its light (`FUN_00039aca`'s LFSR draw when `[0x3d560]` is set) and overrides its panels' shade ramp to `0x40..0x4F` (`FUN_0001abd1(0x40, 0x4F)`); the split screen has its own `RaceRefuelEffect` on player 2's camera, isolated to that view's layer |
| rear-view mirror and weapons monitor box | implemented (§14) — `RaceMirror` renders the shared box's scene into a `RenderTexture`: the main view's eye turned 180° about its up axis for Rear Monitor, or the active player-fired monitored shot's own pose and `TIME.FNT` weapon name for Weapons Monitor.  The scene carries the box, its one-pixel frame and the centred label at (210,99)-(301,147) anchored bottom-right; both General options gate it live |
| view mask, underwater far clip and fog | implemented (§17) — `RaceAtmosphere` follows the current box layer mask, fills the underwater background with the `UnderSea` palette colour, applies the 14.89-unit far clip and the decoded fog curve per panel/face in `PaletteLit`/`PaletteTexturedLit`, and toggles scenery by its mask bit |
| virtual render resolution (`RaceResolutionRenderer`) | implemented — the Configuration screen's Detail/Resolution setting leaves the 3D cameras on the display at High, or renders them into a `RenderTexture` 480 px (Medium) / 240 px (Low) high with the display's aspect ratio (or 4:3 when Detail/Aspect Ratio is `4:3`) and shows it on a presenter canvas behind the HUD.  Detail/Aspect Ratio `4:3` fits the race into a centred 4:3 rectangle: black bars cover the outside and the original's four black columns on each side (leaving the 312-column viewport 4..315, exactly the console's width), the camera viewports are inset and each HUD canvas's corner-anchored elements are laid out inside a `RaceAspectFrame` of that rectangle; `Wide` keeps the previous Hor+ layout.  The display resolution, the HUD's own resolution and `RaceMirror`'s own texture are unchanged; the split-screen camera rectangles split the same virtual frame |
| split-screen two players (`[0x543F4] = 1`) | implemented 2026-12-18 — §8.1 below; player 2's view keys (F6..F10) and index `0x42DB0` are read; the split-screen frame art is deliberately not drawn (removed 2026-12-22), and player 2's camera carries its own `RaceRefuelEffect` |
| no-text-HUD flag (`0x43233` bit 0) | read by `RaceSession.NoHud`; `RaceHud` hides the text HUD, bars, weapon display and turbo lamp while keeping the console art, view name and comment.  The race loop clears the bit (0x58947), so the attract race shows the full HUD; the preview sets it |

**Still owed by the port (inventory 2026-12-21).**

* the **race music 10-second theme jump** (`FUN_00051F85`, `0x59366`;
  [formats/hmp.md](./formats/hmp.md));
* the **unverified sound triggers** and the open voice rules ([race-sounds.md](./race-sounds.md)
  section 7).

### 8.1 The split screen (two players)

The original is told it is two players by one word: `[0x543F4] = 1` (and `[0x54402] = 1`, written
by the LNK1 row).  Everything else follows from it in the game's own code, and so it does here:

* **the machine** - the race is the single-race fixture rebuilt into the two-player race
  (`docs/formats/race-config.md`, "Two players"): record 0 is player 1 (`+0x02` = 0), record 1 is
  player 2 (`+0x02` = 1), `[0x543F8]`/`[0x543FA]` the two vehicles, `[0x54440]`/`[0x54444]` the
  field (2 or 10), the eight AI records renumbered with the remaining vehicles.  Both players'
  controls are live: `FUN_00059869` reads the second binding record (`0x492CA`: O/P, Q/A, M, X, Z)
  into `[0x5442C..0x54430]` because `[0x543DF]` names record 1;
* **the two views** (§4) - the original insets them into `FUN_00044812`'s rectangles (columns
  4..0x13B, rows 0..0x57 for player 1 and 0x65..0xBB for player 2) and leaves the rows 0x58..0x64
  between them and the 4 columns at each side at palette index 0 (measured in the machine's own
  framebuffer); the port's two `RaceCamera`s fill the screen instead - player 1's `Camera.rect` is
  the upper half, player 2's the lower half, full width - so nothing is left uncovered.  The HUD
  keeps the original's rows, so each console art block sits at the bottom of its half.  The scene's
  `DummyCamera` (`cullingMask` 0) stays as the background clear and renders at depth -100, before
  the race cameras: at their own depth 0 it sorted after them and its clear painted the track out
  of both views.  Each camera reads its own player's craft through
  `RaceSession.PlayerWorld/PlayerRotation/PlayerForward/CockpitAnchor`
  (record `+0x02` = 0 or 1).  The 3D scene is shared: `RaceAtmosphere` keeps the two views'
  visibility masks and activates scenery for their union, and re-points `_SlipPanelData`/the
  underwater globals at its own view before that view renders (`OnCameraPreRender`);
* **the doubled HUD** (§5, §6, §7) - `20_Race.unity` holds a second canvas (`HUD 2`, inactive)
  with its own `RaceHud` and `RaceSight` (`player = 2`).  `RaceHud.ApplySplitLayout` moves each
  player's HUD to its viewport's rows and to the two-player console: `CONS_TH<player>` (312x8)
  over `CONS_BH<player>` (312x12) 20 rows tall, `TURBO_H` (25x5) at y1+1, the damage bars on
  y1+9..y1+11, the weapon name at y1+1 and (plain weapons only - the `EDX != 0` branch of
  `FUN_0005C12D` at `0x5C171` prints no READY line in two players) the charge bar on
  y1+2..y1+4.  `RaceSight` reads the owner's record for the weapon id and maps its camera-local
  viewport point through the camera's rect (a split view is a sub-rectangle);
* **what the two-player loop leaves out** (`0x58B32` jumps straight to the console compositor) -
  the track map, the rear-view key / weapons monitor and the opponent comments are disabled in a
  split race (`RaceMinimap`, `RaceMirror`, `RaceComments` each check `RaceSession.IsSplitScreen`).

Two properties of the shipped two-player art that a reader will notice on screen, both from the
data rather than from the port: the `CONS_TH<n>`/`CONS_BH<n>` bitmaps are stored **mirror-imaged**
(the labels read backwards; `FUN_000328E8` is a plain row copy, so the original shows them so),
and the weapon name (`y1+1`, six rows) overlaps the charge bar (`y1+2..y1+4`) - the original blits
the bar first and the name after (`0x5C1A5`, `0x5C1AB`), so the console's children are ordered the
same way in `20_Race.unity` and the name draws on top.

The split-screen frame art is deliberately not drawn (the scene-authored black bars/divider were
removed again on 2026-12-22 because they looked bad), and player 2's camera carries its own
`RaceRefuelEffect`.  Player 2's view keys (F6..F10) are actions of the input asset delivered to
the machine.  The "who has finished" camera handover is implemented (§3 row 2, §8): each player's
`RaceCamera` reads its own view index word (`0x42DAE` / `0x42DB0`) and, while it is 2, shows the
finished-position camera; that player's `RaceHud` hides its HUD text and shows its own
`Finished Position` line, with the viewports unchanged.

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

**The second list is the scenery.**  The one slot draw `FUN_00039a6e` walks *two* panel lists per box:
the first (`box+0x04`) with `FUN_0003948c` and its `flags & 0x05` gate, then - when `word[box+0x06]`
is not zero - the second with `FUN_0003872c`, whose gate is `flags & 0x15` (the same test with bit 4
added).  Nothing about the panels differs; what differs is what they are.  On NEWYORK the first lists
hold the road, the walls, the 0x8F cells and the `Refuel` signs, and the second lists hold the whole
city: `Tower 1A`..`Tower 13B` (33 panels), `SkyLine 1`..`5` (33, `nysla2.spr` .. `nysle3.spr`), the
river `Water` (34 wide panels of `nyriv3.spr` - the ground the track runs over), the two bridge decks
(`Bridge1`/`Bridge2`) and the spectator stands (`Cage Inside`/`Cage Outside`).  The slots those boxes
belong to are named by the .TRD's scenery groups, not by the driving graph: 205 slots on NEWYORK
against the graph's 49 ([track.md](./formats/track.md), "the scenery a group draws";
[trc-geometry.md](./formats/trc-geometry.md), "the second panel list").  `TrackMeshBuilder.IsDrawn`
takes a `scenery` flag for the second gate and the builder emits both lists for every slot, list A
first - which is the original's paint order.

**The third thing a group draws is a `.SHP` object.**  NEWYORK's river has three `nyboat1.shp` on it
and the Statue of Liberty (`libertx.shp`) stands on its island; the other tracks add LONDON's towers and
dome, CHICAGO's bridge, HAWAII's ships and palm billboards and EGYPT's sphinx (76 objects in all).
`FUN_00037931` draws each through the crafts' own shape drawer - the same `.SHP` mesh, the same
name-resolved `.MAT` materials (`CROWD` -> `gscrowd.spr`, `TOP` -> `cantop.spr`), the shape's own scale
exponent - at the record's anchor, lift and 3x3 ([track.md](./formats/track.md), "the scenery objects").
The port places them as children of the track's object (`TrackSceneryObjectBuilder`).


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

**NEWYORK's list (transcribed).**  Its init routine `0x43AAA` loads `NYSUNS.spr` into handle 0
(`0x43AAB`, stored at `0x43A2C`) and the fourteen `NYCL**.spr` skyline pictures into handles 1..14
(`0x43ABE`: wildcard loader with count 0xE and first index 1, into `0x43A2E`), then calls
`FUN_0001298E` with speed 0, the table at `0x43A4A` and the static list at `0x43AA8` (a zero word).
The table is two lists back to back (`0x12A6A` walks the first, then reads the count that follows):

| layer | list | records | picture |
|---|---|---|---|
| near (`[0x12950]`) | `0x43A4C` | 14 | `NYCL08, 01, 02, 03, 04, 05, 06, 07, 09, 10, 11, 12, 13, 14` |
| far (`[0x12952]`) | `0x43AA0` | 1 | `NYSUNS` at azimuth `0x5000`, elevation 0 (on the horizon) |
| static (`[0x12954]`) | `0x43AA8` | 0 | - |

The near records' angles (azimuth, elevation):

| # | picture | azimuth | elevation | # | picture | azimuth | elevation |
|---|---|---|---|---|---|---|---|
| 0 | `NYCL08` | `0xEB12` | `0x0100` | 7 | `NYCL07` | `0xDC45` | `0x0670` |
| 1 | `NYCL01` | `0x7C00` | `0x0A30` | 8 | `NYCL09` | `0xFCFF` | `0x00D0` |
| 2 | `NYCL02` | `0x8D00` | `0x0178` | 9 | `NYCL10` | `0x0C22` | `0x0800` |
| 3 | `NYCL03` | `0x9B23` | `0x0500` | 10 | `NYCL11` | `0x1C56` | `0x0689` |
| 4 | `NYCL04` | `0xAA45` | `0x0780` | 11 | `NYCL12` | `0x2023` | `0x0130` |
| 5 | `NYCL05` | `0xBB12` | `0x0312` | 12 | `NYCL13` | `0x8200` | `0x0C00` |
| 6 | `NYCL06` | `0xCA12` | `0x0300` | 13 | `NYCL14` | `0x9700` | `0x0B00` |

The fourteen pictures are 45..111 px wide and 11..19 px tall (the distant skyline ring), the sun
497x70; all are opaque rectangles whose background is palette index `0xB8` = 184, NEWYORK.MAT's flat
"Sky" record.  The far list drifts with `[0x1295C]` (an eighth of the near step), the near list with
`[0x12958]`; `0x12BB6` paints the far list first, then the static one (`0x12CE6`), then the near list.

**HAWAII's list (transcribed).**  Its init routine is `0x4345A`: it loads `hawcld*A.spr` (count 2) into
handles 0..1 at `0x433C6`, the seven `hawcld*B.spr` (count 7) into handles 2..8 at `0x433CA`, and the
eight `hawcld*C.spr` (count 8) into handles 9..16 at `0x433D8`, then calls `FUN_0001298E` with speed
`0x80`, the table at `0x433E8` and the empty static list at `0x43458`.  The near list at `0x433EA` has
three records; the far list at `0x433FC` has fifteen (the seven B clouds on the horizon `0x0200` at
`0x2000` steps, then the eight C clouds at `0x0680..0x0740`).  The HAWCLD pictures carry transparent
index 0, so they are cut-outs rather than opaque sky-coloured rectangles; there is no sky-index key.

| layer | # | picture | azimuth | elevation |
|---|---|---|---|---|
| near | 0 | `HAWCLD1A` | `0x0000` | `0x0D00` |
| near | 1 | `HAWCLD2A` | `0x3000` | `0x0D00` |
| near | 2 | `HAWCLD1A` | `0x8000` | `0x0A00` |
| far | 0..6 | `HAWCLD1B`..`HAWCLD7B` | `0x0000, 0x2000, ..., 0xC000` | `0x0200` |
| far | 7..14 | `HAWCLD1C,2C,3C,4C,5C,6C,7C,8C` | `0x1000, 0x3000, 0x5000, 0x7000, 0x9000, 0xB000, 0xD000, 0xF000` | `0x0700, 0x0720, 0x0740, 0x0700, 0x0720, 0x0740, 0x0680, 0x06B0` |

**What the Unity port implements.**  `TrackSky` transcribes CAN's, HAWAII's and NEWYORK's tables (the
near list, `FarCells` and `StaticCells`) and the drift rule; `RaceSession.Step` advances the
accumulators with the frame's `DeltaScale`; `RaceClouds` puts each picture on a dome at the record's
direction and turns it by its layer's whole-part angle (near `SkyNearAngle`, far `SkyFarAngle`, static
none), in `0x12BB6`'s order (far, static, near).  The pictures are drawn at the pixel size the race
screen gives them (a
pixel subtends `R/256`) and with the blit rectangle's bottom-centre on the projected point, exactly as
`0x1A421` builds it, so their angular size and anchor are the original's; the port's field of view is
its own (Tier B), so the composition on screen differs.

**The pictures bank with the horizon.**  A billboard is *not* screen-aligned: the sky callback builds a
2x2 rotation out of the camera matrix and `0x1A421`'s corner transform applies it, so the picture's up
is the world's up seen on screen and a rolled camera tilts the sunset and the clouds with the ramp
bands behind them.  EDI is the camera matrix (nine 2.14 words: `+0x0E` is its `[2][1]`, the view's own
elevation, which the same routine compares with `0xD000` at `0x1d2f9`), so its `[0][1]`/`[1][1]` are the
y components of the camera's right and up rows - the world's up axis measured in the screen's own x/y.

``` 
0001d2ff  MOV AX,[EDI+2]  /  MOV BX,[EDI+8]   ; right.y and up.y of the camera matrix
0001d307  CALL 0x22826                        ;   normalised: nx = sin(roll), ny = cos(roll) (2.14)
0001d30c  NEG AX  /  MOV [0x18874],AX         ; m0 = -nx
0001d315  MOV [0x18876],BX                    ; m1 =  ny
0001d31c  NEG AX  /  SAR AX,1  /  SAR BX,1    ; m2 =  ny / 2,  m3 = nx / 2   (the 0x1A600 halves)
0001d325  MOV [0x18878],BX  /  MOV [0x1887a],AX
0001a600  x' = A.x + (-nx*y >> 14) + (ny/2*x >> 13)   ; = A + (x cos - y sin, x sin + y cos)
0001a650  y' = A.y + ( ny*y >> 14) + (nx/2*x >> 13)   ;   with cos = ny, sin = nx
```

`FUN_0001a600` is the transform of every corner of the blit rectangle `(-w/2,-h)..(w/2,0)` about the
projected anchor `A`, so the picture is a rectangle rotated by the roll; the same `(cos, sin)` pair
drives `FUN_0001d3b6`'s band geometry (`0x1d899`), which is why the measured bands cross the screen at
the camera's roll angle.  In Unity terms the picture faces the eye with the world's up as its up -
`RaceClouds.BillboardRotation` - and its centre offset (`+up * height/2`) is taken along the picture's
own up, so the rotated rect still has its bottom-centre on the projected point.  A screen-aligned
sprite (the camera's rotation) stays level on a banked camera and was the port's divergence.
`SkyTests.TheSkyPicturesBankWithTheHorizon` holds it.

A Unity camera has a real depth buffer, so a cloud behind a mountain is hidden here although the
original paints it over.  The one presentation choice inside the picture: the original's rectangle is
opaque and its background (`0x90` on CAN, `0xB8` on NEWYORK) is the sky's own last band (section 11),
which the port paints too, so `SpriteTexture.Build(..., backgroundIndex)` keys that index out and the
pictures read over the lighter bands as well.  The cloud shape itself is unchanged.

## 11. The sky fill (the ramp behind the billboards)

The sky the clouds sit in is **not a texture either**: the same draw callback that paints the
billboards first fills the sky with a gradient of the track palette in bands parallel to the horizon.

**The call.**  CAN's callback `0x43321` sets up one fill and calls the generic gradient routine:

```
00043321  PUSHAD
00043322  XOR SI,SI              ; the billboard list the callback draws as well (0 = the near layer)
00043325  CALL 0x271B0            ; the camera matrix and the eye it stands on
0004332a  CALL 0x2723A
0004332f  SUB EBX,0x1DC900       ; the eye's height over the track's ground plane
00043335  MOV EAX,0x3120388       ; the fixed-point scale of the horizon line's anchor
0004333a  MOV EBP,0x600           ; the shade the band geometry is scaled by
0004333f  MOV CX,[0x42C9C]        ; the material record "Sky", looked up by name in the track's .MAT
00043346  MOV DL,0x10            ; 16 levels
00043348  MOV DH,0x1             ; one layer
0004334a  MOV SI,[0x42C9A]        ; the material record "Ground"
00043351  CALL 0x1A40F           ; FUN_0001D242 -> FUN_0001D6F7, then FUN_0001D3B6's band fills
00043356  PUSH EAX / CALL 0x49EE2 / JZ 0x43366 / CALL 0x12BB6   ; then the billboards (section 10)
```

`FUN_0001D242` reads the record's two indices (`+0x10` base, `+0x14` top), and `FUN_0001D6F7` builds
the level table; `FUN_0001D665` computes the horizon line each band is offset from, `FUN_0001D3B6`'s
loop fills one band per level along it, and `FUN_0001D3F8` - with `DH = 1` it takes its single-layer
path at `0x1D524` - fills the sky above the last band with the record's base index.

**The record and the ramp.**  The runtime entry built from `CAN.MAT`'s 29th record, `Sky`, holds
`+0x10 = 144` and `+0x14 = 159` (the source record's `+0x10` and `+0x11` after the loader's clamp,
mat.md).  Those are not two colours, they are the two ends of the palette's own 16-entry day-sky ramp -
`CAN.PAL` entries `0x90..0x9F`, `(23,30,56)` at `0x90` to `(38,45,63)` at `0x9F` (6-bit DAC values),
and `0xA0` starts a brown ramp, so the record's two indices span exactly that ramp:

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
`0x90`.  That is also why CAN's cloud rectangles' background works: every one of their elevations is
above 8.76 degrees (section 10), so their `0x90` background is the exact colour the sky already is
there.

**The ten tracks.**  Every track's draw callback is this same fill with its own material record and its
own `EBP`; they are the table at `0x42C18`, indexed by the game's track id - 1 (the same index `0x43B6B`
uses to pick the `.CAM` name out of `0x430F8`) and stored in `[0x42C40]`.  The race view hands the slot
down the draw - `0x4491E`/`0x449AB`/`0x44A92` load it into `EDI` for `FUN_00034187`, `FUN_00034200`
holds it at `[0x34420]`, `FUN_0003924F` at `[0x33D2C]`, and `FUN_0003AB49` calls it at `0x3AB34` as the
background pass - and `FUN_00043DE3` calls it directly at `0x43E77` beside the HUD resources.  The
initialiser table at `0x42C44` and the teardown at `0x42C6C` sit beside it (`0x42C98` is a bare `RET`,
which both of them use where a track has nothing to set up or free).

| game id | track | draw callback | `EBP` | `V_15` | `.MAT` `Sky` record | index at the horizon / above the ramp |
|---|---|---|---|---|---|---|
| 1 | CHICAGO | `0x43368` | `0x600` | 39 px | 65 | `0x9F` / `0x90` |
| 2 | HAWAII | `0x434D8` | `0x1800` | 158 px | 25 | `0x9F` / `0x90` |
| 3 | TOKYO | `0x43698` | - | - | - | - (index 1, flat) |
| 4 | NORWAY | `0x437F2` | `0xC00` | 79 px | 31 | `0x9F` / `0x90` |
| 5 | CAVE | `0x43368` | `0x600` | 39 px | 36 | `0x9F` / `0x90` |
| 6 | CAN | `0x43321` | `0x600` | 39 px | 29 | `0x9F` / `0x90` |
| 7 | AMAZON | `0x439CD` | `0x1200` | 118 px | 26 | `0x9F` / `0x90` |
| 8 | LONDON | `0x43652` | `0x1200` | 118 px | 105 | `0x9F` / `0x90` |
| 9 | EGYPT | `0x436AA` | `0x600` | 39 px | 19 | `0x9F` / `0x90` |
| 10 | NEWYORK | `0x43B0A` | `0x1200` | 118 px | 63 | `0xB8` / `0xB8` |

CHICAGO and CAVE share one callback, and both of them - like TOKYO - have no cloud list (their init
slots are the `0x42C98` stub, section 10).  The record is found by *name*: `FUN_0001A024` walks the
loaded material table for `"Sky"` and hands the index back in `DX` (`0x43BC3` stores it to
`[0x42C9C]`), which is why the record number differs per track.  Its `+0x10` is the base and its
runtime `+0x14` is the top (`R + clamp(G - R, 0..0x70)` rounded for the record's shift, mat.md); the
second name the callback looks up, `"Ground"` (`0x43BD6`, `[0x42C9A]`), is the material of the fill's
own ground plane, not of the sky.

The four shades put the last band at `V_15 = 0x100 * 2 * EBP / 0x4000 * tan^2(42.1875 deg)`, so the
ramp reaches 8.76 degrees above the horizon on CAN (39 px), 17.12 on NORWAY (79 px), 24.80 on AMAZON
and LONDON (118 px) and 31.64 on HAWAII (158 px) - HAWAII's ramp is the whole upper sky, CAN's the thin
rim the measurement above pinned.  The palette entries are per track as well: EGYPT's horizon is the
grey `(45,45,45)` of its dusty sky, NORWAY's the pale `(62,61,62)`, HAWAII's the cyan `(51,62,63)`,
CHICAGO's the green-blue `(49,59,63)`, AMAZON's `(53,60,63)`, LONDON's `(58,63,63)`, CAVE's
`(44,50,63)` and CAN's `(38,45,63)` (6-bit DAC, at `+0x14` = `0x9F`), all of them walking down to
`+0x10` = `0x90`.  NEWYORK's `Sky` record has `R == G == 184`, so every one of its sixteen levels is
palette index `0xB8` - the ramp path with a flat answer, a `(6,11,16)` night sky.

**TOKYO has no ramp at all.**  Its callback is the one entry of the table that never calls `0x1A40F`:

```
00043698  PUSHAD
00043699  CALL 0x18BAD          ; the view globals: the clip/viewport rectangle
0004369e  MOV EBP,0x1           ; the palette index
000436a3  CALL 0x2CC14          ; FUN_0002CC14's rectangle fill, one span (FUN_0002D594) per row
000436a8  POPAD
000436a9  RET
```

`FUN_0002CC14` takes the rect from `[0x18154]`/`[0x1815C]` and `[0x18158]`/`[0x18160]` (the values
`FUN_00018BD1` copies from the current clip rectangle), clips it to the screen bounds at `0x2B29C..`
and fills it with `EBP`: Tokyo's whole sky is palette entry 1 of `TOKYO.PAL`, `(1,2,3)` - a black
night sky, painted in the viewport and then covered by the track.  The `Sky` record TOKYO.MAT holds
(record 39, `(48,48,0)`) is never read.

**Below the horizon: the ground plane.**  The fill is *two* fills split at the horizon line.  Above it
`FUN_0001D3B6` paints the ramp bands; below it `FUN_0001D3F8` builds a quad from the anchor line
(`FUN_0001D665`) and fills it with `FUN_0001D584`/`FUN_0001D614`'s colour: the record the callback
looked up by the name **"Ground"** (`0x43BD6`, `[0x42C9A]`, uppercased like every lookup), its runtime
`+0x10`/`+0x14` ramp walked by the mode's shade (`[0x1825C] = 0x1000`).  Every track's `Ground` record
has `base == top` after the loader's shift (LONDON's 16..19 with shift 2 is 16 too), so the ground is
one palette index per track: CHICAGO 124, HAWAII 169, NORWAY 159, CAVE 190, CAN 159, AMAZON 177,
LONDON 16, EGYPT 189, NEWYORK 175.  When the horizon is above the screen the whole viewport is sky
(`FUN_0001D998`, the `Sky` base), when it is below the viewport it is all ground (`FUN_0001D966`, this
index) - the same threshold the bands use.

**What the Unity port implements.**  `SkyRamp` transcribes, for all ten tracks, the record's indices,
the level count, the shade, the `V_k` / `tan(elevation_k)` table, the colour walk and the Ground
record's index (`SkyRamp.GroundIndex`), and
[Rendering/Resources/PaletteSky.shader](../Slipstream%205000/Assets/Scripts/Game/Rendering/Resources/PaletteSky.shader)
is the same rule in a skybox: it takes the world elevation of each pixel's ray, finds its level and
reads that palette index out of the track's own 256x1 LUT; below the horizon it reads `_GroundIndex`.
`RaceSky` builds the LUT and the material from the track palette once `RaceSession` has loaded the
track (the palette is content, so it cannot be a scene asset) and hands it to `RenderSettings`.  Tokyo
is the single-level case - `SkyRamp.Tokyo` has `Levels = 1` and the one index, and the shader paints a
flat colour for it.  Verified in Play Mode: with the camera level the first level boundary lands one
pixel above the screen's centre line and the last one 82 px above it in a 790-line Game view - the
analytic positions for 68 degrees' field of view - and with the camera rolled 28 degrees the bands roll
with the world horizon.  The race scene no longer carries a `Skybox/Procedural` sky; a Tier B sky is
the wrong colour depth behind these pictures.
`SkyTests.TheRampsAreTheSkyRecordsOfTheTracksMaterials` reads all ten tracks' `.MAT`/`.PAL` out of the
archive and holds every transcribed pair and palette against them, so a wrong record number or a wrong
shade fails a test instead of the picture.

Still open: the exact anchor `FUN_0001D665` builds from the camera matrix (the measured line is within
five pixels of the principal point, which is where a pinhole camera's horizon is, so the port uses the
true horizon), and the error-diffused rasterisation of the ground quad (the original's 8-bit filler
dithers the flat fill; the port paints the flat index at its own resolution).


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
| `+0x64` | the lifetime: `-1` from the loader, `0x3A98` for the one the drone's hit branch (`0x4A3FD`, handler body `0x4A3B2`) spawns |

The per-frame body `0x42BD5` takes message `0x104` (tick), subtracts `FUN_00012F03` from `+0x64` and
frees the record when it goes negative (`-1` = never); message `0x106` frees it outright.

**The picture.**  The scene's draw pass (`0x46CE7`, inside the track render callback, `FUN_00026BA1`)
calls every live record's `+0x3C`.  `0x42B99` projects the position with `FUN_0002701E` (the
camera-space transform, cached at `+0x20..+0x28`), reads the half-size with `FUN_00027273` (`+0x34`)
and the picture with `FUN_00027266` (`+0x30`), then calls `FUN_00019ACC(x, y, z, r, picture)`.  That
routine culls by `z Â± r` against the near/far bounds, builds a **camera-space square at Â±r** around the
point and stretches the whole picture into it - the four-corner path's uv table is
`(0,0x4000) (0,0) (0x4000,0) (0x4000,0x4000)` over `(xÂ±r, yÂ±r)`, i.e. the whole image upright, and the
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

## 13. The minimap (`FUN_0003AF50`)

The minimap is drawn once per frame by `FUN_0003AF50`, called from the race loop at `0x58B9B`
(`FUN_000586F2`), after the view routine and before the overlay text:

```
0x58B5B  EAX = [0x543FC]                        ; the track id
0x58B62  EBP = [0x55680 + id*4]                ; the map's centre *pixel* (x | y<<16)
0x58B69  EAX = [0x556A8 + id*4]                ; the map's *distance* (16.16, see below)
0x58B70  SI  = [0x543DD]                       ; player 1's record handle
0x58B77  BX  = [0x543DF]                       ; player 2's record handle (or 0)
0x58B8E  CL  = 0xFC   CH = 0xFF                ; the outline ink, the finish-line ink
0x58B92  DX  = 0xFB                            ; the opponents' ink
0x58B96  EDI = 0x00FF00FE                      ; player 1's ink 0xFE, player 2's 0xFF
0x58B9B  CALL 0x0003AF50
```

### 13.1 The per-track tables

Both are read with the **track id** (`[0x543FC]`, 0..9):

| id | 0 | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 |
|---|---|---|---|---|---|---|---|---|---|---|
| `0x55680` (centre pixel) | (0,0) | (70,50) | (70,56) | (70,56) | (70,58) | (70,60) | (70,56) | (70,56) | (70,56) | (70,56) |
| `0x556A8` (distance, 16.16) | 56.0 | 352 | 352 | 352 | 352 | 384 | 352 | 352 | 448 | 368 |

The centre word is `x | y<<16` (low half = x).  Id 0 is a sentinel: both are effectively unset, and
the port treats it as "no minimap" - a real race never has it.

### 13.2 The setup

```
FUN_00018AE5(0)                ; clear [0x180C8] bit 2 - the library's 3D point transform off
FUN_0002723A(SI)               ; EDI = 0x27254 = the craft's rotation matrix (18 bytes)
FUN_000231F4                   ; keep the yaw of its forward axis
FUN_00022BD9                   ; rebuild a pure yaw matrix
FUN_00022B40(-0x4000)          ; rotate it -90 degrees
FUN_00023003                   ; orthonormalise
FUN_00018B71(...)              ; the viewport keeps the 3D view's rect, its *centre* := 0x55680[id]
FUN_0002CA61(...)              ; the clip rect := the same rect
FUN_000228A0                   ; copy the matrix to 0x3B290 (9 words, 0x4000 = 1.0)
EBP = -distance; FUN_00021BF4  ; scale the matrix's third row by -distance
EAX/EBX/ECX = FUN_000271B0(SI) + that vector    ; = the craft's position + distance * up
[0x3B284/288/28C] = it         ; the map's centre in world space
FUN_000270ED                   ; move the camera there
FUN_0001AB12(distance)         ; the projection distance -> [0x1810C] = distance / 0x100
FUN_00018C12(1)                ; (the "flat" graphics mode)
```

So the map is a **top-down view from `distance` units above the craft**, drawn through the same 2D
library the rest of the screen uses.  Measured on a CAN race frame: the centre was
`(68.135, 368.9, 62.277)` while the craft sat at `(68.135, 16.68, 62.277)` - the +352 is exactly
`0x556A8[6]`.

### 13.3 The projection (`FUN_0003B3D1`, hook `0x1CB72`)

`FUN_0003B3D1(x, y, z)` (world 16.16) returns three values: two map coordinates and a depth.

```
dx = x - centre.x ; dy = y - centre.y ; dz = z - centre.z
X  = (m0*dx + m2*dz) >> 14          ; m0 = word[0x3B290], m2 = word[0x3B294]
Y  = (m3*dx + m5*dz) >> 14          ; m3 = word[0x3B296], m5 = word[0x3B29A]
depth = -dy
```

`(m0, m2, m3, m5)` is the craft's yaw matrix (`0x4000` = 1.0), i.e. `(cos, sin, -sin, cos)` - the map
rotates with the craft's heading, as the picture suggests.  The screen position comes from the
library's projection hook `0x1CB72`, which adds the viewport centre and divides by the depth:

```
screenX = centreX + (X * zoom) / depth
screenY = centreY - (Y * zoom) / depth          ; the only negation in the chain
```

`zoom = [0x18108] = clamp([0x18100] * [0x18104] >> 16, 0x40, 0x4000)`, which is **256** in a race
(`[0x18100] = 0x10000`, `[0x18104] = 0x100`, measured).  So one world unit is
`256 / depth â‰ˆ 256/352 = 0.727` pixels for CAN.

**Verified against the original's own framebuffer**: the .TRD centreline projected with the above
lands on the outline's ink for **1310 of 1413 samples (93 %)** on the frame at poll 37 661 579 - the
remaining 7 % are the 1-pixel rounding along the line ends (`build32/fit-minimap.ps1`, dumps
`build32/frame-m37.bin` + `build32/track-arr.bin`).

### 13.4 What is drawn

* **The track outline** - the record ("cell") table that the .TRD *loader* appends to the array:
  `[0x33D40] + word[array+8]` is a `u16` count followed by `count` records of **0x32** bytes
  (79 records on CAN).  Per record: `+0x00` the next record's offset, `+0x04` a branch record's
  offset (0 = none), `+0x0C/+0x10/+0x14` the record's origin x/y/z as 16.16.  A **line** is drawn
  from the record's own origin to the origin of the record named at `+0x00`, and, when `+0x04` is
  not zero, a second line to that one - ink `0xFC`.  A segment is skipped when the library's
  clip test (`FUN_000198DE`, EBP = 2 points) rejects it.  The offsets are relative to `[0x33D40]`
  and they point *into the same table*, so the table is the track's centreline as a linked chain.
* **The finish line** - one **3x3 filled square**, ink `0xFF`: the slot `word[header+6]` (the last
  slot) has a cell offset at `+0x1E`; the square is centred on that cell's origin
  (`FUN_0002CC14` from `x-1..x+1`, `y-1..y+1`).
* **The craft markers** - `FUN_0003B2B6(handle, ink)`: project the entity's position
  (`FUN_000271B0`), skip it when the depth is negative or the clip test fails, then draw a **5x5**
  marker at the projected pixel: the four edge lines at `x-2`, `x+2`, `y-2`, `y+2` and the four
  corners of the inner 3x3 in **black** (0), the inner 3x3 filled in the ink, and the inner 3x3's
  four corners black again - on screen that is a plus of five ink pixels inside a black ring.
* **Who gets a marker**: every entity in the entity list (`[0x33DEC]`, links at `+0xA4`) whose
  dword `+0xA0` has **bit 2** set, except the two handles passed in (`SI`, `BX` - the players'
  own records); then player 2 (`BX`, ink `0xFF`) and player 1 (`SI`, ink `0xFE`).  Every other
  entity uses `DX = 0xFB`.

  The port takes that set from the data it has: **every driver record's craft** (`+0x1A`, the entity
  handle), minus the player's own - the list's bit-2 records *are* the drivers' crafts, and bonuses
  fail the bit.  Why not the flag itself: the flag lives in the entity *list* at `0x33DEC`, which the
  sim contract does not carry (the contract's 20-record array is the pool at `0x26628`, where the same
  offset means something else - it reads 0 for every opponent).  The list node's flags are written by
  the allocator `FUN_000348D0` from `[0x34A5C]`, and the race's spawns pass `0x2`/`0x41`
  (`0x3C843`, `0x4A365`, `0x59456`), so a port that wants the flag must model the list first.
  Verified on screen: a Single Race shows the three nearest opponents as `0xFB` (dark grey, the system
  tail's `0x20` entry) plus the player's yellow and the white finish square.

The port draws it in `RaceMinimap` (docs/race-screen.md 8): `RaceSlotGraph.Cells` carries the centreline
(the table below is parsed from the `.TRD` the store hands over, and `MinimapTests` pins CAN's 79
records and the first two origins), `RaceMinimap.MapProjection` is the projection above, the drawing
primitives are `FUN_0002CDBE`/`FUN_0002CC14`'s 1-pixel line, filled rect and pixel, and the router
turns the buffer into a 320x200 texture on the scene's `HUD` canvas, flipped once on upload because a
texture's first row is its bottom one.  The parity evidence is the third test: the recorded frame's
centreline projected with that frame's own pose lands on the original's outline ink for over 90 % of
its pixels.  The race loop's own gate at `0x58B52` (`FUN_00049E78` -> `[0x492FE]`) is wired to the
General configuration's Track map option: `RaceMinimap` polls the saved setting each frame, stops
rendering and clears the texture while it is Off, and redraws on the next frame after it is turned
back On (including while a paused race is covered by the configuration scene).

## 14. The rear-view mirror and weapons monitor box (`FUN_00044A25`, `FUN_00044946`)

The race loop does not draw a second view from scratch: it hands `FUN_00044A25` a rectangle in the
four argument registers and the player's view handle in `ESI`, and the routine re-renders the scene
into that rectangle.  This is the mirror that is *always* available from the cockpit, separate from
the Rear View camera mode (`0x44F64`, which draws the whole screen the other way round).

**The box and the label.**

| step | site | what it does |
|---|---|---|
| caller | `0x58BA0..0x58BBD` | `EAX, EBX, ECX, EDX = 0xD2, 0x63, 0x12D, 0x93` (left, top, right, bottom on the 320x200 screen) |
| gate | `0x58BB5..0x58BD8` | `FUN_00049F3F` reads `[0x492DC]`: when set, `FUN_00044946` (the weapons monitor) draws the same box when `[0x43237]` names an active monitored shot, and its carry clear then skips the mirror; when it returns carry set, `FUN_00049F2E` reads `[0x492DA]` and, when set, `FUN_00044A25` draws the mirror (`0x49F36` toggles it with `@`; the shipped image has it clear) |
| outline | `0x44A2C`, `0x2CCD0` | `EBP = 0x8000`: bit 15 selects the four-line rectangle path of `FUN_0002CCD0`, so the box is outlined in ink `BP & 0x7FFF` = **0** (black) |
| interior | `0x44A36..0x44A39` | `INC EAX, INC EBX, DEC ECX, DEC EDX`: the 3D viewport is the box minus one pixel on every side, **(211,100)-(300,146)**, 90x47 |
| centre | `0x44A3C..0x44A44` | `EBP = (x1 + x0) >> 1`, `EDI = (y1 + y0) >> 1`, passed to `FUN_00018B71`: **(255,123)** |
| label | `0x44AA6..0x44ADE` | `FUN_00018BAD` returns the interior; the label is centred (`AX = 2`, `FUN_0002A631`'s mode) across `x0..x1` with its cursor row at the interior's top **+ 2**, drawn with `TIME.FNT` (`[0x4319D]`) in ink **0xFF**, at `0x44AF1` - the bytes `52 65 61 72 00`, `"Rear"` |

**The camera.** `FUN_00044A25` reads the *view that is already installed* rather than placing a
camera of its own: `FUN_000271B0` returns the view entity's position (`+0x14..+0x1C`) and
`FUN_0002723A` copies its nine-word matrix to the scratch buffer `0x27254`, then

```
0x44A6A  NEG word [EDI]     0x44A6D  NEG word [EDI+0x2]   0x44A71  NEG word [EDI+0x4]     ; right row
0x44A75  NEG word [EDI+0xC] 0x44A79  NEG word [EDI+0xE]  0x44A7D  NEG word [EDI+0x10]    ; forward row
0x44A81  XOR ESI,ESI        ; handle 0 = the render view
0x44A83  FUN_000270ED       ; camera position := the pose read above
0x44A88  FUN_00027152       ; camera rotation := the negated matrix
0x44A8D  FUN_00019268 / FUN_00034187   ; the scene, through the per-track callback at 0x42C40
```

The matrix is three basis rows - right, up, forward (`docs/formats/records.md` `+0x48`) - so negating
the right and forward rows and keeping the up row is a **180-degree turn about the camera's own up
axis**.  The mirror's eye is therefore exactly the main view's eye (the cockpit's `head` node in mode
3, the chase point in mode 4, the head again in mode 5, where the mirror then shows the forward view)
and its up is the main view's up, so a banked cockpit shows a banked mirror.

**The weapons monitor (`FUN_00044946`, called at `0x58BBF`).** This routine draws into the **same
box** as the mirror: `EBP = 0x8000` outline, inset to `(211,100)-(300,146)`, centre `(255,123)`,
projection `0x4000` (focal 64 px), and the same centred `TIME.FNT` label row `102` in ink `0xFF`.
Its camera is not the view's: it reads the active player-fired shot `[0x43237]` through
`FUN_000271B0` (position) and `FUN_0002723A` (the shot's attitude at `+0x48`, copied from the shooter
when it spawned), with no 180-degree turn, then draws the scene through the same `0x42C40` callback.
The label text comes from `FUN_0005D5F8` (`dword[shot + 0x60]` -> `FUN_0005C00F`) using the 12-name
table at `0x5D612` (Blaster .. Mini Mines) with no upgrade digit (`-1`).

`FUN_00043E92` stores a newly fired shot handle in `[0x43237]` only when the firing entity is the
player (`word[0x543DD]`), and only the eight weapon helpers that spawn a monitored projectile do so:
ids **2, 3, 4, 5, 10** (`MissileBody 0x5D24B`), **6, 8** (`EnergyBody 0x5CB03`) and **7**
(`ScramblerBody 0x5D33A`).  Those helpers also write the shot's weapon id at `+0x60`, their second argument at
`+0x68` and the shooter entity handle at `+0x6A`; `FUN_00043E7F`'s release callback clears
`[0x43237]` when that shot is freed.  Blaster (0), Disrupter (1), Smoker (9) and Mini Mines (11) do
not register the monitor.  `FUN_00044946` returns carry set when `[0x43237]` is zero, letting the
race loop fall through to the mirror.

**The projection.** The mirror saves the screen's projection (`FUN_00018CC0`, `0x44A50`), sets
`FUN_00018C29(0x4000)` (`0x44A5B`) and restores it after the label (`0x44AE4`).  With the race
screen's `[0x18104] = 0x100` (set at `0x1E2AD`; the 3D library's own init sets `[0x18100] = 0x10000`
there), `FUN_00018C91` gives

```
[0x18108] = (0x4000 * 0x100) >> 16 = 0x40 = 64 pixels
```

and `FUN_0001CB72` projects with `screen = centre + world * 64 / depth`.  That is a quarter of the
race view's focal (256 px), so the box - itself a quarter of the screen's width - covers a *wider*
angle than the view behind it: 2*atan(45/64) = **70.3 degrees** across, 2*atan(23.5/64) = **40.2
degrees** down.  The vertical centre is the middle of the 47 rows; the horizontal one is the
original's integer average, half a pixel left of the box's middle.

**The port.** `RaceMirror` holds the same constants (box, border, label, projection, focal), creates
a point-sampled `RenderTexture` and each frame chooses the branch the race loop chooses:
`ResolveMonitor` checks the General configuration's Weapons Monitor (`[0x492DC]`) and active
player monitored shot first, then Rear Monitor (`[0x492DA]`), otherwise hides the box.  For the
mirror it puts its camera at the main view camera's position with
`rotation * Quaternion.Euler(0, 180, 0)`; for the weapons monitor it uses the shot record's own
position and attitude with no turn, and sets the `TIME.FNT` label to the shader's weapon name (read
from the machine's `0x5D612` table through `RaceSession.ImageText`; no machine leaves it blank).
It tracks `[0x43237]` over the 64 entity records: the newest player-monitored shot becomes active,
and the active handle clears when that shot is freed.  The shared box renders the scene into the
point-sampled `RenderTexture` below.  The texture follows the
port's native-resolution policy: the box is `InteriorHeight * screenHeight / 200` rows on screen, so at
1080p it is 254 rows tall and 486 texels wide (the width keeps the 90:47 grid the projection assumes,
i.e. 1.2 texels per screen pixel because the original's columns are 5:6); `OriginalResolution = true`
renders the original's own 90x47 and is the hook the display configuration will use.  The scene carries
the box on the `HUD` canvas anchored to the screen's bottom-right (18 columns from the right
edge, 52 rows from the bottom, 92x49 columns/rows), with a black `Image` as the one-pixel frame, the
`RawImage` inset by one column/row, and the `Rear` label in `TIME.FNT` at row 102 centred over the
interior (the same label is set to the weapon name while the weapons monitor is drawn).  The projection
is the original's fixed one independent of the view camera's field of view (both routines set 0x4000
themselves), so the box always covers the original's 70.3 x 40.3 degrees even though the port's view
FOV is its own (Tier B) - the reason the mirror reads a little narrower here than it did next to the
original's 62.7 x 35.1 degree view.  The image defaults (`rearMonitor=false`,
`weaponsMonitor=true`, `trackMap=true`) leave the box hidden until a player monitored shot is fired
(or Rear Monitor is turned on); both options are read live from `ConfigurationSettings`, including
while a paused race is covered by the configuration scene.

## 15. The race's sound (the module under `0x4b000`)

The program's whole sound system for a race is one small module in the image.  Nothing about the
race's sound is in the scene's data: the samples come from the archive, the *choice* of sound is the
running program's, and the volume is computed from the listener's own position.  The port therefore
does not decide anything about sound - it reads the module's tables every frame and plays them
(`RaceAudio`, `docs/unity-plan.md` step "Sound").

**The bank.** 24 `.SMP` names sit in the image at `0x4aebe`, packed and NUL-terminated:

| slot | name | slot | name | slot | name |
|---|---|---|---|---|---|
| 0 | `LOW.SMP` | 8 | `BONUSCOL.SMP` | 16 | `DISRUPTR.SMP` |
| 1 | `HIGH.SMP` | 9 | `PITSLP.SMP` | 17 | `ENGSTART.SMP` |
| 2 | `JETPASS1.SMP` | 10 | `CROWDLP.SMP` | 18 | *per track* (`EFnn`/`EMnn`) |
| 3 | `SCRAPE2.SMP` | 11 | `MINEDROP.SMP` | 19 | `BOMBER.SMP` |
| 4 | `SCRAPE1.SMP` | 12 | *per track* (`EMnn`/`EFnn`) | 20 | `SCRAMBLE.SMP` |
| 5 | `CRASH.SMP` | 13 | `WATERHIT.SMP` | 21 | `HYPERNEU.SMP` |
| 6 | `BLASTER.SMP` | 14 | `EXPLOSN.SMP` | 22 | `AMBLER.SMP` |
| 7 | `MISSILE.SMP` | 15 | `LASERHIT.SMP` | 23 | `WOOSH.SMP` |

Slots 12 and 18 are the two `????.SMP` entries and are **rewritten per track** before the bank is
loaded (`0x4b2ca..0x4b2ee`): the track id `[0x543fc]` indexes two tables of four-character codes,
`0x4b38b + 4*track` (slot 12) and `0x4b3b3 + 4*track` (slot 18), both 1-based:

| track | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 10 |
|---|---|---|---|---|---|---|---|---|---|---|
| slot 12 | `EM01` | `EF12` | `EM09` | `EF08` | `EF10` | `EF06` | `EM03` | `EM05` | `EM07` | `EM11` |
| slot 18 | `EM02` | `EF13` | `EM10` | `EF09` | `EF11` | `EF07` | `EM04` | `EM06` | `EM08` | `EM12` |

so a race on Arizona (track 6) loads `EF06.SMP` and `EF07.SMP` beside the 22 fixed names - measured
in the machine's own name table at the race.  `FUN_0004b298` loads every entry through
`FUN_00024b4e` and keeps its resource handle at `0x4afd4` (word), its data pointer at `0x4b004` and
its length at `0x4b064` (dword each); `FUN_0004b41f` unlocks and frees them.

**The flags.** `0x4aeb8` (byte) = the module is installed (`FUN_0004b290`, called from the sound
install `FUN_00010aa4`); `0x4aeb9` (byte) = sound enabled, set by `FUN_0004b298` once the bank is
loaded and tested by every play routine; `0x4aeba` (dword) = the engine loops are wanted
(`FUN_0004b4d0`, the race loop's start).  With the machine's SB16 model the install succeeds, so all
three are 1 in a race.

**The one-shot voices.** 20 slots of 0x14 bytes at `0x4b0f0`:

| offset | type | meaning |
|---|---|---|
| `+0x00` | dword | sound id, 1..16 (0 = the slot is free) |
| `+0x04` | word | mode: 2 = the position below is the sound's, anything else = the object at `+0x06` |
| `+0x06` | word | object handle: `FUN_000271b0` adds it to the pool `[0x26628]` and reads `+0x14/+0x18/+0x1c` |
| `+0x08`, `+0x0c`, `+0x10` | dword | the position (16.16) a mode-2 voice plays at |

`FUN_0004b92a` takes `EDX` = id, `EDI` = mode, `EAX/EBX/ECX` = position and `SI` = object, and fills
the first free slot.  `FUN_0004b498` **zeroes all 20 in every race-loop frame, immediately after that
frame's voices have been played** (`0x58d05` plays, `0x58d0a` clears, inside `FUN_000586f2`), so the
rest of the frame re-registers what the program still wants and the table read at the frame boundary
holds exactly those sounds - which the next frame then plays.  `FUN_0004b4db` walks them with
the frame's listener - `EDX` = mode, `EAX/EBX/ECX` = the listener's position, `SI`/`DI` = the two
objects that count as the listener's own (the call at `0x57f41` passes mode 1, the race camera's
position and `[0x543dd]`) - and:

```
mode 2          position = the slot's +0x08/+0x0c/+0x10
otherwise       position = the object record's +0x14/+0x18/+0x1c (0x271b0)
                (a voice whose object is the listener's own - 0x4b5c1 - takes the
                 distance 0 below, i.e. it plays at full volume; it is NOT silenced)
the listener    at mode 1 the stored +4/+8/+0xc are not used: the pass resolves object 1's
                position instead (0x4b602), because a race's listener is the player's craft
distance        = FUN_00021f87(relative):  max(|x|,|y|,|z|) + ((the other two) >> 2)
drop it         if the distance is over 0x11df0
volume          = FUN_0004b769: 0x7fff * (0x11df0 - distance) / 0x11df0   (full at 0)
```

and at most **four** voices are played a frame (`EBX = 4` at `0x4b596`, decremented per play).

**The id table.**  The id is not the slot: `0x4b7c4` holds 16 dwords, 1-based, each one the address
of a pointer in the `0x4b004` array (and the matching length in `0x4b064`) -

| id | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 10 | 11 | 12 | 13 | 14 | 15 | 16 |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| slot | 5 | 3 | 4 | 6 | 7 | 8 | 11 | 13 | 14 | 15 | 16 | 17 | 19 | 20 | 21 | 22 |
| name | CRASH | SCRAPE2 | SCRAPE1 | BLASTER | MISSILE | BONUSCOL | MINEDROP | WATERHIT | EXPLOSN | LASERHIT | DISRUPTR | ENGSTART | BOMBER | SCRAMBLE | HYPERNEU | AMBLER |

`RaceAudio.TableMatchesMachine` checks the port's copy of this table against the machine's every
race, so a mistyped row shows up as a warning instead of as the wrong sound.

**What asks for what.**  Every call of `FUN_0004b92a` in the program, with the id it passes:

| site | id | sound | when |
|---|---|---|---|
| `0x50ab6` / `0x50ac2` | `EBP`: 3, or 2 above a speed of `0x22e98`, or 8 for water | SCRAPE1 / SCRAPE2 / WATERHIT | the craft's own track impact (`0x50a64`): the scrape id follows the speed read by `FUN_00027145` (`0x50a8e`), the `"WATE"` material (`CMP EAX,0x45544157` at `0x50aad`) overrides it with 8 |
| `0x5098d`..`0x50997` | 1, mode **2** | CRASH | the same body's message path, at the craft's own position |
| `0x506bf` | 0xA | LASERHIT | the strike message, per the attacking weapon (the switch at `0x506a4`) |
| `0x506f3`, `0x507f2` | 0xB | DISRUPTR | idem |
| `0x508d2` | 0x10 | AMBLER | idem |
| `0x508f6` | 0xD | BOMBER | idem |
| `0x50917` | 0xF | HYPERNEU | idem |
| `0x5092d`, `0x50967` | 9 | EXPLOSN | idem |
| `0x50956` | 0xE | SCRAMBLE | idem |
| `0x50797`, `0x507ba`, `0x507d6`, `0x50826` | 6 | BONUSCOL | a bonus taken (one site per bonus type) |
| `0x5080e`, `0x50ce5` | 0xC | ENGSTART | the craft's engine start |
| `0x59052` | 0xC, mode **0** | ENGSTART | the countdown reaching 3 (`[0x54408]`), no position: played at full volume wherever the listener is |
| `0x5c6b3` | 4 | BLASTER | the blaster body firing |
| `0x5c3b6`, `0x5ca11`, `0x5caf0`, `0x5cce8`, `0x5cdf5`, `0x5cf02`, `0x5d00f`, `0x5d11c`, `0x5d236` | 5 | MISSILE | the other weapon bodies firing |
| `0x5d5bc` | 7 | MINEDROP | a mine released |

**The engine loops.**  Two slots of 0x16 bytes at `0x4b0c4`: `+0` object handle, `+2` gear word,
`+4` the last update time (ms), `+8` the speed the pitch comes from, `+0x0c` is written from the
caller's leftover ECX and never read, `+0x10` is the touched-this-frame counter, `+0x12` the
driver's handle (0 = not running).  `FUN_0004b86d` fills one from the vehicle update (`0x5118f`,
`0x512b8`: the craft's handle, `FUN_00027145` = record `+0x2c` = **speed**, gear 0) and increments
`+0x10`; `FUN_0004b498` clears `+0x10` after every play pass.  `FUN_0004b4db` stops the driver and
clears `+0` when `+0` is set and `+0x10 == 0`, and otherwise starts **`LOW.SMP`** on it (`0x4b55d`
reads `[0x4b004]`) and sets the pitch every frame:

```
pitch (16.16) = (speed >> 2) + 0x10000        ; 0x4b570, i.e. 1.0 + speed/4
```

Both slots play `LOW.SMP`; one slot per craft (a one-player race writes slot 0 only - measured in
the machine: slot 0 `+0x12 = 0x10004` and a pitch that follows the craft's speed, slot 1 all zero).

**The three samples the voice table never shows.**  `JETPASS1` (`FUN_0004b840`, volume `0x4000`), the
two per-track engine starts (`FUN_0004b975` at the countdown setup `0x58af3`, `FUN_0004b99d` at
count 1 `0x59063`) and `WOOSH` (`FUN_0004b86d`, when an engine slot's change is not the gear-2
case) bypass the voice table and go straight to the driver through the play block at `0x7950a`:
`+0` data pointer, `+8` length, `+0x14` volume, `+0x28` = `0x100` when `FUN_0001120c` supplied that
volume (`FUN_000110fc` plays without one).  Matching the block's pointer against the bank's 24 data
pointers is the only way to see them.

**The port (`RaceAudio`).**  Reads the flags, the names, the 20 voices, the two engine slots, the
listener block and the play block once per *original frame* - `RaceSession.OriginalFrameAdvanced`,
raised after the machine parks, because the voice table is cleared and rebuilt inside each frame -
and:

* plays a voice's clip when its slot's id appears (or changes), at the volume the original's rule
  gives, and repeats it if it ends while the id is still registered; the four-a-frame limit is
  applied as the machine applies it.  The listener is the player's craft in a race and a voice on
  the craft itself plays at full volume, both exactly as `0x4b5e6`/`0x4b5c1` do - getting those two
  wrong is what made the player's own blaster, scrapes, hits and pickups silent;
* keeps `LOW.SMP` looping while an engine slot's `+0` object is set **and its `+0x10` touched counter
  is non-zero** (`RaceAudio.EngineActive`), at the machine's pitch;
* plays `JETPASS1`, the two per-track engine samples and `WOOSH` from the play block when its
  pointer changes, ignoring the pointers of the samples the voice table already covers.

The original's card is **mono at 11 025 Hz** (`docs/formats/smp.md`), so there is no panning to
reproduce; the distance rule above *is* the stereo image the game had.  Every source plays into the
**Sound** group of `Assets/Audio/MainMixer` (Master > Sound, Music), so the two halves of the mix can
be balanced independently; each source's group is set in the scene.

**What was unknown and is now settled.**  The SOS play service **restarts** a sample re-issued
every frame: `FUN_00062718` takes the first free slot of the 32 per-driver voice records and starts
the sample there; it has no lookup for an already playing copy.  The port still takes the
continuing reading (one play per voice, repeated only when the clip has ended) as a Tier B
presentation choice.  The engine slot's `+0x10` is the touched-this-frame counter and `+0x0c` is
never read (above).  `HIGH`, `PITSLP` and `CROWDLP` (slots 1, 9 and 10) are in the bank but **no
instruction anywhere in the image reads their pointers** - the five by-address reads of `0x4b004`
are slots 0, 2, 12, 18 and 23, and the only indexed read is the id table - so a race can never ask
for them and the port never plays them ([race-sounds.md](./race-sounds.md) §3 has the scan).
Music is out of scope here: the MIDI path (`0x4ae8b`, `0x4b280`, `FUN_0004b658`) is a separate
module; the race theme selector lives in [formats/hmp.md](./formats/hmp.md).

The checklist of every sound a race can make, with the site, the trigger and what has been heard
in the port, is in [race-sounds.md](./race-sounds.md).

**One limit of the boot, not of the sound.**  The machine reaches the race on its own thread before
the session adopts it (`MachineHost.Boot`, `RunToRaceFrames`), so the frames the program runs on the
way in - including the countdown, where `0x59052` asks for `ENGSTART` - are never presented: the
same reason the HUD's countdown digits are not shown on this boot path.  The port's sound therefore
starts with the first frame the session steps, which is the engine loop's start.  A boot that hands
the race over earlier (or a fixture recorded before the countdown) would present those frames too.

## 16. The opponent comments (`FUN_000530B8`, `FUN_00053061`, race loop `0x58BE2`)

A race is not silent about its own events.  When a shot hits an opponent, when a craft's rank
changes, when the player fires or when a weapon slot runs dry, the program asks for a **comment**: a
voice line, and - when the line belongs to one of the ten drivers - that driver's face and current
rank, shown over the HUD's top-right corner while the line plays.  This section is the transcription
of that system.  It is not a transcription of the *wording*: the lines are the archive's `.SMP`
files, and what each one says is the recording itself.

### 16.1 The message body (`FUN_000530B8`)

`FUN_000530B8(id)` is called with the message id in `EAX` by every trigger site (§16.4):

| step | site | what it does |
|---|---|---|
| gate | `0x530B9`, `0x530C6` | returns unless `[0x54084]` (digital audio) and `[0x52EDC]` (a bank is loaded) are both non-zero |
| dedupe | `0x530D3..0x53106` | `[0x52F0C]` enables it: an id equal to any of the last **four** played is dropped |
| remember | `0x5310C` | `[0x531F1] = id` |
| retire | `0x53111..0x53160` | walks the bank's records and, for each one whose `+0x14` play handle is set and whose sample `FUN_000114E4` reports finished, clears `+0x14`/`+0x10` and releases the sample (`FUN_00024978`).  A record still **playing** makes it return at once (`0x5313F`), so one unfinished voice blocks every later comment - the reason a stuck voice shows up as "one comment per race" (§16.6) |
| load | `0x53162..0x5319A` | `EDI = bank + 4 + id*0x1C`; when the record has no sample handle yet: `AL = FUN_00049D67()` (always `0x45` = `'E'`) is written over the record's first byte and `FUN_00024B4E(record)` loads the `.SMP` the record names; the handle goes to `+0x0E` |
| play | `0x5319E..0x531B2` | `FUN_000248A5` gives the sample's data pointer (`+0x10`) and `FUN_00011184` starts it through the SOS play block, returning the play handle (`+0x14`) |
| ring | `0x531B5..0x531DC` | shifts the four remembered ids down and stores this one |
| speaker | `0x531E1` | `[0x52EF4] = [record+0x18]` and `[0x52EF8] = record` |

**The bank.**  `FUN_00052F10(bank, preload, gate)` selects it at race start (`0x58999`: bank 3 with
`EBX = 0`, i.e. every record's sample is loaded up front) and stores the 1-based index in
`[0x52EDC]`.  `[0x52EE4 + 4*bank]` is the bank's base; a bank is `{ u32 count; records[0x1C] }` and a
record is

| offset | size | meaning |
|---|---|---|
| `+0x00` | 14 | the `.SMP` name, NUL-terminated (`FUN_00024B4E` resolves it) |
| `+0x0E` | u16 | the loaded sample's handle, 0 until the line first plays |
| `+0x10` | u32 | its data pointer (`FUN_000248A5`) |
| `+0x14` | u32 | the play handle (`FUN_00011184`), 0 once the voice has finished |
| `+0x18` | u32 | **the speaker**: 1..10 is the vehicle type, i.e. which `GAMEF` face; 0 = no portrait |

| bank | base | lines | what it is |
|---|---|---|---|
| 1 | `0x5231C` | 12 (`EM28a`, `EM28c`, `EM28e`, `EM29`..`EM37`, …) | no portrait on any line |
| 2 | `0x52470` | 10 (`EF01`, `EM23`, `EF05`, …) | no portrait on any line |
| 3 | `0x5258C` | **85** | the in-race set: **six groups of ten lines, one per driver** (ids 4..13, 14..23, 24..33, 34..43, 44..53, 75..84, each group's `+0x18` running 1..10), plus eleven announcer lines (ids 54..64) and the ten position lines 65..74.  Ids 0..3 and 54..74 carry `+0x18 = 0`. |

Bank 3's sample names are the `EM##`/`EF##`/`EPS#` families the earlier sound inventory listed as
"dead data": the `0x52318` table is this bank, and `0x52EDC = 3` is what a race sets (corrected in
[race-sounds.md](./race-sounds.md)).

### 16.2 The per-frame question (`FUN_00053061`)

The race loop calls it once a frame (`0x58BDD`).  It returns the speaker `[0x52EF4]` while the sample
plays and 0 once it has: when the record's `+0x14` handle is set and `FUN_000114E4` reports the sample
finished, it releases it (`FUN_00024978`) and clears `+0x14`, `+0x10` and `[0x52EF4]` (`0x53098`).
So `[0x52EF4] != 0` is exactly "a comment is up".

### 16.3 The draw (race loop `0x58BE2..0x58C6F`)

| element | site | what it does |
|---|---|---|
| speaker | `0x58BEB` | `SI = word[0x55719 + 2*speaker]` - the ten `GAMEF0..9` handles, loaded by the race loader at `0x589A7` (`"GAMEF*.SPR"`, count `0xA` into `0x5571B`); the 1-based index makes the base `0x55719` |
| portrait | `0x58BF3`, `0x58C09` | blit at `CX = 0x104`, `DX = 0x28` through the transparent-capable `FUN_000328E8` (the sprites are opaque, so it takes the `rep movsb` path).  `0x58BFD` asks `FUN_00049E67` whether the "rear monitor" option is on and would put the portrait at row `0x40`; that function reads `0x492FC` and returns 0 in the shipped image, so the row is **40** |
| caption | `0x58C42..0x58C6F` | `EDX += 0x27` (the blit is `PUSHAD`ed, so `EDX` is still 40) → row **79**; `ESI = "FINISHED"`; `EAX = speaker`, `EBX = [0x592D0]` (the driver records), `FUN_0005842C` finds the record whose `+0x00` (vehicle type) equals the speaker; the carry skips the caption; a set `+0x0D` (finished) prints "FINISHED", otherwise `+0x24` (the rank) through `"%d"` at `0x592BC` |
| ink | `0x58C37`, `0x58C12` | `SMALL.FNT` (`[0x54382]`; 7x8 cells) in ink **0xFE**, text mode 2 (**centred** in the clip rectangle `0x104..0x137`) |
| release | `0x58C47` | the face is dropped from the loader's list after the blit (`FUN_00024978` inside `FUN_000328E8`) |

So the portrait is a 52x48 `GAMEF` at `(260,40)` and the rank sits *inside* the picture's lower
border, centred on the same 52 columns, on row 79 - which is what the original's screen shows.

### 16.4 The triggers

Twenty-four sites call `FUN_000530B8`.  The ids are the tables' values (the base is 1-based unless
noted; index 0 is the table's own preceding bytes):

| site | id | what the code checks first |
|---|---|---|
| `0x50689` | `14..23` = `[0x50881 + 4*victimType]` | a weapon hit whose victim is an AI record (`+0x02 == 2`) and whose attacker (`CX`) is the player's record (`0x543DD`): **the victim comments** |
| `0x5087E` | `14..23`, same table | the same check in the other weapon class's hit handler (`AX == 0x543DD`) |
| `0x506D2` | `0x3F` (63) | the blaster's hit path when the hit craft is the player's (`SI == 0x543DD`) - an announcer line |
| `0x50940` | `0x40` (64) | the explosion weapon's hit when the hit craft is the player's |
| `0x509B7` | `4..13` = `[0x509BA + 4*victimType]` | a hit whose vehicle block's `+0x02` is 2 (a car) - the victim comments |
| `0x50C00` | `24..33` = `[0x50C03 + 4*type]` or `33..42` = `[0x50C2B + 4*type]`, the 0-based variant chosen by the sign of `FUN_0002428D`'s byte | the "destroyed" branch of `FUN_0005047C` |
| `0x50D3A`, `0x50D7C` | `0` | a weapon slot's timer reaches zero (`DEC dword [EBX+0x3E]` / `+0x3A`) - an announcer line |
| `0x515A1` | `44..53` = `[0x515A4 + 4*victimType]` | `FUN_0005135E`'s damage message on an AI record |
| `0x5213A`, `0x52184` | `2` or `3`, by the carry of `SHR AX,1` | the player's own craft was hit |
| `0x5A613` | `65..74` = `[0x5A7A4 + 4*rank]` | the player's rank was rewritten: the announcer reads the new position |
| `0x5A6B4` | `75..84` = `[0x5A7CC + 4*type]` | an AI record's rank was rewritten: that driver comments |
| `0x5A9CC` | `0..4` = `[0x5ACB4 + 4*n]` or `[0x5ACBC + 4*n]`, variant by `FUN_000242C0` | an overtake (the new rank is 1) |
| `0x5C689` | `0x36` (54) | the blaster fires (the firer is `0x543DD`) |
| `0x5C949`, `0x5CC06`, `0x5CD13`, `0x5CE20`, `0x5CF2D`, `0x5D03A`, `0x5D147` | `0x3B`, `0x39`, `0x3A`, `0x37`, `0x38`, `0x3E`, `0x3C` (59, 57, 58, 55, 56, 62, 60) | each of the other seven weapon bodies firing, when the firer is the player - announcer lines |
| `0x5D5CF` | `1` | a mine is dropped |
| `0x46C95` | `0..9` = `[0x46F54 + 4*[0x46F88]]` | the front end's vehicle screen: clicking a character's face plays their catchphrase (the manual's "click on the characters face") |

Ids 54..64 and 0..3 name lines with `+0x18 = 0`, so those comments are **voice only** - no portrait
appears; the announcer is heard, not seen.  Ids 4..13, 14..23, 24..33, 34..43, 44..53 and 75..84 are
the ten drivers' lines: the face that appears is the one the line belongs to.

### 16.5 The port

* `RaceComments` reads `[0x54084]`, `[0x52EDC]`, `[0x52EF4]` and `[0x52EF8]` once an original frame,
  exactly like `RaceAudio` reads its tables, and resolves the speaker's caption from the same driver
  records the HUD's other elements read (`Sim.DriverRecordTable`, `+0x00`/`+0x0D`/`+0x24`).
* `RaceHud` shows the scene-authored `Comment face` image and `Comment rank` text at the original's
  position - `GAMEF<speaker-1>.SPR`, 52x48 at `(260,40)`, and the caption in `SMALL.FNT` at row 79,
  ink `0xFE`, centred on columns 260..311 - and hides both while `[0x52EF4]` is 0.
* `RaceComments` plays the record's `.SMP` once per comment, at full volume (the original starts it
  with no volume word).  The face and the caption are shown for exactly as long as `[0x52EF4]` is
  non-zero - the original's own test - because the machine now retires the voice (§16.6); the clip is
  only the port's copy of what the original hears.
* `GAMEF*.SPR` and `SMALL.FNT` resolve through the **track palette** (`SpritePaletteTable`,
  `FontPaletteTable`): a comment is drawn during a race, over the DAC the track `.PAL` set, and the
  archive's own ordering would otherwise hand them the Best Drivers screen's palette.
* **The fallback does not comment.**  The comment triggers are the machine's own code; the
  transcribed `Slipstream.Sim` race does not carry them, so a port running on the fallback sim shows
  no comments rather than an approximation of when they happen.

### 16.6 Why a second comment needed a machine fix (the 8237 position poll)

The comments played exactly **once per race** in the port, and the cause was not in the comment code:
after the first line, every later `FUN_000530B8` aborted in its retire loop (§16.1).  That loop stops
the whole message as soon as it finds a record whose play handle is set and whose
`FUN_000114E4(handle)` says *not finished*, and `FUN_000114E4` (`0x114E4`) asks `FUN_0006388D`
(`0x6388D`), which returns 0 when bit 15 of the word at `voice_descriptor + 0x30` is **set**.  That bit
is "this voice is playing", written by the SOS voice allocator (`0x62A10`, `0x6309E`) and cleared by
the SOS mixer when it has played the sample out.

The mixer is the callback at `0x8027A0` in the loaded driver module (the "HMI DMA Driver For SB16 8
Mono" image at `0x800000`; the SOS runs it from its five-entry callback table at `0x2871C`, driven by
the BIOS tick).  Per call it advances each voice by `[0x1308] + [0x1310]` bytes - the amount it may
mix - which it derives from **the 8237's channel 1 count register**:

```
out 0x0C, al        ; clear the address flip-flop
in  al, 0x03        ; count low
in  al, 0x03        ; count high        -> 2 328 polls in one 48.8 M-poll race run
```

The card's terminal-count interrupt plays no part: the driver's IRQ7 handler at `0x800680` only reads
base+0x0E to acknowledge the DSP and sends the EOI.

The machine's 8237 model answered reads of ports `0x00..0x07` with `0xFF` (only the 16-bit half and
the status port were wired) and moved the current address/count only at terminal count, so the driver
became "0 bytes were played since the last poll", the mixer advanced no voice, the descriptor's
remaining count stayed at the sample's full length and bit 15 never cleared.  Measured before the fix
(msgstate at poll `0x2E80000`): `[0x52EF4] = 1`, `[0x52EF8] = 0x52718`, ring `0x52EFC = 0x0E`, and
voice 12's descriptor `+0x1C = 0xB5A9` with `+0x08` still at the sample's start.

`dma32.c` now answers those reads with the **live** register (`dma_current_registers`): the address is
the armed address plus the bytes consumed, the count is the armed count minus them, wrapped at the
block length for an auto-init transfer, and the consumed byte count comes from the card's own clock
(`sb16_dma_consumed`, derived from `host_virtual_us()` so both builds agree).  After the fix, the same
watch over `0x52EDC..0x52F0C` shows the whole cycle:

| poll | write |
|---|---|
| `48092245` | `[0x52EF4] = 1`, `[0x52EF8] = 0x52718`, ring `0x0E` - the first comment |
| `52402371` | `[0x52EF4] = 0` (`0x24F1F`) - the mixer played the sample out, `FUN_00053061` released it |
| `53051759` | `[0x52EF4] = 3`, `[0x52EF8] = 0x52750`, ring `0x10` - a second comment, a different driver |

and voice 12's descriptor moves as it should (`+0x08` past the sample's start, `+0x1C` down from
`0xB5A9`).  The comment's life is 4.3 M polls ≈ 4.3 s, the length of a 46 505-byte `.SMP`.

## 17. The underwater layer (view mask, far clip and fog)

The original has no Unity-style fog setting and no per-track fog table.  The only non-zero fog call
in the executable is HAWAII's underwater branch: when the eye is in a slot whose box visibility word
(`box+0x16`, masked to `0x5F`) is **exactly** `0x10`, the track draw callback (`FUN_0003aa60`)

* fills the viewport with the `UnderSea` material's base palette index (HAWAII 164, 8-bit
  `(4,65,113)`), replacing the sky/cloud callback;
* sets the far clip to `0xEE480` = 14.892578125 world units (`FUN_00018ad9`);
* enables `FUN_000195f1(0x3B920, 0x8EF80, 0)`: fog start 3.72265625, end 8.935546875, target shade 0;
* gates boxes with `FUN_00039a6e` (`(boxWord & mask) != 0`, plus the bit-8 rule) and scenery objects
  with `FUN_00037931` (`word[obj+0x36] & mask != 0`).

When `FUN_000383f8`/`FUN_00038524` finds no slot at the cockpit eye (the panel plane test rejects it
while the bounds still overlap, as in HAWAII's tunnel entrance), the mask remains the initial
`0xFFFF`, `FUN_00039c58` skips its first pass, and the non-underwater branch of `FUN_0003aa60` runs
`FUN_000375e3` with the default callbacks - drawing every layer, including the tunnel boxes whose
word is `0x9`.  The port mirrors this by returning 0 from `TrackModel.FindSlotAt` and keeping
`TrackVisibility.NoSlotMask` in `RaceAtmosphere`.

Even with a slot found (mask `0x1` at HAWAII's tunnel approach), `FUN_00039c58` first calls
`FUN_00039e67` for the current slot, whose portal recursion draws the connected neighbour boxes
regardless of their visibility word (HAWAII `0x1BCC`'s portal `0x8879` reaches the tunnel box
`0x89B5`, word `0x9`, and continues down the tunnel).  The port follows the same portal panel links
per camera in `RaceAtmosphere.CollectPortalSlots`/`TryPortalRect`, clipping each child by the projected
parent portal rectangle; see [formats/trc-geometry.md](./formats/trc-geometry.md), "Portals".

The fog factor is `FUN_0001c57e` (0 below start, `(depth - start) * 0x4000 / (end - start)` between,
`0x4000` beyond end) evaluated at the minimum projected corner depth of the panel or shape face
(`FUN_00019354`; per panel via `FUN_0003f2c8`, per shape face via `FUN_0001cce9`).  Flat palette
fills blend their shade towards 0 before walking the material ramp; textured fills do not call the
fog, but the far clip and mask still apply to them.  All other callers of `FUN_000195f1` pass start
0, i.e. fog off.

The port implements this in `RaceAtmosphere` and the track/shape shaders, with the decoded tests and
constants in `TrackVisibility`/`UnderwaterFog`; the implementation is described in
[formats/trc-geometry.md](./formats/trc-geometry.md), "The draw mask and the underwater fog".  The
main view and the rear-view mirror each recompute the per-panel and per-face depths for their own
camera (`RaceAtmosphere.OnCameraPreRender`), and the mirror copies the view's clear mode, background
and far clip.

## 18. The vehicle shadows

Every car in the race is drawn a **second time as its own shadow** from a second draw body on its
entity.  The car setup registers it with `FUN_00026F03` (`entity+0x40 = FUN_00011EEC`, its spare word
`+0x44 = 0`), the same call the spawned `DRONE` objects get (`FUN_0004A306`), and nothing else on the
entity list carries one.

**The dispatch.**  The scene pass keeps a shadow list: a count at `0x33EF2` and up to ten `u16`
handles at `0x33EF4`.  `FUN_000397B1` walks a scene object's four sub-lists and calls `FUN_000397FB`,
which takes the node's entity handle (`node+0x34`), asks `FUN_00026F15` for the entity's second draw
body (`entity+0x40`), and appends the handle once when that body is non-zero (and there are fewer
than 10 entries).  `FUN_0003977A` then draws the list: it pushes `EBP`, calls `FUN_0001DC13` /
`FUN_0001DBBE` around the loop, and for each handle calls `FUN_00026B84` -> `entity+0x40`.

`FUN_0003977A` is reached from two places: `FUN_0003948C` (the route panel walker) after a panel
whose flags have **bit 1** set (`panel+0x08 & 2`, the panels that "receive" the shadow) has been
filled, and from `FUN_00039738` (the same, per scenery panel).  Right before the shadow list is
drawn the panel's plane is installed in the pen: `FUN_0001A198` yields the flat colour (palette
index **0**, the black), `FUN_00021FAB` / `FUN_00019746` supply the plane's anchor and `FUN_0001AB34`
the plane through `[0x188B8..C0]` and normal `[0x188C4..CC]` (`FUN_0001ABB5` takes the pen down again
afterwards).  `FUN_0001AB34` only accepts the plane when the normal's part
along the projection direction reaches **`0x200`** of the 14-bit unit (it stores
`0x40000000 / (dot(-V, D) >> 14)` in `0x188B4`, and only when `dot(-V, D) >= 0x200`; otherwise the
carry is set and the shadow is skipped) - a wall cannot receive one.  `NORWAY` panel 0, the wall
whose normal is `(-16375, 475, -198)`, is on the wrong side of that gate; the road panels of the
route list (`flags & 0x05 == 0`, bit 1 set) pass it.  So the shadows are **decal-like: drawn once
per shadow-receiving panel, onto that panel's own plane**.

**What `FUN_00011EEC` draws.**  Not the ship's own mesh: the model record's *second* LOD chain - the
`.ART` node's bank 2 (`art.md`: `RACERnS` / `RACERnSS` / `RACERnSD`, `DRONES` / `DRONESS`), picked by
its own thresholds at record `+0x9C` (`.ART` header `+0x48`: 63440, 195200, 3904000) and the handle
`word[node + 0x4C + 2*slot]` (`FUN_00011ED3`), then handed to `FUN_00025EFD`.  Those meshes are
simplified copies of the craft (`RACER0S`: 50 vertices, 24 faces; the `DRONE`'s `DRONESS` is already
almost flat: 18 vertices, 10 faces, a sheet plus one fin).  `FUN_00025EFD` draws every face flat with
palette index 0: no texture and none of the mesh's material names are ever looked up.

The transform: `FUN_00011EEC` takes the entity's view position (`FUN_0002701E`), the entity's
attitude matrix (`entity+0x48`) and multiplies it with the camera's (`FUN_00026FDC` -> `FUN_0002298F`
into `0x2700C`, copied into the pen at `0x25C54`), so the copy is oriented exactly like the craft and
positioned at the craft's origin.  `FUN_00025EFD` then draws it through the ordinary flat polygon
pen (`FUN_00019F1F` -> `FUN_0001BA18`/`FUN_0001C30A` -> `FUN_0001AE47`), and there the projection
happens: `FUN_0001CC70` moves every vertex **along the view's vertical** to the pen's plane
(`P' = P + V * dot(P - B0, D) / (V . D)`) and rejects a vertex behind it (carry set).  That plane is
the road panel's from the preceding step, so the copy is flattened onto the road: **the shadow is
the craft's bank-2 copy rotated with the craft and pressed onto the plane of the road panel it is
drawn on**.

**Measured** (Single Race Arizona, fixture `build32/race.slips32`, the frame whose mirror is
`build32/tmp-fb9.ppm`, 0'56"25): the shadow of the `DRONE` entity handle `0x10FE` was drawn with
`DRONESS` (mesh record at `0x96E910`, 18 vertices).  Its 18 transformed vertices read out of the
pen's vertex store (`[0x18884]`) at poll 103 960 700:
`(16301,-35382,272407)`, `(17165,-35374,272585)`, ... - the craft's own view-space x and z
(`craft attitude x camera attitude`, translation = the craft's view position `(16759,-8652,276920)`)
with y on **one plane**, `view_y = 0.00097*view_x + 0.0423*view_z - 46934` (fit residual < 1 LSB),
0.405 world units below the craft's origin - the road, sloping with the track.  The black pixels of
the mirror box (`build32/tmp-mirror.png`) are that fill: palette index 0.

**The port.**  `CraftShadow` (`Game/Race/CraftShadow.cs`) reads the model's `.ART`, takes the root
node's bank-2 slot 0 (the `RACERnS`/`DRONES` mesh), builds its vertices at the mesh builder's 1/64
and fans every face, and `RaceSession` places one per craft: an unlit black material, vertices =
`craftTransform * local` projected **along the world's vertical onto the plane of the road panel
under the craft**, re-uploaded each frame.  Like the original's LOD choice the port draws slot 0
only.

The plane is `TrackModel.TryFindShadowPlane`: the craft's slot (`FindSlotAt`), then the route-list
panels of that slot's box that satisfy the original's gates - `flags & 0x05 == 0` (the walker's own
gate), bit 1 set (the branch that reaches `FUN_00039738`) and `normal.y >= 0x200`
(`FUN_0001AB34`'s test, which keeps walls out) - ranked by the **vertical distance** below the craft
(`d * 0x4000 / normal.y`), so the road directly under the craft wins over a banked embankment that
happens to be nearer along its own normal.  `CraftShadow.ProjectOntoPlane` then does the original's
move: x and z stay, the height becomes the plane's (`P - up * dot(P - anchor, normal) / normal.y`).
Measured on `CAN`: the drone's recorded position resolves to slot `0x1ED4` and the plane
`(-36, 16377, 469)` 0.4048 world units below it, the same plane the pen's vertices described.
Only when the track offers no such panel under the craft (the port's `FindSlotAt` gives up above the
slot cell) does the port fall back to `CraftShadow.PlaneDrop`'s horizontal plane `craft.y - 0.405`.

Before the plane lookup the port used that horizontal plane everywhere; on a banked section, whose
road surface is steep, the flat plane cut through the road and the part above it looked like a
shadow painted on a wall.  Following the road's own plane removes that: the shadow now lies on the
surface the craft is over, whatever its slope.

The original writes the shadow once per receiving panel (so a silhouette that spans two panels is
drawn on both planes and overpainted by whichever panel comes later in the draw order); the port
writes it once, on the single plane found above, and does not clip it to that panel's polygon - the
original does not clip either, its plane test only rejects a vertex behind the plane.

The material is `Game/Rendering/Resources/Shadow.shader` (`Slipstream/Shadow`): one unlit colour, no
back-face cull - the original's flat pen (`Cull Off`, palette index 0).  It is the port's own shader
rather than Unity's `Unlit/Color` because a player build holds no built-in shader that no packed
asset references: `Shader.Find("Unlit/Color")` returned null there, the material fell back to the
palette shader (which samples a LUT the shadow has no palette for) and the **shadows were white in
the build** (found 2026-12-16).  The Editor had always found `Unlit/Color` and looked right.
`VehicleShadowTests.TheShadowMaterialIsTheProjectsOwnUnlitBlack` pins the shader's presence.

## 19. The refuel tunnel's lightning

The refuel tunnel is the one track slot the vehicle update treats as a repair bay, and the slot's
own draw covers the craft in it with a burst of zigzag polygons.

**Which slot is the tunnel (`FUN_0003d568`).**  At track load the routine walks the group table's
slot runs (the `+0x04` runs, not the scenery trees) and, for every slot's box, walks the **first**
panel list (`box+0x04`).  For each panel it resolves the material word through the 0x54-byte
runtime material table (`FUN_0001a0f5`, the `.MAT` records the loader uppercased) and compares its
first eight bytes with `0x55464552` (`"REFU"`) and `0x33204c45` (`"EL 3"`): the surface named
`REFUEL 3`.  The last slot that matches is kept in `[0x3d55c]` (and its light is set up at
`[0x3d560]`).  The shipped tracks and their refuel slots: CHICAGO `0x1A42`, HAWAII `0x1CC`, TOKYO
`0x1796`, NORWAY `0xB5E`, CAVE `0x26E`, CAN `0x390`, AMAZON `0x122E`, LONDON `0x147C`, EGYPT
`0xAAE`, NEWYORK `0x35F4`.  The repair itself is `FUN_00050dd5`'s call to `FUN_00035e53`: a driver
whose record's current slot (`+0x28`) equals `[0x3d55c]` has its engine/control damage reduced and
its turbo topped up.

**Spawning the bolts (`FUN_0003d8c0`).**  The slot draw `FUN_00039aca` calls this routine for the
refuel slot while `[0x3d564]` is clear.  It walks the slot's occupant list; for every active entity
(`[entity+0xa0] & 4`) it queues **eight** line entries in the 0x34-byte draw queue (`FUN_0003d524`).
Each bolt starts at the craft's laser mount node (`FUN_00011d36` with the tag `lasr` or `lasl` and
parent `main`) and runs `0xEE480` (16.16 world units, 14.8926) along a direction drawn from the
game's LFSR `FUN_0003667b` (the 16-bit state at `0x36693`, reset to `0x5A4A`: `t = state + 1;
carry = t & 1; t >>= 1; if (carry) t ^= 0xB400; state = t`).  The mount alternates from `lasr`
first (`[0x3dacc]` starts 0 and is XORed with -1 before the test), so the order is
`lasr, lasl, lasr, lasl, ...`.  Five draws are made per bolt: the first two are dead (they only
advance the LFSR), the third is a full `0..0xFFFF` pitch about the view's horizontal right axis
(`FUN_00022b40`, 0x4000 = 90 degrees), the fourth and fifth give a yaw of `+/-((r >> 4))` about the
up axis (`FUN_00022c11`), and `FUN_00023003` orthonormalises.  The basis starts as the view
camera's horizontal forward: `FUN_0002723a` copies the view's matrix (`[0x26628] + view + 0x48`),
`FUN_000231f4` extracts its yaw and `FUN_00022bd9` builds the yaw-only basis, so the bolt
direction is that basis' row 2 after the pitch and yaw.

**Clipping to the slot (`FUN_00035aae`).**  The segment is passed to the slot clipper.  If the
start is in no slot, or the end is still in the start's slot, it is kept whole.  Otherwise the
clipper walks the start slot's first panel list (skipping `flags & 0x40`): for a panel the ray
enters (`dot(dir, normal) < -0x10` in 2.14) it intersects the ray with the panel plane, tests the
hit inside the convex polygon (`FUN_00036cec`), pushes the hit `0x3D0` (0.0149 world units) back
along the panel normal and returns it; when no panel takes the hit, `FUN_0003eeb4` bisects the
segment twelve times and returns the last point still inside the slot.  The clipped endpoint is
what the draw uses, so the bolt stops at the tunnel wall rather than running 14.9 units through it.

**Drawing the bolt (`FUN_0003db46`, branch `+0x28 != 0`).**  The draw transforms the segment to
view space (`FUN_0002227b`), normalises its direction (`FUN_000223b0`) and **rejects** it when the
view-space z exceeds `0x3FFD` (0.99982, 2.14).  `FUN_000226b6` builds a basis from the direction:
row 0 is `normalize(view-forward x dir)` (the constant vector is `(0, 0, -1)`, and the negated
cross `(0,0,-1) x dir` is `forward x dir`), row 1 is `row 0 x dir`.  `FUN_000193c3` tests the
view-space start
against row 1; if it is on the positive side, `FUN_00022d61(0x8000)` rotates the basis 180 degrees
about the direction; a start exactly on the plane is rejected after the flip.  The ink is
`0x40 + (rng & 0xF)` - palette indices `0x40..0x4F`, CHICAGO's blue-white ramp.  The segment is
then cut into **eight** pieces (`delta = (end - start) >> 3`), and for each piece the current joint
is the previous joint plus delta plus a jitter along row 0 of `((rng >> 5) + 0x200)` in 16.16
(0x200..0x9FF = 0.0078..0.0390 world units), with the sign alternating positive first (the toggle
at `[0x3e1cc]` is NOTed before the bit-15 test).  Each piece is filled as a four-corner polygon
(`FUN_00019f33`) of half-width `0x40` (0.00098) in view space: `prev -/+ row0*0x40` and
`cur -/+ row0*0x40`, with the bolt's ink.  The draw is a 2D polygon fill after the 3D scene, with
no depth test.

**The port.**  `TrackModel.RefuelSlot` (`Sim/Race/TrackModel.cs`) transcribes `FUN_0003d568`: it
walks `TrackGroupTable`'s slot runs, looks up the first-list panels' material keys in
`TrackGeometry.NameRecords` and keeps the last slot whose name starts `REFUEL 3` (the `.TRC` name
table carries the same uppercase name as the `.MAT` runtime entry).  `TrackModel.Parse` also adds
the group-run boxes to the parsed geometry and keeps the refuel slot's record, so `Contains` and
`TryGetBoxGeometry` answer for it even when the driving graph does not name it.

`RaceRefuelEffect` (`Game/Race/RaceRefuelEffect.cs`) presents the picture.  `RaceSession` now keeps
the `lasl`/`lasr` mount anchors (`LaserMountOf`) and a `FrameSerial` that increments per original
frame.  Each original frame the effect regenerates the bolts of every driver record whose
`State.Drivers.Slot(r)` equals `TrackModel.RefuelSlot` (the machine's own slot word, so the same
drivers the original's occupant list holds), using a local copy of the `FUN_0003667b` LFSR seeded
`0x5A4A`.  The draws are in the original's order: all of the `FUN_0003d8c0` five-draw directions
first (two dead, pitch, yaw, sign), then `FUN_00039aca`'s single slot-light draw (`& 0x3FFF`, exposed
as `RefuelLight` while an active craft makes `RefuelOccupied` true), then `FUN_0003db46`'s per-entry
draw: only an entry that passes the `0x3FFD`/row-1 view checks consumes the ink and eight jitter
draws.  `BoltDirection` transcribes the yaw basis, the pitch about row 0 and the yaw about row 1;
`ClipToSlot` transcribes `FUN_00035aae`/`FUN_0003eeb4` (panel intersection, point-in-polygon,
`0x3D0` skin, twelve bisections); `Ribbon` transcribes `FUN_0003db46` (the `0x3FFD` reject, the
row-1 flip, the eight pieces, the alternating jitter and the four-corner quads).  The quads are
world-space geometry in the view's plane, drawn with the `Slipstream/Tracer` material and coloured
from the track palette's `0x40..0x4F` entries.

The slot's panels are lit while it is drawn: `RaceAtmosphere` computes each refuel-slot panel's
flat/diffuse shade from `TrackShading.SlotLight` with `RefuelLight` when occupied (otherwise the
slot's own `+0x20` word) and stores those raw 2.14 shades in the panel-data texture's `b`/`a`
channels (`NormalY` is now carried by `TrackPanelInstance`).  `PaletteLit` sees the override flag and
maps the shade straight onto `0x40 + 15 * shade >> 14` instead of the record's own ramp endpoints,
which is `FUN_0001abd1(0x40, 0x4F)`'s effect.  In the split screen a second `RaceRefuelEffect` on
`Player 2 Camera` draws player 2's own bolt picture; the two effects put their world-space meshes
on separate unused layers (30/31) and remove the other view's layer from their camera's culling mask
so neither half shows the other view's ribbons, and each camera's `RaceAtmosphere` follows its own
effect's slot light.

Two presentation choices are Tier B.  The original's `0x40` half-width is sub-pixel beyond a
fraction of a unit (the original's span filler lights every pixel a polygon touches), so each end's
half-width is lifted to at least half an original 200-row row (`RaceEffects.RowSize`), like the
port's other primitives.  The original paints the bolt after the 3D pass with no depth test; the
port keeps the Tracer shader's `ZTest LEqual`, which hides the part beyond the tunnel wall the same
way the slot clip already shortens it.  The effect is regenerated once per original frame (the
original's own cadence) and rebuilt from the current craft and camera pose every render frame, so
the bolts follow the interpolated craft.

Tests: `RefuelEffectTests` (the `REFUEL 3` slot on CHICAGO and all ten tracks, the LFSR sequence,
the constants and mount order, the shade-override range, the direction rotations, the ribbon's
reject/width/jitter and the slot clip) and `RefuelEffectPlayModeTests` (a running CHICAGO race with
the player's record put in the refuel slot queues eight entries, rejects the near-forward one,
draws seven ribbons and takes the 41st LFSR draw as the slot light, then loses them outside it).
`SplitScreenPlayModeTests` checks player 2's camera carries its own effect.