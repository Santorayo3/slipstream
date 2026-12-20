# The Saved Game screen and `SLIPSTRM.SAV`

Decoded from `FUN_00053318` (the main menu's OPT3 load screen), `FUN_00053536` (the Save Game
screen reached from Championship Positions) and their helpers, with the exact instruction
addresses in `re/disasm/slipstrm.asm` and the instruction bodies in `re/recomp32/slipstrm_p0*.c`.
The `SAVED.ST0/1/2` table and the archive's `RES_GAME.SPR`, `RES_GL1..6.SPR`,
`RES_G0<slot>..RES_G7<slot>.SPR` and `RESGAMEZ.ZON` are the screen's assets.

Status: **decoded and implemented** (2026-12-19).  `SaveGameFile`/`SaveGameBridge` implement the
file format and series mapping, `SaveGameScreen` implements both screen modes and the name
entry, the `Saved Game` canvas is authored in `11_Menus.unity`, and `MenuController` wires the
main menu's OPT3 row (`2`) and Championship Positions' Save Game / Escape path.

## 1. The screen (`FUN_00053318` / `FUN_00053536`)

Both entry points share the same setup and drawing:

| step | address | what it does |
|---|---|---|
| string table | `0x53324..0x53339` / `0x53542..0x53557` | `0x49a15` reads the language word, `0x285f5` opens `SAVED.ST<lang>` into the table handle at `0x532bc` |
| font | `0x5333f..0x53346` / `0x5355d..0x53564` | `0x2a5fd` selects `SMALL.FNT` (`[0x54382]`) |
| display start | load: `0x538dc`, `0x53efb`; save: `0x53569..0x5356e` | `0x2ca33`/`0x2ca61` then `FUN_000538dc` |
| resources | `0x538dc..0x53997` | `0x24b98` loads `RES_GL1..6.SPR` into `0x53244[0..5]`; `0x24b98` with the counter byte `0x30..0x37` loads `RES_G0<slot>..RES_G7<slot>.SPR` (8 groups × 6 slots) into `0x53250`; `0x24b4e` loads `RESGAMEZ.ZON` into `0x532b0` and `RES_GAME.SPR` into `0x532b2`; `0x32c9f` uploads the `RES_GAME.SPR` palette; input descriptor `0x532c0` is installed at `0x1ff22` |
| animation init | `0x5392e..0x53950` | six current values (`0x5322a`) = 8, six targets (`0x53236`) = 8, timer (`0x53242`) = `0x3C` (60 ms) |
| slot names | `0x53350..0x53363` / `0x53578..0x535cc` | `FUN_00053efb` (load) reads the names; the save screen calls `0x24591` for a `0x55`-byte dummy buffer of six `"[Unused Slot]"` names when the file/header is absent (`CX == 0`), and either screen treats `CX != 6` as fatal (`0x4a986`/`0x4a86c` in the original). |
| animation | `FUN_00053a1e` | `0x12f03` frame delta subtracted from `0x53242`; borrow adds 60 ms (clamped at 0) and moves each `0x5322a` value one step toward `0x53236` (`current < target` +1 else -1). Its return `ZF=1` means a tick occurred and **no slot moved** (EBP stayed 0). |
| draw | `FUN_00053a76` | `RES_GAME.SPR` at (0,0); for each slot with `current-1 >= 0`, draws group `current-1` from `0x53250[group*6 + slot]` with `0x32748`; sets ink `0xF0`; text box `0x2a631(mode 2, gutter -1, x 0..0x13F)`; resolves `CANC` and draws it at `y = 0x5F` (95). |
| hover | `0x5b801` on `RESGAMEZ.ZON` | `[0x53532]` (load) / `[0x538cc]` (save) is the hovered zone. |

### 1.1 Layout and palette

All positions are 320×200 screen pixels (origin top-left), from the `RES_` sprite headers and
the text calls:

| item | source | placement |
|---|---|---|
| backdrop | `RES_GAME.SPR` | 320×200 at (0,0), embedded palette block first 0, count 248 |
| slot numbers 1..6 | `RES_G0<n>..RES_G7<n>.SPR` | slot 1 (230,110) 19×45; slot 2 (67,110) 21×46; slot 3 (255,106) 25×54; slot 4 (37,106) 24×54; slot 5 (290,100) 30×68; slot 6 (0,101) 27×67; opaque (`Trans=0xFFFF`) |
| highlights 1..6 | `RES_GL<n>.SPR` | `(236,100) 3×10`, `(73,99) 5×11`, `(263,90) 7×14`, `(44,90) 8×14`, `(303,73) 13×22`, `(2,75) 11×20`; drawn by `FUN_000539d6` |
| prompts | `0x29ea8(0x36=54, 0x4F=79)` | `CHSE` (load, valid file, no slot hovered), `NOGA` (load, no valid file), `CHS1` (save, no slot hovered), `LOAD` (during the load animation); centered in the band 54..79; 2 lines sit at 58 and 67, 1 line at 62 (pitch 9 = `SMALL.FNT` height 8 + 1) |
| slot name | `FUN_000539d6` `0x29df4(..., y = 0x40)` | centered full width (0..319) at y = 64 when zone 1..6 is hovered; the name is the slot's stored name or `"[Unused Slot]"` when its offset word is 0 |
| cancel | `FUN_00053a76` `0x29df4(..., y = 0x5F)` | `CANC` centered at y = 95, ink `0xF0`, drawn in every phase |
| name prompt | `FUN_000536e2` `0x29df4(..., y = 0x39)` | `ENTR` centered at y = 57 |
| typed name | `0x2a631(0, -1, 0x63=99, 0xD8=216)`, `0x29df4(ECX=0x6A=106, EDX=0x44=68)` | left aligned at x = 106, y = 68, ink `0xFF` |
| caret | `0x2cda9` | vertical 1-pixel line at x = `106 + width(name[0..cursor])`, y = 68..76 (9 rows), ink `0xFF`; blinks every 1000 ms (`0x5376d..0x5378c`) |

`FUN_000539d6` (`0x539d6..0x53a1d`) draws the zone's `RES_GL` highlight through
`0x32748` and, when `ESI != 0`, skips `zone-1` NUL-terminated names in the names buffer and
draws the selected name at y = 64.  Name entry calls it with `ESI = 0`, so the highlight stays
but the name is hidden (`0x5373c..0x53743`).

The `SAVED.ST<n>` tags are identical in all three languages and carry CR (`0x0D`) for line
breaks:

| tag | English `SAVED.ST0` | use |
|---|---|---|
| `CHSE` | `Select A Saved Game` | load, valid file, no slot hovered (French has 2 lines) |
| `CHS1` | `Select Slot To Save To` | save, no slot hovered (French has 2 lines) |
| `ENTR` | `Enter Name For Game` | name entry |
| `LOAD` | `Loading...` | inside the load animation loop |
| `NOGA` | `You Haven't Saved` CR `Any Games Yet` | load, no valid file |
| `CANC` | `Cancel` | y = 95 in every phase |

The palette's ink `0xF0` is the six-bit RGB `(9,26,7)` (`HudContent.Colour` → eight-bit
`(36,105,28)`); `0xFF` is the system white tail.  In the port `small.fnt` is rebuilt as a
white-mask font (`ScreenFonts.Build("small.fnt", null)`) and the labels are tinted with those
two palette colours, matching `0x2a62a`'s solid-ink calls.

### 1.2 Zone map `RESGAMEZ.ZON`

`RESGAMEZ.ZON` is the same `.ZON` format as the showroom map (`ZoneMap`): 200 rows of RLE
zones.  The meaningful zones:

| zone | where (example pixel) | meaning |
|---|---|---|
| 1 | (241, 95) / slot 1 lamp | slot 1 |
| 2 | (75, 100) | slot 2 |
| 3 | (260, 90) | slot 3 |
| 4 | (40, 90) | slot 4 |
| 5 | (290, 90) | slot 5 |
| 6 | (5, 75) | slot 6 |
| 7 | (160, 100) | Cancel panel (x 118..199, y 92..105) |
| 129..134 | (228,140), (89,140), (252,145), (62,145), (286,145), (30,145) | the six small tower zones, used only by the no-file load screen |

### 1.3 Load screen `FUN_00053318`

Each loop (`0x5336e`): frame delta, `FUN_00053a1e` animation, `FUN_00053a76` draw, `0x5b801`
hover.

* **Escape (key 1)** is tested first at `0x5340d..0x53420`; it sets `EAX = 7` and leaves through
  cleanup `0x534f4`, returning `AX = 0` (cancel).
* **Enter (`0x1c`) or left mouse (`0x80`)** reads the hovered zone `[0x53532]`:
  * **No valid file** (`[0x53530] == 0`): a confirm on `129..134` only toggles
    `target[zone-129] ^= 8` (the small tower starts/stops that slot number's animation) and
    loops.  Any other zone — including 0, 1..7 and outside the towers — jumps to `0x5341b`
    (`EAX = 7`) and cancels the screen.  The screen always draws `NOGA` in this state and never
    draws a highlight even when the pointer is over a slot (`0x53395..0x533c4`).
  * **Valid file** (`[0x53530] != 0`): zone 0 or `> 7` is ignored (loops); zone 7 cancels
    (`0x5348c`); zone 1..6 calls `0x53b17(zone - 1, ESI = 0x54444)`.
    * If `0x53b17` returns carry (empty slot offset 0, bad header, slot beyond the count,
      unreadable file), the loop repeats with the screen still up.
    * On success `0x534a6` sets `target[zone-1] = 0` (the selected slot number animates out),
      then enters the LOAD loop (`0x534b0..0x534f2`): draw the screen, draw `LOAD` with
      `0x29ea8(54,79)`, present, call `0x53a1e`, and repeat while its ZF is 0.  It leaves when
      a 60 ms animation tick happens with no slot moving, i.e. after the selected slot's frame
      reaches 0 and one more tick settles.  No input is read in this loop.
* Cleanup `0x534f4`: `FUN_00053998` unloads art, frees the names buffer if it exists, closes the
  string table, and returns `AX = 0` for `EAX == 7` (cancel) else `AX = 1` (loaded).

### 1.4 Save screen `FUN_00053536`

Setup is the same, except when the names query returns 0 slots the screen allocates the six
`"[Unused Slot]"` dummy names (`0x53592..0x535cb`).  The loop (`0x535d1`) advances the
animation, draws base art and Cancel, hovers `[0x538cc]`, draws the hovered slot's highlight
and name when zone 1..6 (`0x53600..0x5360c`), otherwise draws `CHS1` (`0x5360e..0x53639`), then
presents.

* Only **Enter (`0x1c`) or mouse (`0x80`)** is tested (`0x53666..0x53680`); the main save
  loop has **no Escape test**.
* The hovered zone in `[0x538cc]` decides (`0x53686..0x536bd`):
  * 0 or `>= 0x80` is ignored (loops).
  * 7 cancels: cleanup and returns `AX = 7`.
  * 1..6 calls `FUN_000536e2` name entry; if it returns `EDI == -1` (Escape) the loop repeats.
    Otherwise `ESI = [0x538d0]` (the driver-record table) and `0x53c1e(slot = zone - 1, name)`
    writes the slot; then `XOR EAX,EAX` and cleanup returns `AX = 0` **regardless of whether
    `0x53c1e` succeeded** (the carry is ignored).

### 1.5 Name entry `FUN_000536e2`

Entry (`0x536e8..0x53728`): toggles the selected slot target `^= 8` (so the number starts
animating out), clears the first byte of the name buffer `0x538ac`, sets caret on
(`0x538d6 = 1`), blink timer (`0x538d8 = 1000` ms), cursor (`0x538d4 = 0`), and switches the
display/input mode (`0x20111`, `0x1fe84`).

Each frame:

1. frame delta, animation `0x53a1e`, draw base `0x53a76`; call `0x539d6(hovered zone, ESI=0)`
   (highlight only), resolve `ENTR` and draw it at y = `0x39` (57); present.
2. blink: subtract frame delta from `0x538d8`; on borrow add 1000 and toggle caret
   (`0x538d6 ^= 1`).
3. read the typed key from `0x2035a`:
   * `0x0D` (Enter): `EDI = &name` and leave the loop.
   * Any other key: **check the current name width first** with
     `0x29da6(name, 0x64 = 100)` — if the current string is wider than 100 px the key is
     dropped; otherwise call `0x283f4` (cursor BX = `0x538d4`, maximum `0x1F` = 31 characters).
     This includes backspace and cursor movement, so a name pushed just over 100 px by one
     character cannot be edited further until Enter or Escape.
4. draw the name in ink `0xFF`, box `0x2a631(mode 0, gutter -1, x 99..216)`, at x = `0x6A`
   (106), y = `0x44` (68); when the caret is on, temporarily NUL the byte at the cursor,
   measure the prefix with `0x2a249`, restore it and draw a 1-pixel vertical line with
   `0x2cda9` from `(106 + width(prefix), 68)` to y = 68 + 9, ink `0xFF`.
5. The loop also checks key 1 (Escape) at `0x53843..0x53854`; on Escape it exits with
   `EDI = -1`.  `0x53866..0x53871` toggles the selected slot target back `^= 8` only for that
   `EDI == -1` path.  A successful Enter leaves the target at 0 (slot number hidden) and the
   screen returns.

## 2. The file `SLIPSTRM.SAV`

Little-endian, 8.3 uppercase name beside `SLIPSTRM.EXE`; the port writes it beside
`slipstream-config.json` (the project folder in the Editor, the build folder beside the
executable in a player) with `SaveGameFile.PathOverride` for tests.

```
+0x00  u16 magic = 2
+0x02  u16 slotCount = 6
+0x04  6 x 0x24-byte slot entries:
         +0x00 u16 payloadOffset     0 = unused slot
         +0x02 char[32] name         CP437, NUL-terminated/padded
         +0x22 u16 checksum          16-bit byte sum of the payload (NOT verified on load)
payload blocks appended at the old end of the file on every save
         +0x00 u16 driverCount
         +0x02 u16 round             [0x543FE] low word
         driverCount x 0x32-byte compact driver records
```

### 2.1 Template (`0x53d37`)

When `SLIPSTRM.SAV` cannot be opened, `0x53d37` creates it from image bytes at `0x53d81`
(`02 00 06 00`) and six writes of 0x24 zero bytes from `0x53d85` — 220 (`0xDC`) bytes.  The
port builds the same template in memory (`SaveGameFile.CreateTemplate`) and appends the first
payload before one write, producing the identical bytes.

### 2.2 Save (`0x53c1e`)

1. `0x53d37` ensures the template exists.
2. `0x53e96` clears the target slot's offset word to 0 (it validates header magic 2 and
   `slot < slotCount`; the new entry is immediately overwritten below anyway).
3. `0x53da9` builds the payload from the driver table `[0x54444]`:
   * word 0 = `[0x54444]` (driver record count, normally 10);
   * word +2 = low word of `[0x543FE]` (round);
   * per record the 0x32-byte compact form below;
   * checksum = 16-bit sum of every payload byte (the `ADD BL,[ESI]; ADC BH,0` loop at
     `0x53e6c..0x53e72`).
4. `0x1ecf8` gets the current file size; `0x1ee4e(AL=1)` opens it, `0x1eeb5` writes the
   payload at EOF (`payloadOffset = old size`), `0x1ee7b` closes it.
5. `0x1eb68` reloads the whole file, `0x248a5` gets its data; at
   `4 + slot*0x24` it writes: `+0x00` = payloadOffset (u16), `+0x22` = checksum (u16),
   `+0x02..+0x21` = 32 bytes copied from the name buffer.  `0x1ed4c` truncates and rewrites
   the whole file with the new size (`oldsize + payloadSize`).  Old payload blocks stay in the
   file.
6. `0x53c1c` is `CLC; RET`, and neither `0x53b17` nor `0x53efb` ever compares the stored
   checksum.

### 2.3 Compact driver record (`0x32` bytes)

Source is the 0x4E-byte driver record (`0x54446 + 0x4E*r`, `docs/formats/records.md`):

| compact offset | size | driver record | meaning |
|---|---|---|---|
| +0x00 | u16 | +0x00 low word | vehicle type (1..10) |
| +0x02 | u16 | +0x02 | player slot (0 P1, 1 P2, 2 AI) |
| +0x04 | u32 | +0x04 | cash |
| +0x08 | u16 | +0x08 | Championship points |
| +0x0A | u16 | +0x0A | standing / field index |
| +0x0C | u16 | +0x24 | grid / finishing rank |
| +0x0E | u32 | +0x2A | engine damage |
| +0x12 | u32 | +0x2E | control damage |
| +0x16 | u32 | +0x32 | left pod weapon id |
| +0x1A | u32 | +0x36 | right pod weapon id |
| +0x1E | u32 | +0x3A | left pod rounds / level |
| +0x22 | u32 | +0x3E | right pod rounds / level |
| +0x26 | u32 | +0x42 | turbo index |
| +0x2A | u32 | +0x46 | systems mask |
| +0x2E | u32 | +0x4A | AI class |

`FUN_00053b17` (load) is the exact inverse: validate header word 0 == 2, `slot < word[2]`,
nonzero offset; set `[0x54444] = payload word[0]`, `[0x543FE] = payload word[+2]`; copy each
compact record into `0x54446 + 0x4E*r` at the driver offsets above.

### 2.4 Names (`0x53efb`)

If the file is missing or its header word 0 is not 2 (or the six-slot query fails), the screen
sees no names: the load screen shows `NOGA`, the save screen builds six `"[Unused Slot]"` dummy
names.  Otherwise for each of the six slots: offset word 0 → `"[Unused Slot]"`; non-zero →
the CP437 string at slot + 2 up to the first NUL.  A used slot whose stored name is empty is
copied as an empty string, **not** `"[Unused Slot]"` (only the offset word is tested).

### 2.5 Menu and Championship loop

* Main menu `OPT3` row: `0x5596e` calls `FUN_00053318` with `ESI = 0x54444`.  Cancel returns to
  the menu loop (`0x557d1`).  On load success `0x5596e` writes `[0x543F0] = 0x13`
  (Championship), `[0x543F4] = 0`, scans the loaded records for `+0x02 == 0`; if none it
  returns to the menu loop, otherwise it writes `[0x543F8] = word[rec + 0x00]`,
  `[0x543FA] = 0` and jumps to `0x55d98` (Championship Positions, even if the loaded round is
  past the series length).
* Championship loop `0x55d98`: `do { r = FUN_0005623e(); if (r == 2) break; r = FUN_00053536(); }
  while (r != 0);` — Continue breaks to `0x55dad` (round++, `0x55dfa`, grid reversal), while
  the save screen's Cancel returns to the positions loop and a successful save (AX = 0) also
  falls through `0x55dad` into the next round's introduction.  The original never re-reads the
  save on that path; it keeps its in-memory driver table.

## 3. The port

* `Assets/Scripts/Game/SaveGameFile.cs` — `SaveGameRecord`, `SaveGameSlot`, `SaveGamePayload`,
  `SaveGameFile` (Load/Parse/CreateTemplate/TryReadPayload/TrySaveSlot/DecodeName/
  SlotDisplayName, `PathOverride`, `DefaultPath`) and `SaveGameBridge` (`ToPayload`,
  `FromPayload`).  `ChampionshipSeries.Entry` now carries the damage/weapons/turbo/systems
  fields so the whole compact record round-trips; `ApplyRaceResult` copies them from the live
  driver table, and `DriverCount` carries `[0x54444]` for shorter payloads/tests.
* `Assets/Scripts/Game/Menus/SaveGameScreen.cs` — the authored-screen component: loads
  `RES_GAME.SPR`, `RES_G1..RES_G76` (groups 0..7 × slots 1..6), `RES_GL1..6`,
  `RESGAMEZ.ZON`, `SMALL.FNT`, runs the two modes, the 60 ms animation, the 1000 ms caret
  blink, the no-file tower toggles, the LOAD settle loop, the name entry and its width/31-char
  rules, and exposes `ShowLoad/ShowSave/Point/Tick/Type/Backspace/MoveCursor` plus
  `Loaded`/`Saved`/`Cancelled`.
* `Assets/Scenes/11_Menus.unity` — root `Saved Game` Canvas (CanvasScaler 320×240, disabled
  until shown) with `Screen/Background`, `Slot 1..6`, `Highlight 1..6`, `Prompt Line 1..2`,
  `Slot Name`, `Cancel`, `Entry Prompt Line 1..2`, `Entry Name`, `Caret`; all images/labels are
  scene objects, and `MenuController.savedGame` / `savedGameRow = 2` are serialized in the
  scene.
* `MenuController` — main menu row 2 opens the load screen; cancel restores the start menu;
  `OnSavedGameLoaded` builds the series with `SaveGameBridge.FromPayload`, keeps only a payload
  with a player record, sets mode Championship/link 0/field 10/round/vehicle/loadout, installs
  it in `GameBootstrap` and opens Championship Positions (`final = false`).  Championship
  Positions Save Game/Escape closes the positions canvas and opens the save screen; zone 7
  Cancel re-shows positions; `Saved` calls `OnChampionshipContinue` (round++, grid reversal,
  next intro), matching `0x55dad`.

### 3.1 Safe deviations (documented)

The original has several unchecked/fatal paths.  The port keeps all observable valid-file rules
(including ignoring the checksum and appending payloads), and guards only the undefined ones:

* header magic ≠ 2, slot count ≠ 6 or a file shorter than 0xDC is treated as "no valid save"
  rather than the original's fatal `0x4a986`/`0x4a86c`; the load screen shows `NOGA`.
* a payload whose count is > 10, or an offset/length past EOF, fails `TryReadPayload` and the
  load screen stays up instead of reading outside the buffer.
* saving over an existing corrupt/short file replaces it with a fresh template before
  appending, rather than writing at an unchecked offset; saving to a missing file produces the
  same bytes as the original.
* bytes after the name's first NUL are zeroed (original copies 32 bytes from a possibly stale
  name buffer; they are never read by either program).
* `SaveGameScreen` uses the same scene-authored canvas and original event order; its
  `[0x4a986]` fatal resource errors are returned as `SetUp` false/`Problem` logs instead of
  terminating the process.
* the name entry opens with the default name `SaveGameScreen.DefaultNamePrefix` + the slot
  number (`Save1`..`Save6`, caret at its end) instead of the original's empty field (`0x538ac`
  cleared): the gamepad can then confirm the entry with a select button (South/West/North, the
  Enter key) and cancel it with East (the Escape key) without typing.  Typing, backspace and
  cursor movement keep the original's width/31-character rules from whatever the field holds.

**Native plugin (implemented 2026-12-20).** `slip_champ_record` carries the compact record's
engine/control damage, left/right weapon ids and rounds, turbo and systems words alongside the
vehicle, slot, cash, points, standing, grid and AI class; `OriginalMachine.SetChampionship`
passes every entry's fields to `slip_championship_set`, which writes them into all ten driver
records when `roster_known` is 1 (round 1 rebuilds the field with `FUN_00058448`'s rule).  The
loaded words therefore reach the guest's driver table.  The original race loader then sends
message `+0x201` to each car (`FUN_000586F2` at `0x58908`); `FUN_0005047C`'s handler clears the
record's race counters (`0x5054E..0x5058C`), engine/control damage included, so the race starts
with zero damage exactly as the original.  The weapon ids/rounds, turbo and systems words are not
touched by that reset and survive the race setup.  The player's `RaceLoadout` is still applied
through `slip_race_config_set`, and its fields agree with the loaded player record.
`ChampionshipSeriesPlayModeTests` verifies all fifteen words written by the native call and
that the race-start reset leaves the inventory words intact.
