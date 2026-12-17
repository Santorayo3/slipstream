# The Configuration screen (root + General panel)

The front end's configuration menu.  The root screen is `FUN_000472fb` (loop) with `FUN_0004746a`
(draw); its General panel is `FUN_0004796a` (loop) with `FUN_00047a67` (draw).  Both are the same
320x200 screen: `GARAGEA.SPR` as the backdrop, `CNFFONT.FNT` for every line, the four-line button
routine `FUN_0005609f`, and `FUN_0005b84e`'s hit test over a count-prefixed table of inclusive
`(x1, y1, x2, y2)` rectangles.

Status: **decoded and implemented for the root and General panels (2026-12-16)**; the **Detail panel
is implemented as the port's Resolution option** (2026-12-17) using `FUN_000475d2`'s layout instead
of its six graphics rows.  The other three root rows (Controls, Difficulty, Sound) are in the same
hit table but their panels are still unread; the rows are present and inert.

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

## Port implementation

* **Scene**: `Slipstream 5000/Assets/Scenes/12_Configuration.unity`, listed in the build settings.
  It is a pure uGUI scene authored in the asset - nothing is constructed at run time:
  * Canvas (`Screen Space Overlay`, sorting order 10) + `CanvasScaler` (320x240 reference, Expand)
    + `GraphicRaycaster`, with a `BlackBackground` Image stretch and a `Screen` RectTransform
    320x200 scaled `y = 1.2` (the 4:3 CRT pixel aspect, same as the other menu canvases);
  * `Backdrop` Image (`GARAGEA`); under `Root` and `General`, 14 rows, each a **Button** with a
    `Body` Image and four border `Image`s (top/left/bottom/right), and 19 **TextMeshProUGUI**
    labels/values on the baked `cnffont.fnt` asset with a `TmpFontHydrator` (`cnffont.fnt`,
    palette `garagea.spr`) for the player path; the Difficulty `CNFBLOCK` Image lives in `Root`.
    Under `Detail` (inactive) the three Buttons are the Resolution row, Ok and title with four
    TextMeshProUGUI children.
  * `ConfigurationScreen` (`Assets/Scripts/Game/Menus/ConfigurationScreen.cs`) holds the
    serialized references; at run time it loads the archive art (`ConfigurationArt`) and assigns
    sprites, border colours, localized strings and value texts only.
* **Behaviour**: `Point` / `TryPoint` implement the inclusive hit test and the title-row skip;
  `ConfirmHovered` invokes the hovered row's `Button.onClick`; `ActivateRow` implements the root and
  General jump tables; `Cancel` returns General -> Root and closes from Root; `HandleArrows` uses the
  original option-list arrays.  `CloseRequested` is raised once for Continue/Escape.
* **Additive loading**: `ConfigurationScene.Load(fromRace)` / `Unload()`.
  * `MenuController` opens it from the start menu's `OPT4` row (Configuration, row index 3) as an
    additive overlay over `11_Menus` and unloads it on close.
  * `RaceSession` opens it additively from the in-race pause menu's Configuration row (or
    `OpenConfiguration()`), freezing the `SimulationRunner` while it is up.  When it closes, the
    paused race stays frozen and the pause popup returns (the original's `FUN_00055FEA` restore); a
    direct `OpenConfiguration()` resumes the race after unload.  That path calls `SetFromRace(true)`:
    `[0x47230] = 0`, so Difficulty is locked and `CNFBLOCK` is shown.  See
    [pause-menu.md](./pause-menu.md).
  * The race presentation consumes all five values live, both while racing and while a paused race
    is covered by the configuration overlay:
    * `speedDisplay` (`[0x492DE]`) drives `RaceHud.kilometres` (715/mph or 444/km/h).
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
* **Persistence**: the original has no configuration file (the five values live only in the image's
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
    "resolution": 0
  }
  ```

  The defaults are the image's own five words (0 / 1 / 0 / 1 / 1) plus the port's `resolution` 0
  (High).  A missing, malformed or partial file falls back to the defaults field by field;
  `language` is clamped to 0..2, `speedDisplay` to 0/1 and `resolution` to 0..2.
* **Detail panel (port's Resolution option, 2026-12-17)**: the original's `FUN_000475d2` loop and
  `FUN_000476a5` draw have eight hit rectangles at `0x478d2` and six graphics rows with labels
  `CAT1`..`CAT6` and values from `OFF`/`TEX`/`WIN`/`SHA` tags in `DETAIL.ST<lang>`.  The port keeps
  the panel's title and Ok button and uses its first row (25,43)-(281,59) for one option of our own:
  - label **`Resolution:`** (code constant; the original tables have no such tag) at (31, 46);
  - value centred in original `FUN_000476a5`'s value box 190..281 at y 47:
    **`High`** (`0`), **`Medium`** (`1`), **`Low`** (`2`);
  - clicking the row cycles High -> Medium -> Low -> High, saves immediately and raises
    `ConfigurationSettings.Changed`;
  - Ok is the original (100,169)-(195,187) `BUT1` row and returns to the root; Escape does the same;
  - the title (100,10)-(220,28) and Ok label come from `DETAIL.ST<lang>` (`TITL` = Detail / Détail /
    Details, `BUT1` = Ok / Ok / OK).
  The other five original rows are not built, so the panel's hit table and option list have three
  and two entries respectively (`ConfigurationScreen.DetailRects`, `DetailUp`/`DetailDown`).
  The setting's rendering effect is **virtual resolution only** - the display resolution never
  changes:
  - **High** (0): nothing; the race's 3D cameras render straight to the display as before;
  - **Medium** (1): the race scene's `RaceCamera` 3D cameras render into one `RenderTexture` 480 px
    high; its width follows the display's aspect ratio;
  - **Low** (2): the same at 240 px high (the original's 240-row screen height).
  `RaceResolutionRenderer` (added by `RaceSession.Awake`, like `RaceLoadingScreen`) owns that
  texture, assigns it as every `RaceCamera`'s `targetTexture` and displays it through a
  full-screen presenter canvas at sorting order -100, behind the HUD (0), pause menu (5) and
  configuration overlay (10).  Because it is a normal Unity render target the split-screen
  viewport rectangles map onto the virtual frame; the HUD canvases and the rear-view mirror's own
  render texture keep the display's resolution.
* **Language everywhere (2026-12-17)**: the saved language word is global through `Localisation`.
  `ConfigurationSettings.NotifyChanged()` reaches the Start/Race menus (`mainmenu.st<n>`), Vehicle
  Select (`ch_team.st<n>`), View descriptions (`viewcar.st<n>`), Choose Track title (`chtrack.st<n>`)
  and the garage row/grid labels (`garage.st<n>`), which refresh live; the same event updates the
  race HUD's speed unit.  `TmpFontHydrator` resolves scene-authored `.st0` preview bindings to the
  current language too.  See `docs/formats/st.md` for the remaining non-`.ST` text.

## Still owed

* `Controls` (`FUN_0004827e`), `Difficulty` (`FUN_00047fee`) and `Sound` (`FUN_00047cca`) panels:
  the root rows exist, hover and draw correctly, and confirm logs that the panel is not built yet.
  `Detail` (`FUN_000475d2`) is built as the port's single-option Resolution panel above; the
  original's six graphics settings are not transcribed.
* The `[0x47234]`/`[0x47238]` words the root handler clears when `[0x47230] != 0` (their readers are
  `0x49DC7`/`0x49F04`) are not yet interpreted.
