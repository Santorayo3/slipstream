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
runs the same results screen and update, then continues into the series: the points step
(`FUN_000561cf`), the series length (`FUN_00049f04`), Championship Positions (`FUN_0005623e`),
the Save Game screen (`FUN_00053536`, [save-game.md](./save-game.md)) and Final Positions (`FUN_00056ff0`) -
see section 1.4.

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
* Replay drives the **same machine** back into the race loop with `[0x543D9] = 1` (the original's
  `0x5A80C`): the loop restores the saved record snapshot and RNG state and replays the controls
  the key recorder captured while the race ran - see section 1.2.  A race presented from a capture
  or the transcription has no machine to replay, so it reloads the race scene with the same
  `RaceConfig` instead;
* Continue runs the best-lap update, the unlock step, saves the book, queues a name entry for
  every entry it filled, and loads `11_Menus`, whose `MenuController` opens the Best Drivers
  screen in name-entry mode (the original's `FUN_00042389`, called from inside `0x422EC`);
* a Practice race goes straight back to the menu: the Practice branch of `FUN_000557B6`
  (`0x55AD0`..`0x55ADA`) calls the race loop, then `0x20104` and jumps to the front-end loop
  `0x557D1` - no results screen and no best-lap update.  `RaceSession.OnRaceLoopReturned` loads
  `11_Menus` (the port's front end).

### 1.2 The replay - `FUN_0005A80C`, the key recorder and `[0x543D9]`

The Replay button does **not** start a new race: the race is recorded while it runs and replayed
with the same controls, track and RNG state.

* **`0x5A80C`** is the whole entry point: `PUSH EBX; XOR EBX,EBX; MOV dword [0x543D9],1;
  CALL 0x586F2; POP EBX; RET`.  The results screen calls it at `0x5ABE5` with `EAX = word
  [0x543FC]` (the track id, loaded at `0x5ABDE`), waits for a key (`0x20104` at `0x5ABEA`) and
  jumps back to the screen's body at `0x5A888` (`0x5ABEF`) - after the prologue and the unlock
  step, so the screen re-loads its resources, re-announces and draws the table again.
* **The key recorder** is installed by the Single Race branch just before the race loop
  (`0x55B99`..`0x55BB9`, and `0x55D22..0x55D31` for the Championship): `EAX = 6`, `+6` when
  `[0x543F4] == 1` (the record size: one player's 6 bytes or both players' 12), `EBX = 0x186A0`
  (a 100 000-byte buffer), `EDX = EBP = 0x586F1` (a one-byte `RET` no-op; the analysis had left
  it as data, so it is in `tools/ghidra/extra32.txt`), then `CALL 0x5BC8C` -> `0x20DD8`
  (`KeyRecInstall`):

  | word | value |
  |---|---|
  | `[0x5BC88]` / `[0x20D94]` | `-1`: installed |
  | `[0x20D98]` | the buffer size (`0x186A0`) |
  | `[0x20DAC]` | the record size (`6` single player, `12` split screen) |
  | `[0x20DA4]` / `[0x20DA8]` / `[0x20DA0]` | buffer base, write cursor, end (base + size); the heap block comes from `FUN_00024591`/`FUN_000248A5` |
  | `[0x20DD0]` / `[0x20DD4]` | the callback `0x586F1` (called on play reset and per played record; a no-op) |
  | `[0x20DC4]` | recording armed (`-1`) by `0x20ED2` (`KeyRecInit`, called through `0x5BCDC` at `0x58713` on a race's *first* run), cleared (`0`) by `0x20FEC` (`KeyRecPlayReset`, called through `0x5BD27` at `0x5873C` on a replay) |

  In the captured Single Race fixture (`build32/race.slips32`, at the first entry of
  `FUN_000586F2`, i.e. after the install) the recorder is already live: `[0x5BC88] =
  [0x20D94] = -1`, record size 6, buffer `0x03F8DD5C..0x03FA63FC`.
* **Recording** - on the non-replay path the race loop copies the second player's controls into
  `0x54426`/`0x5442A` (split screen only, `0x58E1D`) and hands `ESI = 0x54420` to `0x5BCEB` ->
  `0x21100`: while more than `0x20` bytes remain, append the frame's delta word (`0x12F03`:
  `[0x12D6C]`) and the record-size control bytes (`0x54420`: axis 1 word, axis 2 word, buttons
  word, plus `0x54426..0x5442B` for player 2), and add the delta to `[0x20DC0]`.  When the buffer
  is nearly full the recording simply stops appending.
* **The replay branch of the setup** (`0x5870A`..`0x58768`): with `[0x543D9] != 0` the loop calls
  `0x5BD27` -> `0x20FEC` (play cursor `[0x20DC8]` back to the buffer base, `[0x20DB8] = 0`,
  `[0x20D9C] = -1`, recording off) and then copies the **snapshot of the driver records** the
  first run saved at `0x5871E` (`ESI = 0x54444`, `0x30E` bytes) from `0x5475A` to `0x54A68`,
  making that the current table (`[0x592D0] = 0x54A68`), and restores the RNG state saved at
  `0x5872A` (`[0x54752]` = EAX, `[0x54756]` = EBX -> `FUN_00024273` writes `[0x24254]`/
  `[0x24258]`).  `FUN_000586F2` still stores its `AX` to `[0x592D6]`; the results screen keeps
  reading `0x54444` (through `[0x5ACF0]`), which still holds the first race's final records -
  the same race gives the same table.
* **Playback** - each frame the replay path (`0x58E0B` -> `0x58E60`) calls `0x5BCFA` with
  `EDI = 0x54420` -> `0x20F0F`/`0x20F27`: the first call skips the wait (`[0x20D9C] == -1`);
  every later call spins in `host_poll` until `(uint16)([0x12E54] - [0x20DB8])` has reached the
  record's delta, then `0x21158` sets the frame delta from that word (`0x12F1C`) and copies the
  record bytes to `0x54420`; split screen then spreads `0x54426`/`0x5442A` back to
  `0x5442C`/`0x54430` (`0x58E79`).  `0x20F27` returns carry when there is no record left *and*
  when the record it just consumed was the last one (`0x20F7A`: the cursor has reached the write
  cursor `0x20DA8`); `0x58E6A` then jumps to `0x591CE`, so the loop ends at the input read of
  the frame after the last recorded one with `[0x592D4] = 1` - it never runs that frame, never
  reaches the countdown exit and skips `FUN_0005A461`.  That is the normal end of a replay: the
  replayed frames run identically to the recorded race up to it, the replayed records at
  `0x54A68` stay one frame short of the totals, and the results screen's table is the array at
  `0x54444` the first race wrote (`0x5A888` re-entry keeps `[0x5ACF0] = 0x54444`; the same race,
  so the same table).  A second Replay resets the play cursor again (`0x5BD27`) and copies the
  snapshot afresh.  The setup's other `[0x543D9]` checks (`0x59F99`, `0x5A263`, `0x5A2D4`) skip
  the two-player/network sync waits on a replay.

The machine parts are transcribed in the plugin:

* `slip_replay_start(track_id)` (`tools/recomp32/plugin32.c`) re-enters `FUN_000586F2` on the same
  machine with `[0x543D9] = 1`, `EAX = track id`, `EBX = 0`, `ESI = 0x54444` and the fixture's
  entry ESP, and waits for the replay's first frame boundary.  It refuses unless the machine was
  opened from the race-setup fixture and its race loop has returned.
* `RaceSession.StartReplay` hides the results canvas, resets the frame ring and timeline at the
  replay's own guest clock, re-reads the state and re-enables the runner; when the replayed loop
  returns `OnRaceLoopReturned` shows the results screen again (the original's `0x5ABEF`) and
  `LoadResultsDrivers` puts the array at `0x54444` into the state the screen and Continue read
  (the original screen's `[0x5ACF0]`).
* the state contract (`simstate_build`) reads the driver records through `[0x592D0]` (the
  fixture's `0x54444` only while that word is 0), so the HUD shows the live table during the
  replay.
* `slip_race_config_set`'s two-player rewrite also writes `[0x20DAC] = 12`: the single-race
  fixture was captured with the one-player record size, the original installs the recorder after
  the two-player word is known.

Measured (`tools/replayrec` on the translation, `build32/race.slips32`, track 6, the program's
AI driving the player's craft, the lap limit `[0x5440E] = 1` written before the setup runs): the
race runs 1217 frames to its normal end (`[0x592D4] = 0`, the final table's ten records
finished, the player's record rank 9, total 94 214 ms).  Both the results screen's own Replay on
that machine (`slip_replay_start`) and a recording of the race played back on a fresh fixture
play the same 1217 frames, ending with `[0x592D4] = 1`, the play cursor at the write cursor and
`[0x592D0] = 0x54A68`.

* **Replay on the machine that ran the race** reproduces the driver records on all 1217 frames
  (rank, laps, finished, the lap and total times).  Its entity records are *new* allocations -
  the replayed setup builds the field again - so their raw bytes (the list's links, the
  picture handles) are new addresses and the whole contract record is never byte-identical.
* **A recording on a fresh fixture** replays the recorded race frame for frame: every contract
  field from `phase` on is identical on all 1217 frames except the two the replay moves by
  construction:
  * `entity_records[i] + 0x80`, the entity's pointer to its driver record: the replay's live
    table is the restored copy at `0x54A68`, so the ten vehicles' pointers name that copy -
    exactly `+0x624` on every frame;
  * `frame_delta`, `delta_scale`, `inverse_delta` (`[0x12D6C]` and its two derived words): the
    playback sets them from the record (`0x21158` -> `0x12F1C`) and the timer's own tick sets
    them again (`0x12E7B` -> `0x12F2C`), whose emulated ticks land a few milliseconds apart
    around the playback's wait - on 754 of the 1217 frames the parked word holds the tick's
    value.  The frames themselves ran on the recorded delta: positions, attitudes, driver
    records and the RNG are identical.  The guest clock (`0x12E54`) runs longer in a replay
    (146 828 ms in the race, 151 442 ms in the replay) because the playback waits each record's
    delta out in emulated time.

### 1.3 A recorded replay - the debug key (F9) and `tools/replayrec`

The Replay needs a race behind it on its own machine.  For working on the replay path - or
showing it - without driving a race, a recording kept in a file replays the same way on a
machine booted from the race fixture beforehand.  It is developer tooling, not part of the
game: the key exists only in the Editor and development builds.

**The file** (`debug-replay.slipreplay`, little-endian; the layout is also in
`tools/recomp32/plugin32.h`):

| offset | size | field |
|---|---|---|
| 0 | 8 | magic `SLIPRPL1` |
| 8 | 4 | track id `[0x543FC]` |
| 12 | 4 | mode `[0x543F0]` |
| 16 | 4 | the lap limit `[0x5440E]` the race ran with |
| 20 | 4 | the AI switch `[0x50254]` the race ran with |
| 24 | 4 | the recorder's record size `[0x20DAC]` (6, or 12 in the split screen) |
| 28 | 4 | the recorder's buffer base `[0x20DA4]` |
| 32 | 4 | the buffer end `[0x20DA0]` |
| 36 | 4 | the buffer size `[0x20D98]` |
| 40 | 4 | the record bytes: the write cursor `[0x20DA8]` minus the base |
| 44 | 4 | the snapshot bytes (0x30E) |
| 48 | 4 | the table bytes (0x30E) |
| 52 | 4 | RNG A `[0x54752]` (saved at `0x5872A`) |
| 56 | 4 | RNG B `[0x54756]` |
| 60 | 4 | reserved (0) |
| 64 | 0x30E | the driver-record snapshot at `0x5475A`: what the replay branch copies to `0x54A68` |
| 64+0x30E | 0x30E | the race's final driver table at `0x54444`: the records the results screen reads |
| 64+0x61C | N | the recorder's records: a 2-byte delta and the record size each |

**Recording.**  `slip_replay_save(path)` (`tools/recomp32/plugin32.c`) takes the file from a
machine whose race loop has returned: the recorder's words and buffer, the snapshot, the RNG
state, the final table at `0x54444`, and the race words.  `tools/replayrec` does the whole job
for a race the program's own AI flies: it opens the fixture, writes the lap limit
`[0x5440E] = 1` and the AI switch `[0x50254] = 1` before the guest starts (the setup reads
them), runs the race to its end, saves the file, and then verifies it (see below).

**Playback.**  `slip_replay_load(path)` installs a recording into a machine opened from the race
fixture with the recorded track and mode configured, before the guest starts: it writes the
recorder's words and buffer (base `[0x20DA4]`, cursor `[0x20DA8]`, size `[0x20DAC]`, callbacks
`0x586F1`), the snapshot at `0x5475A`, the RNG words `[0x54752]`/`[0x54756]`, the race's final
table at `0x54444`, the lap limit `[0x5440E]`, the AI switch `[0x50254]` and `[0x543D9] = 1`.
The race loop's own replay branch (`0x5873C`) then restores the snapshot and the RNG and plays
the records - the same path the Replay button takes, on a machine whose race was never run.

**The debug key.**  `Slipstream.Game.DebugReplay` (with the `DebugReplayKey` component that
`GameBootstrap` adds in the Editor and development builds) reads the recording's header on
**F9**, publishes its race (track and mode) and opens `20_Race`; `RaceSession` takes the
pending recording in `Awake`, boots the machine through
`MachineHost.StartFromFixture(..., replayPath)` and marks the race as a replay so that its end
is handled like the Replay button's (records from `0x54444`).  The recording is looked for at
`SLIP_DEBUG_REPLAY`, then `debug-replay.slipreplay` in the player's data folder, then
`build32/debug-replay.slipreplay` in the checkout (where `tools/replayrec` writes it).  The race
plays in the normal presentation - track, craft, HUD, cameras, sounds - and when the recording
runs out the results screen shows the recorded race's final table; its Replay button plays the
recording again on the same machine, and Continue behaves as it does after a race.

**Measured** (`tools/replayrec`, `build32/race.slips32`, track 6, the AI at the controls, lap
limit 1): the race runs 1217 frames (ten records finished, the player's record rank 9, total
94 214 ms); the recording holds 1217 six-byte records, 11 364 bytes in all.  Booted from a
fresh fixture with the recording installed, the machine plays 1217 frames in which every
contract field from `phase` on is identical to the recorded race's, except the two listed
above - `entity_records[i] + 0x80` (`+0x624`, the restored copy at `0x54A68`) and the timer's
`frame_delta`/`delta_scale`/`inverse_delta` (754 frames).  The replay ends with `[0x592D4] = 1`,
`[0x592D0] = 0x54A68`, the play cursor at the write cursor, and the table at `0x54444`
untouched.  `ReplayPlayModeTests` covers the Replay button's path on a played race;
`DebugReplayPlayModeTests` records its own race, starts the debug replay and covers the
recording's playback and the screen's Replay over it.

## 1.4 The Championship branch - implemented 2026-12-19

`FUN_000557B6`'s Championship branch (`[0x543F0] == 0x13`, from `0x55C09`) runs the showroom
once, builds the ten records with `FUN_00058448`, and then repeats for each round: track
introduction `0x573B7`, report `0x573B7(EBX=1)`, garage `0x4BAEE`, race loop, results screen,
best-lap update, the points step `FUN_000561cf`, series length `FUN_00049f04`, Championship
Positions `FUN_0005623e` (Save Game or Continue), round++ and each record's grid word reversed.
After the last round (`round == [0x543E4 + 4*difficulty]`) it shows Final Positions
`FUN_00056ff0` instead of Championship Positions.  The later rounds do not revisit the showroom.

The tables (in `re/import/slipstrm.img`, transcribed by `Assets/Scripts/Sim/ChampionshipSeries.cs`):

| address | table | values |
|---|---|---|
| `0x556E8` | points by finishing rank 1..10 | `{10, 6, 4, 3, 2, 1, 0, 0, 0, 0}` |
| `0x556FC` | prize money by finishing rank 1..10 | `{650, 450, 350, 200, 100, 50, 0, 0, 0, 0}` |
| `0x543E4` | series length by difficulty 0..2 | `{6, 8, 10}` (the image's `[0x492EA]` is 1, so 8 rounds) |
| `0x54E0F` | round 1..10 -> track id | `{6, 1, 7, 8, 4, 9, 5, 2, 3, 10}` |

**The points step `FUN_000561cf`.**  For every record whose finished byte `+0x0D` is non-zero,
the finishing rank `word[+0x24]` indexes the two tables: `word[+0x08] += points[rank-1]` and
`dword[+0x04] += prize[rank-1]`.  Then every record's standing word `+0x0A` is set to `-1`,
and places 1..count are assigned by repeatedly picking, in array order, an unassigned record
with the greatest signed point word.  The compare is `CMP word[+0x08], AX; JL skip`, so on
equal points the **later record** wins the place.  `ChampionshipSeries.ApplyRaceResult`
transcribes that loop; `AdvanceRound` increments `Round` (`[0x543FE]`) and sets each record's
next grid rank `+0x24`/`+0x26` to `0x0B - finishingRank`.

**The screens.**  Both are scene-authored canvases in `11_Menus.unity` and both draw ten rows
from y = 40 every 13 pixels: the place `"%d."` at x = 20, the racer's name (`0x54E94` by
vehicle type) at x = 40 and the points `"%d"` at x = 250; the title and frame buttons use the
globally selected `RESULTSA.FNT` / `RESULTSC.FNT` (`0x56348`, `0x570c5`), AI records
(`+0x02 == 2`) keep that font (`0x5641a`, `0x5717b`) and every other record switches to the
human font `RESULTSB.FNT` / `RESULTSD.FNT`.

| screen | assets | title | buttons | frame helper |
|---|---|---|---|---|
| Championship Positions `FUN_0005623e` | `RACERES.SPR`/`RACERESD.SPR`, `CHAMPPOS.ST<n>`, `RESULTSA/B.FNT` | `TITL` "Championship Positions" at `(59,10)-(258,26)` | `BUT1` "Save Game" `(40,175)-(127,191)`, `BUT2` "Continue" `(190,175)-(277,191)` | `FUN_00056137`: text row at top + 4; Escape returns 1 (Save Game), hovered Enter/mouse returns 1 or 2 |
| Final Positions `FUN_00056ff0` | `FINALPOS.SPR`/`FINPOSD.SPR`, `FINALPOS.ST<n>`, `RESULTSC/D.FNT` | `TITL` "Final Positions" at `(92,11)-(226,27)` | `BUT1` "Ok" `(109,175)-(209,191)` | `FUN_0005609f`: text row at top + 5; only Enter/mouse over Ok returns, Escape is not checked |

The frame borders are the four one-pixel palette lines `0x25` left, `0x2B` top and `0x0A`
bottom/right; the interior is the backdrop picture's own pixels clipped to the box, bright
while hovered and the dark copy otherwise.

**What the port does.**  `ChampionshipSeries` carries the ten records and the round between
loaded scenes; `GameBootstrap` holds it across the menu/race load.  `RaceSession.ContinueFromResults`
runs the best-lap update and name entries first, then `ApplyRaceResult` and
`GameBootstrap.BeginChampionshipReview`; `MenuController` opens `Championship Positions` (or
`Final Positions` when `IsFinalRound`), and its Continue advances the round and opens the next
round's track introduction (no showroom).  The garage is seeded from the carried loadout and
cash (`VehicleLoadoutScreen.SetProfile`); Start Race writes the loadout back into the series.
`OriginalMachine.SetChampionship` passes every entry's compact fields (the save's damage,
weapon, turbo and systems words included) to `slip_championship_set`, which writes them into
the guest's driver table; the original's `+0x201` race-start reset then clears engine/control
damage while the weapon, turbo and systems words survive the race setup.  A new series' round 1
rebuilds the field from the fixture's `FUN_00058448` shuffle table at `0x586C9` with the
showroom craft in record 0.
Ok on Final Positions clears the series and returns to the main menu; Quit Race clears it too.

The standings canvases in `11_Menus.unity` use the baked `RESULTSA.FNT` (positions) and
`RESULTSC.FNT` (final) assets for the title and button labels; their boxes are the original frames
and their text rows sit at top + 4 / top + 5.  `MenuController` ignores confirm/cancel on the
opening frame of the track introduction and preview, so the Continue click or key that opens the
introduction cannot be read again in the same frame as its skip (`0x5787b`).

The **Save Game button** (`FUN_00053536`, six slots through `SAVED.ST<n>`, [save-game.md](./save-game.md))
is implemented as the scene-authored `Saved Game` Canvas in `11_Menus.unity` (`SaveGameScreen`).
Championship Positions' Save Game button and Escape fire `ChampionshipStandingsScreen.SaveRequested`,
which opens the save screen; Cancel (zone 7) restores Championship Positions, while a successful
save (`Saved`) runs the same `OnChampionshipContinue` path as Continue (`0x55dad`: round++,
grid reversal and the next round's track introduction).  The main menu's OPT3 row opens the
same canvas in load mode (`ShowLoad`); a loaded payload restores the series, craft and loadout
and opens Championship Positions, and Escape cancels back to the Start Menu.

**Debug cheat (2026-12-19).**  Pressing **Ctrl+W** during a running Championship race calls
`RaceSession.FinishChampionshipRaceCheat`: every record is marked finished with the player first
and the opponents placed 2..count, the series' `ApplyRaceResult` (`FUN_000561cf`) runs, the
machine stops, and the front end loads with the post-race review request so Championship
Positions (or Final Positions on the last round) opens; the results screen and best-lap book are
skipped.  This is a test aid only and is ignored outside Championship races.

Tests: `ChampionshipSeriesTests` (EditMode), `ChampionshipStandingsPlayModeTests` and
`ChampionshipSeriesPlayModeTests` (PlayMode: fixture boot with carried records/round/loadout,
Positions Continue to the next round's track, Final Positions Ok to the menu).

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
   indices) and the font `RESULTSA.FNT`.  The port's `RaceResults.SetUp` assigns the font built by
   `ScreenFonts` to the title and button labels, and `FillRows` picks RESULTSA/B per row.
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
   place is found; if its `+0x02` is **2** the font is `RESULTSA.FNT`, otherwise `RESULTSB.FNT`;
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
also what the track list uses: `FUN_0005B339` returns it (or ten when `[0x543F4] != 0`) through
`FUN_00049A23` (`[0x493E6]`, or the boot config word `[0x54008]` when that is non-zero).  The
screen setup at `0x5AF4C`..`0x5AFD0` stamps `CHTRACKB.SPR` (132x15, transparent index 0,
checkerboard index `0x78`) over both the normal and highlight bitmaps of every row above the
count, and `0x5B1B6` compares the hovered row with `CMP AX,BX; JG` so rows `<= count` are
accepted.  (With `[0x53FC8] != 0`, the REFINERY cheat toggled at `0x4D207` by typing the word at a
menu list, `0x5B1A4` skips the gate altogether; the locked rows keep their `CHTRACKB` overlay.)  The
port wires `FastLapBook.allowedTrack` into `TrackSelectScreen.AllowedRow` from
`MenuController.OpenTrack` (10 for split screen) and draws the `CHTRACKB` overlay on locked rows;
`TrackSelectScreen.IsRowAllowed` implements the `0x5B1A4` bypass when `CheatState.Enabled`.  `[0x493E6]`
is 1 in the shipped image.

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
(`+0x00`), which is the word `[0x543F8]` the original compares with.  Its name entry is typed on
the keyboard as in the original and can also be edited with a gamepad (a port addition):
left/right move the caret and up/down step the character at it through empty and A..Z - the
first slot upper case, the others lower case - with a select button ending the entry like Enter
and East exiting like Escape.

**Debug key (2026-12-20).**  Pressing **Ctrl+F8** on the main menu calls
`MenuController.OpenDebugBestDriversNameEntry` (Editor and development builds only): track 0's
first row is replaced in memory by a fresh empty entry with `isNew` set and the screen opens in
name-entry mode (`ShowNameEntry(0, entry)`), so the keyboard and gamepad name entry can be tried
without driving a race.  Leaving the entry puts the row's original record back and saves the
book.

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
  `[0x42008]` start at 0, -0x8000, -0x10000 (a staggered fade-in; a negative level is clamped to
  0 at the blit, i.e. not drawn at all, `0x42278`) and advance each frame by
  `(delta_scale * 0xC000) >> 14`, clamped at 0xFFFF, where `delta_scale` is the clock's own
  `[0x12D70]` that `FUN_00012F03` returns in EBX: `((delta_ms >> 2) << 16) / 1000`, the frame
  delta floored to four milliseconds in 16.16 fixed point - about 49 level units a millisecond,
  so a row crystallises in ~1.33 s and the three are staggered by ~0.7 s each.  The same
  function turns the shared basis at `0x42020` (see below) by
  `((delta_scale & 0xFFFF) * 0x3000) >> 14` - 0x3000 units of a 65536-unit turn per second,
  67.5 degrees, with no track-index term: `0x42960` reads only the clock (`FUN_00012F15`) and
  `0x22B40(A)` pitches the forward and up axes about the right one, `0x22D61(2A)` rolls the
  right and up axes about the forward one by twice the angle, and `0x23003` re-orthonormalises
  (forward normalised, right squared against it, up = forward x right).  So the three crafts
  turn together, 67.5 degrees a second in pitch and 135 in roll, for as long as the screen is
  up - the basis is never reset by `FUN_0004256A`, `0x4212C` or `0x4216A`.  The three
  rows are blitted through `FUN_0003259E` at their levels (`0x42263..0x422B2`, the 256x46
  buffer as one picture); the backdrop and the four boxes are never dissolved.
* **the pointer** (`0x420E8`): `FUN_0005B84E` over `0x4203E`; a hit on the title box counts as
  no hit (`0x420F2`).  Enter (`0x1C`) or the left button (`0x80`) confirms the hovered box:
  `Ok` exits, `>` steps to the next track (wrapping 9 -> 0), `<` to the previous one (0 -> 9),
  each resetting the three dissolve levels.  Escape exits.
* with `[0x422E4] & 1` (the argument the caller passed) the loop also runs a 4 000 ms wait
  (`[0x422E8] = 0xFA0` at `0x420AD`): `0x420C1 TEST dword [0x422E4],1; JZ 0x420DE`; when set,
  `0x420CD CALL FUN_00012F03` (the clock's 0..1000 ms frame delta from `FUN_00012E7B`),
  `SUB [0x422E8],EAX; JS 0x422D4`.  The wait is not reset by hovering or stepping and expiry takes
  the same exit as Ok/Escape (`0x422D4`).  The name-entry loop `FUN_00042389` has no such check.
  The shipped main-menu caller `0x55943` passes `EAX = 0`, so its browse loop never times it out.

### 4.3 What the port does with it

`BestDriversScreen` (`Assets/Scripts/Game/Menus/BestDriversScreen.cs`), authored in
`11_Menus.unity` as a scene Canvas (`Best Drivers`), is the screen and the name entry:
`MenuController` opens it on the main menu's row 5 (`Show(0)`) and, when the results screen's
Continue left an entry behind, in name entry mode (`ShowNameEntry(trackId - 1, entry)`), which
is `FUN_00042389`.  `<` and `>` step through the book; `Ok` or Escape closes it and returns to
the main menu (the original's `JMP 0x557D1`).

The **dissolve** is implemented (`Show`, `Step`, `ResetDissolve`, `AdvanceDissolve`): the three
rows start at 0, -0x8000 and -0x10000 on every open and every `<` / `>` step, each frame
advances them by `AdvanceLevel`'s `((delta_ms >> 2) << 16) / 1000 * 0xC000 >> 14` to 0xFFFF,
and the level is handed to each graphic of the row as `_Level`: the row root's Image (the
`BESTDARK` crop `FUN_000427BE` fills the buffer with, at the row's own rect), the icon, the
`BEST3DBK` backdrop, the craft window and the caret go through `Slipstream/Menu Dissolve`, and
the name and time labels through `Slipstream/TMP Bitmap Palette` - an instance per graphic, all
reading the one `FUN_0003259E` sequence (`MenuArt.Pattern(256, 46)`) at the row pixel the
buffer would be testing.  The row-space mapping is in the **canvas root's local space**, which
is what a UI vertex is in: the shader takes `v.vertex.xy` and maps it against `_RowRect` =
the row's rect measured through the canvas (`InverseTransformPoint` of the row's corners; width
and height of the rect itself, so the authored screen's 1.2x vertical stretch and the
CanvasScaler scale are both handled).  Measured in Play Mode before the fix: the rows'
vertices are canvas-local (the icon's corners at x -127..-79 on the 368.24-wide canvas), a
CanvasRenderer's `unity_ObjectToWorld` is not the RectTransform's world matrix (mapping by
world position clipped every pixel of a 256x46 row at level 24576), `SV_POSITION` runs y down
on D3D, and the mesh-local vertex of a graphic is relative to its own rect - so none of the
three is the space to measure the row in.  Screenshots of the working dissolve (levels
24576/-8192/-40960 then 65535/40960/8192) show the random pixel holes across the icon, the
BESTDARK row band, the name, the time and the craft window.
`HudContent.Palette` now reads a `.SPR` source's trailing palette block, which is what resolves
`BESTF*` and `BEST3DBK` through `BESTBACK.SPR` instead of the default track palette.

The **craft window** is `BestDriversModelView`: a 48x44 window (`RenderScale` x into a
RenderTexture) with the original's off-centre projection (focal 0x100, centre (230, 22) - the
window's own middle is (230.5, 22.5)) and the mesh `RACER<vehicle>.SHP` loaded through
`ShipMeshHydrator` (CARS.MAT materials, `BESTBACK.SPR`'s palette) 0xF7D0 distance units down
the view axis.  Each of the three windows has **its own layer** (28, 29, 30): the three crafts
sit at the same depth down their own view axis, so one shared layer had every camera draw all
three stacked and all three windows showed the same picture (measured: identical pixel hashes
for the three render textures).  The rig sits far below the scene's cameras (11_Menus'
orthographic Main Camera has a 1000-unit far plane and culls every layer).  Rendered by hand in
the Editor: `RACER0.SHP` at the identity basis draws 1178 pixels of the 192x176 texture,
centroid (22.7, 21.6) of the 48x44 window - at the projection centre; and in Play Mode the
three windows of the book's Chicago table show racer0 (red), racer1 (black) and racer2 (green).
The attitude is the screen's shared basis `0x42020` (`BestDriversScreen.TurnAngle` /
`TurnBasis`, `BasisRotation`): pitching about the right axis by A and rolling about the forward
axis by 2A each frame and orthonormalising, `Quaternion.LookRotation(forward, up)` - so the
three rows' crafts are the same attitude and keep turning after the dissolve has saturated, as
`FUN_0004292A` does.  The craft window is one of the row's graphics, so it dissolves with the
rest of the row.

The **idle timeout** is implemented too: `Show(trackIndex, callerFlag)` stores the original's
`[0x422E4]` flag and arms the 4 000 ms timer only when bit 0 is set (`IdleTimeoutEnabled`), while
`ShowNameEntry` / `FUN_00042389` leaves it off (that loop has no timer); `AdvanceIdleTimeout(deltaTime)`
subtracts the capped 0..1000 ms frame delta and calls the same `Exit()` as Ok/Escape once the signed
timer goes below zero.  The main menu's `Show(0)` passes 0 and therefore keeps the browse loop untimed,
matching `0x55943`; `ResultsPlayModeTests` exercises the flag's bit 0, the 1000 ms frame cap and the
negative-result exit.
