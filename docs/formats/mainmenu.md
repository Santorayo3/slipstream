# The front-end menus — the list widget, its bitmaps and the dissolve

Status: **decoded and measured 2026-12-13**; the main menu, the race-type menu and the Two
Players → Split Screen flow are implemented in
[`11_Menus.unity`](../../Slipstream%205000/Assets/Scenes/11_Menus.unity).  This is the first slice of
Step 5 and it names what is built and what is still owed.

## The startup screens (decoded and implemented 2026-12-20)

`SLIP.BAT` ran `LOGO.EXE`, `PLAYGDV.EXE intro.gdv` and then `SLIPSTRM`; the executable itself
first ran `FUN_000565FE` (static `GREMLOGO.SPR`) and `FUN_00056766` (Software Refinery logo and
credits).  The port's startup flow in `00_Boot` is these stages in order, built from the user's
archive by `StartupSequence` after `ContentBoot` opens it:

* **`INTRO.GDV`** - the `PLAYGDV.EXE intro.gdv` cutscene.  `GdvVideoPlayer` plays it (320x180,
  385 frames at 12 fps) with its own sound; any key or click is `PLAYGDV`'s `kbhit` skip, and
  `GdvVideoPlayer.Finished` advances when the last frame ends.  `LOGO_S.GDV`/`LOGO.EXE` is
  deliberately not played: the next stage is the executable's own static Gremlin logo.  The
  cutscene is **optional** (2026-12-21): the port needs only `SLIPCD.RES` and `SLIPSTRM.EXE` from
  the original game, and when the folder has no `INTRO.GDV` this stage is skipped and the flow
  starts at the static Gremlin logo (see [../video.md](../video.md)).
* **Static `GREMLOGO.SPR`** - `FUN_000565FE` (`0x565FE`..`0x56708`): loads `GREMLOGO.SPR` and its
  palette (`0x5664C`), blits it full screen each frame (`0x5667E`), and holds `V` (scancode
  `0x2F`) to print the hidden `Version ID: 24/04/95@14:36:40/CD` line at row `0xBE` (`0x56691`)
  in `SMALL.FNT` solid ink `0xFF` centred across `0..0x13F` (`0x5662C`..`0x56638`).  The nine
  scan codes at `0x5673A` (`0x19,0x1E,0x14,0x19,0x23,0x12,0x26,0x1E,0x31` = `PATPHELAN`)
  toggle `[0x5400C]` (`0x566C5`), selecting the alternate credit table; a mismatch resets the
  sequence (`0x566CC`).  Enter (`0x1C`) or the left mouse button (`0x80`) at `0x566DD` leaves for
  the refinery screen.
* **Software Refinery screen** - `FUN_00056766` (`0x56766`..`0x56A9A`): loads `SHADE1.FNT`
  (`0x567C7`), `SOFTLOGO.SPR` and uploads its palette (`0x56808`/`0x56813`), sets the text box
  centred in `0..0x13F` (`0x567E3`..`0x567FE`), loads `SPDTEST.MAT` (`0x56888`) and `GLOBE.SHP`
  (`0x568B5`), sets the 3D window centre to `(0x104, 0x28)` (`0x568D1`/`0x568D9`) and plays
  `REFINERY.SMP` once when Sound Effects is on (`0x566B4`..`0x567B1`, handle `[0x56AEC]`).
  Each frame blits `SOFTLOGO.SPR` (`0x56962`), draws the globe at depth
  `max([0x56AF0], 0x898)` where `0x29BA8(0xC8, 0x4074, 0x15E, 0)` ramps 200..16500 over 350 ticks
  at 70 Hz (`0x568ED`..`0x568FE`, `0x569D5`), turns the 18-byte row-major 2.14 matrix (nine signed
  words at `0x56AF4`, initially `0x4000` on the diagonal) with `FUN_00022EB1` then
  `FUN_00022B40` by `(0x4000 * [0x12D70]) >> 14` followed by `FUN_00023003`
  (`0x56934`..`0x56951`), and scrolls the picture by `[0x56AE8]` through
  `FUN_0002D98A`/`FUN_0002D91A` (`0x56967`..`0x569C4`).  The rotation is exact fixed-point, not
  an approximation: `[0x12D70]` is `((ms >> 2) * 65536) / 1000` (`FUN_00012F2C`); for a signed
  angle in `-0x100..0x100` both steps use the linear `FUN_000233AD` sine
  `(angle * 0x6488) >> 14` with cosine 1, and otherwise they call `FUN_00023270`/`FUN_0002329D`
  for sine/cosine.  `FUN_00022EB1` mixes columns 0 and 2 of every row
  (`c0' = (c0*cos + c2*sin) >> 14`, `c2' = (c2*cos - c0*sin) >> 14`), and `FUN_00022B40` mixes
  rows 1 and 2 (`r1' = (r1*cos - r2*sin) >> 14`, `r2' = (r2*cos + r1*sin) >> 14`).
  `FUN_00023003` then normalises **row C** (`FUN_00022734` floor-sqrt with truncating IDIV),
  subtracts `(dot(A,C) * C) >> 14` from row A and normalises A (`FUN_00022460` dot), and sets
  row B to the normalised `C x A` (`FUN_00022407`, arithmetic `SAR 14` per component).
  The texture angle `[0x56AE8]` advances by `(0x5000 * [0x12D70]) >> 14` and is masked to
  `0x3FFF`; `FUN_0002D91A` builds the row-pointer table starting at row
  `scroll = ([0x2C420] * height) >> 14` (rows `scroll..height-1` followed by `0..scroll-1`), so
  the displayed picture scrolls upward by `scroll` rows.  The loop is paced in original 70 Hz
  retrace frames (`SimulationClock`, 14/15 ms per frame), not in rendered frames: `[0x12D70]` is
  built from `delta >> 2`, so feeding sub-4 ms render deltas directly would make rotation and
  texture scroll zero; the port accumulates display time and runs whole 70 Hz frames.  The credits at `0x56B06` (English) or
  `0x56DB8` (alternate, `[0x5400C] != 0`) are 17 NUL-separated entries, each split by CR into two
  lines; the pen starts at row `0xB4` (180) and each CR advances by the font height + 1
  (`[0x29CB6]`; SHADE1 is 6x9 so the lines land on rows 180 and 190).  Each entry stays 2000 ms
  (`[0x56AE4] = 0x7D0`, decremented at `0x5698C`); when the timer goes below zero the pointer
  advances, and an empty next entry ends the screen (`0x569AF`).  Enter or the left mouse button
  also leaves early (`0x56A13`..`0x56A2D`).

The port implements the tables/timer/tween/matrix in
[`RefineryScreen.cs`](../../Slipstream%205000/Assets/Scripts/Game/Menus/RefineryScreen.cs), the 3D
pass in [`RefineryGlobeView.cs`](../../Slipstream%205000/Assets/Scripts/Game/Menus/RefineryGlobeView.cs)
and the sequence in
[`StartupSequence.cs`](../../Slipstream%205000/Assets/Scripts/Game/Menus/StartupSequence.cs) (the
startup canvas is runtime-built in `00_Boot`, like the 3D builders, because it runs before
`11_Menus` loads).  `REFINERY.SMP` is played and stopped by `FrontEndAudio` with the refinery
screen.  The startup canvas uses the same centred 4:3 320x200 frame (`Screen`, scaled 1.2 in Y)
as the front-end screens, with a full-screen black backdrop, so a 16:9 window shows black bars on
both sides; `INTRO.GDV`'s 320x180 picture is placed at rows 10..189 of that frame (no AspectRatioFitter
zoom).  The rotation is the exact 16-bit fixed-point transcription in `RefineryScreen.Rotation`
(including the original trig tables and `FUN_00023003`'s row order); the globe's picture materials
scroll vertically by `-scroll / height` with V repeating and U clamped, matching
`FUN_0002D91A`'s row-table rotation.  Tests: `RefineryScreenTests` (tables, timer, PAT PHELAN,
tween, exact first-frame matrix and texture scroll formula from the harness) and
`StartupSequencePlayModeTests` (the live intro -> static logo -> refinery flow and the centred 4:3
frame).

## The flow

`FUN_000557B6` is the front-end loop.  When the "skip the menus" flag `[0x54004]` is clear it calls
`FUN_0004CD6B`, which is the menu tree; its return value picks the branch at `0x55912`:

| return | row clicked | branch |
|---|---|---|
| 0 | *(Escape at the main menu)* | `0x5592F`, back to the loop |
| 1 | One Player's race type, or Two Players → link → Split Screen → OP21/OP22 | `0x559D8`, dispatch on the mode word `[0x543F0]` |
| 2 | Best Drivers (the tree's else branch, OPT5) | `0x55943` |
| 3 | Saved Game | `0x5596E` |
| 4 | Configuration | `0x5594F` |

`FUN_0004CD6B` itself only chooses *which* list to run.  Each `FUN_0004CF09(tag, rows)` call is one
screen:

| site | tag | rows | rows' labels (MAINMENU.ST0) |
|---|---|---|---|
| `0x4CDB0` | `OPT1` | 5 | One Player, Two Players, Saved Game, Configuration, Best Drivers |
| `0x4CEAC` | `OP11` | 3 | Practice, Single Race, Championship |
| `0x4CE42` | `OP21` | 2 | Head to Head, Single Race |
| `0x4CE06` | `LNK1` | 4 | Split Screen, Serial, Modem, Network |

The port adds a sixth main-menu row, **Quit Game**, after `OPT5`: it uses the archive's unused
sixth button pair `MAINBT_6`/`MAINBTH6` at `(19,123)` 120×15, tag `QUIT` (not in the original
`MAINMENU.ST0/1/2`, so `MenuArt.QuitGameLabels` supplies Quit Game / Quitter le jeu /
Spiel beenden), and `MenuController` dispatches row 5 to `QuitGame` (`Application.Quit`, with a
`QuitGameRequested` event for the PlayMode test).  `11_Menus.unity` carries the authored `Row 6`
under `Start Menu`; the other four original rows remain as above.

The tag is passed as an immediate in reverse byte order (`MOV EAX,0x4F505431` is `"1TPO"` in memory,
i.e. `OPT1`), and `FUN_00028685` walks the `.ST` chunk chain for it (tag `u32`, length `u16`, text,
closed by `FF FF FF FF`).  Selecting a row writes the mode word `[0x543F0]` from the table at
`0x4CEFD` (`0x11`, `0x12`, `0x13` for `OP11`'s three rows) and `[0x54440] = 10` driver records
(`0x4CED6`); the two-player rows map through `0x4CF03` and pick 2 or 10 records.

## The resources

| what | entry | how it is used |
|---|---|---|
| background | `MAINMENU.SPR` | `0x4CF70` loads it, `FUN_00032748` blits it solid at (0,0) every frame |
| font | `MENUFONT.FNT` | `0x4CF4A` loads it; the glyph bytes are palette indices resolved through MAINMENU's palette |
| strings | `MAINMENU.ST0` | `0x4CF34`; the tag is the screen prefix + row number |
| buttons | `MAINBT_1..6.SPR`, `MAINBTH1..6.SPR` | one pair per row: normal and hovered |

The widget loads `MAINBT_<n>` with `0x4D045` (the `_` that is already in the name) and `MAINBTH<n>` with
`0x4D072` (the same name with `H` written over that byte), so the two families differ by one character.
The archive has six of each; the original's largest screen uses five, and the port's main menu uses
the sixth for its Quit Game row.

## The row rectangle is in the sprite

`FUN_0005B87F(spriteHandle)` returns `AX/BX = +0x04/+0x06` and `CX/DX = x + width - 1, y + height - 1`,
i.e. the destination rectangle from the bitmap's own header (docs/formats/spr.md).  The six buttons
carry:

| row | sprite | rect |
|---|---|---|
| 1 | `MAINBT_1` | (19, 28) 120×15 |
| 2 | `MAINBT_2` | (19, 47) |
| 3 | `MAINBT_3` | (19, 66) |
| 4 | `MAINBT_4` | (19, 85) |
| 5 | `MAINBT_5` | (19, 104) |
| 6 | `MAINBT_6` | (19, 123) |

The measured click script's coordinates `(60,33)`, `(60,55)`, `(60,73)`, `(60,92)`, `(60,109)` fall
inside those rectangles, which is the independent check that the header really is the destination.

## The label is stamped into the button bitmap

`FUN_0005B9A4(buttonHandle, string, 0xFFFF, 2)` is called once with the normal handle and once with
the highlighted one (`ROR ESI,16` swaps the packed pair, `0x4D0DD..0x4D0ED`).  It:

1. selects `MENUFONT` (`0x2A5FD`), sets the colour to "as stored" (`0x2A62A`, `0xFFFF`);
2. points the text renderer at the *button's own data* (`0x2C7B7`, row table built by `0x2C786`);
3. sets a text box `0 .. width-1` (`0x2A631`, `AX = 2`, `BX = 0xFFFF` = measure the font);
4. draws the string at `x = 0, y = 2` (`0x29DF4`).

Measured in guest RAM at poll 14 000 000, the "One Player" button (data at `0x3FA5CE4`) holds 417 text
pixels at **x = 15..104, y = 2..13**; `15 = (120 - 90) / 2` and 90 is `FontFile.Measure("One Player")`.
So the text is centred in the bitmap, the pen starts at y = 2, and the picture - not a separate text
layer - is what gets blitted.  The hovered pair carries the identical text (the other bitmap at
`0x3FA55AC`).

`MENUFONT` is 18×13 with proportional advances (docs/formats/fnt.md); its ink indices `0xA5`, `0x69`,
`0x68`, `0x66`, `0x65`, `0x62` and `0x88`, `0x5B`, `0x5D`, `0x47` resolve through `MAINMENU.SPR`'s
palette (`FontPaletteTable` names that screen).

**The port draws that label as a TMP line instead of into the picture.**  `MenuArt.TryBuild` now only
turns the archive's `MAINBT_`/`MAINBTH` bitmaps into sprites, and `MenuRow` owns the line: the box is
the bitmap's own width, the string is centred on `MENUFONT`'s measure, the pen row is 2
(`MenuArt.LabelTop`), and the ink is the font's own indices through `MAINMENU.SPR` - the index path of
`FUN_00032A14`, which is what makes the letters keep their face and shadow.  The dissolve therefore had
to move onto the text: the atlas shader (`Slipstream/TMP Bitmap Palette`) samples the *row's* pattern at
the pixel the row's own blit would be testing (`_RowRect` maps the fragment back into the button and
`_Level` is the row's `[0x4D434]`), so text and chrome dissolve with one sequence, exactly as the
original's single bitmap did.

## Hover

Every frame that has no confirmed selection, the widget reads the mouse position (`FUN_0002011E`
returns the driver's `CX/DX`) and hit-tests the row rectangles (`FUN_0005B84E`: a count followed by
`x1, y1, x2, y2` rects; it returns the 1-based row or 0).  The result is stored at `[0x4D432]`, and
`FUN_0004D2C5` draws row `k` with `MAINBTH<k>` when `k` is the hovered one, `MAINBT_<k>` otherwise.
Hover changes the bitmap only; it does not change the level.

## The screen change is a dissolve, not a fade

`FUN_0003259E(sprite, x, y, level)` blits a sprite through a fixed 16-bit sequence:

```
v = 0x5A4A                       ; reset at the start of every call (0x325BE)
for each pixel, left to right, top to bottom:
    n = v + 1
    v = n >> 1
    if (n & 1) v ^= 0xB400
    if (v < level) store the pixel
```

`level = 0xFFFF` is special-cased to the plain blit at `0x325A2`, so a finished screen is exact.  The
level is the widget's `[0x4D434]`, tweened by `FUN_00029BA8`:

| moment | site | tween |
|---|---|---|
| screen opens | `0x4D13E..0x4D166` | `[0x4D434]` 0 → `0xFFFF` over `ECX = 0x46` = 70 frames |
| row confirmed | `0x4D1C9..0x4D1F0` | back to 0 over the same 70 frames |
| while it runs | `0x4D237`, `0x4D245` | the loop keeps drawing until the level is 0 |

The tween is linear (`FUN_00029C29` builds a 32.32 step, `0x29C58` adds it and snaps to the target on
the last frame).  At the display's 70 Hz that is one second each way.  The background does **not**
dissolve: `FUN_0004D2C5` blits `MAINMENU.SPR` solid first and only the rows go through `0x3259E`, so
the effect is the labels and their button pictures crystallising in (and out) on a steady cockpit.

The confirmed row keeps level `0xFFFF` while the others leave (`FUN_0004D2C5` forces it when
`[0x4D430] != 0`), which is why the chosen entry stays whole through the out-dissolve.

## Input

* **Enter** is scancode `0x1C`, read by `FUN_0002029B` from the game's key table; **the mouse's left
  button is posted into the same table as key `0x80`** by the program's own INT 33h handler at
  `0x1FED6` (`ADD EBX,0x80; OR byte [EBX],3` on press, `AND byte [EBX],0xFC` on release).  The widget
  treats `0x1C` and `0x80` alike: confirm the hovered row.
* **Escape** is scancode `0x01`; `0x4D1A8` exits at once with `[0x4D430]`, i.e. `-1` unless a row was
  already chosen - the way out of the front end.
* The widget also arms a **30 000 ms** idle timer (`[0x4D376] = 0x7530`, decremented by the frame
  delta at `0x4D224`); when the signed word underflows (`0x4D22A`) the widget returns `-1`
  (`0x4D430 = 0xFFFF`), the menu tree hands `-1` on (`0x4CEF8`) and `FUN_000557B6` falls into the
  attract race (see "The attract loop" below).  Only the timer produces `-1`: Escape leaves
  `[0x4D430]` at `0` (or the chosen row), so Escape walks back up the tree.
* **The hidden REFINERY cheat (implemented 2026-12-19).**  Every menu-list loop (`FUN_0004CF09`)
  compares each key scancode against the dword sequence at `0x4CD43` (pointer `[0x4CD67]`, reset
  at `0x4CF25`): `0x13 0x12 0x21 0x17 0x31 0x12 0x13 0x15` = **R E F I N E R Y**, terminated by the
  zero at `0x4CD63`.  A match advances the pointer; a mismatch resets it to `0x4CD43` at `0x4D20E`;
  the terminating `Y` toggles bit 0 of `[0x53FC8]` (`XOR dword [0x53FC8],1` at `0x4D207`) and
  resets the pointer.  The switch is not saved.  While it is set, `FUN_0004D2C5` (the widget's
  draw) blits the message string at `0x4D463` - **"Cheating will get you everywhere."** - in
  `SMALL.FNT` (`[0x54382]`), solid ink `0xFF`, centred across x `0..0x13F`, pen row `EDX = 0xBE`
  (190) (`0x4D2DF..0x4D31E`); every menu drawn by the widget shows it.  The switch's other
  effects: `0x5B1A4` skips Choose Track's `[0x493E6]` confirm gate (locked rows keep their
  `CHTRACKB` overlay), and `0x4C041`, `0x4C0A0`, `0x4C17F`, `0x4C3B2`, `0x4C603`, `0x4C8C2` skip the
  garage's price checks and cash deductions.  The port implements all of these in `CheatState`
  (`Sequence`, `Feed`, `Enabled`), `MenuController.ProcessCheatInput` (physical letter keys in
  scancode order; modifiers ignored so the word types in either case), scene-authored
  `Cheat Message` TMP labels on the four menu canvases (`MenuScreen.RefreshCheatMessage`),
  `TrackSelectScreen.IsRowAllowed` and `VehicleLoadoutScreen.CanPurchase` / `CashAfterPurchase`.
  `MenuTests`, `TrackSelectTests`, `VehicleLoadoutTests` and `CheatPlayModeTests` cover it.

## The attract loop (decoded; implemented 2026-12-20)

When a menu list returns `-1` - only the idle timeout does - `FUN_0004CD6B` returns `-1` (`0x4CEF8`)
and `FUN_000557B6` falls through the menu call (`0x55805`) into the **attract prologue**
(`0x5580B..0x558CB`):

```
0005580b  CALL 0x55e3c / 0x4ae4f / 0x20111   ; the front-end cleanup of the menu screens
0005581a  [0x55919] = [0x5440e]              ; the lap limit is put back at the end
00055826  word[0x5440e] = 1                  ; force ONE lap
0005582f  dword[0x54410] = 1                 ; 0x43EA3: the 15 s TV <-> external view cycle
00055839  dword[0x54414] = 1                 ; quit keys ignored; pause exits the loop
00055843  word[0x50254] = 1                  ; player 1 is on the game's own AI
0005584c  dword[0x543f0] = 0x12              ; Single Race
00055856  dword[0x543f4] = 0                 ; one player
00055860  call 0x242c0(9), +1, repeat while == [0x543fc]; [0x543fc] = AX  ; random track 1..10
0005587a  call 0x242c0(9), +1, repeat while == [0x543f8]; [0x543f8] = AX  ; random vehicle 1..10
00055894  word[0x543fa] = 0
0005589d  word[0x54444] = word[0x54440]      ; the field (ten driver records)
000558b7  CALL 0x58448                       ; build the driver records
000558d1  CALL 0x5a7f8                       ; run the race ([0x543d9] = 0, FUN_000586f2)
000558d9  if AX == 0 -> goto 0x55843         ; normal end: another random race, no results
000558e5  [0x5440e] = [0x55919]; [0x50254] = 0; [0x54410] = [0x54414] = 0; CALL 0x20104
0005590d  goto 0x557d1                       ; back to the front-end loop (the menu)
```

The race itself is the original's ordinary Single Race loop with those words (the words are in
[race-config.md](./race-config.md), "The attract race"):

* `[0x54410]` (read by `FUN_00043EA3` at `0x43FD7`): `[0x43239]` counts down from `0x4E20`, then
  every `0x3A98` ms it toggles `[0x4323D]` and calls `FUN_00044054` with F4 (`0x3E`, TV Camera) or
  F5 (`0x3F`, External Camera) - the race alternates the two views.
* `[0x54414]` (read at `0x58D1F`, `0x58D69` and by the AI at `0x5154F`): the race loop skips the
  Enter / Space / mouse quit tests, and the pause button (`[0x54424] & 8`) leaves the loop by the
  quit path (`0x591CE`, `[0x592D4] = 1`) instead of opening the pause popup; the AI also skips
  its random low-speed control tweak.
* `[0x50254]`: `FUN_000512D9` hands the AI's control triple to the player's craft (`0x512E2`).
* `[0x5440e] = 1`: all ten cars finish after one lap (`0x5A676`), `FUN_0005135E` stops steering a
  finished record (`0x51549`) and the loop runs its normal end (`0x592D4 = 0`).
* **No cockpit, so no sight**: the race screen starts on view 0 (`0x43BEB`), the chase-spring camera
  that hands over to **TV** while `[0x54410]` is set (`0x44C2D`, instead of the cockpit `F1`), and
  `FUN_00043EA3`'s dwell (`0x4E20`, then `0x3A98` ms) calls `FUN_00044054` with `0x3E` (TV Camera)
  or `0x3F` (External Camera) only (`0x43FF7..0x4400A`).  `FUN_000522C0`, which draws the neutral
  sight `NSIGHT.SPR` and the lock `TSIGHT*.SPR`, is called by the cockpit view routine alone
  (`0x44B22`, docs/race-screen.md §7.3) - the attract race shows neither, in any of its views.

The port implements it as:

* `MenuController` (`Game/Menus/MenuController.cs`): `ArmIdleTimeout` at each list screen's entry
  (`0x4CF0F`) and `AdvanceIdleTimeout` (`0x4D224`; the frame delta is the clock's 0..1000 ms word,
  `FUN_00012E7B`); when the signed word goes below zero the widget ends and `EnterAttract` publishes
  `RaceConfig.AttractRace(track, vehicle)` and loads the race scene - the prologue.
* `AttractSequence` (`Game/Menus/AttractSequence.cs`, owned by `GameBootstrap` so it survives the
  race scene loads) is `FUN_000242C0`/`FUN_0002428D`: the 16-bit add-with-carry generator from the
  shipped seed (`0x5A4A`, `0x0248`, `0xB753`) scaled to 0..9, +1, repeated while equal to the word
  it replaces.  The port's front end is C# and has no guest RNG, so the generator starts from the
  image's seed; the original's state there is whatever its own menu path left (one global
  `0x24254..58` shared with the face animation, the intro waits, the preview music pick and the
  race).  **Accepted 2026-12-21**: the picks are the demo race's track and vehicle only - no player,
  no gameplay state - so the values need not match the original's session; the rule does, and it is
  the original's (`MenuTests.TheAttractSequenceFollowsTheGamesGeneratorAndNeverRepeatsAWord`).
* `RaceConfig.AttractRace` + the native `slip_race_config.attract` (tools/recomp32/plugin32.c):
  the words are written into the Single Race fixture `race-0x12.slips32` before the guest starts,
  and the field is rebuilt from the guest's own shuffled vehicle table at `0x586C9` with the
  picked vehicle in record 0 and the remaining entries in the AI records (`FUN_00058448`'s
  rule for that craft, each AI record's weapon block rebuilt from the vehicle tables).
* `RaceSession`: in an attract race the pause key leaves for the menu; when the race loop returns it
  reads `[0x592D4]` - 0 repeats the attract race with `AttractSequence.NextRace()`, 1 returns to the
  menu.  No results screen and no best-lap update runs for the attract race, and no sight is drawn:
  `RaceSight` follows the machine's view word and draws in the cockpit view only.

Tests: `MenuTests` (the config and the generator) and `AttractFlowPlayModeTests` (the menu's timeout
and the attract race's words on the machine).

## What the port implements (2026-12-13)

`11_Menus.unity` holds **one Canvas per menu**: `Start Menu` (`OPT1`..`OPT5`) and `Race Type`
(`OP11`..`OP13`), both over `MAINMENU.SPR`.  The frame is the original's: 320x200 mode 13h shown on a
4:3 CRT, so one column is 5/6 of a row (the same `RaceHud.PixelAspect` the race screen uses).  The
rows keep the original's own pixel numbers and the 320x200 rect is stretched vertically to the 320x240
design frame the CanvasScaler declares, which makes the picture 4:3 and each pixel 5/6 as wide as it
is tall.  `MenuArt` builds each row exactly as the widget does - the rectangle from the sprite header
and the archive's own `MAINBT_`/`MAINBTH` bitmaps - and `MenuRow` puts the current language table's
label over it as a TMP line with `MENUFONT` (the box, measure and pen row above), which `MenuDissolve.shader` runs on the
picture and `Slipstream/TMP Bitmap Palette` on the text, with `MenuController` tweening the level
0 → 0xFFFF and back over 70 steps.  `MenuTests` pins the three measurable parts against the original:
the sequence's first values, the level's "draw when below" rule, and the label's box, measure and
417 ink pixels (with the bitmap proved unmodified).

One Player opens the race-type screen; the Two Players link-type menu keeps **Split Screen** only
(the original's Serial / Modem / Network rows are removed - not implemented),
Split Screen opens `Head to Head / Single Race`, and both mode rows lead into the split-screen front
end (below).  Saved Game shows the six-slot load screen (`FUN_00053318`, [save-game.md](./save-game.md));
Best Drivers opens the fastest-laps screen (`BestDriversScreen`, `docs/formats/results.md`).  Confirming a race type records
the mode word (`0x11`/`0x12`/`0x13`) and the ten-record field (`0x4CED6`) and, for **Practice**
(`0x11`, `0x55A16`) and **Single Race** (`0x12`, `0x55ADF`), opens the vehicle showroom
`FUN_000458C8`; the showroom's Accept leads to the track list (`FUN_0005AD44`).  **Practice then
starts the race directly** (`0x55AD0`): there is no garage (`FUN_0004BAEE`), no countdown/key
recorder (`0x5BC8C`) and no results screen - `[0x54444]` = 1 record is built by `FUN_00058448` and
the race runs from the `race-0x11.slips32` fixture with the showroom's craft written into record 0's
vehicle word and `[0x543F8]` (`docs/formats/race-config.md`, "Where the setup begins", and
`MenuController.StartPracticeRace`).  Single Race opens the garage after the track list.  The
**Championship** row (mode `0x13`) opens the showroom, sets the round (`[0x543FE]`, 1) and the
round's track (`byte[0x54E0F + round]`, track 6 Arizona for round 1), builds the ten driver records
and calls the track introduction `FUN_000573b7` (`0x55C09`).  The introduction screen - the globe
with the reporter, the caption script and the voice sample - is implemented in
[track-intro.md](./track-intro.md).  It is followed by the 3D track preview `FUN_00057a79`
([track-preview.md](./track-preview.md)), the commentator's `*IN1` report (`FUN_000573b7` with
EBX = 1) and the garage (`FUN_0004BAEE`).  The series itself - points and prize money, the
standing order, grid reversal, the next round's introduction without the showroom,
Championship Positions and Final Positions - is implemented (2026-12-19, see
[results.md](./results.md) section 1.4 and [race-config.md](./race-config.md)); the Save Game
screen it offers (`FUN_00053536`) and the main menu's OPT3 Saved Game screen (`FUN_00053318`)
are implemented too ([save-game.md](./save-game.md)).

**Two Players → Split Screen (2026-12-17).**  The branch is read out of `FUN_0004CD6B` and
`FUN_000557B6` and transcribes as:

| step | site | what happens |
|---|---|---|
| OPT2 row 2 | `0x4CDDC` → `0x4CE06` | opens **LNK1..LNK4** (`Split Screen / Serial / Modem / Network`); the row writes `[0x543F4]` (1..4) at `0x4CE22` |
| Split Screen row 1 | `0x4D4B2` | `FUN_0004D485` answers EAX = 0, EBX = 1; `0x4CE30..0x4CE42` writes `[0x54402] = 1` and opens **OP21..OP22** (`Head to Head / Single Race`) |
| OP21 row 1 / OP22 row 2 | `0x4CE5E..0x4CE7F` | `[0x54440]` = 2 (Head to Head) or 10 (Single Race); both rows map through `0x4CF03` to mode `0x12` (`[0x543F0]`); `FUN_00059AE3` returns 0 for link modes 0/1 |
| mode branch `0x12` | `0x55ADF..0x55B3B` | showroom `FUN_000458C8` for player 1 (`0x55AE9`, AX = `[0x53FDC]` = 0) → `[0x543F8]`; with `[0x543F4] == 1` the showroom runs again for player 2 (`0x55B11`, AX = player 1's vehicle → `[0x457F4]`, result `[0x543FA]`) |
| track list | `0x55B33` | `FUN_0005AD44` once → `[0x543FC]`; a return of 0 restarts the mode branch at `0x55ADF` (player 1's showroom) |
| driver records | `0x55B4E..0x55B68` | `[0x54444] = [0x54440]`; `FUN_00058448` builds the two/ten records (player 1's `+0x02` = 0, player 2's = 1) |
| garages | `0x55B72`, `0x55B85` | `FUN_0004BAEE(1)` then, for split screen, `FUN_0004BAEE(2)`: the same garage for each player's record; Start Race returns from it |

The port's `MenuController` implements this with two additional menu canvases in `11_Menus.unity` -
`Two Players` (`LNK1` only, Split Screen - the Serial / Modem / Network rows are removed from the
scene, not implemented) and `Two Player Type` (`OP21`..`OP22`) - the existing `VehicleScreen`
run twice with `[0x457F4]`'s reserved craft (`CAR<n>P1.SPR` at the `0x47128` table position, refused
by the pointer) and the title's split-screen alternation (`TITL` ↔ `PLY1`/`PLY2`, gated on
`[0x543F4] == 1`), the existing `TrackSelectScreen` once, and the existing `VehicleLoadoutScreen`
twice (player 1's Start Race opens player 2's garage with player 2's craft).  Player 2's Start Race
publishes the split-screen `RaceConfig` and loads `20_Race` (2026-12-18: docs/formats/race-config.md
"Two players", docs/race-screen.md §8.1).  Escape returns from each child list to
its parent (`LNK1` → `OPT1`, `OP21` → `LNK1`, `OP11` → `OPT1`).

The driver-profile content found in the data - the `VIEWCAR` portraits, biographies and voice
line, and the `CH_TEAM` showroom panel - is implemented in `VehicleScreen`/`VehicleView` (there
is no separate driver-profile `.ST` table in the archive).  The vehicle screen's remaining
omissions (its 1000 ms idle timeout, the panel's own per-craft sample, the fan/jet animation and
the view model's mesh-chain question) are listed in
[vehicle-select.md](./vehicle-select.md) section 9.  The attract timeout is implemented (2026-12-20, "The attract
loop" above).  The original's Serial / Modem / Network
link screens will not be implemented, and their rows are removed from the port's `Two Players`
menu.  Saved Game (`FUN_00053318`/`FUN_00053536`) is implemented
as the scene-authored `Saved Game` canvas in `11_Menus.unity` ([save-game.md](./save-game.md)).
Configuration is now its own additive scene (`docs/formats/configuration.md`), and the
language switch is implemented (`Localisation` reads `mainmenu.st0`/`.st1`/`.st2` through
`ConfigurationSettings.Changed`; the rows relabel live).  Best Drivers is a scene Canvas in
`11_Menus.unity` (`docs/formats/results.md`), which is also where a new fastest-lap entry's name
is typed.

**Scene-authored UI (2026-12-17).**  Every front-end screen in `11_Menus.unity` is pure uGUI scene
content: the Start Menu and Race Type rows and their TMP labels, the Vehicle Select images/crafts/
title/portrait/model window/slot and View-description labels, the Track Select starfield/globe/title/
ten rows and their TMP labels, the Track Introduce starfield/globe/title/reporter face and its nine
caption line pairs, and the garage layers and labels are serialized references on their screen
components.  No screen constructs a UI `Image`, `RawImage` or TMP label at run time; `ScreenText`
only places text in its measured box.  (The one run-time UI object is the gamepad highlight box of
`UiHighlightBox` - one semi-transparent `#fea700` `Image` placed under the highlighted option's
text, over its button graphic; it is port chrome, not screen content, and is described in
`docs/unity-plan.md` section 6.)  (`VehicleModelView` and `TrackGlobeView` remain 3D content
builders: their cameras/globe/mesh children are assembled from the archive at run time, as the race's
track hydrators are.  The startup screens in `00_Boot` are also built at run time by
`StartupSequence`, because they run before `11_Menus` loads.)  `MenuScreen`, `VehicleScreen`,
`TrackSelectScreen`, `TrackIntroScreen` and
`VehicleLoadoutScreen` listen to `ConfigurationSettings.Changed` (subscribing/unsubscribing with
their lifetime) and re-read the language table in place.

**Not implemented (inventory 2026-12-20).**  The `FUN_0004E98C` "Enter Code" screen (`CWL.ST0`,
`CWLBOX.SPR`, `SLIPSTRM.CWL`, called from the widget at `0x4CFAB` when `[0x54300] != 0`; the flag
has no writer found in the image) is not built.  The `.bat`'s `LOGO.EXE`/`LOGO_S.GDV` Gremlin
cutscene is deliberately skipped in the startup flow, which uses the executable's static
`GREMLOGO.SPR` screen instead; `INTRO.GDV` does play (see "The startup screens" above and
[../video.md](../video.md)).  The `2PLAYER` (baud/port), `LINKSET` (address/IRQ/dial), `CONNECT`
and `WAITING` tables
belong to the unimplemented link modes; `FUN_0004DB5F` is their text-entry screen, not a garage
grid ([garage.md](./garage.md) section 1).  The attract race draws the HUD and gauges: `FUN_000586f2`
passes EBX=0 to `FUN_00043B4A` at `0x58947`, clearing `[0x43233]` (the no-text-HUD flag is only set
by the preview `FUN_00057a79`; [../race-screen.md](../race-screen.md) section 6).  Escape at the
main menu is inert in the port: the original runs the `0x5592F`
cleanup and returns to its front-end loop at `0x557BD`.
