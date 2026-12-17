# The race results, the fastest-lap book and the Best Drivers screen

Everything the game does once a race is over: the results screen the Single Race branch shows
(`FUN_0005A820`), the best-lap update and the name entry that follow it (`FUN_000422EC`,
`FUN_00042389`), the record book itself (the fastest-lap block of the saved configuration and
the track-unlock word), and the Best Drivers screen the main menu's fifth row opens
(`FUN_0004208E`).

All addresses are offsets in the flat image (`re/import/slipstrm.img`); the disassembly is
[`re/disasm/slipstrm.asm`](../../re/disasm/slipstrm.asm).

## 1. The flow after a race

`FUN_000559D8` splits on the mode word `[0x543F0]` (0x11 Practice, 0x12 Single Race,
0x13 Championship).  The Single Race branch, from the race loop back to the front end:

| site | what it does |
|---|---|
| `0x55BC4` | `CALL 0x5A7F8` - sets `[0x543D9] = 0` and calls the race loop `FUN_000586F2`; the loop's answer comes back in `[0x592D4]` (0 normal end, 1 quit) |
| `0x55BC9` | `CALL 0x20104` - reads the keyboard; `AX != 0` **skips** the results (the Quit Race path) |
| `0x55BD3` | `EAX = word[0x543FC]` (the track id), `ESI = 0x54444` (the driver records) |
| `0x55BDF` | `CALL 0x5A820` - the results screen; it returns 0 for Continue and 1 for Replay, and **Replay loops inside itself** (`0x5A80C` calls the race loop again and `0x5ABEF` jumps back to the screen's entry at `0x5A888`) |
| `0x55BE4` | `CALL 0x20111`, then `EAX = word[0x543FC]`, `ESI = 0x54444`, `CALL 0x422EC` - the best-lap update and the name entry |
| `0x55BFA` | `CALL 0x20104`, `CALL 0x5BCB2`, `JMP 0x557D1` - back to the front end's menu loop |

The Practice branch has **no** results screen and no best-lap update; the Championship branch
runs the same results screen and update but then continues into the series screens
(`0x561CF`, `0x49F04`, `0x5623E`, `0x53536`, `0x56FF0`), which the port does not have.

A **split-screen** race (`[0x543F4] == 1`) shows the same results screen: `0x5A88F` skips the
announcement's comment bank and `0x422EC` visits both human records (slots 0 and 1), filling up
to two entries and reading a name for each.

### 1.1 What the port does

The machine's entry point is the race loop itself (`FUN_000586F2`), so when the loop returns the
plugin's `call_near` returns and the machine reports its entry returned.  Measured with
`tools/machinecheck --fixture build32/race.slips32 --finish <polls>`: 5 000 ms after the last
player record's finished byte was set the countdown at `[0x5440C]` runs out, `FUN_0005A461`
writes the totals, the teardown runs (the sound voices idle wait included) and the entry
returns with `[0x592D4] = 0`.  Everything after that - `0x55BC9` onwards - is front-end code the
machine never reaches in the fixture boot.

`RaceSession` therefore presents the results itself (`Assets/Scripts/Game/Race/RaceResults.cs`):

* the race is over when `OriginalMachine.Step` returns false with `Ended` set;
* the session re-reads the state (the totals `FUN_0005A461` wrote), freezes the runner and
  shows its scene-authored `RaceResults` canvas with the same table;
* Replay reloads the race scene with the same `RaceConfig` (the original's `0x5A80C`);
* Continue runs the best-lap update, the unlock step, saves the book, queues a name entry for
  every entry it filled, and loads `11_Menus`, whose `MenuController` opens the Best Drivers
  screen in name-entry mode (the original's `FUN_00042389`, called from inside `0x422EC`);
* a Practice race goes straight back to the menu.

## 2. The results screen - `FUN_0005A820`

Arguments: `EAX` = track id, `ESI` = `0x54444` (the `u16` count and the `0x4E`-byte records).

### 2.1 The files it loads

| site | entry | to |
|---|---|---|
| `0x5A8A2` | - | `FUN_00052F10(1, 1, 0, 0x80000)` - select **comment bank 1** (skip when split screen) |
| `0x5A8B0` | `WIN.HMP` (0x5AC56) when the player's rank `<= 3`, else `LOSE.HMP` (0x5AC5E) | music, when `[0x54088] != 0` |
| `0x5A8FF`.. | `RESULTSA.FNT` (`[0x5AD12]`), `RESULTSB.FNT` (`[0x5AD14]`) | the two shaded fonts |
| | `RACERES.ST<lang>` (`"RACERES "`, `[0x5ACFC]`) | the strings: `TIT0`..`TIT9`, `BUT1`, `BUT2` |
| | `RACERES.SPR` (`[0x5AD0E]`) | the 320x200 screen, its own palette |
| | `RACERESD.SPR` (`[0x5AD10]`) | the dimmed copy: the title's and the unhovered buttons' interior |

`RACERES.ST0`'s `TIT` tags are "Race Results - Chicago" ... "Race Results - New York" (index
= track id - 1), `BUT1` = `Replay`, `BUT2` = `Continue`.

### 2.2 The screen

1. `0x5A92B` blits `RACERES.SPR` at (0,0), selects colour `0xFFFF` (each glyph's own palette
   indices) and the font `RESULTSA.FNT`.
2. `0x5A8A7`.. - the **announcement**: the player's record (the one whose `+0x02` is 0), rank
   `word[+0x24]`.  Rank 1 picks `FUN_000242C0(2)`'s 0 or 1 and takes `dword[0x5ACB4 + 4*EAX]`
   (0 = `EM28a`, 1 = `EM28c`); every other rank takes `dword[0x5ACBC + 4*rank]`, the table
   `0x5ACBC` = { 2, 0, 3, 4, 5, 6, 7, 8, 9, 10, 11 } read from the image.  `FUN_000530B8(id)`
   plays that line of bank 1 (0x5231C: twelve records at 0x52320, stride 0x1C -
   `EM28a`, `EM28c`, `EM28e`, `EM29` .. `EM37`), with speaker 0 (no portrait).
3. **three framed boxes** through `FUN_00056137(left, top, right, bottom, tag, sprite, st)`:
   the title `(59,10)-(258,26)` with tag `"TIT" + (track id - 1)` and sprite `RACERESD.SPR`,
   then the two buttons from the hit table at `0x5AD16`: `(40,175)-(127,191)` `BUT1` = Replay,
   `(190,175)-(277,191)` `BUT2` = Continue.  The sprite is `RACERES.SPR` while the box is
   hovered and `RACERESD.SPR` otherwise; the box's border is four one-pixel lines in palette
   indices **0x25 (left), 0x2B (top), 0x0A (bottom and right)**, its interior is that sprite
   blitted at (0,0) inside the clip, i.e. the picture's own pixels at the same coordinates.
   The text is centred in `left..right` (mode 2, gutter -1) with its first row at **top + 4**
   (`0x561AF`).
4. **the table**: `FUN_0002A631(0, -1, 20, 300)` sets left alignment and the text mode; `DX`
   (the row) starts at 40 (`0x28`) and steps 13 (`0x0D`) for each of the `count` finishing
   places (`0x5AAC2`..`0x5AB16`).  For each place the record whose rank word `+0x24` is that
   place is found; if its `+0x02` is **2** the font is `RESULTSB.FNT`, otherwise `RESULTSA.FNT`;
   `FUN_0005ABF6` then prints
   * the racer's name at x = 40: `name = dword[0x54E98 + 4*vehicleType]`, the table
     `Charles Edward-Royce`, `Rysho`, `Horst`, `Victoria Venice`, `The Shaman`, `Slayed`,
     `Cobra`, `Isis the Crisis`, `Kin and Gin Matsu`, `Ted 'Malibu' Beech`;
   * the place at x = 20: the format `"%d."` (0x5AC86) with the rank word;
   * the time at x = 240: if `byte[+0x0D]` (finished) `FUN_00017DB4(dword[+0x12])` fills
     `"HH:MM:SS:hh"`, the screen stores `'` at `[5]` and `"` at `[8]` and prints from
     buffer+3 - so the hours are dropped and the string is `MM'SS"hh`, e.g. `01'48"98`.
     An unfinished record takes the `"%ldms"` branch (0x5AC90) with the same argument pointer
     as the rank above it, a quirk that is unreachable in play: `FUN_0005A461` marks the
     remaining records finished before the race loop returns (0x591E6).
5. **input** (`0x5AB22`..): key 1 (Escape) is consumed first and means **Continue**; with
   nothing hovered the loop repeats; with a row hovered Enter (`0x1C`) or the left button
   (`0x80`) confirms it, and `EAX = (hovered - 1) XOR 1` : row 1 (Replay) gives 1, row 2
   (Continue) gives 0.

### 2.3 The unlock step - `0x5A82F`..`0x5A883`

For a one-player race that is not Championship (`[0x543F4] == 0`): the record whose vehicle
type word equals the player's craft (`word[0x543F8]`, found by `FUN_0005842C`) must be
`finished` and in the **top four** (`word[+0x24] <= 4`).  Then, if the track is the frontier
one - `FUN_00049A23()` (the allowed-track word `[0x493E6]`) equals
`byte[0x54E1A + trackId]` - that word is incremented (`FUN_00049A39`) and the configuration is
saved (`FUN_000499E4`).

`0x54E1A` (the byte table the image holds: `02 08 09 05 07 01 03 04 06 0a`) is the **unlock
ladder** indexed by track id: rung 1 is Arizona (6), then Chicago (1), London (7), Egypt (8),
France (4), New York (9), Canyon (5), Hawaii (2), Tokyo (3) and Amazon (10).  The word is
also what the track list uses: `FUN_0005B339` returns it (or ten in a two-player game), rows
beyond it are drawn through the dissolve and refused at `0x5B1B6`.  `[0x493E6]` is 1 in the
shipped image.

## 3. The fastest-lap book and `FUN_000422EC`

### 3.1 Where it lives

In the saved configuration block (the image's 0x64D bytes from 0x4924D, the file
`res/game/SLIPSTRM.CFG` in the shipped data):

* `0x41FB0` - a pointer table of the ten track blocks: `0x493EA, 0x49462, 0x494DA, 0x49552,
  0x495CA, 0x49642, 0x496BA, 0x49732, 0x497AA, 0x49822` (stride 0x78);
* each block is three 0x28-byte entries:

| offset | type | meaning |
|---|---|---|
| `+0x00` | `u16` | the vehicle type **- 1** (0..9): the icon `BESTF<n>.SPR` |
| `+0x02` | `char[32]` | the driver's name, NUL-terminated (31 characters) |
| `+0x22` | `u32` | the lap time in milliseconds |
| `+0x26` | `u16` | the new-entry flag: the caret blinks while it is set |

The shipped tables (read from `SLIPSTRM.CFG`) are, per track id 1..10:

| track | 1 Chicago | 2 Hawaii | 3 Tokyo | 4 Norway | 5 France |
|---|---|---|---|---|---|
| `+0x00` | 0, 1, 2 | 3, 4, 5 | 7, 8, 9 | 9, 0, 1 | 2, 3, 4 |
| names | S, G, R | G, S, R | R, G, S | S, R, G | S, R, G |
| times | 50000, 55000, 60000 | 65000, 70000, 75000 | 65000, 70000, 75000 | 65000, 70000, 75000 | 60000, 65000, 70000 |

| track | 6 Arizona | 7 Amazon | 8 London | 9 Egypt | 10 New York |
|---|---|---|---|---|---|
| `+0x00` | 5, 6, 7 | 8, 9, 0 | 1, 2, 3 | 4, 5, 6 | 7, 8, 9 |
| names | S, R, G | S, R, G | S, R, G | S, R, G | S, R, G |
| times | 55000, 60000, 65000 | 60000, 65000, 70000 | 80000, 85000, 90000 | 70000, 75000, 80000 | 40000, 45000, 50000 |

(S = `Slipstream 5000`, G = `Gremlin Interactive`, R = `The Software Refinery`.)

### 3.2 The update - `FUN_000422EC(trackId, 0x54444)`

Sets `[0x41FF2] = trackId - 1` and `[0x42385] = [0x41FB0 + 4 * (trackId - 1)]`, then walks the
driver records.  Only the human players (`word[+0x02]` 0 or 1) are considered; the time is
`dword[+0x16]` (the best lap read as a dword).  A non-zero time looks for the first of the
three entries it beats (`time < entry.time`, signed), shifts the entries above it down one
slot, writes the vehicle (`word[+0x00] - 1`), clears the name's first byte, sets the
new-entry flag `+0x26` and calls **`FUN_00042389`** with that entry - the name entry, right
there, before the next record.  `FUN_000499E4` saves the configuration at the end.

### 3.3 The name entry - `FUN_00042389(entry)`

The Best Drivers screen (section 4) in name-entry mode: the same picture and rows, the title
only (no `"<"`, `">"`, `"Ok"` boxes, no pointer), and

* `[0x4208C]` the cursor (starts 0), `[0x42088]` the caret (on), `[0x4208A] = 0x258` (600 ms);
* the loop reads the clock (`0x12E7B`), advances the rotation and dissolve levels
  (`FUN_0004292A`), subtracts the frame's ms from the blink timer (underflow adds 600 back and
  toggles the caret), reads the typed character (`FUN_0002035A`, ASCII with the shift map) and
  hands it to `FUN_000283F4(entry + 2, cursor, 0x1F)`: `AL` 3 = cursor left, 4 = cursor right,
  8 = backspace, default inserts the character when the name is shorter than 31;
* the caret itself (`0x4287D`..`0x428B3`): the name is measured with the cursor's character
  zeroed and with the whole name, the difference places a **one-pixel line, nine rows tall from
  y = 12, in ink 0xFF** at `127 - measure(name)/2 + measure(before cursor)`;
* Enter (`0x0D`) ends the entry, and so does key 1 (Escape); the exit clears the new-entry
  flag and releases the screen's resources.

### 3.4 What the port does with it

`FastLapBook` (`Assets/Scripts/Game/Race/FastLapBook.cs`) holds the ten tracks' three entries
and `allowedTrack`, with the shipped table as its defaults, and saves to
`slipstream-records.json` beside `slipstream-config.json` (the original's own file is read-only
game data in this repository).  `Record(trackId, drivers)` is `FUN_000422EC` (returning the
entries it filled, in the order the original prompts for them) and `TryUnlock` is the
`0x5A82F` unlock step.  The port takes the player's vehicle from the player's own record
(`+0x00`), which is the word `[0x543F8]` the original compares with.

## 4. The Best Drivers screen - `FUN_0004208E`

Route: the main menu's row 5 (`OPT5`, "Best Drivers") - `0x55943`: `EAX = 0`, `CALL 0x4208E`.
The screen first calls `FUN_0004256A`, which loads the resources and sets the shown track
index `[0x41FF2] = 0` (Chicago).

### 4.1 The files

`BESTDRV.ST<lang>` (stem `"BESTDRV "`, handle `[0x4203A]`): the title tags `BU01`..`BU91`
("Fastest Laps - Chicago" ... "Fastest Laps - New York", the digit is the track **index**
0..9) and `BUT2` = `<`, `BUT3` = `>`, `BUT4` = `Ok`.  `BESTBACK.SPR` (`[0x41FD8]`) is the
320x200 screen and its palette; `BESTDARK.SPR` (`[0x41FDA]`) the dimmed copy the unhovered
boxes' interiors show; `BESTF0.SPR` .. `BESTF9.SPR` (`[0x41FDC]`) the ten 48x44 craft icons;
`BEST3DBK.SPR` (`[0x41FF0]`) the 48x44 backdrop of each row's 3D window; `RESULTS.FNT`
(`[0x41FF6]`, the names and times) and `BESTDRV.FNT` (`[0x41FF8]`, the boxes' text);
`RACER0.SHP` .. `RACER9.SHP` (`[0x4200C]`, the ten craft models of the 3D windows).

### 4.2 The screen

* `BESTBACK.SPR` at (0,0), `BESTDRV.FNT`, colour `0xFFFF`.
* four boxes through `FUN_0005609F` - the same border lines (0x25/0x2B/0x0A) and clipped
  interior, its text first row at **top + 5** (`0x56117`): the title `(40,5)-(278,23)` with
  the tag `"BU" + trackIndex + "1"` and `BESTDARK` (it is never hovered), then the hit table
  at `0x4203E`: `(88,177)-(109,195)` `<`, `(206,177)-(227,195)` `>`, `(115,177)-(200,195)`
  `Ok`.  `BESTBACK` is the hovered box's interior, `BESTDARK` the rest.
* three **entry rows** at (32,30), (32,78) and (32,126), each drawn into a 256x46 buffer
  (`FUN_00042726`) by `FUN_000427BE(entry, buffer)`:
  * the buffer is first filled with the picture under it (`BESTDARK` blitted at (-x, -y));
  * `BESTF<vehicle>.SPR` at (1,1), `BEST3DBK.SPR` at (207,1);
  * the name, centred in x 49..206 (mode 2, gutter -1) at y = 12, and the time
    (`FUN_00017DB4`, the same `MM'SS"hh` as the results screen) at y = 26, both in
    `RESULTS.FNT` with solid ink **0xFF**;
  * the caret while the new-entry flag is set (section 3.3);
  * the **craft model**: `FUN_00018B71(207, 1, 254, 44, 230, 22)` opens a 3D window over
    `BEST3DBK` with its projection centre at (230, 22), `FUN_00025D5C(0, 0, 0xF7D0, 0, 0,
    0xF7D0)` sets the depth, and `FUN_00025D80(RACER<n>.SHP, matrix 0x42020)` draws the craft
    that holds the entry's time, turned by the screen's rotation matrix.
* **the animation** (`FUN_0004292A`): three dissolve levels `[0x42000]`, `[0x42004]`,
  `[0x42008]` start at 0, -0x8000, -0x10000 (a staggered fade-in) and advance by
  `(delta_ms * 0xC000) >> 14` to 0xFFFF; the same function turns the rotation matrix at
  `0x42020` by the track index (`trackIndex * 0x3000 >> 14`) and by the frame's delta.
* **the pointer** (`0x420E8`): `FUN_0005B84E` over `0x4203E`; a hit on the title box counts as
  no hit (`0x420F2`).  Enter (`0x1C`) or the left button (`0x80`) confirms the hovered box:
  `Ok` exits, `>` steps to the next track (wrapping 9 -> 0), `<` to the previous one (0 -> 9),
  each resetting the three dissolve levels.  Escape exits.
* with `[0x422E4] & 1` (the argument the caller passed) the loop also runs a 4 000 ms idle
  timer (`[0x422E8] = 0xFA0`); the port is called with 0 and would need the caller's flag to
  reproduce it.

### 4.3 What the port does with it

`BestDriversScreen` (`Assets/Scripts/Game/Menus/BestDriversScreen.cs`), authored in
`11_Menus.unity` as a scene Canvas (`Best Drivers`), is the screen and the name entry:
`MenuController` opens it on the main menu's row 5 (`Show(0)`) and, when the results screen's
Continue left an entry behind, in name entry mode (`ShowNameEntry(trackId - 1, entry)`), which
is `FUN_00042389`.  `<` and `>` step through the book; `Ok` or Escape closes it and returns to
the main menu (the original's `JMP 0x557D1`).

**Owed:** the 3D craft models in the row windows (`RACER<n>.SHP` at 0x42020's rotation) and the
dissolve fade are not drawn: the row shows the `BEST3DBK.SPR` backdrop with no craft in it.
The port also does not reproduce the idle timeout (`[0x422E4] & 1`).
