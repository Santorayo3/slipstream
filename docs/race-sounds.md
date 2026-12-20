# The race's sounds - inventory and status

Every sample the original program can play during a race, where it is asked for, what it means,
and whether the port plays it.  The module's layout, the tables and the play routines are written
down in [race-screen.md](./race-screen.md) §15; this file is the checklist.

The scope is a **race**.  Music is out of scope (a separate MIDI module, `0x4ae8b`/`FUN_0004b658`);
the front end's own samples (`SELECT.SMP`, the studio logo's `REFINERY.SMP` and the vehicle panel's
0x45842 table) belong to the menus and are played by `FrontEndAudio` (see "Front-end sounds" below).

## Where a race's sound comes from

The image holds a bank of **24 `.SMP` names** at `0x4aebe` (`RaceAudio.NamesAddress`).  It is the
only sound data the **effect** path loads.  The race also speaks: the message system starts recorded
comment lines from its own banks (§4 below, [race-screen.md](./race-screen.md) §16), and those are a
separate path in the port (`RaceComments`).  The loaded bank gives three ways to reach the card, and
each one is a separate path in the port:

| path | what it is | how the race asks | in the port |
|---|---|---|---|
| **voice table** | 20 slots at `0x4b0f0`, id + mode + object/position | `FUN_0004b92a`, played by `FUN_0004b4db` once a frame | read at the play pass, played per frame |
| **play block** | one request at `0x7950a` (pointer, length, volume) | `FUN_000110fc` / `FUN_0001120c` | pointer change of slots 2, 12, 18, 23 |
| **engine loop** | two slots at `0x4b0c4` (driver handle, speed) | `FUN_0004b86d` + `FUN_0004b4db` | one looping source, pitch from the slot |

## 1. The 16 ids - what the voice table can play

`0x4b7c4` maps an id to a bank slot.  `EDX` carries the id into `FUN_0004b92a`; `EDI = 1` means
"the slot's object is the sound's position" (`EDI = 2` takes the position from the call instead).

| id | slot | sample | registered at | when | volume | oracle | port |
|---|---|---|---|---|---|---|---|
| 1 | 5 | `CRASH.SMP` | `0x50997` | a craft's damage message, positioned at it (`EDI = 2`) | distance | seen (`mode=2`) | ✓ |
| 2 | 3 | `SCRAPE2.SMP` | `0x50ac2` | the craft's hull touching something at speed **> `0x22e98`** | own-craft: full | seen (own craft) | ✓ |
| 3 | 4 | `SCRAPE1.SMP` | `0x50ac2` | the same impact at any lower speed (`EBP = 3` default) | own-craft: full | seen (own craft) | ✓ |
| 4 | 6 | `BLASTER.SMP` | `0x5c6b3` | the blaster body firing | own-craft: full | seen | ✓ |
| 5 | 7 | `MISSILE.SMP` | `0x5c3b6`, `0x5ca11`, `0x5caf0`, `0x5cce8`, `0x5cdf5`, `0x5cf02`, `0x5d00f`, `0x5d11c`, `0x5d236` | the other nine weapon bodies firing | own-craft: full | seen | ✓ |
| 6 | 8 | `BONUSCOL.SMP` | `0x50797`, `0x507ba`, `0x507d6`, `0x50826` | a bonus taken (one site per bonus type) | own-craft: full | seen (own craft) | ✓ |
| 7 | 11 | `MINEDROP.SMP` | `0x5d5bc` | a mine released | own-craft: full | seen (Mini Mines fired at the target) | ✓ |
| 8 | 13 | `WATERHIT.SMP` | `0x50ac2` | the impact's material word is `"WATE"` (`0x50aad`) | own-craft: full | seen (`CANWALL` renamed to `WATE` in the material table) | ✓ |
| 9 | 14 | `EXPLOSN.SMP` | `0x5092d`, `0x50967` | a weapon that explodes on the target (`0xB`) | own-craft: full | seen | ✓ |
| 10 | 15 | `LASERHIT.SMP` | `0x506bf` | the strike message for a laser-type weapon (`EBX = 1`) | own-craft or distance | seen | ✓ |
| 11 | 16 | `DISRUPTR.SMP` | `0x506f3`, `0x507f2` | the disruptor's hit and its "stunned" branch | own-craft or distance | seen (Disrupter hit; also the `0x507f2` bonus path) | ✓ |
| 12 | 17 | `ENGSTART.SMP` | `0x5080e`, `0x50ce5`, `0x59052` | a craft's engine starting; the countdown reaching 3 (`mode = 0`, no position, full volume) | full | seen | ✓ |
| 13 | 19 | `BOMBER.SMP` | `0x508f6` | the bomber weapon's hit (`0xA`) | own-craft: full | seen | ✓ |
| 14 | 20 | `SCRAMBLE.SMP` | `0x50956` | the scrambler's hit (`0x7`) | own-craft: full | seen | ✓ |
| 15 | 21 | `HYPERNEU.SMP` | `0x50917` | the neutraliser's hit (`0x8`) | own-craft: full | seen | ✓ |
| 16 | 22 | `AMBLER.SMP` | `0x508d2` | the ambler's hit (`0x6`) | own-craft: full | seen | ✓ |

The weapon ids (`6`, `7`, `8`, `0xA`, `0xB`, `0x7`) are the *weapon* numbers in `[vehicle + 0x20]`,
compared in `FUN_0005047c` before each site - which weapon the player carries decides which of
ids 9..16 the race can use at all.

There is **no per-opponent speech through this table**: an opponent's engine start, hit or crash
registers the same ids through the same table, positioned at that craft, so it is heard only when the
listener rule lets it through.  Id 12 (`ENGSTART.SMP`) is the one the countdown itself asks for
(`0x59052`, mode 0, i.e. wherever the listener is) - the cue at the start of a race.  An opponent's
*voice* comes from the message system instead (§4), which is a different path with its own samples.

"own-craft: full" is the rule at `0x4b5c1`: a voice whose object is the listener's own object (the
player's craft in a race) is played **without attenuation**, not silenced.  Voices on other objects
are attenuated by `FUN_00021f87` and dropped past `0x11df0`.

## 2. The samples that never appear in the voice table

| slot | sample | played by | when | volume | oracle | port |
|---|---|---|---|---|---|---|
| 0 | `LOW.SMP` | `FUN_0004b4db` (`0x4b55d`) | every frame while an engine slot has a driver handle - the engine loop | none (the driver's own) | seen (pitch follows speed) | ✓ |
| 2 | `JETPASS1.SMP` | `FUN_0004b840` (`0x4b854`) | the TV camera's station hysteresis change (0x45276: speed >= 0x2ba3e, new station closer than `0x430ec` and within `0x17d40`, called from the TV camera at 0x45196), **not** another craft passing | `0x4000` | seen: play-block pointer `0x00a27700` (slot 2) when F4 selected the TV camera | ✓ |
| 12 | per-track (`EF06`/`EM01`...) | `FUN_0004b975` (`0x4b98a`) | the countdown setup, `0x58af3` | none | seen (`EF06`) | ✓ |
| 18 | per-track (`EF07`/`EM02`...) | `FUN_0004b99d` (`0x4b9b2`) | the countdown reaching 1, `0x59063` | none | seen (`EF07`) | ✓ |
| 23 | `WOOSH.SMP` | `FUN_0004b86d` (`0x4b918`) | an engine slot's change that is not the gear case | none | seen | ✓ |

Slots 12 and 18 are the two `????.SMP` entries the bank gets rewritten with, per track
(`0x4b38b`/`0x4b3b3`, [race-screen.md](./race-screen.md) §15): the engine's start and stop samples
for that hovercraft, which is why they sound different on every track.

## 3. In the bank, never played

| slot | sample | why it is never heard |
|---|---|---|
| 1 | `HIGH.SMP` | no code reads its pointer (`0x4b008`) |
| 9 | `PITSLP.SMP` | no code reads its pointer (`0x4b028`) |
| 10 | `CROWDLP.SMP` | no code reads its pointer (`0x4b02c`) |

This is exhaustive, not a guess: the five places that read a bank pointer by address are
`0x4b55d` (slot 0), `0x4b854` (2), `0x4b918` (23), `0x4b98a` (12) and `0x4b9b2` (18), and the only
indexed reader is `FUN_0004b769`'s `[0x4b7c4 + id*4]`, whose 16 entries cover slots
5,3,4,6,7,8,11,13,14,15,16,17,19,20,21,22.  Slots 1, 9 and 10 are in neither set.  The bank loads
them (they are in the name table) and a race can never ask for them.

## 4. The comment voices - a second path, not the 24-name bank

A race's **effects** are the 24-name bank and nothing else, but a race is not silent: the message
system ([race-screen.md](./race-screen.md) §16) starts **speech** from its own tables, through the
same SOS play body (`FUN_00011184`) the engine start uses.  Two blocks that this file used to list as
"dead data" are that system - the address in the old note was the block's first *name*, not the
pointer the code holds:

| block | what it is |
|---|---|
| `0x52318` / `0x5231C` | **comment bank 1** - `u32 12` and twelve 0x1C-byte records (`EM28a.SMP`, `EM28c.SMP`, `EM28e.SMP`, `EM29`..`EM37`, …).  The record layout and the other two banks are in [race-screen.md](./race-screen.md) §16.1; `FUN_000530B8` loads the record's sample and plays it |
| `0x5258C` | **comment bank 3**, the in-race set: `u32 85` and eighty-five records (`EF93`, `EF104`, `EM38`, … `EPS0`..`EPS9`, `EM95`..`EM101`).  `FUN_00052F10(3, 0, 1)` at `0x58999` loads all of them at race start |
| `0x45840` / `0x4586C` | the **vehicle panel's** ten per-craft samples (`EM47`, `EM50`, `EM49`, `EF45`, `EM51`, `EM52`, `EM48`, `EF43`, `EF44`, `EM53`): `FUN_000458C8` indexes the pointer table at `0x45842` with `[0x457EC]` (the selected zone) and loads the name; `0x460B3` plays it through `FUN_00011184` (Speech-gated) when the mouse button clicks the craft silhouette |

Still unreferenced: `0x5439c` (`BANG1.SMP`, not even in the archive) and `0x58258` (`????.SMP`, the
init script's load buffer, not a sample).  `0x52cac` is the same shape as a bank but no `[0x52EE4]`
entry points at it - the three banks a race can select are `0x5231C`, `0x52470` and `0x5258C`.

So the families `EM##`/`EF##`/`EPS#` **are** reachable from a race (as speech, not as effects), and
the port plays them: `RaceComments` reads the record the machine is playing and plays the `.SMP` it
names, at full volume - the original starts these samples with no volume word (`FUN_00011184` sets
`[0x79532] = 0`, the "a volume is given" flag).


## 5. The rules the port reproduces (and the two that were wrong)

Written down from `FUN_0004b4db`, `FUN_0004b769`, `FUN_00021f87` and `FUN_000271b0`; the corrected
rows are the ones that made the gameplay sounds silent before.

| rule | original | port |
|---|---|---|
| a voice's position | `EDI = 2`: the slot's `+0x08/+0x0c/+0x10`; otherwise `FUN_000271b0(object)` = `[0x26628] + object` `+0x14/+0x18/+0x1c` | identical (`ObjectPosition`) |
| the listener in a race | `[0x4b644] = 1` makes the pass resolve **object 1**'s position and ignore the block's stored `+4/+8/+0xc` (`0x4b602`) | **fixed**: was using the stored point, which is a leftover in a race |
| a voice on the listener's own object | `0x4b5c1`: distance 0, played at full volume | **fixed**: was dropped, which silenced the player's own blaster, scrapes, hits and pickups |
| distance | `FUN_00021f87`: `max + ((mid + min) >> 2)` of the absolute axis differences | identical, with the equal-axis case pinned by a test |
| cut-off | `CMP EAX,0x11df0` / `JG` - over it, the voice is not played | identical |
| volume | `0x7fff * (0x11df0 - d) / 0x11df0`; `d = 0` takes the no-volume play (full) | identical, scaled to 0..1 |
| voices per frame | `EBX = 4` decremented per played voice | identical |
| the table at the frame boundary | `FUN_0004b498` clears all 20 right after the pass (`0x58d05` play, `0x58d0a` clear), so the parked frame's table is empty | the port captures the table **at the pass** (`runtime_sound_state`, `0x4b4db`) |

## 6. What has been verified, and how

**The oracle** (the original bytes in the translation harness, `build32\slipstrm32.exe`).  The
machine's own play pass is logged with `SLIP_SOUNDLOG=1`, and the race is driven from the saved
state with the harness's key script:

```powershell
cd build32
$env:SLIP_RES = "$PWD\run"; $env:SLIP_SOUNDLOG = '1'
$press = @('0x2A00000:39:0x3600000')                       # Space (throttle) held
for ($i=0; $i -lt 36; $i++) { $press += ('0x{0:x}:38:0x20000' -f (0x2A80000 + $i*0x40000)) }  # Alt (fire)
$env:SLIP_PRESS = ($press -join ',')
.\slipstrm32.exe ..\re\import\slipstrm.img --state race.slips32 --polls 0x6000000 2> sfx.log
Get-Content sfx.log | Select-String '^sfx: '     # one line per registered voice
```

That run (100 M polls, player driving, ten-craft race) registers ids **1, 2, 4, 5, 9, 10, 12, 14**
- `CRASH`, `SCRAPE2`, `BLASTER`, `MISSILE`, `EXPLOSN`, `LASERHIT`, `ENGSTART`, `SCRAMBLE` - and every one
of the own-craft voices carries `obj=06cc`, the player's own craft, i.e. the full-volume path.

The remaining triggers were reached in focused oracle runs (all against `build32\race.slips32`, with
`SLIP_SOUNDLOG=1` and `SLIP_TRACE_POKE=1`; `SLIP_POKE` polls/values are hexadecimal):

* ids **7** (`MINEDROP`), **16** (`AMBLER`), **13** (`BOMBER`), **15** (`HYPERNEU`), **11**
  (`DISRUPTR`): the player's pod1 was set (`0x54478`) with rounds (`0x54480`), weapon type 1
  (`0x8c3a30`), and an opponent was placed on the firing line (`0x8c3718..`).  Mini Mines fired
  id 7 (`pass=110/122, obj=06cc`); an Ambler hit played id 16 (`pass=112, obj=06cc`); a Bomber hit
  id 13 (`pass=113, obj=0414`); a Hyper hit id 15 (`pass=112, obj=06cc`); a Disrupter hit id 11
  (`pass=111, obj=0414`).  Setting the AI records' pods (`record*0x4e+0x32`) also produced id 16
  from an AI Ambler and id 11 from the `0x507f2` pickup path.
* id **8** (`WATERHIT`): the player's existing CAN wall scrape uses material index 43 (`CANWALL`,
  watched at `0x14612`); patching that material's 4-byte name (`0x3f87ff4`) to `WATE` made the
  identical scrape (`pass=125/128, obj=06cc`) play id 8 through `0x50ac2`.  This verifies the branch,
  not a drive into the river.
* id **9** (`EXPLOSN`): already in the baseline run (`pass=228, obj=00ae`).
* `JETPASS1`: F4 (`0x3e`) selects the TV camera in a normal race; watching the play block pointer
  (`0x7950a`) logged write `0x00a27700` - bank slot 2's data pointer (`0x00a27700`, length
  `0x00004be8`) - at poll 64 721 353, the `FUN_0004b840` call from the TV camera's station
  hysteresis (`0x4529b`).  It is a **TV camera station change**, not another craft passing by.

**The port** (Unity Play Mode, the same keys scheduled in-process through
`OriginalMachine.Press`/`Mouse`, `RaceAudio.LogVoices` on): 90 s of driving plays
`BLASTER.SMP@1,00` x68, `SCRAPE2.SMP@1,00` x72, `SCRAPE1.SMP@1,00` x11 and
`BONUSCOL.SMP@1,00` - every one at 1.00, because they are voices on the player's own craft - and
the engine loop's pitch follows the craft's speed (`LOW.SMP`, pitch 1.27..1.89 measured).  At boot
the countdown's `EF06.SMP` (slot 12), `ENGSTART.SMP` and the `LOW.SMP` loop are heard, and `EF07`
(slot 18) and `WOOSH` were seen in an earlier session.  Before the two fixes above only the boot
sounds were audible: the voices were registered but every one of them was either dropped as
"the listener's own" or attenuated against a listener position that is a leftover in a race.

## 7. Still open

- [x] `SCRAPE1`, `SCRAPE2` and `BONUSCOL` heard in a race, at full volume (the scrape id follows the
      craft's speed: `SCRAPE2` above `0x22e98`, `SCRAPE1` below)
- [x] `BLASTER`, `MISSILE` registered and played from the machine's table
- [x] engine loop incl. pitch, both per-track engine starts, `ENGSTART`, `WOOSH`
- [x] ids 7, 8, 9, 11, 13, 15, 16 heard (the focused oracle runs above); all play through the same
      `FUN_0004b92a` path the port already handles
- [x] `JETPASS1` logged (play-block pointer changed to slot 2's `0x00a27700` during TV camera)
- [x] whether the driver *restarts* a voice the machine re-issues every frame: **it restarts**.
      `FUN_00062718` (the SOS start service called by `FUN_000110fc`/`FUN_0001120c`) finds the first
      free slot of its 32 per-driver voice records (`0x70d28 + driver*0xc0 + slot*6`) and copies the
      sample pointer/length/volume into it; it never compares against active voices.  Every
      re-issue is therefore a fresh start.  The port's continuing clip is a Tier B presentation
      choice (see `RaceAudio`'s header), not a claim about the driver.
- [x] the engine slot's `+0x10` is the touched-this-frame counter (`FUN_0004b86d` increments it,
      `FUN_0004b498` clears it after every play pass; `+0x0c` is written from the caller's leftover
      ECX and never read).  `FUN_0004b4db` stops the loop and clears `+0` when `+0` is set and
      `+0x10 == 0`; `RaceAudio.EngineActive` now includes that test.

## 8. Front-end sounds

`FrontEndAudio` (on the persistent `GameBootstrap` object) plays the front end's samples through the
same raw `.SMP` decode (`MenuArt.TryRead`/`SoundSample.Parse`/`SoundClip.Build`):

* `SELECT.SMP` (`0x4ade1`, `FUN_0004adfa`/`FUN_0004ae8b`): Sound Effects-gated; `MenuController`
  plays it on every list-widget entry (`BeginIn`, `0x4d16b`) and confirmed row (`Confirm`, `0x4d1eb`).
* `REFINERY.SMP` (`0x56ac9`, `FUN_00056766`): Sound Effects-gated; `StartupSequence` plays it once
  when the Software Refinery logo screen opens and `FrontEndAudio.StopStudioLogo` stops it when
  the screen is skipped or ends.
* the vehicle panel's per-craft sample (`0x45842`, zone 1..10: EM47, EM50, EM49, EF45, EM51, EM52,
  EM48, EF43, EF44, EM53): Speech-gated (it goes through `FUN_00011184` like the View voice line).
  `VehicleScreen` distinguishes the mouse button on the craft silhouette (`PointerOnCraft`, 0x460B3)
  from Enter/gamepad/Accept: a pointer click there stops the previous panel sample, plays this
  craft's sample and does **not** Accept; Enter/gamepad or a pointer click on the Accept button still
  Accepts, and Cancel stops it.
