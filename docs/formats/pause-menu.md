# The in-race pause menu

The original's race loop (`FUN_000586F2`) owns a phase word at `[0x592DA]`: `0` is the running
race, `1` is the pause popup, and `2` is the remote-pause state (the single-row "Paused by Remote"
box).  The popup is drawn by `FUN_0005A34C` and its input is handled at `0x58F33..0x59003`.

Status: **decoded and implemented (2026-12-17)**.

## Entering and leaving

`0x58D5E` tests the pause button (`[0x54424] & 8`, `GameplayConstants.ButtonPause`) and toggles the
phase:

* from phase `0`: `[0x592DA] = 1`, `FUN_00020104` saves the screen, and `FUN_0001FF22(0x5403C)`
  installs the option list;
* from phase `1` or `2`: `[0x592DA] = 0`, `FUN_00020111` / `FUN_0001FF6D` / `FUN_000200B0` restore
  the screen and input state.

The menu itself is drawn by `FUN_0005A34C(AX = [0x592DA])`: phase 0 returns immediately, phase 2
uses the one-row descriptor at `0x54010` and tag `OPR1` ("Paused by Remote"), and phase 1 uses the
four-row table at `0x5401A` and tags `OPT1..OPT4` from the `PAUSED.ST<n>` string table (loaded from
the 8-character filename `PAUSED  ` at `0x54070`; handle at `0x54078`).

## Layout and drawing

Hit table at `0x5401A`: `u16 count = 4`, then inclusive `(x1, y1, x2, y2)` rectangles:

| row | rectangle | tag | English text (PAUSED.ST0) | action |
|---|---|---|---|---|
| 1 | (101,46)-(220,60) | `OPT1` | Continue Race | set continue flag `[0x54080] = 1` at `0x58FF9` |
| 2 | (101,64)-(220,78) | `OPT2` | Configuration | `CALL 0x4B73B`, `CALL 0x191EA`, `CALL 0x55FEA` (Configuration screen) |
| 3 | (101,83)-(220,96) | `OPT3` | Quit Race | `0x591CE`: return value 1, returns from the race loop to the front end |
| 4 | (101,100)-(220,114) | `OPT4` | Exit To Dos | `0x55DEE`: restore the saved stack (`MOV ESP,[0x55DF6]`, `POPAD`, `RET`) |

`FUN_0005A3CB` draws one row, given the inclusive rectangle and the hover flag:

* four one-pixel lines: top and left in palette index `0x1C`, bottom and right in `0x0C`
  (`FUN_0002CDA9`);
* interior `(x1+1, y1+1)-(x2-1, y2-1)` filled in palette index `0x14`, or `0xFD` when this row is
  the hovered one (`FUN_0002CC14`); on the track palette these are grey 80 and red 255,0,0;
* text: `SMALL.FNT` (`[0x54382]`, 7x8 cells), horizontal mode 2 (`FUN_0002A631`, centred in
  `x1..x2`), ink `0xFF` white (`FUN_0002A62A`), placed vertically by `FUN_00029EA8` in the band
  `[y1, y2]` with the 9-row line pitch from `FUN_0002A66A`: `top + ((bottom-top+1) - 9) / 2`.

The hover index `[0x5407C]` is `FUN_0005B84E(0x5401A)` against the pointer position read by
`FUN_0002011E`; it is 1-based or 0 for no hit.  `0x58F4F` accepts key `0x80` (mouse left) or `0x1C`
(Enter) and dispatches on that index (`EAX == 3` Quit Race, `4` Exit To Dos, `2` Configuration,
anything else - including 0 - sets the Continue flag `[0x54080]`).  The next input sample
(`FUN_00059869` at `0x5989E`) clears the flag and forces the Pause bit, which resumes the race.

The option list descriptor at `0x5403C` has count 4, current 0, up `{-1,0,1,2}`, down
`{1,2,3,-1}`, left/right all `-1`, and centres `(160,53) (160,71) (160,89) (160,107)`.

## Port implementation

* `RacePauseMenu` (`Assets/Scripts/Game/Race/RacePauseMenu.cs`) holds the serialized screen, Canvas
  and four `Row`s.  Each row is a uGUI `Button` with a `Body` Image, four border Images (top/left,
  bottom/right) and a `TMP_Text` label on the baked `small.fnt.asset` with a `TmpFontHydrator`
  (`fontId: small.fnt`, `runtimePath: true`, `solidInk: true` - the original recolours SMALL.FNT to
  ink `0xFF`).
* The scene `20_Race` carries the popup as a Screen Space Overlay Canvas (sorting order 5, below the
  configuration scene's 10), scaled like the other menus: reference 320x240 Expand, a 320x200
  `Screen` rect scaled `y = 1.2`.  Nothing is built at runtime.
* `RacePauseMenu` maps the pointer through the `Screen` rect (`TryPoint`), applies the same inclusive
  hit test and option arrays, changes only the interior colour on hover (0x14 -> 0xFD), and invokes
  the row's `Button.onClick`.  Escape is handled by `RaceSession`.
* `RaceSession` (`Assets/Scripts/Game/Race/RaceSession.cs`) owns the paused state: `OpenPauseMenu`
  freezes the `SimulationRunner` and opens the popup; `ClosePauseMenu` resumes.  Row 2 calls
  `OpenConfiguration`, which loads `12_Configuration` additively over the frozen race and locks
  Difficulty (`SetFromRace(true)`); closing the Configuration scene returns to the paused popup.
  Row 3 loads `11_Menus` (front end); row 4 calls `Application.Quit()`.
* The running race hides and locks the OS pointer (`Cursor.lockState = Locked`,
  `Cursor.visible = false`, `RaceSession.SyncRuntimeState`); pausing, the Configuration overlay and
  the results screen release it visible and unlocked, and resuming or the results' Replay locks it
  again.  Mouse input is gated to player control as well: `RaceSession.PlayerInControl` is false
  while paused and during the countdown, so `InputRouter.MouseControlActive` is false and no
  mouse motion is accumulated or sampled (the popup's pointer motion cannot steer).  On resume
  `RaceSession.SyncMouseControl` re-centres the mouse (`InputRouter.ResetMouseAxes` and the
  parked guest's Mouse-scheme block, live axes and motion counters) before the runner runs again;
  this includes the original's `FUN_000200B0` drain at `0x58D9D`, with clearing the held
  deflection being the port's rule.  The race's mouse-scheme steering itself is `FUN_00059904`
  scheme 3; see `docs/formats/configuration.md`.

Tests: `RacePauseMenuTests` pins the hit table, labels, option arrays, palette indices and the
`PAUSED.ST0/ST1` strings.
