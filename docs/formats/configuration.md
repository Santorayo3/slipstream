# The Configuration screen (root + General + Detail + Difficulty + Sound)

The front end's configuration menu.  The root screen is `FUN_000472fb` (loop) with `FUN_0004746a`
(draw); its General panel is `FUN_0004796a` (loop) with `FUN_00047a67` (draw).  Both are the same
320x200 screen: `GARAGEA.SPR` as the backdrop, `CNFFONT.FNT` for every line, the four-line button
routine `FUN_0005609f`, and `FUN_0005b84e`'s hit test over a count-prefixed table of inclusive
`(x1, y1, x2, y2)` rectangles.

Status: **decoded and implemented for the root, General, Difficulty, Sound and Controls panels**
(General 2026-12-16, Difficulty 2026-12-19, Sound 2026-12-19, Controls 2026-12-20); the **Detail
panel is implemented as the port's Resolution, Reflections and Aspect Ratio options** (Resolution
2026-12-17, Reflections 2026-12-22, Aspect Ratio 2026-12-23) using `FUN_000475d2`'s layout instead
of its six graphics rows.  The port omits the two Calibrate Joystick buttons.  The current gaps are
listed under "Still owed" below.

## What the screen loads

`FUN_0004723c` loads, in this order (refcount at `0x4722a`; `FUN_000472bf` releases in reverse):

| entry | where | use |
|---|---|---|
| `CNFFONT.FNT` | `0x47215` / handle `0x47228` | the screen's font (`0x2a5fd` selects it) |
| `GARAGEA.SPR` | `0x471f0` / handle `0x47224` | the 320x200 backdrop, **and the screen's palette** |
| `GARAGEB.SPR` | `0x471fc` / handle `0x47226` | the picture every button's interior is refilled from |
| `CNFBLOCK.SPR` | `0x47208` / handle `0x47222` | the 119x19 half-tone block over Difficulty |
| `CONFIG.ST<lang>` | `0x4751c` | root labels: `TITL`, `BUT1`..`BUT6` |
| `GENERAL.ST<lang>` | `0x47c14` | General labels and values: `CAT1`..`CAT5`, `BUT1`, `TITL`, `OFF0`, `OFF1` |
| `DIFF.ST<lang>` | `0x48210` | Difficulty labels and values: `CAT1`, `CAT2`, `BUT1`, `TITL`, `OFF0`, `OFF1`, `LEV0`..`LEV2` |
| `SOUND.ST<lang>` | `0x47F50` | Sound labels and values: `CAT1`..`CAT4`, `BUT1`, `TITL`, `OFF0`, `OFF1`, `ENG0`..`ENG2` |

`<lang>` is `[0x492E8]` (`0` English, `1` French, `2` German), set by `FUN_0002867f` through
`FUN_00049a15`; `FUN_000285f5` opens the entry and `FUN_00028685` resolves a tag.  The full tables
were extracted from `SLIPSTRM.RES` and decoded with `StringTableFile` (CP437): English, French and
German all carry identical tag sets.

The font's glyph bytes are palette indices, and `CNFFONT`'s are authored against `GARAGEA.SPR`'s
block: face `0xB1` is VGA (60, 60, 63) (eight-bit 242,242,255 by the project's `v*255/63`
conversion), drop shadow `0x72` is (5, 10, 13) (20,40,52), highlight `0x2A` is (54, 54, 54)
(218,218,218), plus the greys in between.  `FontPaletteTable` maps `cnffont.fnt` to `garagea.spr`
(the same 248 entries that `GARAGEB.SPR` carries); `TmpFontBuilder` keys glyphs by the CP437
Unicode character so decoded accents (`é` = byte `0x82`, `è` = `0x8A`) find their cells.

## The button routine FUN_0005609f

Arguments: `EAX = left`, `EBX = top`, `ECX = right`, `EDX = bottom` (inclusive), `ESI` = sprite
handle, `EDI` = 4-byte tag (0 = no label), `EBP` = string-table handle (0x5609f..0x56136).

1. Four one-pixel lines: top in palette index `0x25`, left `0x2B`, bottom and right `0x0A`.
2. Clip to `(left+1, top+1)-(right-1, bottom-1)` and blit the sprite at `(0, 0)`, so the interior
   shows the picture's own pixels at the same screen coordinates.  The caller passes `GARAGEB` for
   ordinary rows and `GARAGEA` for the single hovered row (`0x474c3..0x474cd`).
3. If `EDI != 0`: `FUN_0002a631(mode 2, gutter -1, CX = left, DX = right)`, pen row `top + 5`
   (`0x56117`), resolve the tag through the string table and draw it centred (`FUN_00029df4`).
   Colour `0xFFFF` means the glyph atlas's own palette-coloured pixels.

## Root screen (FUN_000472fb / FUN_0004746a)

Background `GARAGEA` at `(0, 0)`; the 7 hit rectangles at `0x4754e` are drawn in that order with the
tag list at `0x47530`:

| row | rectangle | tag | text (ST0) | action |
|---|---|---|---|---|
| 1 | (100,10)-(220,28) | `TITL` | Configuration | title, skipped by the hit check (`0x4735c`) |
| 2 | (25,43)-(157,61) | `BUT1` | General | `FUN_0004796a` (General panel) |
| 3 | (163,43)-(281,61) | `BUT2` | Controls | `FUN_0004827e` |
| 4 | (25,65)-(157,83) | `BUT3` | Detail | `FUN_000475d2` |
| 5 | (113,171)-(207,189) | `BUT4` | Continue | exit (the same return as Escape) |
| 6 | (163,65)-(281,83) | `BUT5` | Difficulty | `FUN_00047fee`, **only when `[0x47230] != 0`** |
| 7 | (25,87)-(157,105) | `BUT6` | Sound | `FUN_00047cca` |

* Hover index `[0x47528]` = `FUN_0005b84e(table)`; row 1 is compared before the store, so hovering
  the title leaves the previous hover untouched.  The draw routine uses `GARAGEA` for the hit row
  and `GARAGEB` for every other row.
* **`[0x47230]`**: `1` normally; `FUN_00055fea` (called from the race setup at `0x586f2`) clears it
  before entering the screen and sets it after.  When it is 0, row 6 is skipped/ignored and
  `FUN_000328e8` blits `CNFBLOCK.SPR` at **(163, 65)** - exactly the Difficulty rectangle - after
  the buttons (`0x47501..0x47516`).  `CNFBLOCK` is 119x19, transparent index 0, ink `0xA5`
  (VGA (47, 53, 60) -> eight-bit 190,214,242): a light-blue checkerboard that disables
  the Difficulty row while the screen is opened from the race.
* Confirm is key `0x1C` (Enter) or `0x80` (mouse button) checked through `FUN_000204f5`; confirming
  row 5 calls `FUN_0001ff6d`, `FUN_000472bf`, releases the string table and calls `FUN_000499e4`
  (exit).  Key `1` (Escape) exits from the same place (`0x4743c..0x4744e`).
* **Option list** at `0x47586` (count 6, current 0; items = General, Controls, Detail, Continue,
  Difficulty, Sound): up `{-1,-1,0,5,1,2}`, down `{2,4,5,-1,3,3}`, left `{-1,0,-1,-1,2,-1}`,
  right `{1,-1,4,-1,-1,-1}`, centres (91,52) (222,52) (91,74) (160,180) (222,74) (91,96).
  `FUN_0001ff22` installs it; `FUN_0001ff78` moves the current item/cursor on arrow keys.
* After a sub-screen returns (`0x473e8..0x47411`): `FUN_00032c9f(GARAGEA)` (restores the screen),
  hover cleared, option list re-installed, colour `0xFFFF`, redraw.  The string table is reloaded
  with the (possibly changed) language before redrawing.

## General panel (FUN_0004796a / FUN_00047a67)

The same backdrop and button routine.  Hit table at `0x47c46` (count 7); tag pointers at `0x47c28`
are `[0,0,0,0,0,"BUT1","TITL"]`:

| row | rectangle | label | value |
|---|---|---|---|
| 1 | (25,43)-(281,59) | `CAT1` Rear Monitor: | `OFF0`/`OFF1` from `[0x492DA]` |
| 2 | (25,63)-(281,79) | `CAT2` Weapons Monitor: | `OFF0`/`OFF1` from `[0x492DC]` |
| 3 | (25,83)-(281,99) | `CAT3` Language: | `English`/`Francais`/`Deutsch` from `[0x492E8]` |
| 4 | (25,103)-(281,119) | `CAT4` Track map: | `OFF0`/`OFF1` from `[0x492FE]` |
| 5 | (25,123)-(281,139) | `CAT5` Speed Display: | `mph`/`km/h` from `[0x492DE]` |
| 6 | (100,169)-(195,187) | `BUT1` Ok (centred at y 174) | - |
| 7 | (100,10)-(220,28) | `TITL` General (centred at y 15) | - |

* The five row boxes are drawn by `FUN_0005609f` with **no label** (tag 0): frame + `GARAGEB`
  interior (`GARAGEA` if hovered).  Row 6 and 7 carry their label in the button call.
* Labels: `FUN_0002a631(mode 0, gutter -1, CX = 25, DX = 200)` then `FUN_00029df4` at pen x **31**
  and y **46, 66, 86, 106, 126** (`DX` starts at `0x2E`, adds `0x14` per row).
* Values: `FUN_0002a631(mode 2, gutter -1, CX = 204, DX = 281)` and colour `0xFFFF` (`0x47ae9..0x47b04`);
  each drawn at `CX = 0` and y **47, 67, 87, 107, 127** (`0x2F` + `0x14n`).
  The values' tags are `0x4F464630 + value` = `"OFF0"`/`"OFF1"` resolved in `GENERAL.ST<lang>`.
  The language names are the image's own pointers at `0x49D88` ("English", "Francais",
  "Deutsch"); the speed strings are the code literals at `0x47C0B` ("mph") and `0x47C0F` ("km/h").
* The option list at `0x47C7E` (count 6, current 0) is a single column: rows 1..5 and Ok;
  up `{-1,0,1,2,3,4}`, down `{1,2,3,4,5,-1}`, left/right all `-1`; centres (153,51) (153,71)
  (153,91) (153,111) (153,131) (147,178).
* Hover/click: `FUN_0005b84e`; hit row 7 (the title) is skipped before the hover store (`0x479b4`).
  Confirm (Enter/0x80) dispatches through the jump table at `0x47A25`:

| hit row | target | effect |
|---|---|---|
| 1 | `FUN_00049f36` | `[0x492DA] ^= 1` (Rear Monitor) |
| 2 | `FUN_00049f47` | `[0x492DC] ^= 1` (Weapons Monitor) |
| 3 | `0x47A39` | `FUN_00049dad` cycles `[0x492E8]` 0 -> 1 -> 2 -> 0, releases GENERAL.ST, `FUN_00049a15` sets the language digit, reloads GENERAL.ST (`FUN_000285f5`) |
| 4 | `0x49E80` | `[0x492FE] ^= 1` (Track map) |
| 5 | `FUN_00049efb` | `[0x492DE] ^= 1` (Speed Display) |
| 6 | `FUN_00047a08` | exit the panel back to root; key `1` (Escape) takes the same exit |

## Difficulty panel (FUN_00047fee / FUN_000480c7)

The Difficulty loop opens its own `DIFF.ST<lang>` table with the stem at `0x48210` (`"DIFF    "`),
stores the handle at `0x4821c` and the hover index at `0x48218`, and installs the three-item option
list at `0x48256` (`0x48015..0x48024`).  Its draw routine selects `GARAGEA` as the backdrop and
`GARAGEB`/`GARAGEA` for the button interiors exactly as General does.

Hit table `0x48234` (count 4, rectangles from `0x48236`); tag list `0x48224` is
`[0, 0, "BUT1", "TITL"]`:

| row | rectangle | label / tag | value | action |
|---|---|---|---|---|
| 1 | (25,43)-(281,59) | `CAT1` Level: | `LEV0`/`LEV1`/`LEV2` from `FUN_00049f04` | `FUN_00049f14` cycles `[0x492EA]` 0 -> 1 -> 2 -> 0 |
| 2 | (25,63)-(281,79) | `CAT2` Damage: | `OFF0`/`OFF1` from `FUN_00049dc7` | `FUN_00049dd7` toggles `[0x492EE] ^= 1` |
| 3 | (100,169)-(195,187) | `BUT1` Ok (centred at y 174) | - | exit the panel back to root (`0x48096`) |
| 4 | (100,10)-(220,28) | `TITL` Difficulty (centred at y 15) | - | title, skipped before the hover store (`0x48038`) |

* Rows 1 and 2 are drawn by `FUN_0005609f` with **no label** (tag 0): frame + `GARAGEB` interior
  (`GARAGEA` if hovered).  Rows 3 and 4 carry their labels in the button call.
* Labels: `FUN_0002a631(mode 0, gutter -1, CX = 25, DX = 200)` at pen x **31**, y **46** and **66**,
  tags `0x43415431 + row` (`CAT1`/`CAT2`).
* Values: `FUN_0002a631(mode 2, gutter -1, CX = 204, DX = 281)` with ink `0xFFFF`, at `CX = 0`,
  y **47** and **67**.  The level's tag is `0x4C455630 + value` = `LEV0`/`LEV1`/`LEV2`; the damage
  tag is `0x4F464630 + value` = `OFF0`/`OFF1`, both in `DIFF.ST<lang>`:
  - `DIFF.ST0` — `CAT1` `Level:`, `CAT2` `Damage:`, `BUT1` `Ok`, `TITL` `Difficulty`, `LEV0` `Easy`,
    `LEV1` `Normal`, `LEV2` `Hard`, `OFF0` `Off`, `OFF1` `On`.
  - `DIFF.ST1` — `Niveau` / `Dommage` / `Ok` / `Difficulté` / `Facile` / `Normal` / `Difficile` /
    `Off` / `On`.
  - `DIFF.ST2` — `Level:` / `Schaden:` / `OK` / `Schwierigkeitsgrad` / `Leicht` / `Normal` /
    `Schwer` / `Aus` / `Ein`.
* Option list at `0x48256` (count 3: Level, Damage, Ok): up `{-1,0,1}`, down `{1,2,-1}`, left/right
  all `-1`; centres (153,51) (153,71) (147,178).  Confirm is key `0x1C` (Enter) or `0x80` (mouse
  button); Escape (key `1`) takes the same exit as Ok.
* **The two globals and their overrides.**  `FUN_00049f04` returns `[0x47234]` when it is not `-1`,
  otherwise `[0x492ea]` (image **1** = Normal); `FUN_00049f14` increments `[0x492ea]`, wrapping past
  2 to 0.  `FUN_00049dc7` returns `[0x47238]` when it is not `-1`, otherwise `[0x492ee]` (image
  **1** = On); `FUN_00049dd7` XORs `[0x492ee]` with 1.  The root handler (`0x472fc..0x4730f`) clears
  both override words to `-1` when `[0x47230] != 0` (front-end entry); from the race the row is
  locked and covered by `CNFBLOCK`, so the panel cannot be opened there.  The garage resets both to
  `-1` on entry (`0x4cd71`/`0x4cd7b`), and the race/demo record setup (`FUN_00059ae3`, `0x59be6..`)
  saves and restores them.  Consumers read the getters:
  - `FUN_0005c06d` indexes the weapon price at `record + 0x10 + difficulty*4`, so Easy/Normal/Hard
    select the `+0x10`/`+0x14`/`+0x18` price (`Frag` 500/550/600; the shipped Normal default is
    the middle price the reference frame shows);
  - `FUN_000557b6` at `0x55d84` selects the series length at `0x543e4 + 4*difficulty` (6 / 8 / 10
    rounds, `ChampionshipSeries.SeriesLengthForDifficulty`);
  - `FUN_00052035` at `0x52063` gates a human driver's contact damage on `FUN_00049dc7` (Damage Off
    zeroes the two contact amounts for player slots 0/1; AI drivers keep taking damage);
  - `FUN_00051b0a` at `0x51c10` selects the per-track power class table at `0x5409c` by difficulty.

## Sound panel (FUN_00047cca / FUN_00047dae)

The Sound loop opens `SOUND.ST<lang>` with the stem at `0x47f50` (`"SOUND   "`), stores the handle
at `0x47f5c` and the hover index at `0x47f58`, and installs the five-item option list at `0x47fae`
(`0x47d69..0x47d78`).  It draws like General: `GARAGEA` backdrop, `GARAGEB` interiors and
`GARAGEA` for the hovered row.

Hit table `0x47f7c` (count 6, rectangles from `0x47f7e`); tag list `0x47f60` is `[0, 0, 0, 0,
"BUT1", "TITL"]`:

| row | rectangle | label / tag | value | action |
|---|---|---|---|---|
| 1 | (25,43)-(281,59) | `CAT1` Sound Effects: | `OFF0`/`OFF1` from `FUN_00049ddf` | `0x49de7` toggles `[0x492e0] ^= 1` |
| 2 | (25,63)-(281,79) | `CAT2` Engine Sounds: | `ENG0`/`ENG1`/`ENG2` from `FUN_00049e01` | `0x49e09` cycles `[0x492e2]` 0 -> 1 -> 2 -> 0 |
| 3 | (25,83)-(281,99) | `CAT3` Speech: | `OFF0`/`OFF1` from `FUN_00049df0` | `0x49df8` toggles `[0x492e4] ^= 1` |
| 4 | (25,103)-(281,119) | `CAT4` Music: | `ENG0`/`ENG1`/`ENG2` from `FUN_00049e44` | `0x47da3` cycles `[0x492e6]` via `0x49e4c`, then `0x49e24` sets the volume through `0x110dc` -> `0x621c9` |
| 5 | (100,169)-(195,187) | `BUT1` Ok (centred at y 174) | - | exit the panel back to root (`0x47d72`) |
| 6 | (100,10)-(220,28) | `TITL` Sound (centred at y 15) | - | title, skipped before the hover store (`0x47d14`) |

* Rows 1..4 are drawn by `FUN_0005609f` with **no label**; rows 5 and 6 carry their labels in the
  button call.  Labels: mode 0, gutter -1, `CX = 25`, `DX = 200`; letters at pen x **31**, y **46,
  66, 86, 106**.  Values: mode 2, gutter -1, `CX = 204`, `DX = 281`; ink `0xFFFF`; at `CX = 0`, y
  **47, 67, 87, 107**.  The row-1/3 value tags are `"OFF" + value`; rows 2 and 4 use
  `"ENG" + value` (0 Off, 1 Quiet, 2 Normal).
* Option list at `0x47fae` (count 5: Sound Effects, Engine Sounds, Speech, Music, Ok): up
  `{-1,0,1,2,3}`, down `{1,2,3,4,-1}`, left/right all `-1`; centres (153,51) (153,71) (153,91)
  (153,111) (147,178).  Confirm is key `0x1C` (Enter) or `0x80` (mouse button); Escape (key `1`)
  takes the same exit as Ok.
* **The four globals** (the image holds `[0x492e0] = 1`, `[0x492e2] = 1`, `[0x492e4] = 1`,
  `[0x492e6] = 1`):
  - `[0x492e0]` Sound Effects (`1` On).  Off gates the sound wrappers at `0x110fc`, `0x1120c`,
    `0x11298`, `0x112d8`, `0x11318` and `0x113e8`, and `FUN_00056766`'s studio-logo voice.
  - `[0x492e2]` Engine Sounds (`0` Off, `1` Quiet, `2` Normal).  `FUN_00011318` reads it at
    `0x11339`: the engine loop needs Sound Effects On and this nonzero; Quiet plays at `0x3000`
    and Normal at `0x6000` on the `0x7fff` scale.
  - `[0x492e4]` Speech (`1` On).  It gates speech playback (`FUN_00011184`: race comments/results
    at `FUN_000530b8`, track intro at `0x573b7`, preview at `0x57a79`, vehicle View at `0x458c8`)
    and the comment-bank load (`FUN_00052f10` at `0x52f24`).
  - `[0x492e6]` Music (`0` Off, `1` Quiet, `2` Normal).  `FUN_00010f44` returns without starting
    when Off; the race loop (`0x58f9e`) and front-end loop (`0x55954`) start/stop accordingly.
    `0x49e24` maps the level to MIDI volume words `0` / `0x3f` / `0x7f`.
* `SOUND.ST0` — `CAT1` `Sound Effects:`, `CAT2` `Engine Sounds:`, `CAT3` `Speech:`, `CAT4`
  `Music:`, `BUT1` `Ok`, `TITL` `Sound`, `OFF0` `Off`, `OFF1` `On`, `ENG0` `Off`, `ENG1` `Quiet`,
  `ENG2` `Normal`.
  - `SOUND.ST1` — `Effets sonores:`, `Bruit des moteurs:`, `Dialogues:`, `Musique:`, `Ok`, `Son`,
    `Off`, `On`, `Off`, `Léger`, `Normal`.
  - `SOUND.ST2` — `Soundeffekte:`, `Triebwerksgeräusche:`, `Sprache:`, `Musik:`, `OK`, `Sound`,
    `Aus`, `Ein`, `Aus`, `Leise`, `Normal`.

## Port implementation

* **Scene**: `Slipstream 5000/Assets/Scenes/12_Configuration.unity`, listed in the build settings.
  It is a pure uGUI scene authored in the asset - nothing is constructed at run time:
  * Canvas (`Screen Space Overlay`, sorting order 10) + `CanvasScaler` (320x240 reference, Expand)
    + `GraphicRaycaster`, with a `BlackBackground` Image stretch and a `Screen` RectTransform
    320x200 scaled `y = 1.2` (the 4:3 CRT pixel aspect, same as the other menu canvases);
  * `Backdrop` Image (`GARAGEA`); under `Root`, `General` (inactive), `Detail` (inactive),
    `Difficulty` (inactive), `Sound` (inactive), `Controls` (inactive), `Player Controls`
    (inactive), `Joystick Calibration` (inactive) and `Control Conflict` (inactive).  The four
    main panels and the Controls rows are **Buttons** with a `Body` Image and four border
    `Image`s (top/left/bottom/right); the text is **TextMeshProUGUI** on the baked `cnffont.fnt`
    asset with a `TmpFontHydrator` (`cnffont.fnt`, palette `garagea.spr`) for the player path.
    The Player Controls dialog's ten `Label`s and the calibration/conflict `Message` labels use
    the baked `small.fnt` asset with a `TmpFontHydrator` (`small.fnt`, `solidInk`, runtime
    rebuild), while the dialog titles and Ok labels stay on `cnffont.fnt`.  The Difficulty
    `CNFBLOCK` Image lives in `Root`; `Player Controls` also carries ten dark-red `Highlight`
    Images (`0x37`) and the `CONBLOCK` Image, and the calibration/conflict layers carry
    scene-authored backdrop Images (`CONTROLS.SPR`/`JOYCAL.SPR` assigned at run time), title and
    message labels, and their Ok rows.  Under `Detail` the four Buttons are the Resolution row,
    the Reflections row, Ok and title; under `Difficulty` the four Buttons are Row 1 Level, Row 2 Damage, Ok and title;
    under `Sound` the six Buttons are Row 1 Sound Effects, Row 2 Engine Sounds, Row 3 Speech,
    Row 4 Music, Ok and title; under `Controls` the five Buttons are Player 1 Controls, Player 2
    Controls, Reverse Accelerator, Ok and title (the original Calibrate Joystick 1/2 buttons are
    intentionally omitted); under `Player Controls` the ten transparent hit rows match the original table
    `0x490e0` with their labels as direct children of the dialog panel.
  * `ConfigurationScreen` (`Assets/Scripts/Game/Menus/ConfigurationScreen.cs`) holds the
    serialized references; at run time it loads the archive art (`ConfigurationArt`) and assigns
    sprites, border colours, localized strings and value texts only.
* **Behaviour**: `Point` / `TryPoint` implement the inclusive hit test and the title-row skip;
  `ConfirmHovered` invokes the hovered row's `Button.onClick`; `ActivateRow` implements the root,
  General, Detail, Difficulty, Sound, Controls, Player Controls, Joystick Calibration and
  Control Conflict jump tables; `Cancel` returns any sub-panel -> Root (or a dialog to its
  parent) and closes from Root; `HandleArrows` uses the original option-list arrays.
  `CloseRequested` is raised once for Continue/Escape.
* **Additive loading**: `ConfigurationScene.Load(fromRace)` / `Unload()`.
  * `MenuController` opens it from the start menu's `OPT4` row (Configuration, row index 3) as an
    additive overlay over `11_Menus` and unloads it on close.
  * `RaceSession` opens it additively from the in-race pause menu's Configuration row (or
    `OpenConfiguration()`), freezing the `SimulationRunner` while it is up.  When it closes, the
    paused race stays frozen and the pause popup returns (the original's `FUN_00055FEA` restore); a
    direct `OpenConfiguration()` resumes the race after unload.  That path calls `SetFromRace(true)`:
    `[0x47230] = 0`, so Difficulty is locked and `CNFBLOCK` is shown.  See
    [pause-menu.md](./pause-menu.md).
  * The race presentation consumes the configured values live, both while racing and while a paused
    race is covered by the configuration overlay:
    * `speedDisplay` (`[0x492DE]`) drives `RaceHud.kilometres` (715/mph or 444/km/h).
    * `resolution` drives `RaceResolutionRenderer` (the Detail section below).
    * `aspectRatio` (the port's Detail row, default Wide) drives `RaceResolutionRenderer`'s 4:3
      presentation: 4:3 adds black bars outside a centred 4:3 rectangle, insets the 3D camera
      viewports into it and moves the HUD's corner-anchored elements inside it (the Detail section
      below).  The track preview (`TrackPreviewScreen`/`TrackPreviewView`) follows the same
      setting: Wide fills the display, 4:3 keeps the centred 320x200 preview frame.
    * `reflections` (the port's Detail row, default true) drives `WaterReflection.ReflectionActive`:
      Off stops the mirror pass and drops the water shader's reflection branch, On resumes it.
      The track preview mounts the same `WaterReflection` component on the flat-water tracks.
    * `trackMap` (`[0x492FE]`) gates `RaceMinimap` at the race loop's own test (`0x58B52`); Off
      clears and hides the map texture and On redraws it.
    * `rearMonitor` (`[0x492DA]`) and `weaponsMonitor` (`[0x492DC]`) drive `RaceMirror`'s shared
      box in the race loop's order: an active player-fired monitored shot (`[0x43237]`) takes the
      box as the weapons monitor when `weaponsMonitor` is On; otherwise `rearMonitor` On draws the
      rear-view mirror; both Off (or no shot and Rear Monitor Off) hides the box.  The weapons
      monitor follows the active shot's own pose and weapon name from table `0x5D612`, and clears
      with the shot.  The image defaults (`rearMonitor=false`, `weaponsMonitor=true`,
      `trackMap=true`) therefore open with the map on and the box hidden until a monitored shot
      is fired or Rear Monitor is enabled.
* **Persistence**: the original has no configuration file (the values live only in the image's
  globals and are gone on restart).  The port writes them immediately on every change to
  **`slipstream-config.json` beside the executable** (`Application.dataPath`'s parent; in the Editor
  that is the project folder, so a build folder stays portable with the file in it):

  ```json
  {
    "rearMonitor": false,
    "weaponsMonitor": true,
    "language": 0,
    "trackMap": true,
    "speedDisplay": 1,
    "resolution": 0,
    "reflections": true,
    "aspectRatio": 0,
    "difficulty": 1,
    "damage": true,
    "soundEffects": true,
    "engineSounds": 1,
    "speech": true,
    "music": 1,
    "controls1": {
      "scheme": 1, "left": 75, "right": 77, "up": 72, "down": 80,
      "accel": 137, "fire": 130, "select": 131
    },
    "controls2": {
      "scheme": 0, "left": 24, "right": 25, "up": 16, "down": 30,
      "accel": 50, "fire": 45, "select": 44
    },
    "reverseAccelerator": false,
    "joystick1": { "calibrated": false, "axis1Min": -1.0, "axis1Max": 1.0,
                   "axis2Min": -1.0, "axis2Max": 1.0 },
    "joystick2": { "calibrated": false, "axis1Min": -1.0, "axis1Max": 1.0,
                   "axis2Min": -1.0, "axis2Max": 1.0 }
  }
  ```

  The defaults are the image's own words (`rearMonitor` 0, `weaponsMonitor` 1, `language` 0,
  `trackMap` 1, `speedDisplay` 1, `difficulty` 1 Normal, `damage` 1 On, `soundEffects` 1 On,
  `engineSounds` 1 Quiet, `speech` 1 On, `music` 1 Quiet, `controls2` the record at `0x492CA`
  = Keyboard / O P Q A / M X Z, `reverseAccelerator` 0 Off) plus the port's `resolution` 0
  (High), `reflections` true (On), `aspectRatio` 0 (Wide) and its default Player 1 gamepad buttons: Joystick 1, arrows (as the record at
  `0x492BA`), Accelerate 137 = J1RT (right trigger, `ControlBinding.DefaultPlayer1Accel`),
  Shoot 130 = J1B1 (south button, `DefaultPlayer1Fire`), Select 131 = J1B2 (east button,
  `DefaultPlayer1Select`) - the image record's own J1B1/J1B2/S (`ControlBinding.ImagePlayer1*`
  = 0x82/0x83/0x1F) named a mid-90s stick's first two buttons and a keyboard key.  The machine
  root's `SLIPSTRM.CFG` is separate and uses the keyboard records (`Player1KeyboardDefault`,
  `Player2Default`), not these defaults.
  A missing, malformed or partial file falls back to the defaults field by field; `language` is
  clamped to 0..2, `speedDisplay` to 0/1, `resolution` to 0..2, `aspectRatio` to 0/1, `difficulty`
  to 0..2, `engineSounds` and `music` to 0..2, each record scheme to 0..3, unknown key/button
  codes to the keyboard defaults, and calibration ranges to `[-1, 1]` (an out-of-range value returns
  to its default).
* **Detail panel (port's Resolution, Reflections and Aspect Ratio options, 2026-12-17 / 2026-12-22 /
  2026-12-23)**: the
  original's `FUN_000475d2` loop and `FUN_000476a5` draw have eight hit rectangles at `0x478d2` and
  six graphics rows with labels `CAT1`..`CAT6` and values from `OFF`/`TEX`/`WIN`/`SHA` tags in
  `DETAIL.ST<lang>`.  The port keeps the panel's title and Ok button and uses its first three rows
  (25,43)-(281,59), (25,63)-(281,79) and (25,83)-(281,99) for three options of our own:
  - row 1 label **`Resolution:`** at (31, 46) and value centred in original `FUN_000476a5`'s value
    box 190..281 at y 47: **`High`** (`0`), **`Medium`** (`1`), **`Low`** (`2`); clicking the row
    cycles High -> Medium -> Low -> High;
  - row 2 label **`Reflections:`** at (31, 66) and value in the same value box at y 67:
    **`Off`** (`false`) / **`On`** (`true`, the default); clicking the row toggles it.  This is the
    water reflection experiment's switch ([unity-plan.md](../unity-plan.md) section 4) on the five
    flat-water tracks (CAN, AMAZON, LONDON, NORWAY, HAWAII): `WaterReflection` reads
    `ConfigurationSettings.reflections` every frame, so the change takes effect live, including
    from the race's pause menu;
  - row 3 label **`Aspect Ratio:`** at (31, 86) and value in the same value box at y 87:
    **`Wide`** (`0`, the default) / **`4:3`** (`1`); clicking the row toggles it.  `Wide` keeps the
    race presentation as before (Hor+ on a wide display); `4:3` fits the race into the original's
    centred 4:3 viewport: black bars cover the display outside it, the 3D camera viewports are
    inset into it, and the HUD canvases' corner-anchored elements are laid out inside it (see
    `RaceResolutionRenderer` below);
  - the three labels and their values are the port's own strings (the original tables have no such
    tags) in all three languages - English `Resolution:` / `Reflections:` / `Aspect Ratio:` /
    `High` `Medium` `Low` / `Off` `On` / `Wide` `4:3`, French `Résolution:` / `Réflexions:` /
    `Format d'image:` / `Haute` `Moyenne` `Basse` / `Off` `On` / `Large` `4:3`, and German
    `Auflösung:` / `Reflexionen:` / `Seitenverhältnis:` / `Hoch` `Mittel` `Niedrig` / `Aus` `Ein` /
    `Breit` `4:3` (`ConfigurationArt.ResolutionLabelFor`, `ReflectionsLabelFor`, `AspectLabelFor`,
    `ResolutionName`, `ReflectionName`, `AspectName`);
  - every change saves immediately and raises `ConfigurationSettings.Changed`;
  - Ok is the original (100,169)-(195,187) `BUT1` row and returns to the root; Escape does the same;
  - the title (100,10)-(220,28) and Ok label come from `DETAIL.ST<lang>` (`TITL` = Detail / Détail /
    Details, `BUT1` = Ok / Ok / OK).
  The other three original graphics rows are not built, so the panel's hit table and option list
  have five and four entries respectively (`ConfigurationScreen.DetailRects`,
  `DetailUp`/`DetailDown`).  The setting's rendering effect is **virtual resolution only** - the
  display resolution never changes:
  - **High** (0): nothing; the race's 3D cameras render straight to the display as before;
  - **Medium** (1): the race scene's `RaceCamera` 3D cameras render into one `RenderTexture` 480 px
    high; its width follows the display's aspect ratio (or is 4:3 when Aspect Ratio is `4:3`);
  - **Low** (2): the same at 240 px high (the original's 240-row screen height).
  `RaceResolutionRenderer` (added by `RaceSession.Awake`, like `RaceLoadingScreen`) owns that
  texture, assigns it as every `RaceCamera`'s `targetTexture` and displays it through a
  full-screen presenter canvas at sorting order -100, behind the HUD (0), pause menu (5) and
  configuration overlay (10).  If Aspect Ratio is **4:3**, `AspectRect` fits the display to the
  original 16:12 rectangle (side bars on a wider display, top/bottom bars on a narrower one);
  - with **High** (no RenderTexture) each camera's own rect is inset through
    `ViewportRect(baseRect, screenAspect, aspectRatio)` so its 3D view sits in the 4:3 rectangle;
  - with **Medium/Low** the virtual texture is created at 4:3 (e.g. 640x480 / 320x240) and the
    presenter canvas shows it anchored to the centred 4:3 rectangle instead of stretched full screen;
  - a `Canvas` with four black `Image` bars at sorting order -50 covers everything outside
    that rectangle and also the original's four black columns on each side (columns 0..3 and
    316..319 of the 320-column screen), leaving the 312-column viewport 4..315:
    `AspectContentRect(fit)` is exactly the console's own width (`ConsoleWidth / ScreenWidth`),
    so the cockpit sprite at the bottom meets the bars on both sides instead of leaving terrain
    visible beside it;
  - each HUD canvas (both `HUD` and the split screen's inactive `HUD 2`) gets a child
    `RaceAspectFrame` sized to `FitSize(width, height) = 4:3`; every corner-anchored child is
    parented under that frame, so speed/rank/clock/lap/best lap, the comment face, console and
    bars, the minimap, the rear-view box and the weapon/sight overlays are laid out inside the 4:3
    viewport.  In Wide the frame is the full canvas, so nothing moves.  `RaceSight` maps its
    projection through the camera's base full/split rect and, in 4:3, onto the 312-column
    content rect (columns 4..315 of the frame), keeping the sight and the target lock on the
    projected pixels inside the frame.
  The display resolution, the rear-view mirror's own render texture and the configuration
  overlay itself stay untouched; `RaceCamera.ViewportRect`'s full/split rectangles still split the
  same virtual frame.
* **Difficulty panel (2026-12-19)**: the original `FUN_00047fee` loop and `FUN_000480c7` draw are
  transcribed into `ConfigurationScreen.Panel.Difficulty`, with the four-button table
  `DifficultyRects` / option list `DifficultyUp`/`DifficultyDown` and the two settings
  `ConfigurationSettings.difficulty` (0 Easy, 1 Normal, 2 Hard) and `ConfigurationSettings.damage`
  (Off/On).  Clicking Level cycles Easy -> Normal -> Hard -> Easy (`NextDifficulty`); clicking
  Damage toggles Off/On; Ok or Escape returns to the root; the title row is inert.  Both changes
  save immediately and raise `ConfigurationSettings.Changed`.  The existing consumers read the
  configured values: `MenuController` and `RaceSession` pass `difficulty` into
  `ChampionshipSeries.NewGame` (and `SaveGameBridge.FromPayload` on load), giving the 6 / 8 / 10
  round series; `VehicleLoadoutScreen.HoveredPrice`/`BuyWeapon` index the weapon record's
  `+0x10 + difficulty*4` slot price (the 500/550/600 example); `MachineHost` writes both words
  into guest RAM (`[0x492EA]`/`[0x492EE]`) with both override words cleared to `-1` (see the gap
  note below); and the C# fallback's `RaceSimulation` carries `Difficulty` and `DamageEnabled` and
  routes contacts through `RaceSimulation.ApplyContact` (`RaceRules.ApplyContact`), whose
  vehicle-update caller is not transcribed yet (the gate is `FUN_00052035`'s human-slot check).
  The panel's scene objects (`Row 1 Level`, `Row 2 Damage`,
  `Ok`, `Title` and their six TMP labels) are authored in `12_Configuration.unity` and referenced
  by `ConfigurationScreen.difficultyRows` / `difficultyPanel`; `DIFF.ST0/1/2` localise every label
  and the `LEV`/`OFF` values.
* **Sound panel (2026-12-19)**: the original `FUN_00047cca` loop and `FUN_00047dae` draw are
  transcribed into `ConfigurationScreen.Panel.Sound`, with the six-button table `SoundRects` /
  option list `SoundUp`/`SoundDown`/`SoundLeft`/`SoundRight` and the four settings
  `ConfigurationSettings.soundEffects` (Off/On), `engineSounds` (0 Off, 1 Quiet, 2 Normal),
  `speech` (Off/On) and `music` (0/1/2) with the image's defaults (On / Quiet / On / Quiet).
  Clicking Sound Effects or Speech toggles it; Engine Sounds and Music cycle 0 -> 1 -> 2 -> 0
  (`NextSoundLevel`); Ok or Escape returns to the root; the title row is inert.  Every change saves
  immediately and raises `ConfigurationSettings.Changed`.  The panel's scene objects (`Row 1 Sound
  Effects`, `Row 2 Engine Sounds`, `Row 3 Speech`, `Row 4 Music`, `Ok`, `Title` and their ten TMP
  texts) are authored in `12_Configuration.unity` and referenced by `ConfigurationScreen.soundRows`
  / `soundPanel`; `SOUND.ST0/1/2` localise every label and the `OFF`/`ENG` values.  The existing
  audio paths follow the settings live:
  - `MusicPlayer` stops while Music is Off and resumes the wanted sequence when it is turned on;
    Quiet/Normal play at `63/127` and full volume (`MusicPlayer.VolumeFor`, `0x49e24`'s words);
  - `RaceAudio` suppresses voices, direct requests and engine loops while Sound Effects is Off;
    the engine loops need Engine Sounds nonzero and play Quiet at `0x3000/0x7fff`, Normal at
    `0x6000/0x7fff` (`RaceAudio.EngineVolumeFor`);
  - Speech gates the voice playback and comment visibility in `RaceComments` (the bank is not
    loaded), the results announcement in `RaceResults`, the track intro/preview voice in
    `TrackIntroScreen`/`TrackPreviewScreen`, the View voice in `VehicleScreen`, and the track-intro
    caption at `0x5766e` (`TrackIntroScreen.CaptionAllowed`: non-English captions draw only when
    Speech is Off).
* **Controls panel, Player Controls, calibration and conflict (2026-12-20)**: the original
  `FUN_0004827e` loop and `FUN_000483b3` draw are transcribed into
  `ConfigurationScreen.Panel.Controls`; the port omits the two Calibrate Joystick buttons (joystick
  axes use the port's normalized-range calibration - modern devices are calibrated by the OS) and
  moves Reverse Accelerator up into the third slot.  The port's
  hit table `ControlsRects` therefore has five rows: Player 1 Controls `(25,43)-(281,61)`,
  Player 2 Controls `(25,65)-(281,83)`, Reverse Accelerator `(25,87)-(281,105)`, Ok
  `(100,169)-(195,187)` and title `(100,10)-(220,28)`.  The option list has four items
  (Player 1, Player 2, Reverse Accelerator, Ok) with `ControlsUp = {-1,0,1,2}` and
  `ControlsDown = {1,2,3,-1}`.  The first two rows open the Player Controls dialogs; Reverse
  Accelerator toggles `ConfigurationSettings.reverseAccelerator` (`[0x493E8]`, Off/On from
  `OFF0/OFF1` of `CONTROLS.ST<n>`); Ok and Escape return to Root and run the original conflict
  check.  `CONTROLS.ST0/1/2` supply all labels and values (the `CAL1`/`CAL2` strings remain in
  the tables but have no menu entry).
  * `Panel.PlayerControls` is `FUN_00048b22`/`FUN_00048cdb`: `PlayerControlRects` is the screen
    form of hit table `0x490e0` (Movement Control and scheme value, Up/Left/Right/Down/Select/
    Fire/Accel, Ok); `PlayerControlUp`/`Down`/`Left`/`Right` are the table at `0x49132`.  The
    dialog is `CONTROLS.SPR` at `(39,53)`; **all ten lines are `SMALL.FNT` 7x8 in solid ink
    `0x18` (121,121,121)** (not `CNFFONT`), and each box is the inclusive hit rectangle at its
    table position.  The hovered row fills the same inclusive rectangle with palette `0x37`
    (101,0,0) beneath the text (`FUN_0002CC14`), and when the selected player's scheme is not
    Keyboard the `CONBLOCK.SPR` 133x35 mask is blitted last at screen `(54,86)` (dialog-local
    15,33) over the four direction bindings.  The Movement Control row cycles Keyboard ->
    Joystick 1 -> Joystick 2 -> Mouse -> Keyboard (`ControlBinding.NextScheme`, `FUN_00049D12`);
    a binding row starts capture and the next known key/button code from the table at `0x201BF`
    (`ControlCodes`, including LMB/RMB and J1B1..J2B2, plus the port's
    `J1LB/J1RB/J1LT/J1RT` and `J2LB/J2RB/J2LT/J2RT` extensions for the four shoulder/trigger
    controls and `J1B3/J1B4/J2B3/J2B4` for the remaining two face buttons on each gamepad) is
    stored in that word of the player's record (`ControlBinding`, record offsets
    `+2/+4/+6/+8/+A/+C/+E`).  Escape cancels a capture, or returns to the Controls panel when not
    capturing.  The scheme names are the original literals (`Keyboard`, `Joystick 1`, `Joystick 2`,
    `Mouse`); the `DEF0..DEF6` labels substitute `%s` with the code's table name (`J1LT`, `J2RT`, ...).
  * `Panel.JoystickCalibration` is `FUN_000487fe`/`FUN_000489b3`: the dialog remains implemented
    in the scene/code, though the port's Controls panel no longer exposes Calibrate buttons.
    `CalibrationRects` is the local
    Ok rectangle `(83,75)-(141,90)` at dialog origin `(39,53)`, with `CONTROLS.ST` `JCT1` when
    no device is present on that port and `JCT2` when it is; `JCB1` is Ok.  The backdrop is
    `JOYCAL.SPR`; the **`CNFFONT` title** `CAL1`/`CAL2` is mode 2 across the full local width
    0..232 at y10 (screen `(39,63)`, 233x13), and the **`SMALL.FNT` mode 1 body** (`JCT1`/`JCT2`)
    is solid white at screen `(54,88)` in box x54..256.  The Ok button is
    `FUN_000491ae`: local screen rect `(122,128)-(180,143)`, border lines left `0xA4`, top
    `0xA5`, right `0x8C`, bottom `0x8B` (`182,210,238`, `190,214,242`, `80,113,153`,
    `72,105,145` after the project's six-bit conversion), a 57x14 interior slice of `JOYCALD.SPR`
    normally or `JOYCAL.SPR` while hovered, and the `CNFFONT` Ok label centred in x122..180 at
    y131 (`top+3`).  A present device's raw stick range is captured and saved to
    `joystick1`/`joystick2`, and `InputRouter` applies the normalized range; with no device Ok
    exits without setting the calibrated flag.
  * `Panel.ControlConflict` is `FUN_0004858a`/`FUN_000486a3`: leaving Controls compares the two
    records (`ControlBinding.HasConflict`, `FUN_00049B3A`) - the same non-keyboard scheme is a
    conflict, and any key/button code one player uses that the other also uses is a conflict
    (keyboard records contribute all seven codes, joystick/mouse records their three buttons).
    It uses the same `JOYCAL` backdrop, Ok button geometry/colours and fonts: `CNFT` is the
    `CNFFONT` 13 title at `(39,63)`, `CONF` the `SMALL.FNT` 8 solid-white body at `(54,88)`,
    and `JCB1` the `CNFFONT` Ok label at `(131)`.  Both messages are laid out by
    `ConfigurationScreen.FormatDialogMessage`, a transcription of `FUN_00029DF4`/`FUN_0002A297`/
    `FUN_0002A51B`: the local 15..217 box, 9 px line pitch (`FUN_0002A66A` = height + 1) and the
    fixed-point per-space justification of every wrapped line (the last line stays left-aligned).
    The scene's TMP labels carry the resulting explicit lines and `<space=N>` rich-text gaps;
    the public message accessors return the raw `.ST` text.
  * Startup fallback `FUN_0004989c` is `ControlBinding.ApplyDeviceFallback`: Player 1's shipped
    Joystick 1 record becomes Keyboard + arrows + Space/Alt/Ctrl when no joystick is present, and
    a missing mouse or joystick scheme falls back to Keyboard.  The original tested the image's
    `+A` (0x82); the port also maps the default `+A` (right trigger, 0x89) to Space/Alt/Ctrl so a
    default record without a gamepad still drives the keyboard.  `ConfigurationScreen` applies it
    once to the loaded settings; `InputRouter` also resolves it per sample when needed.
  * `InputRouter.Sample`/`SampleSecond` now sample the two records: keyboard scan-code mappings
    (`ControlCodes.TryKey`), up to two `Gamepad`/`Joystick` devices mapped to original ports 1/2
    (`InputRouter.JoystickDevice(0/1)`, `buttonSouth`/`buttonEast`/`buttonWest`/`buttonNorth`
    as JnB1/JnB2/JnB3/JnB4, `leftShoulder`/`rightShoulder` as JnLB/JnRB,
    `leftTrigger`/`rightTrigger` as JnLT/JnRT), Mouse-scheme relative axes (below), and Reverse
    Accelerator XORing button bit 0 on each player's mask.  The existing `InputSystem_Actions`
    map still supplies Roll, Pause, mouse pointer/delta and the view keys.  The keyboard scheme
    runs the original's sticky-axis ramp (`FUN_00059A05`, `InputAxisRamp`): both axes advance by
    `min([0x12D70] << 2, 0x4000)` per sample toward ±0x4000 while the direction key is held and
    decay by the same step to 0 when released, with the frame's `DeltaScale` passed by
    `RaceSession` (`Sample(frame.DeltaScale)`).  Joystick axes stay on the port's normalized-range
    calibration (`JoystickCalibration`; modern devices are calibrated by the OS, which is why the
    two Calibrate Joystick buttons are omitted from the Controls panel); they are **not ramped**.
    Modern gamepads map all four face buttons (`buttonSouth/East/West/North` as B1/B2/B3/B4) and
    their four shoulder/trigger controls to the extra binding codes.
  * **Machine-path controls and the gameport (2026-12-21)**: the original machine reads its two
    records every frame (`FUN_00059869` at `0x59874`/`0x598d3`), so `MachineHost.ApplyConfigurationWords`
    writes them into guest RAM (`0x492BA`/`0x492CA`) from the session's effective bindings:
    `ControlBinding.MachineRecord` keeps each binding's own scheme (Keyboard, Joystick 1/2 or
    Mouse), with the seven key words always the scan codes the plugin presses (`g_player1_keys`:
    arrows + Space/Alt/Ctrl; `g_player2_keys`: O/P/Q/A + M/X/Z).  The **keyboard scheme** gets
    those direction keys pressed and the guest ramps its own axes with `FUN_00059A05`; a
    **joystick scheme** reads the gameport at port `0x201` (the image's own P1 record is
    Joystick 1): `FUN_00059904` scheme 1/2 calls `FUN_000207BD`, which calls `FUN_0002089A` to
    trigger the axis one-shots (a write to `0x201`) and count the reads of `0x201` while an axis
    bit stays set.  The plugin models that port (`runtime32.c`):
    `gameport_set_stick(port, axis1, axis2)` sets each axis's timer in reads (`GAMEPORT_REST` = 400
    at centre, 0..800 over the travel; axis 1 positive right, axis 2 positive down) from
    `slip_set_axes`, which `RaceSession.SendAxes` calls with the analog sample (yaw, pitch with
    pitch positive up, so the plugin negates pitch).  `gameport_calibrate` marks both sticks
    calibrated in the guest's block at `0x1FBE8` and writes centre `REST+1` with ranges `±REST`
    (the raw value `FUN_0002089A` returns is the count + 1: its loop calls `host_poll`, which
    delivers the frame's timer callback - `FUN_0002090B` reads `0x201` for the buttons - once
    during the loop), so `FUN_000207BD` normalises the counted reads back to the host's stick
    value: proportional, immediate, with only the original's `0x400` deadzone.  Measured in the
    harness: yaw 2048/4096/8192/12288/±16384 in gives 2048/4096/8192/12288/±16384 at `[0x54420]`
    (pitch up 0x2000 gives `[0x54422]` -8192), 0x100 gives 0, one frame each; the keyboard
    record still ramps (0 -> 3668 -> 7336 on consecutive frames).

    The **mouse scheme (3)** is the original's own branch, `FUN_00059904` at
    `0x5999C..0x599E3`, and it is driven through the guest's own counters rather than the
    keyboard ramp.  The timer hook `FUN_00020068` calls `INT 33h` `AX=0Bh` and adds the returned
    counts into `[0x1FBC8]`/`[0x1FBCA]`; each race frame `FUN_00059904` drains them with
    `FUN_000200B0` (an `XCHG` with zero), then does `axis1 += dx << 5`, `axis2 += dy << 6`
    in 16-bit registers and clamps each signed result to `±0x4000` (`0xC000`/`0x4000`).  There
    is **no ramp and no return to centre**: the deflection stays where the mouse left it, and
    only moving the mouse back reduces it.  Axis 2 is positive down, so in the original mouse
    down pitches the nose down.  The port's `InputRouter` accumulates `Mouse.current.delta`
    every host frame (`DefaultExecutionOrder(-200)`, before the runner's `-100` step) so no
    motion is lost on a render frame that runs no step; a Mouse-scheme sample drains the counts
    once (`ConsumeMouseMotion`), applies the port's `InputRouter.InvertMouseY = true` preference
    (negates the Y counts, so mouse down pitches the nose up; the original leaves Y un-inverted),
    carries the fractional count to the next sample, and uses the counts at the original's own
    scale; `OriginalMouseAxis` applies the same shifts and clamp for the trace/transcribed path.
    On the machine path
    `RaceSession.FeedMouseMotion` **adds** the scaled, inverted counts to `[0x1FBC8]`/`[0x1FBCA]`
    while the guest is parked between steps, exactly as `FUN_00020068` adds each timer tick's
    counts; the race frame's drain happens only once every 71-114 ms (five to eight 70 Hz steps),
    so `FUN_00059904` sees the motion of every step in between rather than just the last one.
    The guest's own scheme-3 branch then does the arithmetic.  Because the scheme reads relative motion
    and holds the deflection, `RaceSession.SyncRuntimeState` hides and locks the OS pointer
    (`Cursor.lockState = Locked`, `Cursor.visible = false`) while the race is running, releasing
    it for the mouse-driven pause popup, Configuration overlay and results screen (the
    original's pointer bracket: pausing calls `FUN_00020104` at `0x58DC4`, which draws the
    software pointer, and resuming calls `FUN_00020111` at `0x58D93`, which erases it).
    The port also gates the Mouse scheme to player control: `RaceSession.PlayerInControl` is
    true only for a live race past its countdown (`[0x54408] == 0`), not paused, not in the
    pause/Configuration/results screens, and not the attract/AI demo or a replay.
    `InputRouter.MouseControlActive` follows it, so while false `Update` does not accumulate
    `Mouse.current.delta` and a Mouse-scheme sample reports centred axes and no counts; the
    pointer can then work the pause and options menus without steering.  On the transition
    into control (after the countdown reaches zero, or on resuming from pause where the
    original drains the counters with `FUN_000200B0` at `0x58D9D`)
    `RaceSession.SyncMouseControl` calls `InputRouter.ResetMouseAxes` and zeros the parked
    guest's Mouse-scheme state block (`0x54438`/`0x5443C`), live axes (`0x54420`/`0x5442C`) and
    motion counters (`[0x1FBC8]`/`[0x1FBCA]`) for the Mouse-scheme record.  Clearing the held
    deflection there is the port's rule (the original's setup `FUN_0005983D` clears the
    blocks and its countdown gate `0x51169` zeroes the axes it passes on, while its resume
    only drains the counters); it keeps motion made during the countdown or while a menu was
    open from veering the craft at the start or after resuming.

    The **machine folder's `SLIPSTRM.CFG`** still carries the keyboard records
    (`MachineRoot.BuildMachineConfig`): it is what the bare boot reads, and the host's written
    records replace it in RAM right after `slip_machine_open`/`slip_machine_open_state` (and again
    when the front-end walk reaches the race, because the guest's startup check `FUN_0004989C`
    reloads the CFG block).
* **Language everywhere (2026-12-17)**: the saved language word is global through `Localisation`.
  `ConfigurationSettings.NotifyChanged()` reaches the Start/Race menus (`mainmenu.st<n>`), Vehicle
  Select (`ch_team.st<n>`), View descriptions (`viewcar.st<n>`), Choose Track title (`chtrack.st<n>`)
  and the garage row/grid labels (`garage.st<n>`), which refresh live; the same event updates the
  race HUD's speed unit.  `TmpFontHydrator` resolves scene-authored `.st0` preview bindings to the
  current language too.  See `docs/formats/st.md` for the remaining non-`.ST` text.

## Still owed

* `Detail` (`FUN_000475d2`) is built as the port's Resolution, Reflections and Aspect Ratio panel
  above; the original's six graphics settings are not transcribed.
* **Difficulty and Damage reach the original machine; the C# fallback's contact caller is still
  owed.**  `MachineHost` captures `ConfigurationSettings.difficulty`/`damage` on the main thread
  and writes `[0x492EA]`, `[0x492EE]` and both override words (`[0x47234]`/`[0x47238] = -1)
  before the guest starts for a fixture boot and again when the race is reached for the front-end
  walk, so `FUN_00051b0a`'s AI class table and `FUN_00052035`'s Damage gate read the configured
  values; a failed write aborts the boot.  The C# fallback's `RaceSimulation` carries the same
  `Difficulty` and `DamageEnabled` settings and applies contacts through
  `RaceSimulation.ApplyContact` -> `RaceRules.ApplyContact`, but the vehicle update that would
  detect a contact and call it (`IRaceVehicleModel`) is still not transcribed.
