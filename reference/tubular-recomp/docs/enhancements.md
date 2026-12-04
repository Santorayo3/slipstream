# Game enhancements

Changes that go **beyond** the original 1994 program.  Everything here is additive:
the recompiled game must still behave exactly like the original bytes (the oracle diff
in [oracle.md](oracle.md) stays clean), so each entry lists what it touches, how it is
verified, and what a user has to know.

The original game is unchanged unless noted; the port's own runtime
([../src/recomp](../src/recomp)) implements the additions.

| # | change | state |
|---|--------|-------|
| 1 | `settings.ini` - the OPTIONS page survives a restart | done |
| 2 | CUSTOM OPTIONS in the main menu: a page of sub-menus (difficulty, display, audio) | done |
| 3 | 60 Hz presentation: every refresh shows the freshest game state | done |
| 4 | Smooth scrolling: the playfield camera slides between guest frames | done |
| 5 | 16:9 aspect: the playfield extends to the right, menus/cinematics/mode-12h screens stay 4:3 | done |
| 6 | A real cursor in the menus: the entry under it is clicked | done |
| 7 | A debug level select: `F1`..`F11` in the main menu start level 2..12, `F12` the final battle | done |
| 8 | A shield: the `SHIELD` row of CUSTOM OPTIONS and its bar (beside the panel in 16:9, in the viewport's top corners in 4:3) | done |
| 9 | Sound effects that the original driver silenced are audible | done |
| 10 | The arena's permanent laser in the final battle is muted | done |
| 11 | `SFXFix`: sound effects no longer cut each other off | done |
| 12 | The remastered soundtrack (`MUSIC` row, `[Sound] Music`) | done |
| 13 | SFX and music volume (`SFX VOLUME` / `MUSIC VOLUME` rows, `[Sound] SFXVolume`/`MusicVolume`) | done |
| 14 | `RENEW SHIELD`: a full shield at the start of every level (`[Gameplay] RenewShield`) | done |
| 15 | `LIVES`: how many ships a game starts with, including unlimited (`[Gameplay] Lives`) | done |

---

## 1. `settings.ini` - the options of the main menu are saved

**Problem.**  The original game keeps its options only in memory (four words of
`DGROUP`), so every start begins with the compiled-in defaults:
difficulty *Easy*, player 1 *Mouse*, player 2 *Keyboard*, sound *MusicAndFx*.

**Change.**  The runtime keeps a human-readable copy next to the executable and
applies it before the guest boots.  Nothing in the recompiled code changes: the four
option words are poked into `DGROUP` in `machine_boot()` and mirrored back whenever the
game writes one of them.

### Location

`settings.ini` in the directory of the executable that runs the game - `build\` in a
normal checkout, next to `tubular.exe` / `part2.exe`.  It is created on the first start
(and on the first start after deleting it) and rewritten every time an option changes in
the game's OPTIONS page.  Like everything in `build\`, it is generated and not tracked by
git.

`PART1.EXE` (the publisher logo) has no options page, so it neither reads nor creates
the file.

### Format

```ini
; Tubular Worlds - saved settings
;
; These are the options of the game's OPTIONS page.  The game writes this
; file whenever you change an option there, and reads it when it starts,
; so you can also edit the values by hand between runs.
; A ';' or '#' starts a comment - also at the end of a line.

[Difficulty]
; Level selects how hard the worlds are.
;   Easy | Normal | Hard
Level=Easy

[Controls]
; What each player steers with.
;   Keyboard | Mouse | Joyport1 | Joyport2
; Joyport1 is the first stick on the gameport, Joyport2 the second one.
ControlsPl1=Mouse
ControlsPl2=Keyboard

[Sound]
;   NoSound | MusicAndFx | FxOnly
Sound=MusicAndFx
; Music selects the soundtrack: the AdLib music the game plays itself, or the
; remastered .OGG file of the same name from assets/music.
;   Original | Remaster
Music=Remaster
; SFXVolume and MusicVolume set how loud the sound effects and the music
; are: 1 is very quiet (but audible), 10 is full volume.
;   1 .. 10
SFXVolume=10
MusicVolume=10

[Video]
; Fullscreen fits the picture to the monitor at its original 4:3 aspect
; (the default); Windowed shows it in a normal window (--scale sets its
; size).
;   Yes | No
Fullscreen=Yes

; Scale is the exact zoom of the windowed picture in screen pixels: the window is
; 320x240 times Scale (2x = 640x480, 5x = 1600x1200), the same on any display.
;  1x | 2x | 3x | 4x | 5x
Scale=2x

; Motion and Aspect are the other CUSTOM OPTIONS rows (see changes 3, 4 and 5).
Motion=Interpolated
Aspect=16:9
```

| section | key | values | game option |
|---------|-----|--------|-------------|
| `[Difficulty]` | `Level` | `Easy` (0) ?? `Normal` (1) ?? `Hard` (2) | the menu row called *level* (`DGROUP:0x86f5`) |
| `[Controls]` | `ControlsPl1` | `Keyboard` (0) ?? `Mouse` (1) ?? `Joyport1` (2) ?? `Joyport2` (3) | player 1 control (`DGROUP:0x86f9`) |
| `[Controls]` | `ControlsPl2` | same | player 2 control (`DGROUP:0x86fd`) |
| `[Sound]` | `Sound` | `NoSound` (0) ?? `MusicAndFx` (1) ?? `FxOnly` (2) | sound mode (`DGROUP:0x8701`) |
| `[Sound]` | `SFXFix` | `No` ?? `Yes` (default) | port setting, no menu entry (see change 11) |
| `[Sound]` | `Music` | `Original` ?? `Remaster` (default) | port setting (see change 12) |
| `[Sound]` | `SFXVolume` | `1` ?? `10` (default) | port setting, the `SFX VOLUME` row (see change 13) |
| `[Sound]` | `MusicVolume` | `1` ?? `10` (default) | port setting, the `MUSIC VOLUME` row (see change 13) |
| `[Gameplay]` | `Shield` | `None` ?? `Invul` (default `Big`) | port setting, the `SHIELD` row (see change 8) |
| `[Gameplay]` | `RenewShield` | `No` ?? `Yes` (default) | port setting, the `RENEW SHIELD` row (see change 14) |
| `[Gameplay]` | `Lives` | `0` ?? `9` (default `2`) or `Unlimited` | port setting, the `LIVES` row (see change 15) |
| `[Video]` | `Fullscreen` | `Yes` (default) ?? `No` | port setting (see change 2) |
| `[Video]` | `Scale` | `1x` ?? `5x` (default `2x`, also `2`) | port setting, the `SCALE` row: the exact window size in screen pixels, `320x240 * Scale` (see change 2) |
| `[Video]` | `Motion` | `Original` ?? `Interpolated` ?? `Extrapolated` | port setting (see change 4) |
| `[Video]` | `Aspect` | `16:9` (default) ?? `4:3` (also `Wide`/`Normal`) | port setting (see change 5) |

Rules of the parser (`src/recomp/settings.c`):

* names are case-insensitive; the plain numbers in brackets also work (`ControlsPl1=1`);
* section names are for readability only - the keys are matched by name, so a missing
  or renamed section header does nothing;
* unknown keys and unknown sections are ignored (so extra notes can be added freely);
* a value that is not understood keeps the default and prints one warning to stderr;
* `part1.exe`, `part2.exe` and the oracle all derive the path the same way, so a
  `--mem-hash` comparison of the recompiled build against the original bytes uses the
  same options on both sides (PART1 has no options page and ignores the file).

### The sound option needs a second word

The game re-reads the sound mode from its own "effective mode" word (`DGROUP:0x52c0`)
every time the menu opens (`0x7946`: `MOV AX,[0x52c0]; MOV [0x8701],AX`), and the
startup sound probe writes that word from the detection result (1 = card found,
0 = none).  So patching only the option word is not enough - it would be replaced on
the first menu entry.

The runtime therefore

* applies the saved sound mode to `0x52c0` as soon as the probe has run, and
* treats a change as the player's choice only while the OPTIONS page is open
  (`DGROUP:0x844e != 0`); outside the page a differing option word is the menu's own
  copy and is put back to the saved value.

A detected mode of 0 (no card - `--no-sound`) is left alone: the game then behaves like
the original machine without a card, and the file is **not** rewritten, so a
`--no-sound` test run cannot wipe a saved "music and fx".

### Implementation

| file | role |
|------|------|
| [src/recomp/settings.c](../src/recomp/settings.c) | parse / write / watch the four option words |
| [src/recomp/settings.h](../src/recomp/settings.h) | `settings_init`, `settings_apply`, `settings_poll`, `settings_print` |
| [src/recomp/machine.c](../src/recomp/machine.c) | `settings_apply()` at the end of `machine_boot()`, `settings_poll()` once per frame, and the exit report line |
| [src/recomp/main.c](../src/recomp/main.c), [src/recomp/frontend_win.c](../src/recomp/frontend_win.c) | `settings_init(argv[0])` before boot |
| `tools/recomp/build.ps1`, `tools/oracle/build-oracle.ps1` | compile the new module |

The exit report ends the game-state block with a line such as (one line in the log,
shown wrapped here; the fields after `sound` came with later changes)

```
  settings: level=Normal controls=Keyboard/Joyport2 sound=FxOnly display=windowed scale=2x
            motion=Interpolated aspect=16:9 shield=None renewsh=off lives=2 sfxfix=on
            music=Remaster sfxvol=10 musicvol=10 (E:\...\build\settings.ini)
```

### Verification

* first start without the file creates it with the compiled-in defaults;
* hand-editing the file and starting the game pokes exactly those values into
  `DGROUP:0x86f5/0x86f9/0x86fd/0x8701` (checked with `GUEST_SAMPLE`);
* `Sound=FxOnly` survives the menu entry: after frame 7 000 both `0x8701` and the
  effective mode `0x52c0` read 2, and the file is unchanged;
* changing *sound* on the OPTIONS page (cycle `2 -> 0`) moves both words and rewrites
  the file to `Sound=NoSound`, keeping the other keys;
* `--no-sound` (no card) leaves `0x52c0` at 0, shows the saved option in the menu and
  does **not** rewrite the file;
* `part1.exe` neither reads nor creates the file;
* with a non-default `settings.ini` the recompiled build and the oracle still produce
  identical `--mem-hash` lines (both apply the same patch), and the windowed
  `tubular.exe` reports the loaded values in its exit log.

---

## 2. CUSTOM OPTIONS in the main menu (a page of sub-menus)

**Problem.**  The main menu is drawn and driven by translated code (`0x7946`: four
entries, selection bound `DGROUP:0x8451` = 3, `sel == 1/2/3` hardcoded to the actions),
so a fifth entry cannot be added there without patching the translation.

**Change.**  The port draws nothing of its own.  It **rebuilds the data the guest
renders** and lets the guest draw, animate and steer it: once the guest's own menu text
is on its way in, the port replaces the glyph list with its own five rows (the four
originals on the options page's 12-pixel grid plus `custom options` between `OPTIONS`
and `1 PLAYER`), hands every glyph the animation state the guest's text builder would
have given it, points the selection marker at a table of its own and translates the one
confirm the guest has no action for.

```
    OPTIONS                <- original, moved up six pixels
    CUSTOM OPTIONS         <- new entry, right below OPTIONS
  > 1 PLAYER               <- the selection the original menu starts on
    2 PLAYER
    EXIT TO DOS
```

The entries therefore fly in letter by letter with the rest of the menu, in the guest's
font and colours, with the guest's marker sprite and its own up/down handling.

### The label list

The menu text is a glyph list at `DGROUP:0xB892`: `0x5e` records of `0x19` bytes, one per
character, terminated by a record whose first byte is 0 (`0xfdb6` fills it from the
string at `0x8494`, `0xfe58` then copies the font descriptor in).

| offset | meaning |
|--------|---------|
| `0` | active flag (1) |
| `1` | glyph index (`a`..`z` = 0..25, digits = `0x1a`+, punctuation above) |
| `2..3` | x, `4..5` y (the drawn position, rewritten by the animation) |
| `6..7`, `8..9` | the same position in 1/16 pixels, which `0xff17` integrates |
| `0xa..0x18` | font/animation descriptor: velocity x/y, acceleration x/y, colour, duration, start delay, fade step |

The rows of the original list sit on `y = 108/120/132/144`, centred on `x = 166`.

`anim_setup()` gives a row everything `0xfe58` would: the descriptor words (read from
`0x878b`, the block the guest hands to `0xfdb6`), the per-glyph delay (`index * 5`), and
the position the flight starts from.  That last one is not a constant - `0xff17` moves a
glyph by `n*v + a*n*(n+1)/2` sixteenths of a pixel, so with the menu's descriptor
(`v = 41, -82`, `a = -1, 2`, `n = 41`) a glyph starts 51 pixels left and 102 pixels below
its row and is walked home; the port computes that sum and offsets every record by it.
The colour fades the same way, stopping at `0x10` - the value `0xff17` tests for "already
faded" - which is also what a row gets when it is placed without animation (the value
column of the page when it is toggled).

`menu_is_ours()` checks the 43 glyphs against the text the port wrote; `menu_recognised()`
accepts the guest's own list as soon as its first three glyphs spell `opt`.  Positions are
never tested: they move during the flight.  Rebuilding from constants (rather than editing
what is there) means a rebuild that lands *inside* the guest's own build is repaired on the
next frame instead of leaving half-shifted rows behind.

### The selection marker

The guest draws the marker from the table at `[DGROUP:0x8452] + sel*4 -> (x, y)`: it
loads the word there and blits its own marker sprite.  The port points `0x8452` at a table
of its own - eight `(x, y)` pairs in spare DGROUP at `0xE000`, above everything the guest
uses - and rewrites it every frame (`x` = label left minus 8, `y` = the row).  The guest
indexes it exactly like the original table, so the marker cannot land on a stale or
neighbouring entry no matter what the selection does, and the last entry is repeated so
even an out-of-range selection stays on screen.

The port also raises the selection bound `0x8451` to 4 while its list is up, so the guest's
own up/down handling reaches the new entry.  It never restores that bound or the table
pointer itself: the guest writes both whenever it loads the menu (3, `0x8460`), the
options page (4, `0x8470`), a game or the hall of fame (`0x8484`).

### How the actions reach the guest

Navigation - up/down, the key repeat delay (`0x8454`/`0x8458`), the beeps - is the
guest's.  The mouse uses the cursor of change 6 instead of its motion (which no longer
reaches the guest while a menu screen is up), and the gameport keeps steering and
confirming.  Only the confirm is translated: `Enter`, or a
mouse/gameport button edge, is taken by the port and the **guest's index** is written to
`DGROUP:0x8450` before Enter is tapped (`kbd_push(0x1c)` + break):

| menu entry | guest index | guest action |
|------------|-------------|--------------|
| `OPTIONS` | 0 | opens the original options page |
| `CUSTOM OPTIONS` | - | the port's own page (below) |
| `1 PLAYER` | 1 | starts a one-player game |
| `2 PLAYER` | 2 | starts a two-player game |
| `EXIT TO DOS` | 3 | leaves the game |

Because `CUSTOM OPTIONS` took index 1, the rebuild also moves the selection the guest set
when it loaded the menu (`0x8450 = 1`) to 2, so the menu still starts on `1 PLAYER`.

Three details make the tap behave:

* the guest only accepts a confirm once its text has finished flying in (`0x844f` is 0
  until then and `0x7bbd` busy-waits instead of dispatching), and while a record still has
  a running animation the port *passes the key and the buttons through* instead of taking
  them: that is exactly what the guest uses to skip the animation (the 600 steps of
  `0x80df` in that busy-wait).  A click or `Enter` during the flight therefore skips it
  and does not start a game;
* the confirm is delivered on the *next* frame, after the port has cleared the idle timer
  and the demo flags (`0x8455`, `0x8459`, `0x845a`), set the input flag (`0x844f = 1`) and
  re-armed the repeat delay (`0x8458 = 0x14`), so a stick that is being deflected cannot
  move the selection out from under the guest's dispatch;
* the port takes the buttons away from the guest only while it owns the confirm (its list
  is up and standing still); a press that starts before that belongs to the guest.  A press
  the port takes stays taken until it is released - even if the port's own action (opening
  the page, which starts its own animation) would otherwise hand it back, because the guest
  would read the same press again as a confirm of row 0.  Buttons that were already down
  when the menu appeared are not a press either: the port seeds its edge detector with the
  current state and only accepts a press that starts afterwards, mirroring the guest's own
  `0x8454 & 0x10` latch.  The sticks always pass through, so the
  guest's own steering works everywhere; the mouse's motion is replaced by the cursor of
  change 6 on the menu screens and passes through everywhere else.

While the list on screen is not the port's (the attract demo runs inside the same menu
loop), the port neither writes nor consumes anything.

### The CUSTOM OPTIONS pages

A second kind of glyph list page in the same style, one level deep: the root page names
the three groups (plus KEYBINDINGS, change 17) and everything else lives in a sub-page of
its own, with `EXIT` as the last row.

```
CUSTOM OPTIONS        DIFFICULTY            DISPLAY               AUDIO
  DIFFICULTY            LIVES   2             FULLSCREEN  WINDOWED  MUSIC         REMASTER
  DISPLAY               SHIELD  BIG           SCALE       2X 640X480 SFX VOLUME   10
  AUDIO                 RENEW SHIELD YES      MOTION      ...       MUSIC VOLUME  10
  KEYBINDINGS           EXIT                  ASPECT      ...       EXIT
  EXIT                                        EXIT
```

The root page is a centred menu like the main menu's entries (rows `y = 110`, `122`,
`134`, `146` - the block is centred against the tallest page, DISPLAY); a sub-page is
laid out like the guest's options page - label column
`x = 102`, value column `x = 206` (there has to be room for `MUSIC VOLUME`), `EXIT`
centred - and its rows are centred vertically on the 12-pixel grid (`y = 110/122/134`
for three rows, `y = 116/128` for two, `104/116/128/140` for four, `104/116/128/140/152`
for five, `98/110/122/134/146/158` for the six-row KEYBINDINGS page), four pixels higher
than the guest's own page so `EXIT` stays clear of the copyright lines at the bottom.
The marker sits to the left of each row (label left minus 8), exactly like the guest's
own.

```
DIFFICULTY page:  LIVES        2/3/4/5/U/0/1                 <- change 15
                  SHIELD        NONE/SMALL/MEDIUM/BIG/INVUL  <- change 8 (default BIG)
                  RENEW SHIELD  NO <-> YES                    <- change 14 (default YES)
DISPLAY page:     FULLSCREEN  FULLSCREEN <-> WINDOWED
                  SCALE       1X 320X240 -> 2X 640X480 -> 3X 960X720 -> 4X 1280X960
                              -> 5X 1600X1200
                  MOTION      INTERPOLATED -> EXTRAPOLATED -> ORIGINAL
                  ASPECT      NORMAL (4:3) <-> WIDE (16:9)
AUDIO page:       MUSIC       REMASTER <-> ORIGINAL      <- change 12
                  SFX VOLUME   1 .. 10                   <- change 13
                  MUSIC VOLUME 1 .. 10                   <- change 13
```

Every page ends in `EXIT`: on a sub-page it returns to the root page (with the root's
selection unchanged), on the root page to the main menu - `Escape` does the same.  The
guest draws and steers the pages: the port sets the selection bound (`0x8451`) to the
current page's row count minus 1, so the same up/down code (keys and stick; the pointer
hovers the row under the cursor, change 6) moves between the rows with its own beeps and
repeat delay, and the port supplies the list, the marker entries and the confirms:
`Enter`/a button opens a sub-page or cycles a row's value, `EXIT` goes one level up, and
the pages keep resetting the idle timer (`0x8455`) so no attract demo can start
underneath them.  Leaving the root page rebuilds the menu with its flight again, exactly
as the guest does when its own options page closes.

The pages' text flies in like everything else - a sub-page simply starts its own flight
when it opens - and because the port leaves the input flag (`0x844f`) to the guest, the
marker only appears when the flight is over - the same as on the original options page.  A
press during the flight skips it (see above) instead of selecting anything.

All six values are stored in `settings.ini` (`[Video] Fullscreen`, `[Video] Scale`,
`[Video] Motion`, `[Video] Aspect`, `[Gameplay] Shield`, `[Sound] Music`), so they survive
a restart, and the windowed frontend follows them within one frame (change 4 describes
what MOTION does, change 5 what ASPECT does, change 8 what SHIELD does, change 12 what
MUSIC does).  SCALE is the exact integer zoom of the windowed picture in **screen
pixels**: one unit is 320x240 (the game's 320x200 with the CRT's 1.2 vertical
correction), so the window is 640x480 at 2x and 1600x1200 at 5x, on any display - the
DPI is not applied, so a HiDPI monitor gets a physically smaller window at the same
scale.  2x is what the port always used, so that is the default; fullscreen ignores the
value, and `--scale N` overrides it for one run.  The row shows the size it gives
(`5X 1600X1200`).

### Fullscreen

`build\tubular.exe` switches the window to a borderless fullscreen window on the monitor
it is on and fits the picture to it at its original **4:3 aspect**, centred, with black
bars on the sides of a widescreen monitor.  The 320x200 mode is a 640x400-dot picture of
a 4:3 raster, so its pixels are 5/6 as wide as they are tall - not square; the frontend
stretches the 200 lines by 1.2, exactly as the CRT did.  `StretchBlt` runs in
`COLORONCOLOR` (nearest neighbour), so nothing is filtered or blurred.  A 640x480 mode
is 4:3 already.  On a 1920x1080 monitor the picture is 1440x1080; on a 2560x1440 one it
is 1920x1440.  Windowed mode uses the same aspect: the client is `320 * scale` by
`240 * scale` in physical screen pixels - the `SCALE` row of the CUSTOM OPTIONS `DISPLAY`
page, `1x`..`5x`, `[Video] Scale`, default `2x` (a 640x480 window); `--scale N` overrides
it for one run, and the row shows the size the value gives.  In
16:9 mode the client is the same
height with a 16:9 width (`853x480` at scale 2), so 4:3 content is
pillarboxed inside it (see change 5).

### Detection

The port works on the menu while the guest's menu tick callback is installed
(`DGROUP:0x5c4a == 0x7ff8`), the options page is closed (`DGROUP:0x844e == 0`) and the
hall-of-fame name entry is not active (`DGROUP:0x879c == 0`) - and, within that, only
while its own list is the one being displayed.

### Implementation

| file | role |
|------|------|
| [src/recomp/overlay.c](../src/recomp/overlay.c) | list rebuild, animation state, marker table, CUSTOM OPTIONS page, confirm translation |
| [src/recomp/overlay.h](../src/recomp/overlay.h) | `overlay_tick`, `overlay_active`, `overlay_owns_input`, `overlay_key`, `overlay_print` |
| [src/recomp/machine.c](../src/recomp/machine.c) | `overlay_tick()` per frame, `overlay_key()` in `kbd_push()`, mouse/gameport *button* masking while the port owns the confirm, exit report line |
| [src/recomp/settings.c](../src/recomp/settings.c) | `[Video] Fullscreen` and `[Video] Scale` parse/write, `settings_fullscreen()` / `settings_set_fullscreen()`, `settings_scale()` / `settings_set_scale()` |
| [src/recomp/frontend_win.c](../src/recomp/frontend_win.c) | borderless fullscreen, 4:3 aspect fit, the window size of `[Video] Scale` (`WM_APP_SCALE`), follows the settings once per frame |

`overlay.c` is compiled into the recompiled build **and** into the oracle (both build
scripts list it), so a change here needs `tools\recomp\build.ps1` *and*
`tools\oracle\build-oracle.ps1` before comparing hashes - otherwise the two sides differ
by the port code itself.

### Verification

* the dumped menu shows `OPTIONS`, `CUSTOM OPTIONS`, `1 PLAYER`, `2 PLAYER`,
  `EXIT TO DOS` on the 12-pixel grid in the guest's font, and frames inside the flight
  (6 620, 6 680) show the new row's letters arriving in sequence between the `OPTIONS`
  row and `1 PLAYER` - the entry is part of the guest's own animation;
* a dumped `0xB892` after the flight holds 43 glyphs with `y = 102/114/126/138/150` and
  the 1/16-pixel copies equal to the row positions times 16;
* the marker sits on `CUSTOM OPTIONS`, `OPTIONS` and `EXIT TO DOS` after one up, two ups
  and two downs, and moving the cursor over the menu moves it row by row (change 6) -
  never anywhere else;
* skipping works exactly as before: `--mouse 300:0:0:1:2` (the intro) plus a second
  input brings the menu up at frame 709 instead of 832, the same for `Enter` and a gamepad
  button, and a press at frame 900 (mid-flight) makes the text ready at 902 instead of
  1 083 - with the menu still up, no game started;
* a click held from the intro through the menu appearing does nothing, a click during the
  text flight does nothing, and a click after it starts a one-player game - the same for
  `Enter` (`--press 1200:1c`);
* the cursor works the whole way through: moving it hovers a row, a click on `1 PLAYER`
  or `2 PLAYER` starts that game (`0x52c2` = 1 / 2), a click on `OPTIONS` opens the
  guest's own page, and a click on `CUSTOM OPTIONS` - selected with the cursor, whether
  the motion and the click arrive in the same frame or not - opens the port's root page,
  whose next click (row 0) opens `DIFFICULTY` and cycles `SHIELD`;
* `--press 7200:50 --press 7300:1c` starts two players, `--joy 0:32768:32768:0
  --joy 7200:32768:32768:1` one player, and `EXIT TO DOS` ends the guest at frame 7 401
  with machine exit code 3 - the frame and code the oracle reports;
* up + Enter opens `CUSTOM OPTIONS`: the dumped `0xB892` holds `DIFFICULTY`, `DISPLAY`,
  `AUDIO`, `EXIT` centred on `y = 110/122/134/146`, the text flies in without a marker
  and the marker appears once it has landed; the guest's own down/up moves it between the
  four rows (bound 3, nothing else is reachable) and Enter on `DISPLAY` opens its page
  (`FULLSCREEN WINDOWED`, `SCALE 2X 640X480`, `MOTION ...`, `ASPECT ...`, `EXIT` on
  `y = 104/116/128/140/152`, bound 4), Enter on `SCALE` cycles `1X`..`5X` and re-sizes the
  window while it writes `Scale=` to `settings.ini`, Enter on `MOTION` cycles the mode and
  writes it to `settings.ini` while the
  row keeps the settled colour, Enter on `EXIT` returns to the root page with the list
  rebuilt and the marker back on `DISPLAY`, and Enter on the root's `EXIT` returns to the
  menu with the marker back on `CUSTOM OPTIONS`; `Escape` does the same one level at a
  time; `DIFFICULTY` and `AUDIO` have four rows on `y = 110/122/134/146` with bound 3;
* `OPTIONS` still works - the guest page opens, animates, takes its own input and, on
  `EXIT`, returns to the menu where the entry is rebuilt and the marker lands on
  `1 PLAYER` (the guest's own post-page selection);
* `--mem-hash` is identical between the recompiled build and the oracle for 60 000 frames
  of the attract loop, 14 000 frames of the same loop, and 11 400 frames of menu
  navigation + `CUSTOM OPTIONS` + all three sub-pages + every toggle + leaving the pages +
  starting a game (the two runs must start from the same `settings.ini`: MOTION is not a
  parity setting and it changes the `MOTION` row's text, so a different starting value
  changes the page's flight length).

---

## 3. 60 Hz presentation: every refresh shows the freshest game state

**Problem.** The guest latches a picture once per emulated vertical retrace - 70.09
times a second (`vga_latch_frame`) - and the window can only show what Windows'
compositor refreshes: 60 times a second on a 60 Hz screen, 144 on a 144 Hz one.  The
windowed frontend used to wake on the guest's latch, compose the picture immediately
and then call `DwmFlush()`; which picture a refresh received was decided by where the
two clocks happened to be when the flush returned, and the compose happened as *early*
as possible after a latch instead of as *late* as possible before the refresh.  The
picture on screen was then on average 22.4 ms - about 1.6 guest frames - behind the
machine (measured over 1 400 frames of the attract loop: `picture age mean 22.4 ms,
max 32.7 ms`).

**Change.** The presenter no longer follows the latch, it follows the compositor's
refresh grid:

* it asks DWM for the refresh period and the last vertical blank
  (`DwmGetCompositionTimingInfo`, `qpcRefreshPeriod`/`qpcVBlank`) and keeps its own
  grid of deadline times, re-anchoring to DWM whenever the two are more than 2 ms out
  of phase (a mode change, a resize, a refresh it missed).  Re-deriving the deadline
  from `qpcVBlank` every frame instead makes DWM's prediction wiggle, which composes
  twice into one refresh and leaves the next one empty - that was the first version;
* it sleeps until `lead` before the next refresh - the longest compose of the last 32
  (measured 0.7 ms mean, 2.5 ms max) plus 1.5 ms for the compositor to pick the surface
  up - and composes there, so the newest picture the guest has produced is the one that
  appears.  Sleeps are millisecond sleeps (`timeBeginPeriod(1)`), the last 2 ms are a
  yield loop;
* a refresh for which no newer picture exists is skipped and the screen keeps the
  picture it has, so on a screen faster than the game (144 Hz) every guest picture is
  still shown exactly once, on a refresh boundary, instead of being composed two or
  three times;
* when DWM has no timing information at all (compositing off, a remote session) the
  presenter falls back to the old latch-driven path by itself.

The machine is not touched: this is the presentation of the picture, so guest RAM, the
video card and every register are exactly what the original produces (the oracle diff
stays clean), and the game keeps its original 70.09 Hz step.

### The single black frame (fixed)

Moving the compose to just before the refresh exposed a second problem that the old
timing had been hiding: `blit()` painted the **whole client black** (the letterbox
around the 2240x1400 picture on a 2560x1440 screen) and only then `StretchBlt`ed the
picture over it - two drawing operations.  A compositor refresh that falls between the
two puts the black fill alone on screen, which is the occasional completely black,
single-frame flash.

It was invisible before because the old presenter composed about 16 ms after a latch,
far from any composition.  Composing just before the refresh - the point of the change
above - happens right next to one, so the slow phase drift between the game's 70.09 Hz
and the compositor's 60 Hz moved that two-operation window across the composition
deadline a few times a second.

The bars never change while the geometry stays the same, so they are now painted only
when the picture geometry changes (`blit_fill_w/h/ox/oy/dw/dh`), forced by `WM_PAINT`
and by the fullscreen toggle.  A present is then exactly **one** `StretchBlt`, and there
is no state in which the client is black.

| exit report | old | now |
|---|---|---|
| `client fills` in a 1 000-frame run | 1 005 (one per present) | 3-4 (one per geometry) |
| `compose` cost | 0.7 ms | 0.7 ms |
| `picture age` | 9.6 ms | 9.5 ms |

`TUBULAR_FILL_EVERY=1` brings the old two-operation present back for an A/B, and the
`client fills` counter is part of the exit report.

### What this can and cannot smooth

The gain is in *which* state each refresh shows, not in how often the game advances.
The game's motion is produced by guest code into VRAM and is quantised to whole
framebuffer rows and whole pixels: the camera is the CRTC start address together with
the attribute controller's pixel panning, which moves in whole bytes (4 pixels) plus
0..3 pixels of panning and never by a fraction of a pixel - the level moves it once
per tick (measured in the playfield: `0x00001979 -> 0x0000197a -> ...`, one pixel per
frame while the ship idles, a row per frame or two when it flies) - and the tube, the
ships and the enemies are drawn per tick by `FUN_0000_1a7c`/`FUN_0000_1d24` and the
sprite blitters (`FUN_0000_2e8b`/`FUN_0000_2e9b`).  A 60 Hz refresh can therefore only
ever show 60 of the 70.09 states the machine produces per second - one in seven is not
displayed, and one refresh in six shows a two-step jump (two pixels of camera or one
extra game step of the ships) instead of one.  That is exactly the frame-dropping a real
70 Hz VGA forces on a 60 Hz monitor, and no presentation change can remove it: there is
no state *between* two ticks to show, and the playfield camera cannot sit between two
pixels.

What can be removed is the part the frontend *was* adding on top: a randomly chosen
picture per refresh and up to a full guest frame of extra delay.  (The other candidate -
faking a sub-row camera by stretching the playfield over one duplicated line - was
rejected: it distorts the picture by a whole row, and on this screen the status panel
below the line-compare split would shimmer.)  Measured with `TUBULAR_PRESENT=legacy`
(the old loop) against the new one, both over frames 1-1 400 of the same attract loop
(`latched=1303 changed=1290` on both sides, so the two runs produced the same pictures),
same machine, 60 Hz compositor:

| exit report line | old (latch-driven) | new (refresh grid) |
|---|---|---|
| `blits` / `new frames` | 1137 / 1133 | 1124 / 1122 |
| `mean gap` / `max gap` | 17.6 / 31.0 ms | 17.8 / 34.0 ms |
| `picture age` | **22.4 ms** mean, 32.7 ms max | **9.7 ms** mean, 28.3 ms max |
| `composes late` | not measured | 2 of 1 124 |
| `refreshes without a new picture` | not measured | 125 (the guest latched 1 303 pictures for 1 400 frames) |
| `compose` | 0.7 ms + a blocking `DwmFlush` (16.0 ms mean as measured) | 0.7 ms mean, 2.6 ms max |

The picture is therefore about 13 ms - almost a whole guest frame - more current than
before, which is what the eye notices as input lag and as "the ship answers a beat
late".  The refresh statistics are printed at exit (see below), so any machine can be
measured the same way.

### Implementation

| file | role |
|------|------|
| [src/recomp/frontend_win.c](../src/recomp/frontend_win.c) | `render_main`: the refresh grid, `lead`/`work_lead`, `sleep_until`, the skip and the late-compose recovery; `record_present` for the statistics; `frame_latched` timestamps the latch |

Nothing else changes: `machine.c`, `vga.c`, the generated code, the headless frontends
and the oracle are untouched, and the windowed frontend is not part of the oracle, so
no build script needs a new file.

Diagnostics:

* `TUBULAR_PRESENT=legacy` runs the old latch-driven loop (for the A/B above);
* `TUBULAR_FILL_EVERY=1` runs the old two-operation present (black client fill, then the
  picture), which is what produced the single black frame described above;
* `TUBULAR_PRESENT_LOG=1` writes one line per compose
  (`present N shown=... work=... stale=... period=...`), which is what the table was
  computed from.

The exit report now ends the frontend block with

```
  frontend: refresh 59.95 Hz
  frontend: present: 125 refreshes without a new picture, 2 composes late,
            picture age mean 9.7 ms max 28.3 ms, compose mean 0.7 ms max 2.6 ms
```

`picture age` is the honest number: it measures the time between the guest latching
that picture and the refresh that puts it on the screen.

### Verification

* `--mem-hash` over 2 000 frames is identical between the recompiled build and the
  oracle (`part2.exe` and `part2-oracle.exe`), i.e. the machine is untouched;
* the black flash: the composited screen (what a screen recording sees) was sampled for
  6 s of solid gameplay with the window on top, three times per present variant -
  `TUBULAR_FILL_EVERY=1` (the old two-operation present) produced a black frame in
  **every** run, the single-operation present **none** in all three, while the exit
  report shows `client fills=3` instead of one fill per present;
* `build\tubular.exe` plays: a `--press 7100:1c --fast-until 10400` run reaches the
  level, the level is drawn, the ship and the enemies move, and the exit report shows
  the numbers above (`1 composes late`, `picture age mean 9.4 ms max 17.7 ms`);
* the A/B table above, measured with the two `TUBULAR_PRESENT` modes on the same
  machine;
* `--frames` still leaves the last picture on the window, `--fast-until` still runs
  the guest unpaced (the presenter skips its composes for that stretch, so the
  fast-forward is not limited to 60 Hz), and the CUSTOM OPTIONS page still switches
  fullscreen/windowed within one refresh.

---

## 4. Smooth scrolling: the playfield camera slides between guest frames

**Problem.**  The guest advances 70.09 times a second and the compositor refreshes 60
times a second, so the playfield camera moves by a non-integer number of guest pixels
between two refreshes.  The camera **is** the picture: the CRTC start address and the
attribute controller's panning register say which pixels the beam shows, and the game
moves them by its own scroll step - one pixel sideways, one whole 320-pixel row up or
down.  At 60 Hz that means five refreshes advance by one pixel and the sixth by two: a
sawtooth of one guest pixel (7 output pixels at 7x) that is the scrolling judder.

**Change.**  The windowed frontend slides the finished picture by the fraction of a guest
pixel the camera has moved since the frame it shows, at *output* pixel granularity:

* **capture.**  At every retrace latch `vga_capture_frame()` renders the picture into a
  ring of CPU buffers (12 of them, `frontend_win.c`) together with the camera it was
  latched with: `cam_x = S % 320`, `cam_y = S / 320`, `S = 4 * start + pan`, i.e. the
  level position of the picture's first pixel.  The playfield is captured with a guard of
  4 guest pixels around it, so the picture can be slid without reaching the end of the
  image, and the status panel below the line compare split is captured as it is.  The
  guard *rows* are real level - the rows above and below the window, which the game has
  already drawn - but the guard *columns* repeat the picture's own edge column: the camera
  runs along the level as a linear stream, so the pixel next to a row in memory is the end
  of the row above (and the pixel after it the start of the row below), never the
  neighbouring picture column.  Sliding by less than a pixel exposes one or two *output*
  pixels of the guard, and with the address-adjacent pixel there that showed up as a thin
  line of an unrelated colour along the left edge - measured on a latched picture, the
  first column of the guard differed from the picture in 96% of the rows while ordinary
  neighbouring columns differ in 30-45%.  Repeating the edge column makes the exposed sliver
  invisible.  The capture costs 180 us on the guest thread, once per guest frame (not once
  per refresh).
* **camera samples.**  The samples are timestamped twice: the wall clock the presenter
  walks, and the guest clock.  The camera is interpolated on the **guest** clock - the
  game produced it evenly, while the pacing that keeps the guest on the wall clock
  corrects in milliseconds - and the wall-minus-guest offset is smoothed over about a
  second, so the jitter of the pacing loop cannot reach the picture.
* **interpolation.**  The game's camera is quantised twice (whole pixels, whole ticks),
  so the samples read `108, 109, 109, 110, 110` - a staircase, and interpolating between
  two of those reproduces the staircase's uneven velocity.  The corners of the staircase
  do lie on the real motion, so a least-squares line through the last five corners (per
  axis, `cam_fit`) is the camera's real position and velocity; it is evaluated at the aim
  time - one guest tick (plus 1.5 ms) before the refresh, so both surrounding pictures
  exist - and clamped to within half a pixel of the two surrounding samples, so a stop or
  a turn cannot overshoot.  The result is quantised once to the output pixel grid, never
  accumulated, so a long slow scroll cannot drift.
* **presentation.**  One present is two clipped `StretchBlt`s: the playfield (guard
  included) is drawn at `playfield rectangle - translation + rounding`, and the status
  panel is drawn exactly where the line compare split puts it, from the capture past its
  guard columns, so the panel is neither moved nor shifted.  Both rectangles are clipped
  to fixed areas, so the boundary never moves and no client pixel is left undrawn; nothing
  is stretched or duplicated, so pixel art stays crisp.
* **special cases.**  Interpolation history is dropped (a "reset") when the mode, the
  split or the level changes, when a picture was not captured, when the camera jumps
  (a level transition, a teleport, a warped level), when two pictures are more than one
  scroll step apart, and when the language switch `--fast-until` leaves the paced
  presentation.  The level is double buffered, so consecutive pictures alternate between
  two buffers a whole number of level rows apart and a raw row delta of that size is no
  motion at all.  That distance is *measured*, not assumed: it is the median of the last
  16 raw deltas, because the delta is the distance plus the tick's own scroll step, and it
  is 384 for one level and 385 for another.  A single wrong value is not a small error -
  the buffers alternate every frame, so it turns into a phantom one-row scroll every
  frame, which is exactly the one-pixel vertical bounce a fixed 385 produced on a level
  whose buffers are 384 rows apart.
* **the guard rows are real level.**  The rows just outside the window are the level the
  game has already drawn (it draws the strip it needs one frame ahead), and the status
  panel is copied untouched.  Measured over consecutive pictures: the pixels of the visible
  window and of those rows agree with the neighbouring picture to within the moving
  objects.  The columns are not level memory, as described above, and repeat the edge.

**Modes.**  `[Video] Motion` in `settings.ini`, the CUSTOM OPTIONS page's MOTION row,
`--smooth original|interpolated|extrapolated` or `TUBULAR_SMOOTH`:

| mode | what it shows | added latency |
|------|---------------|---------------|
| `Original` | whole latched pictures, exactly as before | none |
| `Interpolated` | the camera between the two surrounding pictures | one guest tick (15.8 ms) |
| `Extrapolated` | the camera predicted from the last corners to the refresh itself | none |

Extrapolation is capped at one guest tick of prediction and falls back to the newest
picture's own camera when the corners cannot be fitted, and the prediction error is
reported.  It is the mode for players who feel the extra tick; `Interpolated` is the
default because it cannot guess wrong.

**What this cannot do.**  Ships, enemies and projectiles are still drawn by the guest at
70.09 Hz, so they keep their own 70/60 beat; only the playfield slides.  The slide is a
translation of the finished picture, so an object that is *stationary relative to the
screen* keeps its position exactly (it moves with the picture) while the background
slides behind it - which is what makes the scroll smooth.  A refresh the compositor never
got is still a missed refresh: the reported "refreshes missed" counts them, and the next
picture has to make the whole step.

### Measurements

Same guest run in each mode (attract demo with the level scrolling, 10 s each, ~350
presented frames, 60 Hz compositor, `--no-joy`; camera step = physical pixels the camera
advanced between two presented frames, so the ideal value is the same in every mode):

| mode | scale | camera step mean | sd | steps >1 px off the mean |
|------|-------|------------------|----|--------------------------|
| `Original` | 2.5x windowed | 1.46 px | **1.29** | 108 of 359 (30%) |
| `Interpolated` | 2.5x windowed | 1.48 px | **0.53** | 5 of 351 (1.4%) |
| `Extrapolated` | 2.5x windowed | 1.47 px | **0.52** | 1 of 331 (0.3%) |
| `Original` | 7x fullscreen | 4.08 px | **3.45** | 354 of 355 (99.7%) |
| `Interpolated` | 7x fullscreen | 4.09 px | **0.39** | 1 of 355 (0.3%) |
| `Extrapolated` | 7x fullscreen | 4.21 px | **0.79** | 14 of 350 (4.0%) |

The fullscreen rows were measured with the earlier square-pixel zoom (7x on that
2560x1440 monitor); the 4:3 fit now gives 6x horizontally there, which scales the
right-axis steps by 6/7 and leaves the comparison between the modes the same.

The camera advances at 0.59 guest pixels per refresh (35 pixels a second), i.e. 1.46
output pixels at 2.5x and 4.08 at 7x; the remaining spread is the rounding of that
fraction to the output pixel grid (its floor is 0.5 px at 2.5x and 0.35 px at 7x, so the
interpolated rows are within one pixel of the ideal), and the remaining outliers are
missed compositor refreshes (the fullscreen 7x present being 3.1 megapixels of
`StretchBlt`; a run that is also writing client snapshots with `TUBULAR_SHOT` drops to
50 Hz and shows a dozen).  The vertical axis is flat where the camera is not travelling
vertically: `Original` 0.00 and `Interpolated` sd 0.08 (max 1 output px) at 2.5x.  The
picture is *not* older than before (9-14 ms in every mode): the newest picture is shown
and slid, only its *camera* is up to one guest tick behind.

### Implementation

| file | role |
|------|------|
| [src/recomp/vga.c](../src/recomp/vga.c) | `vga_capture_frame()`: the playfield with its guard band, the status panel and the camera of the latched picture; `--dump-capture` writes a capture as a PPM |
| [src/recomp/frontend_win.c](../src/recomp/frontend_win.c) | the camera ring, the guest-clock offset, `cam_fit`, `smooth_present` (two clipped blits), the mode switch, the statistics |
| [src/recomp/settings.c](../src/recomp/settings.c) | `[Video] Motion`, and the CUSTOM OPTIONS row that cycles it |
| [src/recomp/machine.c](../src/recomp/machine.c) | `--dump-capture`, `--cam-log` (one line per latched frame with its camera) |

Diagnostics: `TUBULAR_PRESENT_LOG=1` writes one line per present
(`slide N shown=... tex=... latch=... px=... cam=... camera_age=... ev=...`),
`TUBULAR_SHOT=prefix` writes up to twelve numbered snapshots of what the *client* shows
(`prefix_0001.ppm`, one every 0.5 s), which is how the two defects below were pinned down
without depending on the window being on top, and the exit report gained

```
frontend: motion=interpolated, guest clock 70.09 Hz (14.268 ms per picture),
          latched 70.20 Hz, presented 59.62 Hz
frontend: camera: 352 slid presents, 3 interpolation resets, 1 slides refused,
          capture 179 us mean 291 us max, delay 15768.1 ms
frontend: camera step right between presents (physical px): mean 1.48 sd 0.53
          min 0.00 max 3.00, 5 of 351 more than 1 px off the mean
frontend: camera step down between presents (physical px): mean 0.00 sd 0.08
          min -1.00 max 1.00, 0 of 351 more than 1 px off the mean
```

A slide is *refused* (the latched picture is shown unslid) when the interpolated
camera ends up further than the guard band from that picture's own camera - a sample the
fit could not reconcile - and a camera step is only counted between two pictures that
continue each other, so a reset or a teleport cannot swamp the statistic.

The headless build's `--cam-log` prints `cam N t=<guest s> mode=13 start=... pan=...
x=... y=... split=...`, which is how the camera's own behaviour was established: the
game scrolls one pixel per two ticks, wraps x at 320 without moving the picture, and
alternates two picture buffers whose rows are 384 (one level) or 385 (another) apart.

**What two rounds of play turned up.**  Two things were wrong in the first version, and
both were found by comparing captured state rather than by looking at the screen:

* the vertical bounce.  `--cam-log` shows the raw camera y alternating between the two
  buffers on every frame (`y=404`, `y=20`, `y=404`, ... - 384 rows apart, which is *no*
  motion), while the learned buffer distance had been locked to 385 by an earlier level.
  The leftover 1 row per frame came out as a one-guest-pixel up-and-down bounce of the
  whole playfield, 7 output pixels at 7x, and it never recovered because the delta still
  matched the learned distance within the tolerance.  The distance is now the median of
  the recent measurements, so it re-learns and cannot be off by one for long;
* the thin line at the left edge.  A snapshot of the client (`TUBULAR_SHOT`) showed a
  one-output-pixel column at the picture's left edge whose content differed from its
  neighbour in 96% of the rows while every other column inside a guest pixel was
  identical, and whose content matched the picture's right-hand columns one row up.  That
  is the horizontal guard reading the address before the row - the end of the row above -
  and it is right for the *stream* but unrelated to the picture *beside* it.  The guard
  columns now repeat the edge column (see the capture bullet), and the same snapshots show
  no seam column at all.  The status panel was shifted by the same four guard columns
  (its blit started at source column 0 instead of past the guard), which moved "1P" 28
  output pixels to the right at 7x; it is aligned now.

### Verification

* `--mem-hash` over 6 000 frames is identical between `part2.exe` and
  `part2-oracle.exe` with this change in place: the machine is untouched, the capture
  only reads the latched snapshot;
* the mode can be switched while the game runs (CUSTOM OPTIONS -> DISPLAY -> MOTION): the value
  cycles `INTERPOLATED -> EXTRAPOLATED -> ORIGINAL`, is written to `settings.ini`, and
  the frontend follows within one refresh (the exit report names the mode it used);
* `--frames` still leaves the last picture on the window, `--fast-until` still runs
  unpaced (no capture happens while it does), `TUBULAR_PRESENT=legacy` still selects the
  latch-driven loop, and the intro, the menus and the 640x480 screens are presented from
  the whole latched picture exactly as before (`camera: ... slid presents` only counts
  the playfield screens);
* the numbers in the table above are the exit report of six runs
  (`--fast-until 11500 --press 7100:1c --smooth <mode>`), two per mode.

---

## 5. 16:9 aspect: the playfield extends to the right

**Change.**  The CUSTOM OPTIONS `DISPLAY` page gained an `ASPECT` row in the same style as the
others: `NORMAL` (4:3, the original picture) or `WIDE` (16:9, the default).  It is stored as
`[Video] Aspect=16:9|4:3` in `settings.ini` and can be toggled while the game runs.

In `WIDE` the **scrolling playfield** is rendered 432 pixels wide instead of 320: the
original picture is left-aligned and the extra 112 pixels show more of the level, the
enemies and the tunnel.  Menus, the attract intro, the level-intro screen and the
GET READY / GAME OVER cards keep the original 320-pixel picture and are pillarboxed
(black bars left and right) inside the 16:9 window; the status panel stays the original
320 pixels wide and is centred.

### Why 432 and not 426.67

A mode X picture is 320x200 at a 5:6 pixel aspect, so exact 16:9 would be 426.67
pixels.  The level's 8-bit shadow buffer is addressed in 16-byte segments
(`row = W bytes = W/16 segments`), so the width must be a multiple of 16: **432**
(16.2:9) is used and the picture is fitted to the 16:9 window, a 1.25% horizontal
difference that is below one output pixel at normal window sizes.

### How the width is changed

The visible picture is one linear pixel strip: screen row `y` begins at `S + W*y`
and the game paints world-x straight into it.  Widening is therefore a change of the
row geometry in the playfield renderers:

* `tools/recomp/patch-wide.py` rewrites the constants of the translated playfield
  routines (tile strip painters `0x19c1`/`0x1a7c`, the shadow tile/tube blitters
  `0x1d24`/`0x2ebd`/`0x2e1e`, the sprite display list `0x4d06`, the sprite clippers
  `0x5203`/`0x5184`, the single-sprite blitter `0x4f1c`, the scroll math `0x512b`,
  the row-offset table `0x1950`, and every other blitter that indexes that table) to
  the runtime globals `g_pf_w` (320 or 432), `g_pf_row` (80 or 108), `g_pf_rm1`,
  `g_pf_wm1`, `g_pf_wrap` and `g_pf_spawn`.  In 4:3 the globals hold the original
  values, so the generated code computes exactly what the original bytes do.
  The row loop of the tile blitter `0x2e1e` is listed as a **separate function**
  (`0x2e8b`) in the disassembly, because `0x2e1e` handles its eight-row group inline
  and jumps into `0x2e8c` for any other row count.  It needs the same rewrite as its
  parent: unpatched, the first and last *partial* tile-row group of every painted
  strip advanced 80 plane bytes per row while the rest of the picture advanced 108,
  which drew a diagonal smear through the top (and bottom) rows of the playfield that
  followed the horizontal scroll.  Any further split like that is found by looking at
  the jump targets that leave a rewritten function's own byte range.
* `wide_level_begin()` runs at the start of the level layer setup `0x1732` - after the
  level-intro screen, before the layer records and the row table are built - and
  selects 432/108 when `Aspect=16:9`.  `wide_level_extra_paint()` then paints the
  columns the original 320-wide initial draw left out, and `wide_single_buffer_fix()`
  keeps the playfield record on `0x536`.
* `wide_level_end()` runs at the start of `0xf848`, which paints the **GET READY /
  GAME OVER cards** - the static `320x200` pictures (`TEDIT/MAP/MAP9A.DAT`) shown when
  the ship is lost and when the level is given up - and puts the geometry back to
  320/80.  The cards are drawn by the same strip renderers as the playfield, so with
  the wide geometry they took 54 tiles per row from a 40-tile source: the picture sat
  left of centre (its glyphs are centred on x = 160) and the last 112 columns showed
  the *next* source row, which is where the stray "G" at the right edge came from.  The
  cards are 4:3 screens like the menus, so they are pillarboxed again; the next level's
  `0x1732` selects the wide geometry again.  Because the guest's status panel keeps the
  plane row stride it was drawn with, `vga_playfield_set()` moves the panel rows below
  the line-compare split to the new stride when the width changes - otherwise the
  panel that the card takes over from the last playfield frame is read with the wrong
  pitch and falls apart into stripes.
* `wide_world_begin()` runs at the start of `0x8cac`, which paints the **WORLDS
  transition screen** shown between the worlds (the `WORLDS.SHP` picture with its own
  `Worlds.zmp` music).  It is a static 320x200 picture drawn by the same strip
  renderers, and it starts right after the last level of a world - whose wide geometry
  is still selected - so it has to go back to 4:3 here as well.  Left wide, the picture
  sat left of centre with a seam at x = 320 and the right-hand columns showing the next
  source row.  The new world's first level selects the wide geometry again at `0x1732`.
* the attract demo draws a level of its own, through frame loops of its own (`0x8026`,
  `0x82e0`, `0x86d1`, `0x8e97`, `0xfad9`).  They swap `DGROUP:0x1d8a` exactly like the
  level loop, so `wide_single_buffer_fix()` is inserted at the end of **every** function
  that writes both records, not just `0x12a1`; and their sprite routines `0x8b65` /
  `0x8fa9` clip against a rectangle they store in `DGROUP:0x6a52..0x6a58` whose right
  edge is the literal picture width `0x140`, so that one follows `g_pf_w` as well
  (otherwise an object the wider view reveals disappears at x = 320).
* the spawn horizon at `0x13e0` (`BP = (player_x + 0x148) >> 3`) becomes
  `g_pf_spawn = W + 8`, so the tile script spawns everything the wider view shows
  before it enters the screen; objects therefore have their full behaviour from the
  start (no frozen fallback is needed).

### The 64 KB/plane limit and the single buffer

The original packs two playfield strips (records `0x536` and `0xb4b`, 384 rows apart)
into the 64 KB per plane the guest can address.  At 432 px/row two strips need ~83 KB,
which does not fit (the limit is the guest's 16-bit VRAM addressing and 16-bit CRTC
start register, not host RAM).  In 16:9 the port therefore uses one strip: it keeps
`DGROUP:0x1d8a` on `0x536`, and the 432-px strip fits with room to spare.  The runtime
latches a complete frame at vertical retrace, so the displayed picture is still one
consistent frame - the double buffer guarded a real CRT scanning memory while the CPU
drew, which does not happen in the snapshot presenter.

### The playfield shadow buffer

The game keeps a 384-row copy of the playfield (one byte per pixel, `DGROUP:0x7f`) and
uses it for two things: the vertical tube copy (`0x1d24`) duplicates rows across the
384-row wrap, and the sprite restore (`0x4d06`, `0x50d9`) puts the background back under
a sprite's previous rectangle.  Its rows follow the picture width, so at 432 px it needs
384 * 432 = 165,888 bytes.  The **allocation** does not follow it: the table the game
runs at startup (`DS:0x00db`, through `int 21h` AH=48h) reserves the 4:3 size, `0x1f40`
paragraphs = 384 * 320 bytes, and the level's sprite banks are placed immediately behind
it at `0x861d` (the player's own sprite data at `0x861d0`).

At 432 px/row the buffer grows by `0x940` paragraphs and would cover those banks.  The
final battle's arena is the only level whose camera scrolls *down* (its mode-7 camera
script at `0xa9f9` turns the path vertically), so its vertical tube copy is the only one
that runs over the rows which coincide with the sprite bank - and it overwrites them.
The ship then disappears while its display-list entry is still written, because `0x40e0`
reads an empty sprite; nothing else notices, the bank is overwritten in place.

`wide_level_begin()` therefore points `DGROUP:0x7f` at segment `0xc000` - free RAM above
the VGA window (the buffer ends at `0xe8800`, below the `0xf0000` IRET stub the runtime
installs) - whenever a level starts wide, and back at the segment the DOS allocator
handed out when it does not.  Every reader and writer of the buffer goes through that
word (the image contains no hardcoded `0x66dd`), so the move is invisible to the rest of
the game and leaves a 4:3 run byte-identical to the original bytes.  The guest's
allocation itself stays where it was, so the buffers behind it keep their 4:3 addresses.

### Presentation

The windowed frontend fits **only the wide playfield** (432x200) to 16:9; everything else
keeps the shape the CRT gave it.  A 320x200 menu, cinematic or WORLDS transition screen,
and a 640x480 mode-12h screen (PART1's publisher logos, which run before the game and
are presented by the same window) stay 4:3.  In 16:9 mode the client is 16:9; those
screens are pillarboxed inside it, the playfield fills it, and in fullscreen the playfield
fills the monitor.  The rule is `wide_picture(w, h)` - wider than the game's 320 pixels
*and* no taller than its 200 lines; testing the width alone mistook the 640x480 logo
screens for the wide playfield and stretched them to 16:9.  Their pixels were square on
the CRT (640x480 is 4:3 already), so the 4:3 fit leaves them unstretched, while the
320x200 picture is scaled 1.2 times taller than wide, exactly the 5:6 pixel of mode
13h/X.  The window opens
at the saved shape (`settings_load_video()` reads `[Video]` before the window exists, so
it does not have to grow into it on the first present) and keeps it when it comes back
from fullscreen.  The camera interpolation from change 4 sees a single buffer (no
384-row alternation), so it tracks the camera's true per-frame step.

The displayed picture is decoded with the row geometry of **its own** frame: the latch
at vertical retrace snapshots the four planes with `g_pf_w`/`g_pf_row` alongside them,
and the scanout, the line-compare split (the centred status panel) and the camera
capture all read those latched values.  The width changes *during* a frame
(`wide_level_begin()` at a level start, `wide_level_end()` for the card screens, the
menu when it opens), so decoding a 320-pixel
snapshot with the live 432-pixel stride would shift the sampled position by 112 pixels
per row and show the previous picture torn into diagonal stripes for one frame.

### Implementation

| file | role |
|------|------|
| [src/recomp/settings.c](../src/recomp/settings.c), [settings.h](../src/recomp/settings.h) | `[Video] Aspect`, `settings_aspect()` / `settings_set_aspect()` |
| [src/recomp/overlay.c](../src/recomp/overlay.c) | the `ASPECT  NORMAL/WIDE` row of the `CUSTOM OPTIONS` -> `DISPLAY` page |
| [src/recomp/wide.c](../src/recomp/wide.c), [wide.h](../src/recomp/wide.h) | level-begin / level-end and world-transition (card screens) / single-buffer hooks, the playfield shadow buffer's segment |
| [src/recomp/vga.c](../src/recomp/vga.c) | `g_pf_*`, the mode X row stride, width, camera decomposition, centred panel, panel row re-stride |
| [src/recomp/cpu16.h](../src/recomp/cpu16.h) | the `g_pf_*` declarations |
| [tools/recomp/patch-wide.py](../tools/recomp/patch-wide.py) | rewrites the playfield constants in the generated C and inserts the hooks |
| [tools/recomp/build.ps1](../tools/recomp/build.ps1) | runs the patcher and links `wide.c` for PART2 and the window |
| [src/recomp/frontend_win.c](../src/recomp/frontend_win.c) | 16:9 client, 4:3 pillarbox, aspect switch |

### Verification

* **4:3 is untouched**: with `Aspect=4:3` the patched build's `--mem-hash` is
  byte-identical to the original bytes for **13 000 frames** *including the level start
  and the first level* (`--press 7100:1c`), so every rewritten constant still evaluates
  to the original value;
* **the wide playfield is the original picture plus columns**: run both aspects with
  the same scripted input and `TUBULAR_WIDE_SPAWN=328` (the original spawn horizon, so
  the object timeline is identical) and compare the *leftmost 320 columns* of the two
  dumped frames.  They have to be identical pixel for pixel - the extra 112 columns are
  the only difference.  Over the first level (frames 10 050-11 260) 117 of 122 sampled
  frames are identical and the other five differ by eleven pixels of one animated
  object that the original's second buffer still shows one tick longer, which single
  buffering removes.  This is the test that found the `0x2e8b` stride: the top/bottom
  rows of the playfield differed by a diagonal smear that grew with the horizontal
  scroll;
* the status panel is identical to the original panel, shifted by `(432-320)/2 = 56`
  pixels (checked pixel for pixel against the 4:3 dump of the same frame);
* the **GET READY / GAME OVER cards are 320x200 and centred**: after a scripted crash
  (`--press 7100:1c --press 10400:48:2000`) frames 11 076-11 195 dump as 320x200 with
  the text centred on x = 160 and the status panel intact, and the 16:9 and 4:3 runs
  produce *identical* card frames once the fade-in has finished; the level that
  follows (`0x1732` at frame 11 198) is 432x200 again.  Pressing ESC during a level
  (`--press 10600:01`) shows the GAME OVER card the same way.  Disabling the panel
  re-stride leaves the guest's RAM hash identical over 12 000 frames (only the VGA
  planes of the panel band differ), so the change cannot alter guest behaviour;
* the **WORLDS transition screen is 320x200 and centred** even though it starts right
  after a wide level: replaying `0x8cac` from a menu state fixture (`--call 0x8cac
  --state ...`) dumps the scene as 320x200, and with the geometry forced to 432 the same
  replay shows the left-aligned picture with its seam at x = 320 and the red panel cut
  off at the right edge - the screen the port showed before `wide_world_begin()`.  The
  replay's machine state is byte-identical to the original bytes' (`--diff-state`), so
  the hook restores exactly the original 4:3 scene;
* the playfield dumps as 432x200 from the frame the level layer setup runs
  (`0x1732`), while the attract intro, title, menus and the CYBERLINK level intro stay
  320x200 and are pillarboxed - the attract demo never reaches `0x1732`, so it keeps the
  320 geometry even though it draws a level;
* the fullscreen window shows the extended playfield at 16:9 with the status panel
  centred and enemies already visible on the right (`TUBULAR_SHOT` client snapshots);
* the `DISPLAY` page cycles `NORMAL <-> WIDE`, writes `Aspect=16:9` to
  `settings.ini` and the next level/picture follows the setting;
* **the final battle's vertical scroll no longer erases the ship**: flying right with
  the scripted arena camera (`--press 7000:58 --press 7300:1c --press 7400:4d:9000`)
  keeps the sprite bank at `0x861d0` intact at frames 11 000 and 12 500 (after the
  camera has scrolled down to `scroll_y` = 142) and the ship is drawn at screen x = 407.
  Before the shadow move the bank was all zero at frame 11 000 and `0x40e0` wrote no
  pixels at all while still adding its display-list entry; the leftmost 320 columns of
  the fixed picture are pixel-identical to the 4:3 picture of the same frame, so the
  move changes nothing but the bank.

Known difference: the **attract demo** still shows stray sprite pixels when the
playfield is wide.  They are stale, not misplaced - the byte is written once and never
again, so it drifts into view with the scroll instead of being restored from the shadow
buffer.  That scene has its own sprite path (`0x53fd`, which draws directly and skips the
display list while `DGROUP:0x69fd` is set) and it cannot be compared against the 4:3 run
pixel for pixel, because the wider clip legitimately lets more objects through.  The
level itself - the loop `0x12a1` uses - is exact.

---

## 6. A real cursor in the menus

**Problem.**  The original menu has no pointer: `int 33h` hides the driver cursor at
startup and no guest code reads its position.  The only use of the mouse is its
*motion* - `0x7ad4` reads `int 33h` fn 0Bh (dy), shifts it right and turns its sign into
the up/down bits the keyboard and the gameport produce - so moving the pointer walks the
selection and nothing on the screen says where it is.  On the main menu (which the port
extends to five rows) and on the options pages that is awkward: the mouse is an invisible
stepping wheel, not a pointer.

**Change.**  On every screen where the original selects an entry with the mouse's motion
- the main menu, the port's CUSTOM OPTIONS page and the guest's own OPTIONS page - the
motion no longer reaches the guest.  Instead the port keeps a real cursor, the window
draws it over the finished picture, hovering a row moves the guest's selection marker
there and a click confirms the row under it.  The sprite is
`assets/custom/mouse_cursor.png` (32x32, the point is its centre), and the cursor only
exists on those screens: never during the attract intro/demo, the guest's hall of fame,
a level, or a game.

### The position

The overlay keeps the pointer in 1/16 guest pixels (320x200 for every menu screen), so
it can move smoothly although the picture is pixel art.  It starts in the middle of the
row the guest highlights (the selected marker entry) every time a screen is (re)built,
so it appears on the selection instead of somewhere arbitrary.  From there the window
feeds it the raw device motion: one device count is one client pixel, and the fraction
of a guest pixel that is depends only on the picture's scale (the front end divides by
`sx`/`sy` of the current geometry and keeps the remainder), so the pointer keeps up with
the hand at every window size and in fullscreen.  In a released window (`Ctrl+F10`,
`--no-grab`) the system pointer is visible and its mapped position is used instead, so a
click lands where that arrow is.  The position is clamped to the 320x200 screen, so
pushing further does not lose motion.

The cursor only becomes visible - and clickable - once the text has landed
(`list_busy()` is false, the same moment the guest's own marker appears).  While the
letters fly in the pointer is hidden and a click is the guest's "skip the animation";
this is unchanged from change 2.

### Hover and click

The row geometry is not a second table: the port reads the marker table the guest is
drawing from (`[DGROUP:0x8452]`) and uses each entry's `(x, y)` as the row's marker
position.  A row is the 12-pixel band `y-2 .. y+10` across the whole width of the
screen - label, value column and a centred `EXIT` row are all under it, and no two rows
share a band - so clicking anywhere along a row works.  Because the table is the guest's
own - the port's table for its lists, the guest's static `0x8470` table for its OPTIONS
page - the hit boxes follow whatever is on screen without another copy of the layout.

* **hover.**  When the pointer enters a different row the port writes the guest's
  selection (`DGROUP:0x8450`), so the guest's own marker jumps to it with its own look.
  It only reacts to a *change* of row: a selection moved with the arrow keys or the
  stick stays where it is while the pointer rests in the same row.
* **click.**  The row under the pointer is written to `0x8450` and then confirmed
  exactly like a keyboard confirm: on the port's menu `CUSTOM OPTIONS` opens its page and
  the other rows are translated to the guest's indices before Enter is tapped; on the
  CUSTOM OPTIONS page the row's action runs; on the guest's OPTIONS page the guest's own
  Enter dispatch runs (the value cycles, `EXIT` closes the page).  A click outside every
  row is swallowed and does nothing.  A gameport button still confirms the selected row
  (a stick has no pointer) and `Enter` is untouched.
* **activity.**  Moving the pointer resets the menu's idle timer and the demo flags
  (`0x8455`, `0x8459`, `0x845a`) exactly as the mouse's motion used to through the
  guest, so holding the menu with the cursor does not let the attract demo start
  underneath it.  On its own CUSTOM OPTIONS page the port keeps doing that every frame,
  as before.

The guest's mouse-motion steering is hidden in `mouse_int33` (`int 33h` fn 0Bh returns
0,0 while one of the menu screens is up); in a game the mode is off and the motion still
steers the ship.  Keys, the key repeat delay, the beeps, the stick steering and the
selection bounds are the guest's, unchanged.

### Presentation

The sprite is decoded from the PNG into a 32-bpp buffer with GDI+ (C interface) once, at
window creation.  Its artwork is in the game's own resolution, so it is composited into
the **320x200 frame** right after the picture is rendered: its 32x32 pixels are guest
pixels, the sprite's centre sits on the pointer's (rounded) guest position, and the
single `StretchBlt` that presents the frame scales the cursor exactly like the rest of
the picture - same pixel grid, same 4:3 aspect, same nearest-neighbour look.  A 32-pixel
cursor is therefore 1/10 of the menu's width, as drawn.  It is drawn only while the mouse
is grabbed (the normal state - with `Ctrl+F10` the system pointer is visible and takes
over) and only when the overlay says a menu pointer is up.  If the PNG cannot be read a
small crosshair is put at the same place instead, with a warning in the log, so the
pointer remains usable.

A menu with the cursor up is presented as the **whole latched picture**:
`smooth_present` declines the capture path for that screen, because the pointer points at
fixed rows and a camera slide (the menu has a line-compare split too, so it is otherwise
"playable") could move them out from under it.  Nothing of the cursor reaches guest RAM
or the video card, exactly like the black bars of change 3 - the oracle diff stays clean.

### Implementation

| file | role |
|------|------|
| [src/recomp/overlay.c](../src/recomp/overlay.c) | the pointer position (1/16 guest pixels), the home position, the row hit test from the active marker table, hover/click translation, the guest's own OPTIONS page (`MODE_GUEST`, recognised by its `level` list) |
| [src/recomp/overlay.h](../src/recomp/overlay.h) | `overlay_pointer_move`, `overlay_pointer_set`, `overlay_cursor_active`, `overlay_cursor_pos`, `overlay_hides_motion` |
| [src/recomp/machine.c](../src/recomp/machine.c) | `int 33h` fn 0Bh zeroed while a menu screen is up; `--mouse` also moves the port's cursor |
| [src/recomp/frontend_win.c](../src/recomp/frontend_win.c) | the PNG -> pixel buffer at window creation, `draw_menu_cursor` composited into the 320x200 frame DIB before the single `StretchBlt`, the raw/WM_MOUSEMOVE deltas in guest 1/16 pixels, `smooth_present` declining a screen with the cursor up |
| [tools/recomp/build.ps1](../tools/recomp/build.ps1) | links `gdiplus` (the PNG decoder) for the windowed frontend |

Diagnostics: `TUBULAR_CURSOR_LOG=1` prints one line per guest frame
(`mode`, the list's glyph count, busy/settled, the button state, the pointer, the
selection), the window log prints when the pointer is shown/hidden and whether the sprite
loaded, and the exit report line gained the cursor state:

```
  menu: main, selection=2, display=windowed, motion=interpolated, aspect=16:9, cursor=on at 156,130 (moves 5, hovers 2, clicks 1) (menu shown 1, custom 0)
cursor: 742 menu draws, sprite loaded
```

`TUBULAR_CURSOR=<file>` loads a different sprite (for experiments).

### Verification

* the sprite loads (32x32, hotspot 16,16) and is drawn at the pointer: a windowed run
  (`--fast-until 6900`, window snapshots) shows the arrow on `1 PLAYER` where the home
  position is, and an injected relative move (`mouse_event`, 36 counts down) moves it to
  `2 PLAYER`, with the guest's marker following (`hovers` counts it);
* the same run with an injected left click on `2 PLAYER` reports `players=02` - the
  game started by the click under the cursor, not by the selection the mouse motion
  would have walked to;
* **mouse motion no longer walks the selection**: `--mouse 7000:0:4` moves the pointer
  inside the `1 PLAYER` row; the guest's selection stays 2 (`GUEST_SAMPLE` of
  `0x8450` over frames 6990-7300), where the old path read the +4 dy as one down step;
* `--mouse 7000:0:12` (one row down) hovers `2 PLAYER` (selection 3) and a click then
  starts two players; `--mouse 7000:0:-12` + click opens `CUSTOM OPTIONS`; on its root
  page the home position is `DIFFICULTY`, a click opens that page, a click on `SHIELD`
  cycles the shield (`settings.ini` changes), one row down + click on `EXIT` returns to
  the root page (the cursor homes on `DISPLAY`, the selection the root had), and a click
  on the root's `EXIT` returns to the rebuilt menu with the cursor back on
  `CUSTOM OPTIONS`;
* the guest's OPTIONS page: two ups + Enter open it (pointer homes on `EXIT`), one row
  up + click cycles `SOUND` (`MusicAndFx -> FxOnly` in `settings.ini`), and a click on
  the untouched `EXIT` row closes it (the menu rebuilds and the cursor homes again);
* the joystick still navigates and confirms (`--joy ...` up + button opens
  `CUSTOM OPTIONS`), and `Enter` still starts a game (`--press 7100:1c` -> `players=01`);
* `--mem-hash` is identical between the recompiled build and the oracle for 12 000
  frames of `--press 7100:1c` (menu -> game) and for 12 000 frames of a cursor run
  (motion, click into `CUSTOM OPTIONS`, clicks through `DIFFICULTY` and its `SHIELD`
  row, Escape back to the root page and the menu, move + click on a game start), in 4:3:
  the cursor is presentation and the shared `overlay.c`/`machine.c` code is the same on
  both sides;
* the pointer is hidden everywhere else: the attract intro/demo, the level intro and the
  game (the window log prints `menu pointer hidden` when a game starts), and on the
  guest's OPTIONS page it disappears as soon as the attract demo takes the screen over
  (the page is only the options page while its list starts with `level`).

---

## 7. A debug level select in the main menu

**Problem.**  The port can only be played (and checked) from the beginning: the level is
the pair the level driver walks on its own - `FUN_0000_1068(world, map letter)` loads
`TEDIT/MAP/MAPnn.DAT` and `TEDIT/OBJ/OBJnn.DAT`, the world's character set, animation
set, music and spawn table - and the front-end loop `FUN_0000_1016` starts at world 0
and only ever moves forward.  Reaching level 10 for a five-second check means playing
nine levels.

**Change.**  On the main menu the function keys `F1`..`F11` start a **one-player game on
level 2..12** with whatever the OPTIONS page currently says (difficulty, controls and
sound are untouched), and `F12` starts the **final battle** - world 7 map A, the arena the
game itself only reaches after its last level.  It is a port addition only: in the oracle
(`-DORACLE`) `cheat_available()` reports 0, so the reference build keeps the original
behaviour unless `ORACLE_CHEAT_HOOKS=1` is set - a debug switch that enables the same
keys and the matching interpreter hooks for state comparisons
([oracle.md](oracle.md#comparing-a-level-a-scripted-run-starts)).

### The eleven keys

The shipped data has eight worlds (the level byte `DGROUP:0x103`) and, per world, up to
three maps (`A`, `B`, `C`).  The even worlds `0`, `2`, `4` and `6` own the complete set:
`MAPnA`..`MAPnC` with their `OBJnA`..`OBJnC`, a spawn table and the world's character set,
animation set and music.  The odd worlds `1`, `3`, `5`, `7` have only `MAPnA` and a
**zero** spawn table - they are the "download data" intros of blocker A in
[status.md](status.md), where nothing can be played.  That makes twelve levels in the
game's own order; the select starts at the second one (the first level `0A` is the
training level nobody needs to re-check):

| key | level | world | map | data |
|-----|-------|-------|-----|------|
| `F1` `F2` | 2 3 | 0 | B C | `CHAR00`, `ANIM00`, `SONG00`, spawn table `0x6b82` |
| `F3` `F4` `F5` | 4 5 6 | 2 | A B C | `CHAR02`, `ANIM02`, `SONG02`, spawn table `0x6c32` |
| `F6` `F7` `F8` | 7 8 9 | 4 | A B C | `CHAR04`, `ANIM04`, `SONG04`, spawn table `0x6ca2` |
| `F9` `F10` `F11` | 10 11 12 | 6 | A B C | `CHAR06`, `ANIM06`, `SONG06`, spawn table `0x6d1a` |
| `F12` | final battle | 7 | A | `CHAR07`, `ANIM07`, `SONG07`, spawn table `0x0000` (the boss object is created by the mode-7 setup `0xf713`, not by the map script) |

`F1`..`F10` are the scancodes `0x3b`..`0x44`, `F11`/`F12` are `0x57`/`0x58` (the window
frontend's key map had to learn the last two; that is also why the state capture of
change 3 moved from `F12` to `Ctrl+F12`).

### The final battle is world 7

The battle is a normal level of the world/map set - just not one of the twelve the game
counts: after world `6` map `C` the front-end loop advances the world counter to `7`
(`0x105a`/`0x105c`), and the level driver starts world 7 with map `A` like any other
(`0x18db` -> `TEDIT/MAP/MAP7A.DAT`, `CHAR07`, `ANIM07`, `SONG07`).  Its spawn table is
zero, so the map script creates no ordinary enemies; the mode-7 handler `0x171b` ->
`0xf713` sets the arena up (timer `DGROUP:0xa913` = 2, `0xaa8b` = 400, the tile script
over the first 128 rows) and the 80-hit object of the map (`0xb648`) calls `0xf74c` when
it is destroyed, which spawns the boss itself (`0x56ea` with the record at `0xa014`).
`F12` therefore uses the ordinary level request - world 7, map A - exactly like
`F1`..`F11`, and nothing of the level driver is bypassed.

Only *after* the battle does the game leave the level set: the loop reaches world 8,
`FUN_0000_1016` returns `0x1267` and the startup loop calls `0xf922` - the outro
(`CHAR93`/`MAP93`, the "battle mode activated"/"prepare for confrontation" text and the
credits), which is **not** the fight.  A start that jumps straight to `0xf922` (the
startup loop's head `0x0067` -> the call at `0x0079`) shows that outro instead of the
arena, which is why the key takes the level path.



### How the level is chosen

Nothing is patched in the game data and no level table is duplicated.  The request only
replaces the two numbers the driver would otherwise take from its own counters, and the
guest does the rest:

* **world.**  `FUN_0000_1016` clears the world counter with `XOR CL,CL` before its loop
  body (`0x102d`/`0x102f`).  `cheat_level_loop()` sits right behind that `XOR` and writes
  the requested world into `CL`.  (In the attract loop the following code reloads `CL`
  from `DGROUP:0x63b5`; the cheat only ever starts a played game, so that path is not
  taken.)
* **map letter.**  `FUN_0000_1068` receives the world in `AL` and the map letter in `AH`,
  stores `AL` into `DGROUP:0x103` and then sets `AH` to 0 with its own `XOR AH,AH` at
  `0x106c`.  `cheat_level_begin()` is inserted **after** that `XOR` (before `L_00106e`)
  and writes `AL`/`AH` from the request, then forgets it.

From there the guest's own path runs unchanged: `0x14e3` sets up the world's character
set, animation set and music (`CHAR0n`/`ANIM0n`/`SONG0n`), `0x1528` begins the level -
`0x18db` builds `MAPnn.DAT`/`OBJnn.DAT` from `AL`/`AH` - and the spawn table comes from
`0x6b72 + mode*2`.  Because the request is consumed once, the game continues normally
afterwards - map `A -> B -> C`, then the next world by itself, and finishing map `C`
still ends the session.

The key starts the game exactly like the menu's `1 PLAYER` row: it is turned into the same
confirm request (`request_confirm(1)`), so the settings the menu applied and the world's
own entry sequence are the ones a click would give.  That sequence - the
`CYBERLINK ... DOWNLOAD DATA` screen of the world - runs before the level driver and
takes about 2 000 frames, exactly as it does in a game started from the menu; `Enter`,
`Escape` or `Alt` (the action button) skip it.

The keys are taken by `overlay_key()` only while the port owns the main menu, i.e. after
the text has landed and before anything else takes the screen over; while the letters fly
in, a key is still the guest's "skip the animation", and on the CUSTOM OPTIONS page or the
guest's own OPTIONS page `F1`..`F12` are not intercepted.

### Implementation

| file | role |
|------|------|
| [src/recomp/cheat.c](../src/recomp/cheat.c) | the pending request (world, map letter), the two hooks, `cheat_available()` |
| [src/recomp/cheat.h](../src/recomp/cheat.h) | `cheat_level_request`, `cheat_level_loop`, `cheat_level_begin`, `cheat_available` |
| [src/recomp/overlay.c](../src/recomp/overlay.c) | the `F1`..`F12` scancodes, the twelve-entry world/map table (`{7,0}` is the final battle), `cheat_start()` (request + the menu's own 1-player confirm) |
| [src/recomp/frontend_win.c](../src/recomp/frontend_win.c) | `F11`/`F12` added to the key map; the state capture moved to `Ctrl+F12` (with the key-up swallowed) |
| [tools/recomp/patch-wide.py](../tools/recomp/patch-wide.py) | `insert_before()` and the two hooks in the generated C (`L_00102f:`, `L_00106e:`) |
| `tools/recomp/build.ps1`, [tools/oracle/build-oracle.ps1](../tools/oracle/build-oracle.ps1) | compile `cheat.c` into both builds |

Diagnostics: one line when the key is taken and one when the level driver consumes it,
both in the window's log:

```
cheat: F1 -> level 2 (world 0, map B)
cheat: start world 0, map B (MAP0B.DAT)
```

```
cheat: F12 -> final battle (world 7, map A)
cheat: start world 7, map A (MAP7A.DAT)
```

The second line comes about 2 000 frames after the first, because the world's entry
sequence (`CYBERLINK ... DOWNLOAD DATA`) plays first - the game's own behaviour, not a
delay of the level select; with `Enter` at frame 7 300 both lines are in a 9 000-frame
run and the level is running.  World 7 has no entry sequence, so its second line follows
the first within ~60 frames (`mark: fn_00171b`/`fn_00f713` at frame 7 499 with the
`Enter` at 7 300).

### Verification

* headless, after the world entry, `F1`..`F11` were run (the table above is the result):
  `--press 7000:<scan>` + `--press 7300:1c` (skip the entry) gives
  `MAP0B`/`MAP0C` with `mode=00` and spawn table `0x6b82` for `F1`/`F2`,
  `MAP2A`..`MAP2C` with `mode=02`/`0x6c32` for `F3`..`F5`, `MAP4A`..`MAP4C` with
  `mode=04`/`0x6ca2` for `F6`..`F8` and `MAP6A`..`MAP6C` with `mode=06`/`0x6d1a` for
  `F9`..`F11`, each `players=01` with the level running
  (`CHAR0n`/`ANIM0n`/`SONG0n` of that world, `level=00`);
* `F12`: `cheat: F12 -> final battle (world 7, map A)` and ~2 000 frames later
  `cheat: start world 7, map A (MAP7A.DAT)`, the state dump showing
  `mode=07 players=01 state=0001 spawn_table=0000` - the arena is running.  `--mark
  b648` shows the 80-hit object's handler executing once the level starts; the boss
  (`0xf74c`) follows only after it is destroyed, so a headless run without firing never
  sees it (the flight itself was checked in the window);
* the real window (`build\tubular.exe`, `--fast-until 7000`) with an injected `F1`
  key-down/up on the settled menu: the log shows `cheat: F1 -> level 2`, the menu pointer
  disappears, the world entry plays (dumped frames show the Vulcan World `CYBERLINK`
  screen) and `cheat: start world 0, map B (MAP0B.DAT)` follows - the level then runs in
  the window (window snapshot at the red cave playfield);
* `Ctrl+F12` still writes a state capture (`capture: ...cap_009.*`) while `F12` alone now
  starts the final battle;
* **the keys add no state of their own**: with `ORACLE_CHEAT_HOOKS=1` (the two matching
  interpreter hooks) `--mem-hash` is identical to the recompiled build for 15 000 frames
  after `F1`, `F6`, `F11` and `F12` (`--press 7000:<scan>` + `--press 7300:1c`), so the
  key path behaves exactly like the level select it reuses.  The same runs *used to*
  diverge from frame 7 378 when the tree's `settings.ini` carried `Aspect=16:9` and
  `Shield=Invul`: that is the port's own enhancements changing guest state (RAM only,
  the planes and the poll counts stay equal), not the key path - a state comparison now
  pins the original configuration by itself
  ([oracle.md](oracle.md#state-parity-needs-the-original-configuration)).

---

## 8. A shield: the `SHIELD` row and its bar

**Change.**  CUSTOM OPTIONS gained a `SHIELD NONE` row on its `DIFFICULTY` page, which
cycles `NONE -> SMALL -> MEDIUM -> BIG -> INVUL` (default `BIG`) and is stored as
`[Gameplay] Shield` in `settings.ini`; change 14 adds the `RENEW SHIELD` row beside it,
which gives every player the points back at the start of each level.  The window also
draws a shield bar for each
player - player 1's on the left, player 2's on the right.  In the **16:9** picture the
bars sit beside the status panel (player 1's to the left of the panel and player 2's to
the right, in the 56 free columns on either side of the original 320-pixel panel); in the
**4:3** picture they sit in the 4:3 viewport's own top corners, 2 pixels in from the
border.

The setting is not just a picture: each life starts with that many shield points, a hit
spends one instead of killing, and the player is then untouchable for three seconds with
his ship blinking.  A hit that costs a point also costs the ship **every extra it
carries** - the weapon levels, the two pod extras and the speed upgrade it collects in
the level.  `INVUL` never spends the last point, so it never dies (but still drops the
extras on every hit).  See *The gameplay* below.

### The artwork

`assets/custom/shield_bar.png` is a sprite sheet of one column and five rows of `20x8`
pixels: the states run **Invul, Big, Medium, Small, None** from the top.  The sheet shows
three red segments for invulnerability, three blue-grey ones for big, two for medium, one
for small and an empty frame for none.  The setting counts from `None = 0`, so the row
that is drawn is `4 - value`.

### Where the bar goes

The shape of the picture decides it.  In **`WIDE`** the scrolling playfield is 432 pixels
wide but the status panel below the line-compare split stays the original 320 and is
centred, which leaves `(432 - 320) / 2 = 56` columns of black margin on either side.
Both bars are drawn flush with the panel's bottom rows (guest rows 192..199 for the
level's usual split at 191), right-aligned against the panel with a 2-pixel gap: player 1
at guest `x = 34..53` and player 2 mirrored at `x = 378..397`.

In **4:3** the picture is the viewport, so the bars go into its own top corners, 2 guest
pixels in from the border: player 1 at `x = 2..21` and player 2 at `x = 298..317`, both at
`y = 2..9`.  Nothing is cleared around them: the sheet's frame is opaque and its interior
clear, so the level shows through the empty part of the gauge - which is what an empty
frame in the middle of the picture has to do.

Either way a bar only exists in a level: a menu, the intro, the level-intro screen and the
GET READY / GAME OVER cards are gated out by the same "the level's HUD painter ran"
signal, so a 320-pixel screen never gets corners that the level did not draw.

### Presentation

The frontend already composites the menu pointer into the 320x200/432x200 frame DIB
before the single `StretchBlt` presents it (change 6); the shield bars go in the same
way, right after the picture is rendered, so they are guest pixels on the game's own
grid, scaled nearest-neighbour with everything else.  Both present paths draw them:

* `blit()` - the whole latched picture, after `vga_frame_rgba()`;
* `smooth_present()` - the interpolating path, into the capture, after it was copied into
  the DIB and before its two rectangles are presented.  The 16:9 bars go into the
  capture's panel rows at the capture's guard columns (the panel is never slid, so they
  cannot move); the 4:3 bars go into the capture's playfield rows and therefore slide with
  the level under them, the way every other pixel of the playfield does - their 2-pixel
  border padding is exact whenever the camera is on a whole guest pixel and differs by the
  sub-pixel the interpolation slides, at most half a guest pixel.

The geometry both paths place the bars with is the size of the pixels that were
actually drawn (`vga_frame_rgba()` reports it, and `smooth_present()` takes it from the
capture it presents): the guest can latch a frame of another playfield width while the
window is composing, and the bars must never be placed for a picture that is not the one
on screen.

`vga_split_row()` exposes the displayed picture's first panel row (both the live and the
latched register copy it is decoded from), which is what the frontend anchors them to.

Nothing of it reaches guest RAM or the video card, exactly like the menu cursor and the
letterbox bars, so the oracle diff stays clean and the headless `--dump` frames stay pure
guest output.

### It fades in with the HUD, and only exists in a level

The level does not simply appear: its palette is ramped from black over about a second,
the status panel a little later than the playfield, and the shield bookkeeping the bar
shows uses the same palette.  Drawing the sheet's fixed RGB would leave the bar bright
while everything around it is still dark.  It is therefore drawn **in the game's own
palette**: every colour of the sheet is looked up once in the palette the picture fades
to (`DGROUP:0x58c2`; the palette slots ramp the table at `0x55c2` toward it and upload
that one), and the pixel is drawn with the value the displayed palette
(`vga_display_palette()`, the latched DAC) currently has for that entry.  While a fade
runs that value is the faded one, so the bar brightens exactly like the HUD beside it;
when the fade is over the entries hold the level palette's own colours again (the frame's
three are exact entries of it; a segment colour is drawn with the nearest entry within
the 10-per-channel tolerance).  A sheet colour that the palette has no close entry for
keeps its own RGB, scaled by the ratio of the two palettes' totals
(`shield_fade_scale()`), so it fades too.

The bars are only drawn while the **level itself paints its status panel**.  That is a
positive signal from the guest: `0x13a5` is the level's HUD painter (`0x12a1` calls it at
the top of the level loop's body, and nothing else does), so `tools/recomp/patch-wide.py`
inserts a `wide_hud_paint()` call at its entry and the window draws the bars only while
it ran during the last four frames (`wide_level_live()`).  Leaving the level - the fade
out, the GET READY / GAME OVER card, the menu, the attract loop - therefore clears them,
even in the frames where the playfield geometry is still the wide one and the status
panel is still in place.  The two rectangles are also cleared to the margin's black
before they are drawn, so a bar can never leave anything of itself behind.

### The gameplay: one point per hit, three seconds of mercy

The original game already has nearly all of it in the player record (`DGROUP:0x10e` for
player 1, `0x322` for player 2):

| offset | meaning |
|--------|---------|
| `+0x28` | selected extra: `0`..`2`, the weapon type (`0x6d07` sets it from a pickup) |
| `+0x29` | level of the selected extra, `0`..`3` |
| `+0x2a`..`+0x2c` | level of weapon type `0`/`1`/`2`, `0xff` = that weapon is not owned |
| `+0x2d` | carries the extra of item type 4 (the sprite `0x5fdd` animates) |
| `+0x2f` | carries the extra of item type 3 (the two 8x8 pods `0x6a6e` collides) |
| `+0x206` | speed upgrade level: `1` at the start of a life, `4` when maxed |
| `+0x30` | carries a shield: `0` = none, otherwise a counter 1..`0x59` that wraps (`0x6283` increments it every frame and flashes the `SHIELD` text above the ship at two points of the cycle) |
| `+0x31` | shield points left (`0x5f23` draws the digit in the panel) |
| `+0x32` | death counter, `0` = alive |
| `+0x34` | lives |
| `+0x208` | invulnerability timer in frames: `0x60ba` counts it down once per frame and skips the collision checks while it runs |

`0x6a03` is the hit handler: `[DI+0x32] != 0` returns, `[DI+0x208] != 0` returns the
player untouched, `[DI+0x30] == 0` falls through to the death at `0x6a4c`, everything
else `DEC [DI+0x31]` - one point spent - and clears `+0x30` when it reaches zero (`0x6a26`).

So the port only has to

* **give the points** at the end of `0x5f33`, the record reset the game runs at the start
  of a game (from `0x5e1e`) and again on every respawn (`0x1068` at `0x112a`).  `None`
  arms nothing, so a game set to `None` behaves exactly like the original;
* **arm the timer** when a hit spends a point - and for `Invul`, put the three points
  back, so the counter can never reach zero and the player can never die;
* **drop the extras** when a hit spends a point: the selected weapon and its per-type
  levels, the two pod extras and the speed upgrade go back to the values `0x5f33` leaves
  behind, i.e. the ship is the base ship again - exactly what a *death* costs in the
  original, only without the death.  Lives, the shield itself and the "extras collected"
  counter `+0x36` are not upgrades and stay;
* **blink the ship** while that timer runs.

The hit hook sits right before `0x6a24`, which is only reached when a point was really
spent (an invulnerable or a shieldless hit jumps past it to `0x6a44`/`0x6a6c`), so the
port never re-arms the timer on a hit the shield already ignored, and never touches the
game's own respawn invulnerability.  `210` frames is three seconds at the game's 70.09
ticks a second.  The blink is `9` frames per phase, 3.9 blinks a second: `0x65c1` paints
the ship, `CALL 0x40e0` at `0x65ea` draws the hull and the block after it the engine
flames, so the hook jumps from `0x65e8` (before those two pushes, so the emulated stack
stays balanced) straight to the projectile loop at `0x66a0` - hull and flames skipped,
the 17 projectile records still drawn.

The extras are dropped by the same call: `+0x28`/`+0x29` back to `0`, `+0x2a` back to `0`
and `+0x2b`/`+0x2c` back to `0xff` ("not owned"), `+0x2d` and `+0x2f` back to `0` and the
speed `+0x206` back to `1` - exactly the bytes the record reset `0x5f33` writes, so a
shield hit leaves the same base ship a respawn would, and the game itself repaints it:
`0x6249` compares `+0x28` with the type it drew last (`+0x3a`) and hands `0x0987` the base
palette when they differ, exactly as it does after a weapon pickup changes the type.
Nothing else is touched, so the ship keeps its position, the shield's remaining points,
its lives and the invulnerability window the same hook arms.  A pickup collected after
the hit raises the extras again as usual.

With `Shield=None` the hook returns before any of this, so a shield the *game* hands out
still costs only what it always cost (nothing but the point).

One thing has to be suppressed.  `0x6283` keeps a *message* timer in the same `+0x30`
byte that says "carries a shield": it counts 1..`0x59` and wraps, and at two points of
every cycle it calls `0x65a3` with the colour table at `0x5120` (or the item name's),
which hands seven colours to `0x0987` - the game's palette-animation driver - as a
one-step-per-frame ramp into the target palette.  Those seven entries are `0xf0..0xf6`
for player 1 (`0xf7..0xfd` for player 2), **the entries the ship itself is drawn with**,
and the table at `0x5120` is the yellow-to-dark-red set.  A shield picked up in the
original game therefore flashes its message above the ship for a moment; a shield the
port gives for a whole level would repaint the ship over and over, which is exactly what
happened first: with a shield on, the ship pulsed blue/orange from the moment the level
appeared (and the port's own bar, which uses those entries, pulsed with it).  So the port
skips that block while its own shield is carried (`shield_quiet()` at `0x6289`): the
counter stays at `1`, which still means "has a shield", and the message - palette flash
included - never fires.  With `Shield=None` nothing is skipped, so a shield the game hands
out behaves exactly as before.

The game's *invulnerability* visual is still the game's: `0x60ba` hands the same seven
entries a two-frame flash (`0x60e6`) every fourth frame while `+0x208` runs, so the ship
strobes orange for the three seconds of mercy after a hit, just as it does after a respawn
in the original.

Everything else stays the game's own: the death, the respawn, the pickups that add
points, the panel digit and the `SHIELD` text that flashes above a ship that carries one.

The two players are handled on their own records.  The hooks pass the register the guest
itself uses for the player there (`DI` in the hit handler, `SI` in the record reset and in
the ship painter), each record keeps its own points and its own timer, and the bar reads
`shield_hud_state(player)`.  Two players spend, blink and die independently.

### Implementation

| file | role |
|------|------|
| [src/recomp/settings.c](../src/recomp/settings.c), [settings.h](../src/recomp/settings.h) | `[Gameplay] Shield` parse/write, `settings_shield()` / `settings_set_shield()`, `SETTINGS_SHIELD_*` |
| [src/recomp/shield.c](../src/recomp/shield.c), [shield.h](../src/recomp/shield.h) | the gameplay: points per setting, dropping the ship's extras, arming the game's invulnerability timer, the blink window, `shield_hud_state()` |
| [src/recomp/overlay.c](../src/recomp/overlay.c) | the `SHIELD  NONE/SMALL/MEDIUM/BIG/INVUL` row of the `CUSTOM OPTIONS` -> `DIFFICULTY` page |
| [src/recomp/vga.c](../src/recomp/vga.c), [cpu16.h](../src/recomp/cpu16.h) | `vga_split_row()` (first row of the displayed status panel), `vga_display_palette()` (the displayed palette), `vga_target_palette()` (`DGROUP:0x58c2`), `vga_frame_rgba()` reporting the size it drew |
| [src/recomp/wide.c](../src/recomp/wide.c), [wide.h](../src/recomp/wide.h) | `wide_hud_paint()` / `wide_level_live()`, the "the level is on screen" signal |
| [tools/recomp/patch-wide.py](../tools/recomp/patch-wide.py) | the `wide_hud_paint()` hook at the entry of the level's HUD painter `0x13a5`, plus the four shield hooks (`shield_player_init` at the end of `0x5f33`, `shield_quiet` at `0x6289`, `shield_hit` at `0x6a24`, `shield_hide_ship` at `0x65e8`) |
| [src/recomp/frontend_win.c](../src/recomp/frontend_win.c) | the PNG -> pixel buffer at window creation (shared GDI+ decoder), the palette lookup, `draw_shield_bars()` in `blit()` and `smooth_present()`, exit-report line |
| [assets/custom/shield_bar.png](../assets/custom/shield_bar.png) | the bar artwork |

Diagnostics: the window log prints whether the sprite loaded, one line whenever the bars
appear or disappear (`shield: bars shown/cleared (picture WxH, panel row R)`), the exit
report adds `shield: N bars drawn, sprite loaded/unavailable`, and `TUBULAR_SHIELD=<file>`
loads a different sheet (for experiments).  The CUSTOM OPTIONS row and the setting are
also in the menu's exit report line (`shield=none|small|medium|big|invul`) and in
`settings_print()`.

### Verification

* cycling `SHIELD` on the page with the pointer (down to the row, then a click per step)
  walks `None -> Small -> Medium -> Big -> Invul`, writes `Shield=Invul` to
  `settings.ini`, and the dumped page shows `SHIELD INVUL` with the marker on the row;
* the window at `--fast-until 11500 --press 7100:1c` (`Aspect=16:9`) draws both bars in
  the black margins: player 1's sprite occupies guest `x = 34..53`, `y = 192..199` and
  player 2's `x = 378..397`, `y = 192..199`, measured on `TUBULAR_SHOT` client snapshots;
  `Shield=Small` shows one blue segment and `Shield=Big` three, so the value really
  selects the row (and not just any sprite);
* both present paths draw them: `Motion=Interpolated` (the `smooth_present` path) and
  `Motion=Original` (the `blit` path) report the same bar count per frame and the same
  placement in the client shots;
* **`Aspect=4:3` draws them in the viewport's top corners**, 2 guest pixels in from the
  border: with a `TUBULAR_SHIELD` sheet whose `None` state is a solid white 20x8 block,
  `--fast-until 11500 --press 7100:1c` snapshots at an 800x600 client (`sx` 2.5, `sy` 3)
  show the blocks at client `x = 5..54` and `x = 745..794`, `y = 6..29` - guest
  `x = 2..21` / `298..317`, `y = 2..9` - on the `blit` path exactly, and within one client
  pixel of that on the interpolating one, where the playfield (and the bar in it) slides
  by the fraction of a guest pixel the camera moved; the log goes `bars cleared (picture
  640x480, panel row -1)` -> `bars shown (picture 320x200, panel row 191)`, so the menu
  and the intro still draw nothing;
* the same white-block sheet measures the 16:9 placement unchanged: guest `x = 34..53`
  and `378..397`, `y = 192..199`;
* **it fades in with the HUD**: client snapshots of `--fast-until 10050` (frames
  10050-10250, the level's palette ramp) show the bars dark and brightening together with
  the status panel beside them, instead of standing out at full colour;
* **leaving the level clears them**: with `--press 7100:1c --press 10600:01` the log goes
  `bars shown (picture 432x200, panel row 191)` -> `bars cleared (picture 432x200, panel
  row 191)` -> `bars cleared (picture 320x200, panel row 191)`; the fade-out snapshot
  taken right after giving up shows the wide picture with the panel and *no* bars.  The
  first "cleared" line is the case that was wrong before the level-live gate: the picture
  is still the wide one with its panel, but the level no longer paints it;
* `Aspect=4:3` and `Shield=None` still draws the two empty frames (the sheet's `None`
  state) in the corners, exactly as the 16:9 margins always have: the bar is also a view
  of a shield the *game* hands out, which exists with the port setting off;
* **the gameplay, measured on the guest**: a scripted run into level 12 with
  `Shield=Small` samples the player record and the timer once per frame.  The level reset
  arms `flag=1, points=1`; the first hit spends the point (`points 1 -> 0`, `flag -> 0`)
  and sets the timer to exactly `210`, the player stays alive; the timer reaches `0` after
  210 frames, the next hit kills (`+0x32 = 1`), and the respawn arms the point again, life
  after life;
* **Invul**: five hits in 15 000 frames, each one re-arms the 210-frame window, the points
  stay at `3` and the death counter and lives never move;
* **a shield hit costs the extras**: a throw-away build writes a full set of extras into player
  1's record at frame 10 500 (`+0x28 = 1`, `+0x29 = 2`, levels `1,2,3`, both pod extras
  set, speed `3`), which the per-frame sample shows unchanged frame after frame.  With
  `Shield=Small` the next hit (frame 13 182) reads back `weapon 0, level 0, levels
  0/0xff/0xff, no pods, speed 1`, the points go `1 -> 0`, the timer is armed at `210` and
  the death counter stays `0` - the hit cost the ship everything it had collected and
  nothing else.  With `Shield=Invul` the same poke is dropped by the first hit (13 182) and
  stays dropped through the 19 hits of the run, while the points stay at `3`, the timer
  re-arms every time and lives and the death counter never move;
* **the blink is the picture, not a guess**: with the blink disabled in a throw-away build
  and both runs dumped frame by frame, the frames inside the window differ from the
  blinking build in a 24x24 box at the ship and nowhere else, for exactly 9 of every 18
  frames (3.9 blinks a second), and from frame 9303 on - the end of the 210-frame window -
  the two runs are identical again;
* **the ship keeps its own colours**: `0x5120` holds the yellow-to-dark-red set the game
  flashes over the ship's seven palette entries, and the shield's message timer runs that
  flash for as long as a shield is carried.  With `shield_quiet()` in place the displayed
  palette of a level with `Shield=Small` is byte-identical to the one with `Shield=None`
  (checked at frame 9 000: all 256 entries), and the *rendered* guest picture of that
  frame differs from the `None` run only in the 31x8 box of the panel's shield digit
  (94 pixels in rows 192..199) - the ship and the rest of the frame are identical;
* **two players are independent**: `--press 6500:1c` (the attract menu's cursor starts on
  "2 players") starts a two-player game; player 2's shield is spent at frame 9 512 with
  his `+0x208` set to `210` while player 1 still carries his point and his timer stays
  `0`, and the same blink comparison at that moment shows the difference in player 2's
  ship only;
* **guest state untouched**: `--mem-hash` of the recompiled build and of the oracle
  (`build\part2-oracle.exe`, rebuilt from the same runtime sources) are identical for all
  9 500 frames of a scripted run from the menu into the level, with the `0x13a5` hook in
  the recompiled build and absent from the oracle - and after the gameplay hooks were
  added, identical again for all 15 000 frames with `Shield=None`.

---

## 9. Sound effects that the original driver silenced

**Symptom.**  The final battle (world 7, `F12` in the menu) plays its music but no sound
effects: the map's whole introduction is silent and the effects only come back somewhere
in the middle of the level.

**Cause.**  The song tables carry 48 sound-effect records at `song+0x16`, ten bytes each:
four event-stream pointers (key, instrument, volume, pitch), a duration, and the
instrument index.  Only record 0 (the metronome) has a volume stream; records 1 and up
leave the volume (and the pitch) pointer at `0`.  `0x0180` copies those four pointers
into the track record unchecked, and the per-tick scanner `0x04da` then compares the
word at `song+0x8b4 + pointer` with the running song tick.  With a zero pointer that
word is the *music's own first event*, so on the song tick that matches it the effect
slot's volume byte (`track+0x14`) is overwritten with the music's value - `0x00`.
`0x0307` turns a volume of `0` into the carrier's total level `0x3f`, which is -47 dB:
inaudible.  The effect stays inaudible until one of those aliased reads happens to
deliver a nonzero byte.

The final battle starts an effect (the level's "ready" sound) *before* the first music
tick, so its slot is poisoned from the very first frame and every later effect that
reuses the slot inherits the mute, which is why the whole introduction of the map is
silent and why the effects only come back when a later aliased read delivers a nonzero
byte.  Whether an effect is hit depends on where it sits relative to the music's ticks:
in the mine level (level 1) no effect lives across a matching tick, so nothing is lost
there - which is why the bug looks level-specific although the driver does the same
thing everywhere.

**Change.**  `tools\recomp\patch-wide.py` inserts a guard at `L_000518`, the volume
substream of `fn_0004da`: when the track's volume-stream pointer is `0` the stream is
skipped, the slot keeps the effect's own level (`0x7f`, full volume) and no volume event
is queued.  `snd_volume_stream_active()` in
[sound.c](../src/recomp/sound.c) decides that in the runtime.  `0xffff` is deliberately
*not* treated as "no stream": `0x0120` uses it to mute a track, and there the aliased
read (a zero volume) is exactly what silences it.

This cannot touch the music: all 13 song files give every one of their 11 music tracks a
nonzero volume pointer, so only effect slots - the ones `0x0180` fills from the effect
records - can reach the guard.

**Verification.**
* **the effects are audible again**: `--press 7000:58 --press 7300:1c --trace`, 9 000
  frames, compared against a control build made from the same generated C with only that
  one guard line removed.  The control writes carrier `0x43 = 0x3f` (-47 dB) for every
  effect on channel 0; the fixed build writes `0x00` (full volume) for all of them, from
  the first effect of the level to the last (`43=00` for the final twelve writes).
* **the music is untouched**: over the same 9 000 frames only 21 timestamps differ at all,
  and the differing registers are channel 0's two total-level registers (`0x40`, `0x43`)
  plus one effect that lands on channel 3 instead of 0 (`a3`, `b3`).  Every music
  register of channels 1-9 (`0x44`..`0x4d`, `0x20`..`0x35` and so on) is byte-identical.
  `--render-song SONG07.ZMP --record` is bit-identical between the two builds.
* **level 1 is untouched**: the same two builds produce byte-identical OPL streams for
  the attract screen, the menu and the mine level (12 500 frames), and also when the
  mouse fires throughout the level (13 600 frames, 505 extra writes over the same run
  without firing, all identical).  The guard is evaluated there but never has an effect:
  the mine level's effects never live across the one song tick whose aliased read would
  have hit them, so nothing needed fixing - and nothing changed.
* **parity is unchanged**: `--parity --mem-hash` over 4 000 frames of the final battle is
  identical to the control (the helper reports "stream present" in a parity run), so the
  oracle comparison still sees the original bytes.

---

## 10. The arena's permanent laser is muted (world 7 map A)

**Symptom.**  With the effects audible again (#9) the final battle has one sound that
never stops: a high, pulsating zap that starts with the level and sits over the music
and over every other effect.

**Cause.**  The effect driver has a *single* effect slot (track 0 of the song), so only
one effect can play at a time; `fn_00f887` queues an effect in its ring (`0xab1c`) and
then installs it on that slot with `0x0180`.  World 7's arena is the only level in which
the game calls `0xf887` for the same effect - **id `0x05`**, the arena's laser - on
every frame from the first frame on (the `--log` of the effect entry shows 117 calls in
21 s).  The driver can only repeat it, so the slot is permanently re-taken by that one
zap: it becomes a constant ~5 Hz buzz, and the effects that would normally be heard
(explosions, pickups, the player's own shots) are cut off within milliseconds.

**Change.**  `snd_effect_volume()` in [sound.c](../src/recomp/sound.c) is called by
`fn_00f887` right after the install (`tools\recomp\patch-wide.py`): the slot's volume
byte (`ES:0x20a`, i.e. `track+0x14`) is set to `0` - which `0x0307` renders as the
carrier's total level `0x3f`, -47 dB - while a muted effect owns the slot, and restored
to the value it had before for the next effect, so no other effect changes level.  The
mute is `SND_MUTE_FX` (bit per effect id, default `0x0020` = effect 5) and only applies
when the guest's world counter (`DGROUP:0x103`) is 7; a parity run keeps the original.

Only the *sound* is dropped: the ring entry, the duration handling and the install all
run as before.  Suppressing the install instead (skipping `0x0180`) is not an option -
the level then aborts its own load with "Memory allocation failed" right after the level
start effect.

**Verification.**
* **the noise is gone, nothing else is quieter**: recorded WAV of
  `--press 7000:58 --press 7300:1c`, 9 000 frames, level part 110..128 s.  Without the
  mute RMS 9 378 and 34 % of the energy above the music's range (mean sample-to-sample
  step 2 508); with it 7 755 and 1 659 - the quietest 0.25 s window of the level drops
  from 5 310 to 3 849, i.e. what is left is the music.  Muting any other candidate
  (`0x0b`, `0x0a`, `0x0e`) changes neither number, so `0x05` is the whole of it.
* **the level still plays through**: the same build runs the 9 000 frames to the normal
  end of the level (128.4 s of audio, no early exit), and `--parity --mem-hash` over
  4 200 frames - including the level start - is still identical to
  `build\part2-oracle.exe`.
* **level 1 and every other world are untouched**: `snd_effect_muted()` returns 0 for
  every world but 7, and a scripted run from the menu into the mine level (12 000
  frames, mouse firing throughout, compared against a control build made from the same
  generated C with the mute compiled out) gives a byte-identical OPL register stream.
---

## 11. `SFXFix`: sound effects no longer cut each other off

**Symptom.**  Effects are only heard one at a time: fire while something explodes and the
explosion stops dead, and in a busy level some sounds seem to be dropped altogether.

**Cause.**  The AdLib driver has a *single* effect slot.  `fn_00f887` (play effect) installs
every effect on track record 0 with `0x0180`, which overwrites the four stream pointers of
the effect that was playing there; track 0 is OPL channel 0, so there is exactly one
effect voice in the whole machine.  On top of that the request ring at `0xab1c` refuses an
effect when it is full, which is the case where a sound does not start at all.

**Change.**  `[Sound] SFXFix` in `settings.ini` (default `Yes`, no menu entry).  With it
on, [sound.c](../src/recomp/sound.c) tells the synthesiser when OPL channel 0 carries
effects (set by the effect install, cleared again by `0x06ad` when the driver hands track 0
back to the music at song start and on the loop), and [opl.c](../src/recomp/opl.c) adds
voices for the effects that the slot keeps stealing from:

* a "play effect" call is reported before the driver's ring decides anything, so the
  request rate of every effect id is known; an effect that the game asks for again and
  again in quick succession (the weapon, the arena's laser - four or more calls in
  0.35 s) is *rapid*;
* the note image of an effect (its two operators' register bytes plus F-number/block) is
  captured from the first note the driver itself plays for it;
* while such an effect keeps being asked for but the driver's single slot is held by a
  *different* effect (a pickup, an explosion), a copy of the captured note is started on
  one of 12 extra voices, at most one every 60 ms and never for longer than 250 ms, and
  it is released when that deadline passes - so the weapon keeps sounding *next to* the
  pickup instead of being cut off;
* the copies are only made while the slot belongs to somebody else, so an effect that
  does get the slot is never doubled; a collision that replaces a note mid-release is
  kept alive on a voice as well;
* the copy's deadline is taken from the synthesiser's own sample clock (`synth_time`),
  not from the guest clock: the windowed frontend reboots the machine between PART1's
  logo screen and the game, which restarts `g_vtime` at 0 while the mixer's clock keeps
  running.  A guest-clock deadline was therefore already in the past when the copy was
  first rendered and every copy was released before it made a sound - which is how the
  parallel effects vanished from the windowed build once the logo screen was linked in
  (`a48be9f`);
* the guest's register writes are untouched - the voices exist only inside the
  synthesiser - and a chip reset (`0x01`/`0x08`) drops them.

`SFXFix=No` (and any parity run) plays the original behaviour exactly.

**Verification.**
* **guest state unchanged**: `--parity --mem-hash` over 4 200 frames of the final battle is
  identical to `build\part2-oracle.exe` - the engine never changes, only the mixer.
* **music untouched**: `--render-song SONG07.ZMP --record` is still byte-identical to the
  original render (hash `D3ABF2...`).
* **the weapon is no longer cut off**: recorded WAV of the mine level holding fire for
  24 s, A/B with `SFXFix=Yes/No`.  Before the firing starts the two are within 2 % of each
  other; during and after it the `Yes` run carries extra voices (RMS 4 515 -> 5 052 and
  peak 17 985 -> 26 914 in the firing window), which is the weapon kept alive while the
  ring and the slot were taken by other effects.
* **the mechanism, measured on the driver**: an instrumented run logs every effect install
  and every copy - 124 copies in 12 500 frames, each with the slot owned by a different
  id (e.g. `id=0 slot=28`, `id=7 slot=10`), i.e. exactly the case where the original
  drops the sound.
* **stable**: 14 000-frame runs of the final battle and of the mine level with the mouse
  firing throughout reach the end of the level normally (no early exit, no stuck voice).
* **the windowed build with the logo screen**: `TUBULAR_SFX_LOG` of the same 4 000-frame
  run shows each copy's deadline 18 frames (257 ms) after it starts (`created at frame
  279`, released at `frame 297`), where the guest-clock deadline released it at frame 279
  itself; a recorded A/B of that windowed run with `SFXFix=Yes/No` differs in the menu and
  the attract demo (RMS 4 675 against 4 642 at the first menu effect, up to 770), which is
  the extra voices heard again.

---

## 12. The remastered soundtrack (`MUSIC` row, `[Sound] Music`)

**Problem.**  The game's music is the OPL2 register stream its own AdLib player writes
from the `*.ZMP` tracker files.  A remastered recording of every song ships in
`assets/music` (`SONG00.ogg` .. `SONG07.ogg`, `START`, `INTRO`, `OPTION`, `WORLDS`,
`END`), one file per `.ZMP` and named like it, and a player may want to hear those
instead.

**Change.**  A `MUSIC` row on the `CUSTOM OPTIONS` -> `AUDIO` page (`ORIGINAL` /
`REMASTER`, default `REMASTER`), stored as `[Sound] Music` in `settings.ini`:

* `Remaster` silences the OPL2 *music* and mixes the `.OGG` of the song the guest is
  playing into the same stereo stream as the synthesised sound effects;
* `Original` leaves everything as the original machine: the guest's own OPL2 music.

**The guest stays the clock.**  Nothing in the music player is replaced or re-timed.
The port learns the song from the guest itself:

* `dos.c` hands every readable file the guest opens to `music_note_file()`; a `*.ZMP`
  open names the track (`SONG00.ZMP` -> `assets/music/SONG00.ogg`, matched
  case-insensitively, so the game's lower-case DOS names work);
* `tools/recomp/patch-wide.py` inserts four one-line hooks into the generated code,
  next to the existing sound hooks:
  `0x00ae` (a song is set up: the decoder is rewound or replaced), `0x0120` (playback
  starts, called by `0xf860`: the `.OGG` starts from its beginning), `0x0471` (the
  player's per-frame tick) and `0x0445` (every channel is silenced - end of a song or
  leaving a screen: the `.OGG` stops).

The `0x0471` hook matters for two screens that never go through `0xf860`: the title
screen (`0x81e7`/`0x82c4`, `START.ZMP`) and the **END screen** (`0xf9b0`, `END.ZMP`)
only call `0x00ae` + `0x0171` and then let their frame callback (`0xfab6`) run the
player's `0x0471` themselves.  `0x0171` is **not** a stop - it merely clears the
"advance the per-track durations" flag `DGROUP:0x529a` - so the guest's music plays from
the first tick on, and the port starts the `.OGG` with that first tick
(`music_song_tick()`), exactly like the guest.

The loop point `0x06ad` is deliberately *not* an event.  The remastered tracks are
arrangements longer than one loop of the tracker song (SONG00: 193 s against a 132 s
loop at the game's 70.09 Hz), so they play through once and then loop at the end of the
file for as long as the guest keeps the song running.  A song the guest stops - leaving
a screen (`0x0445`), or a screen whose `0x00ae` loop flag is 0, whose music ends at its
loop tick - therefore cuts the `.OGG` at exactly the moment the original would have gone
silent.

**Silencing only the music.**  `opl.c` asks `music_silences_opl()` before a note is
keyed on (`0xb0` bit 5).  The AdLib driver has a single effect slot, track 0 = OPL
channel 0 (`docs/enhancements.md #11`), so

* a key-on on channel 0 while an effect owns the slot is the guest's sound effect and
  stays audible - as do the SFXFix voices that copy it;
* every other key-on is a music note and is dropped, and whatever the music had running
  on that channel is released so no note hangs behind the track.

The OPL register image the guest writes is untouched (the guest cannot read it back),
so no guest state changes.

**Fallback.**  If `assets/music/<name>.ogg` is missing or unreadable the port prints one
warning per song and leaves the OPL2 music alone.  `--music DIR` (both frontends) points
the port at another directory; a parity run, `--mem-hash`, and `--render-song` always
play `Original`, so the state comparisons and the `.ZMP` renderer keep the original
sound.

**Implementation.**

| file | role |
|------|------|
| [src/recomp/music.c](../src/recomp/music.c) | track bookkeeping, `.OGG` decoder and the stream mixer |
| [src/recomp/vendor/stb_vorbis.c](../src/recomp/vendor/stb_vorbis.c) | Ogg Vorbis decoder (public domain, v1.25) |
| [src/recomp/music.h](../src/recomp/music.h) | `music_note_file`, `music_song_*`, `music_silences_opl`, `music_mix` |
| [src/recomp/sound.c](../src/recomp/sound.c) | `music_tick()` per buffer, `music_mix()` after the OPL2 render |
| [src/recomp/opl.c](../src/recomp/opl.c) | the key-on gate |
| [src/recomp/dos.c](../src/recomp/dos.c) | `*.ZMP` opens name the track |
| [src/recomp/overlay.c](../src/recomp/overlay.c) | the `MUSIC` row of the `CUSTOM OPTIONS` -> `AUDIO` page |
| [src/recomp/settings.c](../src/recomp/settings.c) | `[Sound] Music` parse/write, `settings_music()` |
| `tools/recomp/patch-wide.py` | the four player hooks |
| `tools/recomp/build.ps1`, `tools/oracle/build-oracle.ps1` | compile `music.c` |

**Verification.**

* **the gate works**: with a 220 s *silent* `.OGG` substituted for the whole soundtrack
  (`--music DIR`), a 6 000-frame run of the intro/menu records digital silence (RMS 0)
  in every two-second stretch where the original recording has music - e.g. seconds
  10-12, 15-17, 30-32, 45-47, 50-52 and 65-67 of the run - while the sound effects of
  the intro are still there (their stretches correlate with the original recording at
  0.4-0.6);
* **the track is really mixed**: with a 440 Hz test `.OGG`, a 300-frame run contains a
  440 Hz component of magnitude 800 (single-bin DFT) and nothing at 1 000 Hz, i.e. the
  tone the file holds and not OPL output;
* **the right song at the right time**: `TUBULAR_MUSIC_LOG=1` shows
  `intro` at frame 14 (stopped by the guest at 5 773), `option` at 6 092 (stopped at
  8 596) and `song00` at 8 677 - exactly the file opens of the guest, and a 9 000-frame
  run mixes 122.5 s of them;
* **the tick-only screens** (title and END): with `--press 7100:1c` the title screen
  starts `start` at frame 7 177 with `0 tracks muted` - that is the `0x0471` path, since
  `0x81e7` never calls `0xf860` - and the guest silences it at 8 642; `Worlds` then
  starts at 8 664 and `song00` at 10 051, and the run mixes 137.6 s in total.  The END
  screen (`0xf9b0` with `End.zmp`) has exactly the same shape, so `END.ogg` starts with
  its first `0x0471` tick after the last world;
* **the menu row**: the dumped `CUSTOM OPTIONS` root page reads `DIFFICULTY`, `DISPLAY`,
  `AUDIO`, `EXIT` and the `AUDIO` page reads `MUSIC  REMASTER`, `SFX VOLUME`, `MUSIC
  VOLUME`, `EXIT` on the 12-pixel grid, and a confirm on the row rewrites `settings.ini`
  to `Music=Original` (and the exit report says `music=original`);
* **mid-song switching**: with `option.zmp` playing, opening `CUSTOM OPTIONS` -> `AUDIO`
  and confirming `MUSIC` stops the `.OGG` in that frame (the exit report's `mixed` count
  ends there, at 82.2 s of intro plus 27.9 s of the menu song) and the OPL2 music
  continues;
  confirming again while `Music=Original` starts the `.OGG` from the beginning of the
  track;
* **the game's own sound mode wins**: with `Sound=FxOnly` the world start mutes six
  tracks (the melodic ones) and the `.OGG` stays off for the whole level - the level
  section of that recording is byte-identical to the same run with `Music=Original`;
* **guest state unchanged**: `--mem-hash` over 9 000 frames is identical to
  `build\part2-oracle.exe` (the hooks only talk to the host).

---

## 13. SFX and music volume (`SFX VOLUME` / `MUSIC VOLUME` rows)

**Problem.**  The game has no volume control at all: the AdLib driver plays every effect
at the level the song file gives it, and the music - the OPL2 player's own notes or the
remastered `.OGG` of change 12 - is mixed at a fixed gain, so the only way to make the
game quieter was the system mixer.

**Change.**  The `AUDIO` page of `CUSTOM OPTIONS` gained two rows, `SFX VOLUME` and
`MUSIC VOLUME`, each cycling `1 .. 10` (default `10`) and stored as `[Sound] SFXVolume`
and `[Sound] MusicVolume`.  The level is an amplitude factor of `(level/10)^2`: `10` is
the mix the port has always produced, `5` a quarter (-12 dB) and `1` one percent
(-40 dB) - very quiet, but still audible.

### What is scaled

The runtime mixes two sources and now scales them apart, after they are summed into the
stereo stream:

* **effects** - OPL channel 0 while `snd_effect_live()` says the driver's single effect
  slot owns it, plus the virtual voices of `SFXFix` (change 11), by `SFXVolume`;
* **music** - every other OPL channel (the eight music tracks, while `Music=Original`)
  and the `.OGG` track (while `Music=Remaster`), by `MusicVolume`.

The guest's registers and its state are untouched: the split and the gain live in the
synthesiser's output stage (`opl_synth_render` in [src/recomp/opl.c](../src/recomp/opl.c))
and in the `.OGG` mixer (`music_mix` in [src/recomp/music.c](../src/recomp/music.c)).
The rows are ordinary settings rows of change 2, so they fly in with the page, take the
keyboard, the stick and the cursor, and `EXIT` still goes back to the root page.

`Music=Original` and `Music=Remaster` scale the same way; the values are also applied to
`--record` runs of the headless frontend, which is how they are measured.  A parity run
(`--mem-hash`, `--render-song`, ...) always mixes at full volume, so a recording made
for a comparison against the original bytes does not depend on the file.

### Implementation

| file | role |
|------|------|
| [src/recomp/settings.c](../src/recomp/settings.c), [settings.h](../src/recomp/settings.h) | `[Sound] SFXVolume` / `MusicVolume` parse/write (1..10, clamped), `settings_sfx_volume()` / `settings_music_volume()`, the taper `settings_volume_gain()` |
| [src/recomp/opl.c](../src/recomp/opl.c) | the music/effect split of the OPL2 mix and the two gains |
| [src/recomp/music.c](../src/recomp/music.c) | `MUSIC_GAIN * settings_volume_gain(MusicVolume)` in `music_mix()` |
| [src/recomp/overlay.c](../src/recomp/overlay.c) | the `SFX VOLUME` / `MUSIC VOLUME` rows of the `CUSTOM OPTIONS` -> `AUDIO` page |

### Verification

* the dumped `AUDIO` page reads `MUSIC  REMASTER`, `SFX VOLUME  10`, `MUSIC VOLUME  10`,
  `EXIT` on `y = 104/116/128/140` (labels `x = 102`, values `x = 206`), and a confirm on
  either volume row cycles the number and writes `SFXVolume=1` / `MusicVolume=1` to
  `settings.ini`;
* **the cursor works on the page**: the pointer moves freely (a horizontal move stays
  where it is put - the list is recognised by its real glyphs, so the page is not
  rebuilt and re-homed every frame - and a vertical one hovers the row under it), and
  three clicks on `SFX VOLUME`, `MUSIC VOLUME` and `EXIT` cycle the two numbers and
  return to the root page (`custom root, selection=2, sfxvol=1, musicvol=1`,
  `hovers 3, clicks 3`);
* **the taper is exact**: `--record` WAVs of the same 8 000-frame attract run read an RMS
  of 1 964 at `MusicVolume=10`, 491 at `5` (a quarter) and 21.4 at `1` (the music at
  1%, plus the effects running at `SFXVolume=1`); the remastered track reads 2 396 and
  25.2 for 10 and 1;
* **the effects scale on their own**: with `Sound=FxOnly` (the guest mutes its melodic
  tracks) and `Music=Original`, a menu run with the same key presses reads an RMS of
  809 at `SFXVolume=10` and 21.2 at `1` - the 21.2 is the music the "fx only" mode
  leaves at `MusicVolume=1`, i.e. `sqrt(19.6^2 + 8.1^2)`;
* **full volume is unchanged**: `--render-song SONG00.ZMP --render-loops 1` produces a
  WAV that is byte-identical to the one the build before this change writes
  (25 464 820 bytes, 0 differing bytes);
* **guest state unchanged**: `--mem-hash` over 10 000 frames that open `CUSTOM OPTIONS`
  -> `AUDIO` and cycle both volume rows is identical to `build\part2-oracle.exe`.

---

## 14. `RENEW SHIELD` each level (`[Gameplay] RenewShield`)

**Problem.**  The player records survive a level change.  The level-complete path
(`0x1143` -> `0x120f`) returns to the level driver's loop (`0x1016`), which starts the
next level without the record reset of `0x5f33` - that reset only runs at the start of a
game and on a respawn.  Weapons, extras and shield points therefore carry into the next
level: a `BIG` shield that lost two points still has one when the next level begins.

**Change.**  The `DIFFICULTY` page of `CUSTOM OPTIONS` gained a `RENEW SHIELD` row
(`NO` / `YES`, default `YES`), stored as `[Gameplay] RenewShield`.  With `YES` every
player who carries the port's shield gets the `SHIELD` setting's points again at the
start of each level - `SMALL` 1, `MEDIUM` 2, `BIG` 3, `INVUL` 3 - so a level starts with
the shield the option names.  (`INVUL` keeps three points anyway, so the row only
changes the three limited strengths, and it takes a picked-up shield down to the
setting's value as it does everything else: "reset to the setting" means exactly that.)

### Where it runs

`shield_level_begin()` is called at the entry of `0x1732`, the last step of the level
start.  Only `0x1528` calls `0x1732`, so this is every level of a real game - the
attract demo never reaches it - and it is the same place the port selects the wide
geometry.  The hook rewrites `+0x31` (the points) of each player record that carries the
port's shield (flag `+0x30` set).

A record without that flag is left alone: that is `Shield=None`, where a shield can only
come from the game's own pickup and the original behaviour has to stay.  The hook cannot
rob a respawn either - a hit that spends the last point clears the flag and kills the
ship, and the respawn's `0x5f33` arms the points anyway.

### Implementation

| file | role |
|------|------|
| [src/recomp/settings.c](../src/recomp/settings.c), [settings.h](../src/recomp/settings.h) | `[Gameplay] RenewShield` parse/write, `settings_renew_shield()` / `settings_set_renew_shield()` |
| [src/recomp/shield.c](../src/recomp/shield.c), [shield.h](../src/recomp/shield.h) | `shield_level_begin()`: the `SHIELD` setting's points at every level start |
| [tools/recomp/patch-wide.py](../tools/recomp/patch-wide.py) | the call at the entry of `0x1732` |
| [src/recomp/overlay.c](../src/recomp/overlay.c) | the `RENEW SHIELD  NO/YES` row of the `CUSTOM OPTIONS` -> `DIFFICULTY` page |

### Verification

* the dumped `DIFFICULTY` page reads `SHIELD  INVUL`, `RENEW SHIELD  NO`, `EXIT` on
  `y = 110/122/134`, and a confirm on the row cycles `NO <-> YES` and writes
  `RenewShield=Yes` to `settings.ini` (the exit report names it `renewsh=on`);
* **the hook runs at the level start**: with a marker value (`start_points() + 4`) the
  guest record - `DGROUP:0x13e/0x13f`, sampled with `GUEST_SAMPLE` - reads `01 03` from
  the record reset at frame 8 655 (`--mark 5f33`) and `01 07` from frame 10 052, one
  frame after `--mark 1732` reports the level start (10 051); a hit then takes it to
  `01 06` (frame 10 990), so the value written is the record's shield points;
* `RenewShield=No` keeps `01 03` through the level start of the same run (no `07`), and
  with the real value the level start reads `01 03` - the points of `Shield=Big`;
* `--mem-hash` over 12 000 frames that start a game (`--press 7100:1c`, level start at
  10 051) is identical to `build\part2-oracle.exe`: a parity run has no port shield, so
  the hook has nothing to renew.

---

## 15. `LIVES`: how many ships a game starts with (`[Gameplay] Lives`)

**Problem.**  A new game starts with two ships - the per-player setup `0x5e1e` stores 2
in `player+0x34` (`0x5e74`) - and every death takes one away (`0x110a` for a respawn,
`0x11ad`/`0x11bf`/`0x11d8` when the last player dies).  A count below zero sets the
game-over flag `+0x35`, and `0x60f6` stops the player state machine while it is 0.  The
count is not configurable, and the store itself only runs while `0x52b9` is 0 - the flag
`0x87` sets once a game has been won.

**Change.**  The `DIFFICULTY` page gained a `LIVES` row that cycles `2, 3, 4, 5, U, 0, 1`
- up from the original two first, then the harder games - and is stored as
`[Gameplay] Lives` (`0..9`, or `Unlimited`).  `U` makes the count unlimited: the player
never runs out of ships.

### Where it is written

* `lives_player_init()` runs at the end of the per-player setup `0x5e1e`, which a new
  game runs for both players (its only caller is the new-game entry `0x146c`).  It writes
  the setting's count over the game's own two, and it runs on the path that skips that
  store as well (`0x52b9 != 0`).  It is the *new* game that is set up, so a game restarted
  with another setting starts with the new count.
* `lives_after_reset()` runs at the end of the record reset `0x5f33` - the start of a
  game and every respawn.  With `Unlimited` it puts the count back to 9, so a death takes
  it to 8: neither negative (no game over) nor zero (which `0x60f6` would treat as "no
  ships"), and the reset that follows the death restores it.  The panel draws `0..3` as
  ship icons and `4..9` as a digit (`0x5ed6`), so it shows a `9` then.

The 1-up pickup (`0x635d`) still adds a ship, and `0` is a legitimate hard mode: the first
death ends the game.

### Implementation

| file | role |
|------|------|
| [src/recomp/settings.c](../src/recomp/settings.c), [settings.h](../src/recomp/settings.h) | `[Gameplay] Lives` parse/write (`0..9` or `Unlimited`), `settings_lives()` / `settings_set_lives()` |
| [src/recomp/lives.c](../src/recomp/lives.c), [lives.h](../src/recomp/lives.h) | `lives_player_init()` and `lives_after_reset()` |
| [tools/recomp/patch-wide.py](../tools/recomp/patch-wide.py) | the calls at the end of `0x5e1e` and `0x5f33` |
| [src/recomp/overlay.c](../src/recomp/overlay.c) | the `LIVES` row of the `CUSTOM OPTIONS` -> `DIFFICULTY` page |

### Verification

* the dumped `DIFFICULTY` page reads `LIVES  2`, `SHIELD  INVUL`, `RENEW SHIELD  NO`,
  `EXIT` on `y = 104/116/128/140`, and eight confirms on the row read
  `2 -> 3 -> 4 -> 5 -> Unlimited -> 0 -> 1 -> 2` in `settings.ini` (the page shows `U`
  for unlimited);
* **the count reaches the guest**: `DGROUP:0x142` (`player+0x34`, sampled with
  `GUEST_SAMPLE`) reads `05`, `00` and `09` at a game start with `Lives=5`, `0` and
  `Unlimited`;
* **Unlimited never runs out**: flying right into the first level with `Shield=None`,
  the same 40 000-frame run reads `0x142` as `2 -> 1 -> 0 -> 0xff` (game over, then the
  attract demo) with the default two ships, and as `9` in every one of its 30 001
  sampled frames with `Lives=Unlimited` - the record reset (`--mark 5f33`) fires every
  ~1 200 frames as the ship dies and the game keeps restarting levels;
* `--mem-hash` over 12 000 frames that start a game with `Lives=5` and `Shield=Big` in
  the file is identical to `build\part2-oracle.exe`: a parity run pins both to the
  original configuration (two lives, no shield).

## 16. The 16:9 title screen: the original menus, 432 columns wide

**Problem.**  Change 5 widens the *playfield* to 432 columns, so a level fills a 16:9
window - but the game's own menu screens are 320x200 pictures and stay pillarboxed in
the middle of it.  The title picture is the screen a player sees most, and it sat in a
4:3 box with black bars on both sides.

**Change.**  The port carries its own wide title background,
`assets/custom/title_16_9.png` (432x200) - the title picture's own bubbles carried out
into the margins - and in 16:9 that artwork **is the picture**: it is drawn over the
whole frame, and what the game itself draws on the title screen (the logo, the menu's
rows, the copyright) is laid on top of it.  The wide version therefore looks exactly
like the original, only it fills the window the way a level does.  The artwork is derived
from the title picture itself: the backdrop in guest RAM at `0x66dd0` is the same
picture, its bubble texture repeats horizontally with a period of 200 pixels (which is
what carries the pattern into the margins without a seam), and the frame it was taken
from (6158, before the logo drops in) has no logo on it while the copyright notice stays.
[assets/export/menu_background_16x9.png](../assets/export/menu_background_16x9.png) is
the export the final file was made from, and
[assets/export/menu_background.png](../assets/export/menu_background.png) is that same
backdrop at its original 320x200 - the key below needs it.

### What is composed, and where

`blit()` composes the picture into the frame DIB right after `vga_frame_rgba()`, next to
the menu pointer and the shield bars, and presents it as **one** 432x200 picture:

* the artwork fills all 432x200 columns and rows.  Every colour in it is a colour of
  the original backdrop, so each pixel is drawn with the **displayed** palette value of
  the palette entry that colour belongs to - the same lookup the shield bar uses.  The
  game fades a picture by ramping the uploaded DAC one 6-bit step per frame toward the
  target (`FUN_0000_0add` with period 1, ticked by `FUN_0000_09ec`); starting a game
  blackens all 256 target entries, so every colour loses one step per frame and clamps
  at zero.  Reading the same entry means the margins lose exactly the same step on
  exactly the same frame - a subtract-one ramp, not a multiply - so the 4:3 picture and
  the wide artwork fade as one picture.  The fitted brightness is only the fallback for
  a colour the current palette does not contain (and for recognising the picture);
* what the game drew over its own backdrop goes on top of it, at x = 56
  (`(432 - 320) / 2`).  Which pixels those are is a key against
  `assets\export\menu_background.png` (`RCDATA` 105): a pixel the backdrop - fitted to
  the screen's brightness - does not explain is something the game drew, and it is
  copied as it is.  The key starts at the picture's third column, because columns 0, 1,
  318 and 319 of the original picture are its black border rather than artwork, and the
  picture's pure-black bottom rows (192..199, below the copyright) are the game's filler
  and are not keyed at all - which is what gives the wide picture its full height
  instead of a black band under the menu.

Nothing of it reaches guest RAM or the video card: the guest still draws its own
320x200 screen and the machine's state is the original one, as with the bars.

### Which screens are wide, and how bright

The menu screens cannot be recognised by the port's own menu state alone: the game
draws the title picture and its menu in its attract loop long before the loop that
handles the input starts (frame ~6860 in the attract sequence, while the title is up
from ~6150), and a picture that switches shape halfway through would be a visible jump.
So the frontend *recognises the picture*:

* `overlay_title_screen()` says so while one of the port's menus is up (the title, the
  guest's OPTIONS page and the CUSTOM OPTIONS pages);
* otherwise the backdrop is fitted to the guest's picture over rows 78..97 - the band the
  title always shows as backdrop, above the menu's rows and below where the logo drops
  in (the top rows are covered once the logo has arrived, which is why they are not
  used).  The least-squares fit gives `k`, the brightness the screen is being shown at,
  and the band's match percentage says whether the picture is the title at all.  The
  screen counts as the title from `k >= 0.25` and 70% match, is held once recognised (so
  a fade-out stays wide instead of snapping back to 4:3 halfway) and is dropped when the
  picture is bright but does not match (`k >= 0.25`, match < 60%) - another screen - or
  when the picture is not 320x200 any more;
* the hold ends with the menu: starting a game fades the title out and then fades the
  level intro in from black, and that intro is darker than `TITLE_FIT_MIN`, so the hold
  used to carry the wide artwork behind it and fill the intro's 4:3 margins with the
  menu's background.  The first compose after `overlay_title_screen()` has gone drops
  the latch, so the next screen gets its black bars - and the artwork comes back only
  when the title is recognised again (back in the attract loop or the menu);
* the letterbox bars are repainted when the wide picture ends.  `blit_begin()` fills the
  client black only when the picture's rectangle changes, and a picture that fills the
  client (the wide title screen or the wide playfield) never changed that rectangle -
  a 4:3 picture landing on the same rectangle as an earlier one (the level intro after
  the menu, a GET READY card after a level) was drawn without repainting the margins and
  showed the wide artwork the frame before had left there.  A full-client present now
  invalidates the cached fill, so the black bars come back with the first 4:3 picture;
* `k` is refitted over every pixel the backdrop explains, so the logo, the menu's rows
  and the port's own pages cannot pull it off.  It recognises the picture and is the
  fallback brightness for an artwork colour the palette does not contain; the key that
  separates the game's drawing from the backdrop is compared at the *same* per-entry
  displayed value, so a fading backdrop never misclassifies itself as something the
  game drew.  The mapping is rebuilt whenever the target palette becomes a new
  non-black one and is kept through a fade-out (whose target is black); if the first
  compose of the title comes after the fade has already started, the offset the DAC
  ramp lost is recovered from the artwork's own colours, so even that case fades with
  the picture instead of falling back to a multiply;

A 320x200 picture in 16:9 no longer takes the camera path of change 4 - it has no
camera, and the camera ring can still hold the samples of the demo level that ran
before - so `blit()` presents these screens.  The pointer is mapped into the guest's
320x200 part of the wide picture (not into the margins), and the port's menu cursor is
drawn at the guest's x plus 56.

### Implementation

| file | role |
|------|------|
| [src/recomp/frontend_win.c](../src/recomp/frontend_win.c) | `title_load()`, `title_build_colour_table()`, `title_map_palette()`, `title_fit()`, `title_screen_up()` and `title_compose()`; the compose in `blit()`, the picture rectangle for the pointer in `blit_end()`, the `+56` in `draw_menu_cursor()`, and `present_one()` leaving 320x200 pictures to `blit()` in 16:9 |
| [src/recomp/overlay.c](../src/recomp/overlay.c), [overlay.h](../src/recomp/overlay.h) | `overlay_title_screen()`: the port's own menus are title screens too |
| [src/recomp/tubular.rc](../src/recomp/tubular.rc), [winres.h](../src/recomp/winres.h) | `TUBULAR_TITLE_ID` and `TUBULAR_TITLE_REF_ID` (`RCDATA`), so a distribution without an `assets` directory still has the artwork and its key |
| [assets/custom/title_16_9.png](../assets/custom/title_16_9.png) | the 432x200 artwork |
| [assets/export/menu_background.png](../assets/export/menu_background.png) | the original 320x200 backdrop, the key's reference |

`TUBULAR_TITLE` and `TUBULAR_TITLE_REF` point the frontend at other PNGs for one run;
they must be 432x200 and 320x200 (anything else is reported and ignored, and the menus
keep their 4:3 picture).

### Verification

* the composed picture **is** the artwork: comparing a windowed capture against
  `title_16_9.png` over all 432 columns gives a mean per-channel difference of 0 at
  rows 4, 172, 180, 190, 195 and 199 (the copyright band and the bottom rows included -
  those are the rows the artwork was edited in) and only where the game draws (rows 40
  and 150, the logo and the menu's rows);
* **the fade is the palette's own, end to end**: the game sets the whole target to black
  at frame 7 101 and `FUN_0000_09ec` steps each of the 256 entries down by one 6-bit step
  per frame, so the picture is black at frame 7 164 (63 steps; `--mem-hash` and the
  dumped frames are identical on the oracle and the translation for the whole run).  A
  windowed capture of 33 composed frames through that fade has **every one of the 22 400
  margin pixels** equal to `max(full - t, 0)` at t = 0, 1, 3, ..., 63 - the same values
  the 4:3 picture shows for those palette entries - where the old multiply-by-`k` left
  the darker margin colours brighter than the centre;
* the fade **in** works the same way: the target palette is the full title palette
  before the fade, so the mapping is made from it and the margins climb with the
  displayed DAC as the picture brightens, and the title settles at the artwork's own
  values (48/51/57 band mean);
* the state transitions appear once in the exit log (`title: 16:9 title screen on
  (background at 100%, backdrop match 86%)`) and do not flip while the title, the logo,
  the menu's rows and the copyright come up; the frames where the game is still
  building its menu list (a scrolling column of letters, frame ~6650-6740) are the
  guest's own drawing and appear in the dump of the guest screen too;
* the guest's own picture is untouched: the same frames dumped from
  `build\part2.exe` carry the 4:3 title in its original form (`--dump`), and
  `--mem-hash` parity over 3000 frames of the attract loop is identical to
  `build\part2-oracle.exe` (parity pins `Aspect=4:3`, which never composes);
* **the background ends with the menu**: a windowed run that boots into the attract
  menu, presses Enter at frame 7 100 and keeps presenting logs
  `title: 16:9 title screen on` while the menu is up and `title: 16:9 title screen off`
  as it goes; the `TUBULAR_SHOT` client captures before the press have the artwork in
  the margins (left mean 11/11/104) and the ones after it are pure black there (0/0/0)
  around the 4:3 level intro, with the wide playfield still filling the client once the
  level starts.

## 17. `KEYBINDINGS`: the five play keys, rebindable

A sub-page of CUSTOM OPTIONS (`docs/enhancements.md` #2) that binds the keyboard keys of
the five play actions - LEFT, RIGHT, UP, DOWN and FIRE - to any key of the keyboard.

```
CUSTOM OPTIONS -> KEYBINDINGS
  LEFT    LEFT
  RIGHT   RIGHT        confirming a row waits for the next key
  UP      UP
  DOWN    DOWN         ESC cancels the wait
  FIRE    LCTRL
  EXIT
```

The value column shows the bound key (`settings_key_text()`: `LEFT`, `LCTRL`, `SPACE`,
`A`, `F1`, `PAD5`; a key the name table does not know is written `KEY 175`).  Confirming
a row turns its value into `PRESS KEY` and arms the wait; the next key down is taken by
the port, written to `settings.ini` and the row shows the new key.  `ESC` cancels without
changing anything, moving the selection off the row (the cursor, or an arrow) cancels
too, and a key that another action already holds is **swapped** - the two actions trade
keys, so no action is ever left without one.

### The guest never learns about it

The guest reads its keys from the keyboard controller through its own int 9 handler, so
the bindings are applied in the window, where the scancodes are made: a bound key is
turned into the guest's own scancode for its action (`0x4b`/`0x4d`/`0x48`/`0x50` for the
cursors, `0x38` on the fire queue) and swallowed, and the key an action *left* behind is
swallowed as well, so a rebound key replaces the old one instead of adding to it.  The
guest code, the generated C and the state parity are untouched - only which physical key
produces which scancode changes.

FIRE is the guest's fire button (`0x38`), the queue the window already had for `Alt`;
`Alt` keeps firing on top of the binding (it is the original control), and left Ctrl -
the default - no longer sends its own `0x1d`.

Only the **keyboard** is bound.  The gameport joystick and the mouse are the game's own
inputs and keep working exactly like the original (`--joy`, `--mouse`, the int 15h stick
and the int 33h mouse are untouched).

### The marker decides, not the pointer

A hovering pointer takes the selection once, not continuously: the cursor selects a row
when it moves onto it, and after that it must move at least `HOVER_SLOP` (2 guest pixels)
before it may take the selection over again.  A mouse resting on a row - or the one-pixel
jitter of a hand on it while the player steers with the keyboard - therefore cannot put
the selection back where it stands, and `menu_confirm()`/`page_confirm()` read the
selection the marker is on (`DGROUP:0x8450`).

The menu's own rules are untouched: while the logo slides in and the rows arrive letter
by letter the guest owns the key, so a press skips the animation (its 600-step
fast-forward) and confirms nothing - a confirm only happens once the list has landed
(`overlay_owns_input()`).

### The key table

`VK_LCONTROL`/`VK_RCONTROL` (and `VK_LMENU`/`VK_RMENU`, `VK_LSHIFT`/`VK_RSHIFT`) are
bindable, so "left" and "right" can differ: a Windows key down reports the generic
`VK_CONTROL` plus the scancode and the extended bit in lParam, and `action_of_key()`
tells the halves apart from those two fields.  A binding stores the Win32 virtual-key
code, so a hand-edited `settings.ini` can name any key the table knows or write its
number.

### Implementation

| file | what it does |
|------|--------------|
| [src/recomp/settings.c](../src/recomp/settings.c) | `[Keys]` Left/Right/Up/Down/Fire, the name table, `settings_key()`/`settings_set_key()` (with the swap) and `settings_key_text()` |
| [src/recomp/overlay.c](../src/recomp/overlay.c) | the PAGE_KEYS page, `ROW_KEY` rows, the `PRESS KEY` state and `overlay_key_capture()` (the window thread posts the key, the guest thread applies it) |
| [src/recomp/frontend_win.c](../src/recomp/frontend_win.c) | `action_of_key()`, the injection of an action's scancode, the swallowing of the key an action left behind, and the `overlay_key_capture()` call in front of every key down |

### Verification

* **the menu**: navigating CUSTOM OPTIONS -> KEYBINDINGS and confirming DOWN makes the
  list grow by exactly "press key" minus "down" (43 -> 47 glyphs), and the value of the
  bound row afterwards is one glyph (`a`): 40 - measured from the port's own glyph list
  in a guest-memory capture;
* **the capture**: pressing `A` on the armed DOWN row writes `Down=a` to settings.ini and
  the row shows `A`; `ESC` instead leaves the list at 43 glyphs and settings.ini alone;
* **the rebinding reaches the game**: with DOWN rebound to `A`, `A` moves the menu
  selection down (0 -> 1) while the physical Down arrow no longer does (0 -> 0), read
  from the guest's selection word `DGROUP:0x8450` in the exit report;
* **a keyboard confirm is the marker's row**: with the port's cursor moved onto 1 PLAYER
  (hover selects 2), Up moves the selection to CUSTOM OPTIONS (1) and Enter opens the
  CUSTOM OPTIONS page - not 1-player, which is what the guest's own index 1 means;
* **the animation still skips, and still confirms nothing**: ESC out of CUSTOM OPTIONS
  re-animates the main menu, and an Enter during that flight settles it (the guest's own
  skip) without selecting anything (`players=00`); the next Enter opens the page;
* **a captured modifier is the half that was pressed**: capturing left Ctrl stores
  `lctrl` (shown as `LCTRL`) rather than the generic `ctrl`, so a binding to one half
  stays one half;
* **the file**: `[Keys]` is parsed (`Fire=space` shows as `fire=space` in the exit
  report), rewritten when a binding changes, and absent lines fall back to the original
  keys (the four cursors and `LCTRL`);
* **parity**: `--mem-hash` over 3000 frames of the attract loop with a scripted key is
  still identical to `build\part2-oracle.exe` - the bindings never touch guest state.

## 18. Gamepads: the stick, the d-pad and the fire button

**Change.** The window turns a real gamepad into the digital stick the game wants:
the analog stick is calibrated and exactly centred at rest, the d-pad moves the ship,
and **any** of the four face buttons (or either shoulder) fires.  A DualShock 4 and an
Xbox pad both work, because the legacy joystick API numbers the two families alike.

### Why the game needs help

The guest's stick support is digital.  `FUN_0000_0e7c` probes port `201h` once at boot
and keeps the counts as the stick's centre; `FUN_0000_0ebe` then turns
`(count - centre) >> 3` into the up/down/left/right bits and only the *sign* survives,
with a dead zone of eight counts out of ~367 - a little over 2% of the travel.  The
centre is never sampled again, so a stick that rests somewhere else than where it was at
that instant makes the ship creep in one direction, and one that was deflected then has
no travel left on that side.  That is what "the ship moves on its own, and then the
stick stops answering" was.

### What the window does

* **calibration.**  The range the driver announces (`JOYCAPS`) gives the rest position
  (its midpoint) and the half travel, so no sample has to be taken at rest.
* **dead zone.**  Microsoft's XInput thumb-stick dead zone (7849 of 32767) *and* a little
  hysteresis (a direction holds until 3/4 of it) - far wider than the game's eight
  counts, so driver noise and a worn pot never reach the ship.
* **posting.**  A deflection is posted at the end of the range (`0` / `65535`), which is
  all the game looks at; at rest the neutral position is posted, which is exactly what
  `joy_reset_centre()` posts before the guest boots, so the count the startup probe
  latches *is* the neutral count.
* **d-pad.**  A POV hat on both families; its eight sectors map onto the same two axes,
  so the game's own menus navigate with it too.
* **fire.**  DirectInput numbers the four face buttons 1..4 (square/cross/circle/triangle
  on a DualShock, A/B/X/Y on an Xbox pad) and the shoulders 5/6 (L1/R1, LB/RB); all six
  are fire.  7/8 are L2/R2 on a DualShock but Back/Start on an Xbox pad, so they act as
  the game's *second* button instead (on an Xbox pad: Back only, Start is Escape).
* **start is Escape.**  The pad's Start button - Options on a DualShock, Start on an Xbox
  pad - is injected as the keyboard's Escape: a make/break pair through the same queue a
  real key uses (`input_inject()`), which is how the game aborts a level
  (`FUN_0000_0e5f` tests scancode 1) and how the port's own options pages are left.  With
  that, the whole game plays from the pad.
* **the logos skip too.**  PART1, the publisher's logo screen that runs before the game,
  has no gameport or mouse support at all: it leaves a logo as soon as a key arrives on
  its own int 9 buffer (`FUN_0000_0554` appends it, `FUN_0000_06af` consumes it; Enter
  and Escape are handled explicitly, and any other key does the same).  So while PART1
  runs the window sends Escape for *any* pad button - face, shoulder, second or start -
  and for the **left mouse button**, so a pad or the mouse alone skips the logos; once
  PART2 is up only Start is Escape.
* **no stick / unplugged.**  A centred stick is posted, never the last deflection, so a
  pad that is pulled out mid-flight cannot leave the ship flying.
* **two pads.**  Joystick 1 goes to gameport A (Joyport1) and joystick 2 to gameport B
  (Joyport2), each with its own range, dead zone latch and start button, because the two
  can be different devices.  A port that no pad was reported for keeps its axis bits low
  and therefore times out at once, so a machine with one stick (or none) behaves exactly
  as it did before stick B was modelled - which is what leaves `--mem-hash` against the
  oracle alone.
* **polling and holds.**  Each pad has its own thread that reads it as fast as the driver
  allows (~700 reads a second on the test machine), because the guest samples the
  gameport once per frame (70.09 Hz) and its menus move the selection on the *edge* of a
  direction or button bit (`FUN_0000_7946` keeps the "was down" latches at
  `DGROUP:0x8454`).  Reading the pad on the presenter's beat gave only ~31-43 polls a
  second - fewer than the guest's 70 - and taps were lost, which is what "sometimes I had
  to press twice" was.  Every direction, button and the start key is also held for
  `JOY_HOLD_US` (30 ms, two guest frames) before it is released, so a poll that saw a tap
  cannot have it fall between two guest frames.  An empty joystick slot is parked and only
  probed again every couple of seconds: a read of a slot with no device costs ~18 ms,
  which collapses the whole loop to ~50 Hz.
* **`TUBULAR_JOY_LOG=1`** prints every change with the raw axes, the hat, the buttons, and
  the guest's own counts and direction bytes (`DGROUP:0x5d9c`/`0x5da0`, `0x5da5`/`0x5da6`),
  plus the read rate of each pad.

### Implementation

| file | role |
|------|------|
| [src/recomp/frontend_win.c](../src/recomp/frontend_win.c) | `joy_poll()` (read, calibrate, dead zone, d-pad, buttons), `joy_reset_centre()`, `JOY_DEADZONE`, the `TUBULAR_JOY_LOG` trace |
| [src/recomp/machine.c](../src/recomp/machine.c) | unchanged: the 558 one-shot model and `joy_post()` the window feeds |
| [src/recomp/overlay.c](../src/recomp/overlay.c) | unchanged: a pad button still confirms the port's own menus |

### Verification

Measured on a DualShock 4 (`054c:05c4`, 6 axes, 14 buttons, POV), `build\tubular.exe
--no-logo --mute --frames 30000` with `TUBULAR_JOY_LOG=1`:

* **at rest the guest is centred and stays centred**: the driver's rest reading
  `33288,32767` (0.6% and 0% of the half travel) posts `32768,32768`, and the exit
  report reads `joy: active=1 x=32768 y=32768 ... guest axes=0f dir1=00 dir2=00
  centre=00bf/00bf cur=00bf/00bf` - the counts the game measured equal the centre it
  latched at boot (`00bf` = 191);
* **the stick still moves**: full left posts `axes 0,32768`, full right `65535,32768`,
  full up `32768,0`, full down `32768,65535`, and the guest decodes `04`, `08`, `01`,
  `02` (`[0x5da5]`);
* **the d-pad moves the ship**: `pov 0/9000/18000/27000` post `32768,0` /
  `65535,32768` / `32768,65535` / `0,32768`, and the guest's direction byte becomes
  `01` (up) - `guest 00bf,0008 dir 01/00`, i.e. counts `0008` against a centre of
  `00bf`;
* **any face button fires**: square, cross, circle and triangle (`dwButtons`
  `1/2/4/8`) and L1/R1 (`0x10`/`0x20`) all post button 1 and the guest's direction
  byte shows the fire bit `10`; L2/R2 (`0x40`/`0x80`) post button 2 (`20`);
* **Start is Escape**: pressing it logs `joy: start down -> Escape make`, and the guest's
  own scancode table byte `DGROUP:0x5c57` reads `ff` while it is held and `00` once the
  break code has been delivered - the guest's int 9 handler has the key.  In a game it
  ends the run with the "GAME OVER" screen and returns to the menu, exactly like the
  keyboard's Escape.  Headlessly the same key through `kbd_push()` moves the guest: with
  `--press 7100:1c --press 7600:01` the `--mem-hash` lines are identical up to
  `hash 7599` and first differ at `hash 7600` (`ram=73711812` against `6eb5d95d`);
* **the same stick headlessly**: `--joy 0:32768:32768 --joy 100:55:55` ends with
  `dir1=05` (up+left) and `cur=0008/0008`, i.e. the diagonal the guest computes;
* **the second stick is the second port**: `--joy2 0:32768:32768 --joy2 100:0:32768` ends
  with `joy2: active=1 x=0 y=32768 centre=00bf/00bf cur=0008/00bf` and the guest's second
  direction byte `[0x5da6]` at `04` (left) while `[0x5da5]` stays `00`;
* **two pads in the window**: with both plugged in the trace shows `joy1:` and `joy2:`
  changing on their own rest positions (the two pads report `33288,32767` and
  `32511,32767`), and both direction bytes follow (`dir1 08 dir2 08`, then `dir1 01
  dir2 04`, ...); in a 2-player game each ship answers its own pad, and Start on either
  one leaves the level;
* **both ports read centred at boot**: the exit report shows `centre=00bf/00bf` for
  `joy:` *and* `joy2:`, so a pad that is plugged in later still rests in the middle;
* **the logos skip with the pad**: `build\part1.exe` with `--press 60:01` (Escape) ends
  the logo run at frame 401 instead of 640 - the key leaves the first logo - and a face
  button pressed during the window's logo produced `joy1: logo button -> Escape make`
  just before `frontend: PART1 exited, rebooting into PART2`, with the logo disappearing
  on the press;
* **no tap is lost**: `TUBULAR_JOY_LOG=1` reports the read rate (`joy1: 703 polls/s,
  joyGetPosEx 0.00 ms`, `joy2: no pad in that slot` with the second pad unplugged), and
  twenty quick d-pad taps in the main menu moved the selection every time.  The trace of
  one tap shows the hold: `pov 18000 -> axes 32768,65535`, then the hat already centred
  and the axes *still* `32768,65535`, then `32768,32768` - so the guest saw the press and
  the release on separate frames;
* **the machine is untouched**: `--mem-hash` over 3000 frames of the attract loop is
  identical to `build\part2-oracle.exe`, and `--joy` still drives port `201h` the way it
  always did - only the window's input path (which value it posts) changed.

## 19. A gamepad at the first start becomes player 1's control

**Change.** The original starts a game with player 1 on the mouse and player 2 on the
keyboard.  The port keeps that, except that gamepads which are plugged in when the game
is started for the first time become the players' controls: player 1 takes the first pad
(else the mouse it defaulted to) and player 2 the second one (else the keyboard).  It is
decided once: the choice is written to `settings.ini`, so unplugging a pad later does not
silently move a player back to the mouse or the keyboard.

### How the detection works

`settings_apply()` runs before the guest boots (from `boot_image()`).  A start that finds
no `ControlsPl1`/`ControlsPl2` line in `settings.ini` fills the two guest words
`DGROUP:0x86f9`/`0x86fd` in from what is plugged in, and writes the file, which is what
makes it a *first* start's default - the next run reads the line and leaves it alone.

"Plugged in" is answered by the runtime (`input_pad_present(0/1)`): the windowed frontend
does one `joyGetPosEx()` in `joy_reset_centre()`, before the guest thread starts, and
reports a successful read.  A headless build, and a `--no-joy` run (which models a machine
without a gameport), never report one, so they keep the original defaults - which is what
keeps `--mem-hash` comparable with the oracle.  Changing the device on the game's OPTIONS
page (the port mirrors that word, enhancement 1) or editing the line by hand overrides the
choice for good.

### Implementation

| file | role |
|------|------|
| [src/recomp/frontend_win.c](../src/recomp/frontend_win.c) | the one `joyGetPosEx()` in `joy_reset_centre()` that reports `input_pad_seen()` before the guest boots |
| [src/recomp/machine.c](../src/recomp/machine.c) | `input_pad_seen()`/`input_pad_present()`, suppressed by `--no-joy` |
| [src/recomp/settings.c](../src/recomp/settings.c) | `saw_controls`, the default in `settings_apply()`, the rewritten `[Controls]` comment in the file |

### Verification

* **with one pad plugged in**: deleting `build\settings.ini` and starting
  `build\tubular.exe` writes `ControlsPl1=Joyport1` / `ControlsPl2=Keyboard`, and the
  exit report reads `settings: ... controls=Joyport1/Keyboard`;
* **with two**: the same start writes `ControlsPl1=Joyport1` / `ControlsPl2=Joyport2`
  (`controls=Joyport1/Joyport2`), and both ports report a centred stick
  (`joy2: active=1 ... centre=00bf/00bf`);
* **without one**: the same start of the headless `build\part2.exe` (no frontend, so no
  pad) gives `controls=Mouse/Keyboard`, the original default;
* **it is the first start's choice**: starting headless again over the file the window
  just wrote keeps `controls=Joyport1/Keyboard` even though no pad is reported;
* **the guest gets the words it reads**: they are `DGROUP:0x86f9`/`0x86fd`, the two the
  game reads at `0x146c`, so player 1 is on the stick without touching the OPTIONS page;
* **parity**: a headless run leaves them at the original 1/0, and `--mem-hash` over
  1000 frames of the attract loop is still identical to `build\part2-oracle.exe`.