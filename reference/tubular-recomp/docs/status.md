# Plan and status

Handover document for the static recompilation of Tubular Worlds.  It records what
the project is aiming at, which phases are done, the exact state of every subsystem
and what to do next.  For the mechanics of the pipeline see
[../tools/README.md](../tools/README.md).

Last updated: 2026-12-01.  `build\tubular.exe` now runs the release the way
`TUBWORLD.BAT` did - PART1's publisher logos boot first, then the machine reboots into
PART2, both translations linked into the one window; `--no-logo` skips the logo.  See
"The two programs in one binary" in [../tools/README.md](../tools/README.md).

The note of the previous update is unchanged: the last level's missing enemies - and the ship's jump at
the start of it - were one spawn handler that the pre-disassembly decoded one byte off,
`0xe31e`; see item 8 under "What was wrong".  The game itself still runs at its original
speed: the runtime's CRT
model was wrong in two ways - it invented a 100 us "display-enable period" and ran a
60 Hz frame - and the game calibrates its own tick from exactly that signal, so it was
advancing its logic at 23.9 Hz instead of the 70.09 Hz it was written for.  With the beam
derived from the CRTC registers and the tick delivered from the PIT phase (the handler
re-arms it after waiting for the retrace), the game advances one step per displayed frame
again: 2 989 ticks in 42.8 s, and its own divisor comes out just under one frame.  The
whole attract loop was checked against DOSBox-X 2024.07.01 - its title/menu at 96 s is
this build's frame 7 000, its demo level at 160 s is this build's frame 11 200 - so the
attract-loop frame numbers in the notes below are now about 2.4x smaller.  See
"Running at the wrong speed" below and [../tools/README.md](../tools/README.md).)

The oracle diff is still clean with the new timing: **all 60 000 frames of PART2** and all
643 of PART1 hash identically, and fixtures recorded before the change still load - the
reader consumes the old rate-based field and defaults the PIT phase.  The fixed level-12
run below (menu -> `F12` -> level start) is bit-identical to the oracle for all 15 000
frames as well.

## How to work on this (the methodology, learned the hard way)

A bug is **always** a difference between the original program and our implementation, so
the job is to find that difference and close it - not to guess at the symptom.  The
ground truth is the oracle (the original bytes on the same runtime) and the machine state.

1. `--mem-hash` on both builds over the same run and diff the logs.  The first differing
   line is the first frame whose state differs; nothing before it can be wrong.
2. `--dump-mem 0:0x120000:FILE` at that frame on both sides and diff: the differing bytes
   are the variable that is wrong.
3. `GUEST_WATCH=` / `GUEST_WATCH_READ=` on that range (a write usually shows up under the
   *previous* frame number, because the frame counter ticks after the polling interrupt)
   name the function, the instruction and the values it consumed or produced.
4. Compare the generated C of that function (`build/recompiled/<target>/recomp.c`) with the
   original bytes (`re/disasm/<target>.asm`) and the decompiled C
   (`re/decomp_all/<target>`).  The difference is normally one expression - a cast that
   binds tighter than the operator, a shift, a missing flag, a sign, a width - or one
   function whose body was cut short.  Fix the emitter or the entry list, regenerate,
   rebuild, re-run the diff.

When the game *looks* stuck (the window keeps showing an old picture, nothing changes for
seconds) the two builds usually still agree, because both implement the same runtime: the
difference is then in the **machine model**, not in a translated expression.  `--watchdog`
prints the function the guest is in once a second plus `outer=`, the last function the
*program* entered (the `recent calls` trace is flooded by interrupt-handler entries, so a
guest that spins inside one loop shows up only in `outer`); the guest stack is dumped with
it.  Two runtime-side counters tell the story: `polls (outer N, vtime T s)` in the exit
report (how much of the machine's time is spent inside `host_poll()` services - a small
fraction means the guest is stuck in an interrupt handler or an ISR wait) and the `ticks`
rate against `vtime`.  A guest that behaves differently *between runs* cannot be a translation
bug at all: the generated code is deterministic, so something the guest *measures* is
unstable - the clock, the gameport, the PIT.  `--press-poll POLLS:SCAN` reproduces an
input that arrived at an arbitrary point of the program's inner loops.

**Do not validate with screenshots.**  A rendered frame is at best a quick orientation
("this is the level intro, not the menu"): it folds the palette, the CRTC start address,
the line-compare split, the pixel panning and the retrace latch into one image and cannot
say which byte is wrong, and "it looks right" proves nothing.  Play the game only *after*
the state parity is clean, and only to check things state cannot show (presentation, input
feel); if a glitch appears while playing, go back to step 1 instead of touching a model.
Every bug listed below was found this way and was a wrong expression or a truncated body,
never "the model needs a fudge factor".

## Goal

A native Windows program (MSYS2 clang64, later also Linux) that runs the game from
C code generated out of a Ghidra decompilation, without DOSBox and without the
original CPU emulation.  "Done" for a first milestone means:

1. `PART1.EXE` plays its logo screen, `PART2.EXE` reaches the title screen, the
   options menu and one playable level with graphics, input and sound.
2. The readable decompiled C in `re/decomp_all/**` compiles and can be read as the
   documentation of the game.
3. The whole chain is reproducible from `assets/install` with one command.

**Milestone 1 is met**: the windowed build shows the intro, the title and the menu,
Enter or a mouse click starts a 1-player game with music, the level intro, the
playfield and "GAME OVER", and the window's key presses, mouse motion and joystick reach
the game's own handlers.  What is left for a *finished* port is polish, not function: the
high-score entry flow (the save storage is in place), the odd game modes the shipped data
has no spawn table for, and the parts of the OPL2 that are still approximated.

## Phases

| # | phase | state |
|---|-------|-------|
| P0 | split the MZ images, import into Ghidra, get every function decompiled | **done** |
| P1 | compile the decompiled C (types, globals, DOS memory model) | **done** |
| P2 | static recompilation: p-code to C plus a DOS/VGA runtime that boots the game | **done** |
| P3 | graphics and palette path (mode X, palette slots, hardware scrolling) | **done** |
| P4 | input, sound, save games, windowed frontend (Win32), real-time clock | **in progress** (input incl. mouse/joystick, sound, window, save storage) |
| P5 | naming and readability pass over the 590 functions (`docs/annotations.csv`) | 38 names so far |
| P6 | optional Linux build of the runtime | not started |
| P7 | differential oracle: interpret the original bytes on the same runtime, compare machine state, then per-function fixtures | **done** (whole attract loop bit-exact; every code function replayed and compared - see [../README.md](../README.md#validation-coverage)) |

## Current numbers

| | PART1 | PART2 |
|---|---|---|
| image / load layout | 5 KB, DGROUP `0x0093`, SS `0x011A` | 115 KB, DGROUP `0x0FFD`, SS `0x1C1A` |
| instructions after `MzPrep` pre-disassembly | all | all |
| functions in `EmitC` | 48 | 590 (119 recovered from pointer tables) |
| p-code ops translated | 5 146 | 149 504 |
| `DecompileAll` | 40 ok, 7 data, 1 failed | 576 ok, 12 data, 2 failed (`0x0000`, `0xffcb` - junk entry points) |
| instructions outside every function | 0 | 0 (was 66 bytes in 3 runs) |
| `gen-c.ps1` (readable tree) | `clang -fsyntax-only` exit 0 | exit 0 |

Recompilation and runtime build without warnings of interest; `LOCK`/`UNLOCK` and
80-bit operands (from bytes that only look like code) are skipped by design.

## Verified working

* **Both programs boot** on `src/recomp` (image at segment `0x1000`, PSP at `0x0F00`,
  MZ relocation words patched, IVT and BIOS data area filled like DOS does).
* **PART1 shows the "Dongleware SELECTIONS" / "CREATIVE GAME DESIGN" logo** (mode 12h,
  16 colours, planar) and then exits by itself after ~640 frames - it is the little
  publisher intro that the batch file runs before the game.
* **The window runs both programs the way `TUBWORLD.BAT` did.**  `build\tubular.exe`
  links PART1's translation next to PART2's (PART1's symbols prefixed, `backend_dual.c`
  dispatches to whichever was booted), boots PART1 first, and reboots the machine
  (`machine_reboot`: guest RAM, devices, DOS layer, timers, input) when it exits, so the
  original logos show up on every start and then the game begins.  The log reads
  `frontend: PART1 (part1.img) runs first` / `frontend: PART1 exited, rebooting into
  PART2`; `--no-logo` skips the logo.  The headless builds and the oracle still boot one
  program, so their frame numbers and state comparisons are unchanged (PART1's 640 frames
  and PART2's first 800 frames hash identically to the oracle after the change).
* **PART2 runs the whole front end and its attract loop.**  A 26 000 frame run
  (`--dump` every 2 000) shows: the intro's monitor wall with its timeline (text pages
  such as "NEUROVISUAL INSTALLATION" and "PROTECTIVE SUIT ... OK", palette fades,
  milestone pictures; "PREPARE FOR CONFRONTATION" at ~frame 4 000, the intro ends at
  ~frame 6 900), the title picture with the main menu (`OPTIONS / 1 PLAYER / 2 PLAYER /
  EXIT TO DOS`, interactive from ~frame 7 100) and the "collect extras to equip ship"
  help pages, the scrollable demo levels with ship, tiles, rocks and the object engine
  (~frames 10 500-14 000), a second menu pass (~frame 16 000) and, at ~frame 24 000,
  the title again - the loop has closed, and the attract loop walks through several
  worlds on its way.  A run is reproducible: two runs of the current build produce the
  same `--mem-hash` lines.
* **The pace is the original one.**  The frames above are 14.27 ms each (70.09 Hz, mode
  13h timing) and one of them is one game step: `--frames 6000` covers 85.6 s of guest
  time with 5 989 timer ticks, and the same landmarks appear at the same *seconds* in
  DOSBox-X (title/menu at 96 s there, at 99.9 s here; the demo level at 160 s there,
  frame 11 200 = 159.8 s here; the difference is DOSBox's boot and loading time).
* **Deterministic**: the same `--frames` value always produces the same frames, so a
  dumped frame can be compared byte for byte between two builds.
* **Sound is detected and the music plays.**  The AdLib probe (`FUN_0000_0752`) now
  succeeds: `sound: present=0001 mode=01` and the player writes thousands of OPL2
  registers during the front end.  `src/recomp/opl.c` turns those writes into audio
  (nine 2-operator FM channels, waveforms 0-3, envelopes, TL/KSL, tremolo and
  vibrato, feedback and connection); `--record FILE.wav` captures it and the windowed
  frontend plays it through waveOut.
* **Keyboard input drives the game.**  `--press FRAME:SCAN[:HOLD]` sends a make code
  and the matching break code, the game's own `int 9` handler fills its scancode queue
  and key-state array, and from the menu a single Enter starts a 1-player game:
  "HERE WE GO!", the level intro ("CYBERLINK V1.0 ... THE VULCAN WORLD / ZOOMING
  WORLD"), the level itself with the ship and terrain, "GET READY" and, when the ship
  is not steered, "GAME OVER".  The windowed frontend feeds the same queue from
  `WM_KEYDOWN`/`WM_KEYUP`.
* **Windowed frontend** (`build\tubular.exe`): the 320x200 picture at its original
  4:3 aspect (a 640x480 client at the default `--scale 2`), keyboard, mouse and
  sound.  The guest clock stays the virtual one (so delay loops and the OPL2
  timers see a 1994 PC) and `host_pace()` sleeps while the guest is ahead of the wall
  clock, which makes the game run at its original speed.
* **Presentation is tear-free and paced to the game.**  The picture is composed in a
  memory DC (one 32-bpp DIB section) and put on screen with a single `StretchBlt`; the
  guest signals an event from its retrace latch (`vga_frame_notify`) instead of a
  low-priority `WM_TIMER` waking the blit, and each present waits for the compositor
  (`DwmFlush`).  The guest latches 70.09 frames a second and produces a *new* picture
  with every one of them (one game step per frame), so a 60 Hz compositor shows 60 of
  them: measured over 11.4 s, 687 blits, mean gap 16.7 ms, longest gap 41 ms.  Before
  this, the frontend stretched straight into the window DC from a 15.6 ms `WM_TIMER`,
  which tore on the scrolling demo and duplicated/skipped frames.
* **The scrolling playfield is slid between guest frames.**  The camera *is* the CRTC
  start address plus the pixel panning, so the frontend captures every latched picture
  with the camera it was latched with (and a four-pixel guard band of the level around
  it) and presents it moved by the fraction of a guest pixel the camera has advanced
  since - quantised to the *output* pixel grid, i.e. 1/2.5 or 1/7 of a guest pixel, with
  the status panel below the line compare split left untouched.  The camera is read one
  guest tick in the past (`Motion=Interpolated`, the default) or predicted to the refresh
  (`Motion=Extrapolated`), `Motion=Original` keeps the old per-frame presentation.  Over
  the same 12 s run at 2.5x the camera step between refreshes goes from 1.48 +/- 1.29
  output pixels to 1.48 +/- 0.54 (38% of refreshes more than a pixel off the mean -> 1.7%),
  at 7x from 4.18 +/- 3.43 to 4.17 +/- 0.83, and the picture is no older than before.
  Details, the numbers per mode and what cannot be smoothed (the sprites, which the guest
  still draws 70.09 times a second) are in
  [enhancements.md](enhancements.md#4-smooth-scrolling-the-playfield-camera-slides-between-guest-frames).
* **The displayed frame is latched at vertical retrace.**  `vga_frame_poll()` (called
  from `host_poll()`) copies the four planes, the CRTC/sequencer/graphics-controller/
  attribute registers and the DAC into a snapshot as soon as the emulated beam enters
  vertical retrace, and `--dump`/`vga_frame_rgba()` render that snapshot under a lock.
  Everything the guest draws or reprograms after the latch belongs to the next frame,
  which is what a CRT shows; before, the frontend read the live planes from another
  thread and could mix two frames (`frames latched=... changed=...` in the state dump).
* **The mouse works.**  `FUN_0000_0fb2` finds the int 33h driver, hides its cursor and
  `FUN_0000_0fe6` polls fn 3 (position/buttons) and fn 0Bh (relative motion) once per
  frame; in a game the motion becomes the same cursor-up/down bits the arrow keys
  produce.  The menu screens are the port's exception (enhancement 6): the motion is not
  handed to the guest there, a real cursor is drawn instead, and clicking the row under
  it confirms (see [enhancements.md](enhancements.md#6-a-real-cursor-in-the-menus)).
  The same menu has the port's debug level select (enhancement 7): `F1`..`F11` start a
  one-player game on level 2..12 - the eleven that follow the first level - and `F12`
  starts the final battle, world 7 map A (`MAP7A.DAT`): the arena the game reaches after
  its last level, where the mode-7 handler `0xf713` sets the fight up and the map's
  80-hit object spawns the boss.  The shipped data has three maps (`A`..`C`) only for the
  even worlds `0`, `2`, `4`, `6`, and the odd worlds are the "download data" intros of
  blocker A below, so those twelve are the complete playable set.  The request replaces
  the world (`CL` at `0x102f`) and the world/map pair (`AL`/`AH` at `0x106e`, after the
  driver's own `XOR AH,AH`) and lets `0x14e3`/`0x1528`/`0x18db` do the rest - world 7
  included.  The oracle build compiles `cheat_available()` to 0, so the reference keeps
  the original behaviour and a run without a function key stays bit-identical.
  Player 1's
  default control source is the mouse itself (`DGROUP:0x86f9` = 1, read by `0x7c8c`
  into `DGROUP:0x52bc` and turned into `[SI+0x1ff]` = 1 by `0x5e1e`), so the ship is
  steered by the same relative motion counters in `FUN_0000_60ba`, not by the keys -
  so the window captures the pointer, hides it and forwards the raw device motion
  (`WM_INPUT`; a warped pointer would produce bogus steps that the game's 512-unit
  steering ring turns into a jump in the wrong direction; `Ctrl+F10` releases the
  grab).  The ship steers smoothly in all four directions now: 18 300 frames of a level
  with mouse steering are bit-identical to the interpreter, and the teleporting that
  looked like a broken mouse was the unsigned `IDIV` in the generated C (see
  "What was wrong"), not the input path.  Verified at
  frame 7 100 of the current timeline (the menu pass of the attract loop):
  `--mouse 7100:0:0:1` starts a 1-player game ("HERE WE GO!" - the click lands on the
  initial selection now that the cursor is up), as does `--press 7100:1c`.  Note that
  this menu pass masks
  the up/down bits (`AND CL,0x30` at `0x7b08`, gated by `DGROUP:0x844f`), so only confirm
  and back act there - that is the game's own behaviour, not a runtime gap.
* **The joystick works.**  Port `0x201` now models the four 558 one-shots: a write
  triggers them and each axis bit reads high for 24 us plus 11 ns per ohm of the pot.
  The game measures an axis by counting the passes of `FUN_0000_0f82`, so the counter
  behind the one-shot advances once per port read (one tick = one count = the ~3 us a
  pass of that loop takes on a 4.77 MHz 8086); timing it against the 50 us virtual clock
  quantised the counts by +-13, which is wider than the game's own dead zone.  `FUN_0000_0e7c`
  records the first probe as the stick's centre and `FUN_0000_0ebe` turns the deltas into
  the same up/down/left/right (bits 1/2/4/8) and button bits (0x10/0x20) the arrow keys
  and the mouse produce, so no separate joystick path is needed in the game.
  Verified: with `--joy 0:32768:32768 --joy 100:0:32768` the guest's direction byte
  `[0x5da5]` is `04` (left), with `...:65535:...` it is `08` (right), with Y `0` / `65535`
  it is `01` / `02` (up/down), and button 1/2 give `0x10`/`0x20`.  End to end: a button
  press at the attract menu (frame 7 100) starts a 1-player game, and
  held up from frame 12 000 of a game the ship flies to the top-left corner and the level
  runs on where the unsteered run is still in the "zooming world" transition.  The window
  reads a real stick with `joyGetPosEx` and hands the guest a calibrated, exactly centred
  one - rest position from `JOYCAPS`, Microsoft's XInput thumb-stick dead zone with
  hysteresis, the d-pad on the same two axes, fire on any of the four face buttons or
  either shoulder, and Start on the keyboard's `Esc` (and any button on `Esc` while
  PART1's logos run - that program has no joystick support)
  ([enhancements.md](enhancements.md#18-gamepads-the-stick-the-d-pad-and-the-fire-button)) -
  and posts the neutral position before the guest boots, so the startup probe latches the
  neutral count: a `--no-logo --mute --frames 30000` run of `build\tubular.exe` on this
  machine ended with `joy: active=1 x=32768 y=32768 ... centre=00bf/00bf cur=00bf/00bf`,
  i.e. the stick is   exactly centred at rest and `dir1`/`dir2` stay `00`.  On a first start (no
  `ControlsPl1`/`ControlsPl2` line yet) a pad that is plugged in also becomes player 1's
  default control - player 2 keeps the keyboard, and without a pad player 1 keeps the
  mouse ([enhancements.md](enhancements.md#19-a-gamepad-at-the-first-start-becomes-player-1s-control)).
* **DOS services**: `int 21h` 09/0B/19/25/35/2A/2C/30/33/3C/3D/3E/3F/40/41/42/44/47/
  48/49/4A/4C/4D, with a host file table built from `assets/install` (107 files).
  The install tree is **read-only**: a create (`AH=3Ch`), an update-open (`AH=3Dh`
  with write access) and a delete go to a save directory (`--saves`, default `saves/`)
  that shadows it, seeded with a copy of the installed file on the first write, and a
  read prefers the saved copy.  That is where the hall-of-fame rewrite of `HOF.DAT`
  (`0x7a1e`, `file_open_write` = `AH=3Dh AL=0x11`, create on failure) will land; the
  original files keep their 1994 timestamps.
* **Interrupt handlers**: PART2 installs `int 8` -> `0x0b24` and `int 9` -> `0x0c60` by
  writing the IVT with `ES = 0`; both are delivered by the runtime
  (`host_poll` -> `pit_deliver_ticks`/`run_timer_isr` / `kbd_push`).  The tick comes from
  the PIT counter's own phase (one IRQ0 per programmed period, re-armed by the handler),
  so the game advances one step per displayed frame - 70.09 Hz.
* **Palette**: 255 entries uploaded; the intro fades, the title picture and the level
  palette all come from the `.COL` files through the slot system (`FUN_0000_09ec`).
* **Video**: the game sets mode 13h and then unchains it (SEQ 0x04, chain-4 off), so
  the runtime renders mode X: four planes, one pixel per plane per byte position.  The
  timer ISR programs the CRTC start address (`0x0855`: regs `0x0c/0x0d` = scroll offset
  / 4), the attribute-controller pixel panning (`0x0876`: reg 0x13 = `(scroll & 3) * 2`,
  i.e. the doubled dot clock turns 2 into one pixel) and the PIT divisor from
  `DGROUP:0x5c44`; all three are modelled, together with the line compare split that
  `FUN_0000_08c5` programs.
* **Virtual clock**: deterministic, ~400x faster than real time
  (`--frames 1500` is about 0.3 s).  `--wall` and the windowed frontend keep the same
  clock but pace it to the host clock (`host_pace()`), so the game plays at its
  original speed while the guest still measures time like the 1994 machine.  Every run
  is reproducible.  `3DAh` and the PIT counter read that clock through
  `guest_time_fine()` (poll resolution), and the beam comes from the CRTC registers
  (mode 13h: 31.78 us per scanline, 449 scanlines, 70.09 Hz), so the game's own timer
  calibration (`FUN_0000_0c38`) measures 13.8 ms - just under one frame - however the
  run starts.  See "Running at the wrong speed" below.
* **Analysis**: 590 functions, 66 orphan bytes.  The object behaviour library at
  `0xa78f..0xca36` (135 functions) is only reachable through pointer tables and is
  recovered by `ExtraEntries.java` from `tools/ghidra/entries/part2.txt`.

## Differential oracle (P7, done)

`build\part2-oracle.exe` runs the **original load image** through a small real-mode
interpreter (`src/oracle/cpu86.c`) on exactly the same runtime objects as the recompiled
build.  Every difference in the exit state is therefore a translation/analysis bug, not a
model difference.  The design, commands and debug aids are in [oracle.md](oracle.md).

```
powershell -ExecutionPolicy Bypass -File tools\oracle\build-oracle.ps1
build\part2-oracle.exe re\import\part2.img re\import\part2.layout.txt --frames 600
```

Parity reached so far (the whole attract loop, not just the front end):

* **PART1**: all 639 frames have an identical `--mem-hash`; the full exit dump matches
  (639 frames, 438270 VGA writes, 13674705 polls, 13056 DAC writes, IVT, sequencer).  Only
  the `fn_XXXX` label in the exit report differs (current IP vs last entered function).
* **PART2**: `--mem-hash` agrees on **every one of 60 000 frames** - guest RAM (image,
  DGROUP, task records, stack) and the whole video card (four planes, CRTC, sequencer,
  graphics controller, attribute controller, DAC) frame by frame, with identical poll and
  tick counts (59 824 ticks, 1 095 791 936 polls at the end).  `--dump-mem 0:0x120000` and
  `--dump-vram` at frame 60 000 are byte-identical as well.
* **PART2 with input**: identical hashes for a run with `--press` (Enter), one with mouse
  motion + click, and a mixed one (mouse motion, click, arrow key) - 15 600 frames each.
* The only lines that still differ in the exit report are *reporting* artefacts: `g_fun`
  (current IP vs last entered function) and the function-coverage set, which differs by
  `2e8b`/`2e8c` (a mid-function entry the generated code logs through `ENTRY`).

It found and fixed four real recompiler bugs: `EmitC` used to emit
`port_out(AL, 0x43)` for `OUT 0x43,AL` because its "out" heuristic assumed the port is the
16-bit operand (the recompiled build ran the timer at 18.2 Hz instead of the game's
24.4 Hz); `SUBPIECE` truncated to the destination size before shifting, so DX after `MUL`
was always 0 and the level's scroll offset lost its carry (CRTC start address 0x3d6a
instead of 0x7d6a at frame 21); `AF` was never written at all, so the score's decimal carry
(`AAA` at `0x5ec5`) used a stale value (frame 15 669); and `INT_CARRY` compared the
*truncated* sum with `0xffff`, so `CF` was 0 after every `ADD`/`SUB` and the camera scroll
lost its `INC DX` (frame 16 605).  An analysis gap sat in front of them: the spawn handler
`0xb724` kept only its first three instructions because a stray alignment byte had thrown
the linear sweep off, so `EmitC` dropped the rest of it (frame 15 484).  The oracle also
found four interpreter bugs (a `CMP` that stored its result, `MOV moffs` using `ES`, a
missing `TEST AL,imm8`, and `REP` string ops not polling per element) - see
[oracle.md](oracle.md).

The next step in this phase was the per-function harness - one function replayed from a
recorded state on both sides - and it is in place now (below).

### Per-function harness (P7, done)

`tools\oracle\function-diff.ps1` turns the differential into a per-function one and
reports the coverage in the README:

1. **Record** - `partN-oracle.exe ... --frames N --state-dir DIR` writes a *fixture* the
   first time the program enters each function.  `DIR\fn_XXXXXX.bin` is the whole
   machine state at that moment: registers, guest RAM, the four planes and every video
   register, the PIT/OPL/clock phase, the DOS handles/heap and the BIOS cursor
   (`src/recomp/state.c`; one named field each, memory and the planes RLE-compressed,
   about 0.55 MB per function).  Existing fixtures are not overwritten, so the attract
   loop, a played game and any later scenario accumulate coverage.
2. **Replay** - `partN.exe ... --state F --state-out G` restores the fixture and calls
   that one function; the replay ends at the first `RET`/`IRET` the function executes at
   its own level (what the generated code turns into a C `return`; `CALL`s inside the
   body nest, an injected handler's own `RET`s do not count) or when `--call-polls`
   (default 2 000 000) is spent, which is what a function that waits for the timer, the
   retrace or a key hits.
3. **Compare** - `--diff-state A --diff-state B` prints every difference: registers by
   name, guest memory by linear address, the video planes per plane and offset, any
   other field by name.

`--call ADDR` replays a function other than the one the fixture was recorded at
("synthetic entry"), which is how code the shipped data never runs is compared as well -
and with several base states spread over the run, with different registers, so the
branches that depend on the arguments are taken too.

Three outcomes say nothing about the translation and are reported as such rather than
counted as failures: a **data entry point** (a table or font the pre-disassembly turned
into a function - the interpreter refuses its first bytes and the game never calls it), a
**self-modifying** call (`code=N` > 0: the function overwrote its own code segment, which
the interpreter follows and the generated C cannot) and a **wild jump** (a computed call
that landed on bytes that are not an instruction - only reachable when a synthetic entry
hands the function a garbage pointer).  A difference with `code=0` and no wild jump is a
bug, and there are none.

## What was wrong (fixed over the sessions so far)

These were the bugs that kept the game from drawing anything, or from being playable.
Each one is worth knowing before touching the recompiler again.

0. **Self-branching delay loops never polled.**  `EmitC` treats a backward branch as a
   loop head and calls `host_poll()` there, but it required `target < address`, so a
   `LOOP $` (Ghidra lowers it to a conditional branch to itself, e.g. the `0x7a1` loop
   of the OPL delay `FUN_0000_079e`) got no poll.  Guest time therefore did not advance
   inside the game's busy-wait loops and no interrupt could be delivered there: the
   AdLib probe timed out with the same value it started with and sound was never
   detected.  The test is `target <= address` now.
1. **The guest stack leaked two bytes per call.**  Ghidra's p-code for `CALL` pushes
   the return address (`$SP -= 2`, store), and `EmitC` emitted that - but the `RET`
   was translated to a plain C `return`, dropping the `$SP += 2`.  Every function that
   balances `PUSH`/`POP` around calls then restored the wrong slot: the OPL detect at
   `FUN_0000_0752` ended with `DS = 0x0400`, so the allocation table at `DGROUP:0xdb`
   read zero, no heap block was handed out, every `file_load` wrote into segment 0 and
   the shape decoder `FUN_0000_561c` (which shifts the 4-byte map header off a buffer
   in `[0x79]`) overwrote the interrupt vector table.  The sprite blitter then looped
   on a garbage shape header - the old "guest stalled in `fn_002e8b`".
2. **A function body that fell off its end did not continue.**  `FUN_0000_079a` has no
   `RET`; it runs into `FUN_0000_079e` (the OPL delay).  The generator emitted nothing,
   so the delay loop was skipped and another return address leaked.
3. **Unique p-code temporaries were split by size.**  Ghidra truncates a temporary by
   reading the same offset at a smaller width (`$U8500:2` of `$U8500:4`); naming them
   `u8500_2` / `u8500_4` made the narrow read an uninitialised variable.  That produced
   a garbage `CS` for `CALL DX`, which turned into `call_near(0x90cb)` - a wild jump
   into the middle of a function (one byte into the data that precedes it).
4. **`CS` for an indirect call came out as 0.**  Ghidra derives the (unchanged) code
   segment of a near call from the return address, `(inst_next >> 4) & 0xF000`, which
   is 0 in the imported image.  It is now emitted as `g_cs`, which also keeps the
   interrupt vector installs correct (`0000:0b24` must stay `1000:0b24`).
5. **`SUBPIECE` truncated before it shifted.**  `EmitC` emitted
   `out = (uint16_t)(uint64_t)x >> 16`, and the destination cast binds tighter than
   `>>`, so the shift ran on the already truncated 16-bit value: the high half of every
   16-bit `MUL` (DX) came out as 0 (31 sites in PART2, none in PART1).  `FUN_0000_512b`
   computes the scroll offset as `y * 320 + x` and keeps the carry of the product in
   DX, so the CRTC start address lost 0x4000 and the demo level scrolled differently
   from the original - the oracle showed it at frame 21 (`crtc[0c]=3d` vs `7d`, same
   `[0x5c4e]`).  The shift is parenthesised in `EmitC.java` now.
6. **A spawn handler was emitted with only its first three instructions.**  The compiler
   pads functions to even addresses with one `0x00`; after a `RET` the pre-disassembly
   sweep folded that byte into a fake instruction, so every following instruction sat one
   or two bytes off and `ExtraEntries` could only lay out `0xb724` up to `0xb72f` (the
   body runs to `0xb752`).  The decompiled C *did* show the whole handler - the
   decompiler re-decodes what it needs - but `EmitC` walks the function *body*, so the
   `CALL 0x6bcb` and the six object-field stores after it were missing: the demo level's
   containers were never initialised and the first state divergence appeared at frame
   15 484.  The same misalignment left `0xad4a` and `0xb582` (text boxes that the code
   `CALL`s) as orphan code that no function owned.  The entry list has `force ADDR END`
   lines for the three ranges now; PART2 has **0 orphan instruction bytes**, and `EmitC`
   prints a warning for any body that ends without control flow and without a successor
   function, so this cannot go unnoticed again.
7. **`AF` was never written and `CF` after `ADD`/`SUB` was always 0.**  Two independent
   p-code lifts were wrong.  Ghidra's x86 language does not compute the auxiliary carry
   (`# AF not implemented` in `ia.sinc`), so `ADD/ADC/SUB/SBB/CMP/INC/DEC/NEG` left
   `R8(0x204)` alone while `AAA` at `0x5ec5` (the score's decimal carry) and `PUSHF` read
   it - the score digits at `DGROUP:0x518`/`0x636a` were 7 too high from frame 15 669.
   `EmitC` now emits AF itself, exactly like `src/oracle/cpu86.c` (bit 4 of
   `a ^ b ^ result`), in front of the `INT_CARRY`/`INT_SBORROW`/`INT_SCARRY` helper op so
   `ADC`/`SBB` still see the incoming CF.  And `INT_CARRY` was emitted as
   `R8(0x200) = (uint8_t)((uint64_t)a + b) > 0xffffULL;` - again the destination cast
   binding tighter than the comparison - so CF came out 0 for every 8-bit sum and the
   camera scroll lost its `INC DX` at frame 16 605.  Same family as the `SUBPIECE` and
   `SAR` bugs: parenthesise anything that must be computed before it is truncated.
8. **The last level spawned no enemies: its spawn "create" handler was one byte off.**
   The spawn tables at `DGROUP:0x6b82/0x6c32/0x6ca2/0x6d1a` are 224 records of eight
   bytes - `{handler, draw, create, param}` - indexed by `map_cell - 0x20`.  `0x56ea`
   copies `handler`/`draw` into the task record and `CALL [BP+4]`, the `create` entry.
   Every world's table has a record whose create function is `0xe31e`; the cell is
   `0x53` in world 0, `0x3d` in world 2, `0x2f` in world 4 and **`0x20` in world 6**.
   `0xe31e` is preceded by the compiler's `0x00` pad byte at `0xe31d`; the linear sweep
   folded that pad into a fake instruction, so Ghidra laid out `fn_00e31d` from the pad
   and the real entry `0xe31e` was not an instruction of it.  `call_near(0xe31e)` then
   hit `bad_entry` and fell into the misaligned body (`ADD BH,AL`, ..., `XCHG AX,SP`,
   ...), which replaces the guest `SP` with `AX` (a cell coordinate), wrecks the caller's
   stack and leaves the object record uninitialised.

   World 6 map C - the game's last level - has 100 cells of `0x20` and the spawn horizon
   reaches one immediately at level start, so the very first spawn triggers it.  The
   level-12 run (menu at frame 7 000, `F12`, `Enter` at 7 300 to skip the world intro)
   first differed from the oracle at **frame 8 858**: the first task record
   (`DS:0x1d8c`) was `0x00` instead of `0xff`, its object (`DS:0x1d91`) was all zero
   instead of `[SI]=1` with the fields `0xe31e` writes, the tile-scan position
   (`DS:0x6b6a/6b6c/6b6e`) was left at `0/1/2` instead of `0x2e/0x0f/0x2e1e`, and the
   stack at `SS:0x170..` had different saves - that is the "little jump" the ship made:
   the corrupted `SP` and scan state, not a separate bug.  The runtime's call trace
   (`... 005731 0056ea`) names the tile script -> spawn task -> create call.  The bug was
   latent in every world; the attract loop hit the same cell at frame 100 098 of a long
   run and then died with "Memory allocation failed".

   `tools/ghidra/entries/part2.txt` has `force 0xe31e 0xe332` now.  `forceWindow` also
   drops a function that merely *overlaps* the forced range (with its bytes before the
   range), so the pad-byte artifact `fn_00e31d` is gone instead of surviving as a
   one-byte function.  Verified against the oracle: 15 000 frames of level 12 hash
   identically frame by frame (guest RAM, VGA planes and registers), and replaying
   `fn_00e31e` alone from its recorded entry fixture (`--call e31e --state ...`) gives
   `state diff: identical`.  See [oracle.md](oracle.md) for `ORACLE_CHEAT_HOOKS`, which
   lets the oracle run the same scripted level start.

Two more, in the runtime and the analysis:

* **Gameport**: port `0x201` returned `0x00`, so `FUN_0000_0ebe` read every button as
  pressed and the intro left after three ticks.  It returned a constant `0xf0` (buttons
  up, axes timed out) after that; the axes themselves were modelled later, see "The
  joystick works".
* **Mode X**: the renderer treated mode 13h as a linear framebuffer.  With chain-4 off
  every byte is one byte of *one* plane chosen by the map mask, and four pixels share
  a byte position; the picture was a 4:1 smear of the last plane written.
* **One handler was still one byte off** (`0x99a4`, the alignment byte at `0x99a3` was
  taken as the function start).  The action table at `DGROUP:0x921c/0x9224` points at
  it, and `0x99a4` was not inside any of the scanned pointer-table ranges, so
  `ExtraEntries` did not see it.  It is a listed entry now.
* **Line compare and pixel panning** were ignored, and even once modelled the split sat
  at the wrong row and restarted the wrong window: the CRTC register counts scanlines
  while mode 13h runs the BIOS's 400-line timing (two scanlines per memory row), so the
  level's `0x17e` split falls at picture row 191; and on the match the adapter resets the
  memory address counter and the panning to 0, which is where the game keeps its status
  panel.  The renderer used the raw value (so the split never fired) and read below it
  from the scrolled window; the last 8-9 rows showed leftover tile memory - the garbled
  band under "GET READY" and in a level.  `split_row()` now applies the same
  `(line_compare + 1) / lines_scaled` mapping DOSBox uses and `row_base()` restarts the
  lower part at offset 0 with panning cleared.  A display-model fix, so the oracle and
  the recompiled build agree before and after it.
* **`SAR` came out as a logical shift.**  `EmitC` emits `out = (uint16_t)<expr> >> n;`
  and the destination cast binds tighter than `>>`, so the value was converted to
  `uint16_t` *before* shifting and `(int16_t)x >> n` (`INT_SRIGHT`) shifted in zeros.
  The game decides the joystick direction with `SAR DX,3` on the delta between the
  current and the centre axis count (`0x0eec`), so both directions came out as the
  positive one; the 42 `SAR`s in PART2 (sprite row maths, level-intro scans) happened
  to see non-negative values and drew exactly as before.  The shift is parenthesised in
  `EmitC.java` now (`(uint16_t)((int16_t)x >> n)`); `PART1` has no `SAR`.
* **`IDIV`/`INT_SREM` came out as *unsigned* divides.**  The same precedence trap as
  `SAR`: `EmitC` emits `out = (uint32_t)(<dividend>) / div_guard(<divisor>);` and the
  destination cast binds tighter than `/`, so the dividend was converted to `uint32_t`
  first and the whole expression became an unsigned division (`div_guard` used to cast
  the divisor to `unsigned` as well, which had the same effect).  It never showed up in
  a state diff because the level loop only divides non-negative values - until the ship
  steers: `FUN_0000_60ba` decays the mouse velocity with `AX = vel*8 / 9`
  (`0x61ad`-`0x61bc`), and for a *negative* velocity (any movement up or left) the
  unsigned divide produced e.g. `0x1C71C6BC` instead of `-96`.  The result went back
  into the velocity, then into the integrator, and the ship moved **115 pixels in a
  single frame** - the "random teleporting" that looked like a broken mouse.  The
  division and the remainder are parenthesised in `EmitC.java` now, and `div_guard` is
  `((d) ? (d) : (__typeof__(d))div_guard_zero(0))` so it cannot change the operand type.
  Verified with the interpreter: 18 300 frames of a level with mouse steering into all
  four directions are bit-identical, and a single delivery of 44 000 counts (which used
  to teleport the ship 131 pixels) now leaves it where it belongs.

### The one that made the game "unpredictable": the timer calibration

The symptom was that screen transitions stuck about half the time - Enter at the intro
faded to black and never reached the title picture, "1 player" never reached the level -
and that the same run repeated could behave differently.  It was not the input and not
the screen loading: it was the emulated **time base**.

`FUN_0000_0c38` (`timer_install`, `0x0be6`) *calibrates* the game's timer at every
screen start: it times 398 display-enable periods (`3DAh` bit 0, `FUN_0000_092f`/`0938`)
with the PIT counter and stores the count in `DGROUP:0x5c44`; the timer ISR then
reprograms the PIT with it (`FUN_0000_0bfa`).  The runtime sampled `3DAh` from
`g_vtime`, which only moves in 50 us steps, while a real adapter's scanline is ~32 us -
so the bit 0 window (`frac(line) < 0.75`, ~28 us) was *shorter than the clock step* and
aliased.  The measured count came out at 0x0404 (1028), 0xbfbf (49087) or 0xf9fa
(63994) depending on the phase the measurement happened to start in, i.e. the game's
own tick rate was anywhere between 19 and 51 Hz from run to run on identical code.

At the low end it is fatal: a 1028-count divisor arms the ISR at ~1.1 kHz, and every
tick of `timer_isr` starts by *waiting for vertical retrace* (`FUN_0000_091d`), so each
tick consumes a whole frame of guest time.  The machine then spends ~99% of its time
inside the interrupt (measured: 94 313 outer polls out of 14 869 473, `outer=` in the
exit report), the program advances a few hundred VGA bytes per second, the palette is
left where the fade-out put it (all black) and the picture freezes - with the ISR still
ticking, which is why the naive "guest stalled" detector never fired.

The first fix is in `src/recomp`: `guest_time_fine()` (the same virtual clock with the
poll resolution kept, one poll = `--quantum`/64) now feeds both `3DAh` and the PIT
counter, the counter honours the 8253 latch command (`OUT 43h,0`) that `FUN_0000_0c0b`
issues before reading its two bytes, so both bytes come from the same instant, and the
calibration became reproducible.  That part stands.

### Running at the wrong speed: the display-enable period and the tick phase

The calibration being *stable* was not the same as being *right*.  To make it stable the
same fix had modelled one display-enable period as "exactly two clock steps", i.e. 100 us,
and the CRT ran 60 frames of 449 scanlines a second.  A real mode 13h adapter produces a
blanking pulse **once per scanline** - 100 characters of 8 dots at 25.175 MHz, 31.78 us -
and 449 of those scanlines make a 70.09 Hz frame.  Nobody noticed, because 49 900 counts
is a perfectly plausible number and the game ran: it ran its logic at 23.9 Hz instead of
70.09 Hz (measured then: 2 403 ticks in 100.75 s), i.e. **everything the game advances -
scroll, ship, objects, the intro's timeline - moved at about a third of its real speed**.
The picture itself was never affected, which is what made it look like "the game is just
slow" rather than like a bug in the video path.

How the real number is produced: the beam in `src/recomp/vga.c` now comes out of the CRTC
registers (mode 13h: 100 characters of 8 dots at 25.175 MHz, 449 scanlines - `vga_crt_update`),
`3DAh` bit 0 is the blanking output with one pulse per scanline and held high through the
vertical blanking interval, and the PIT counter reads that same clock through
`guest_time_fine()`.  `FUN_0000_0c38` starts its measurement inside the vertical blanking
(its first wait for bit 0 returns at once there), so it measures 398 pulses *plus the
blanking it started in*: ~16 500 counts = 13.8 ms, which is 97% of a frame.

That last detail is the whole point: the divisor is *just under one frame*, and the tick
handler waits for the retrace (`FUN_0000_091d`) before re-arming the PIT (`FUN_0000_0bfa`).
So the counter's phase has to be modelled, not just its rate - the runtime used to add
`dt * 1193182 / divisor` to an accumulator and fire from a free-running rate, which
ignores the re-arming and can never lock to the frame.  It now raises IRQ0 from the
counter's own phase (one request per programmed period, quiet until the handler reprograms
it), so each tick starts at the top of a frame: **one game step per displayed frame,
70.09 Hz** (measured: 2 989 ticks in 42.8 s, and 5 989 in the 85.6 s of 6 000 frames).

Checked against DOSBox-X 2024.07.01 (`cycles = 20000`) with the game's own pictures as the
clock, since the emulator's `3DAh` reads cost it too much emulated time to be a usable
reference for this measurement: the title/menu is on DOSBox's screen at 96 s and is this
build's frame 7 000 (99.9 s); the demo level at 160 s is this build's frame 11 200
(159.8 s, same HUD readings).  The few seconds are DOSBox's boot and loading time.  A
35 Hz tick would put both pictures at twice those times, so the attract loop's pacing also
rules that out.  The code is in `crt_update`/`status_phase` in `src/recomp/vga.c` and
`pit_deliver_ticks` in `src/recomp/machine.c`.

Because that was a runtime (machine model) bug and not a translation bug, the
recompiled build and the oracle agree before and after it; they now agree on a
*stable* timeline instead of a randomly chosen one, and 4 000 frames of PART2 (plus all
643 of PART1) still hash identically with the corrected time base.

## Blockers

### A. Odd game modes have no spawn table (data, not a runtime gap)

`FUN_0000_1528` (level start) calls `FUN_0000_5646` with `AL` = the **game mode**
(not a level number): `FUN_0000_1016` - the attract/front-end driver - counts `CL`
from 0 to 7 and passes it in `AL` to `FUN_0000_1068`, which stores it in `DGROUP:0x103`
and keeps it in `AX` (`XOR AH,AH`) for the level start.  `FUN_0000_5646` then does
`[0x6b70] = word[0x6b72 + mode*2]` and clears the 128 task records at `DGROUP:0x1d8c`.

The table is read as `word[0x6b72 + AL*2]` with `AL` = the mode and the four valid
entries are `6b82 / 6c32 / 6ca2 / 6d1a` (spawn sets for modes 0, 2, 4 and 6); the odd
slots are zero in the shipped image and nothing in the disassembly writes them (the
only references to `0x6b70..0x6b80` are the table base, the store in `FUN_0000_5646`
and the `ADD BP,[0x6b70]` of the tile script), so a mode with no table spawns nothing.
The same `AL` selects the music file ("SONG0<mode>.ZMP"), so the mode is really a
"world/game type" index.

`FUN_0000_1016` only advances the mode when `DGROUP:0x52bc == 4` (attract mode): in a
played game `CL` starts at 0 and is incremented only after `FUN_0000_1068` returns
without carry, i.e. after a level is finished.  A game started from the menu therefore
stays at `mode=00 spawn_table=6b82`; the attract loop walks modes 0 -> 1 -> 2
(`DGROUP:0x103` is written with 00, 01, 02 over the 60 000 frames) and reaches the
odd ones, and so does a played game after its first completed level.

The per-frame update `FUN_0000_13e0` calls the tile script `FUN_0000_5731` **only when
the mode is even** (`TEST [0x103],1` at `0x13ee` jumps over the call), so a running
level never spawns from a zero table.  The four level-intro functions that *do* scan
the map are exactly the odd ones - `0x1693` -> `0xf58e`, `0x16af` -> `0xf670`,
`0x16f0` -> `0xf6d6`, `0x171b` -> `0xf713` (modes 1, 3, 5, 7, table at `0x5e8f`), each
calling `0x5731` over a fixed map range - so an odd world's "download data" intro builds
its picture out of an empty set.

An earlier build printed

```
machine: entry 3a52 is not an instruction of fn_003952 (from ... 0056ea)
machine: entry 2079 ... 4f52 ... 5245 ... 6d65 ... 726f ...
```

and drew garbage sprites in those intros.  That was **not** the data: the `0x5245 /
0x4f52 / 0x3a52 / 0x6d65 / 0x726f / 0x2079` values are the ASCII words of the
"ERROR: Memory allocation failed!" string at `DGROUP:0x0000`, which the tile script only
reads when its arithmetic is wrong.  With `CF`/`AF` correct (see bugs 6 and 7 above) the
same intros - mode 1 starts at frame 32 078 in the attract loop - run with **zero**
runtime reports, render the world being built, and the oracle agrees frame for frame, so
this is the original program's behaviour: an odd mode has no spawn set, so its world
stays empty.  Nothing in the repository is patched and `assets/install` stays pristine.

What is still open here is a question about the game data, not about the port: whether
the retail odd worlds were meant to look like that (the level-intro text, music and the
special cases at `0x1528`/`0x5a16`/`0x5bde` for modes 3, 5, 6, 7 suggest content that the
shipped tables do not back), and whether a *played* level reaches its end and hands over
to mode 1 with the same empty result.  DOSBox-X can answer the first one by playing the
same intro.

### B. Screen composition: timing (done)

Line compare and pixel panning are modelled, and the level's "rectangle where two
pictures meet" turned out to be level art (the lower half of the demo level is a very
dark rock fill: `(8,0,0)`, not black).  The remainder was **timing**: the dump used to
read the CRTC registers and the planes live, at the moment the frame counter ticked,
which is not synchronised to the guest's page flips - and the windowed frontend even
read them from another thread while the guest drew, so a picture could mix two frames.

`vga_frame_poll()` now latches the display state (planes, CRTC, sequencer, graphics
controller, attribute controller, DAC and video mode) once per frame, when the
emulated beam reaches the CRTC's vertical retrace start (line 412 of 449 in mode 13h),
and every
renderer reads that snapshot (`vga_dump_ppm`, `vga_frame_rgba`).  A frame the guest is
still drawing is simply shown one retrace later, exactly like a CRT; the latch count
is printed as `frames latched=`.  Which frames change is now well defined: the ten of
160 sampled frames that differed from the old build were the ones where the guest drew
during retrace.  `--dump-vram` still dumps the **live** state, which is what makes it
good for telling a drawing bug from a display bug.

The window then has to *present* those latched pictures.  That used to follow the latch
(wake on it, compose, `DwmFlush()`), which let the phase of the two clocks decide what a
refresh showed and put a picture on screen that was 22.4 ms old on average; the presenter
now walks the compositor's refresh grid and composes the newest picture just before each
deadline (9.6 ms mean picture age, one compose per refresh).  See
[enhancements.md](enhancements.md#3-60-hz-presentation-every-refresh-shows-the-freshest-game-state).
What stays: the guest's 70.09 Hz states are quantised to whole framebuffer rows and
pixels, so a 60 Hz refresh can only show 60 of them - one in seven is not displayed, and
one refresh in six shows a two-step jump instead of a one-step one.

### C. Sound (done)

`snd_opl_init` (`FUN_0000_0752`) decides "AdLib present" by comparing `BX` with
`0xC000` after reading port `0x388`: reset both timers (reg 0x04 = 0x80), read the
status (expect 0x00), start timer 1 with preset 0xFF (reg 0x02 = 0xFF, reg 0x04 =
0x21) and read the status again (expect 0xC0).  The runtime models the two OPL2 timers
(80 us and 320 us steps, flag bits 0x40/0x20, IRQ bit 0x80, masks latched by the reset
write) and the probe succeeds; `src/recomp/opl.c` then synthesises the nine 2-operator
channels into a stereo stream that `--record` saves as a WAV and the windowed frontend
plays through waveOut.

The operator numbering is the OPL2 one: a channel's two operators are addressed by
`slot` and `slot + 3` in every register group, with the slots of channels 0-2 at
`0x00-0x02`/`0x03-0x05`, channels 3-5 at `0x08-0x0a`/`0x0b-0x0d` and channels 6-8 at
`0x10-0x12`/`0x13-0x15`.  The player writes exactly those 18 slots, and each carrier's
`0x40` (TL) and `0x60`/`0x80` (AR/DR/SL/RR) writes *are* the note's level and envelope.
An earlier table listed `0x18..0x2a` for the second half of the operators: every carrier
write of the guest (`0x03-0x05`, `0x0b-0x0d`, `0x13-0x15`) was dropped and the synth
paired each channel with the wrong operator, six of which were never written at all and
therefore attacked from AR=0 - the music started quiet and swelled over about half a
minute until those operators reached full level, then stayed loud.  `--record` shows it
as a rising RMS; with the correct table the level is flat (the song's own dynamics are
all that is left).

The waveOut ring in `src/recomp/sound.c` hands the device four 40 ms buffers: it
prepares the headers once at open (`waveOutPrepareHeader`; a header that is not
prepared makes every `waveOutWrite` fail with `WAVERR_UNPREPARED`, which is total
silence) and fills a buffer again only after the driver marks it `WHDR_DONE`.  Playback
starts once the ring holds four chunks, so the device begins with real audio instead of
a burst of silence.  The state dump reports the path as
`audio: out=1 writes=N errors=0 starved=0 played=SS.Ss`: `out` is the open device,
`writes` the buffers the driver accepted (x40 ms should equal the guest time), `errors`
the failed writes and `starved` the buffers that had to be padded with silence because
the ring ran dry - a non-zero `starved` means the host cannot synthesise as fast as the
card consumes.

The soundtrack can be replaced: `[Sound] Music=Remaster` (the default) plays the
remastered `.OGG` of the song the guest is playing from `assets/music` and silences the
OPL2 music (the effects stay the guest's own), `Original` plays the AdLib music.  The
guest's player stays the clock - `music.c` learns the song from the `*.ZMP` opens and
mirrors the player's start/stop/loop events - and a missing `.OGG` falls back to the
OPL2 music with a warning.  See [enhancements.md](enhancements.md#12-the-remastered-soundtrack-music-row-sound-music).

Still to do in this area:

* the synth is an approximation: envelopes use a `rate_time()` curve instead of the
  chip's exponential tables, KSL is a dB-per-octave estimate, and **rhythm mode is
  ignored** (the player sets `0xBD` bit 5 but never triggers the percussion bits, so
  no sound is lost today).
* `FUN_0000_00fc` (TopSpeed delay calibration, `MUL ES:[0]` / `DIV BX`) no longer
  divides by zero - the PSP carries the `int 20h` / `int 21h; retf` stubs DOS installs,
  so the product is non-zero - but the calibration itself is only an approximation.

### D. Input (done)

`--press FRAME:SCAN[:HOLD]` now sends the make code and, `HOLD` frames later (default
6), the matching break code, because the game reads the key-state array
(`DGROUP:0x5c56 + scancode`, `0xff` = down) for directions and pops the make-code
queue at `DGROUP:0x5cd8` for Enter/Escape:

| scancode | key | menu effect |
|----------|-----|-------------|
| `0x48 / 0x50 / 0x4b / 0x4d` | arrows | move the selection (only where the game enables it, see below) |
| `0x1c` | Enter | confirm (also the `Alt` state bit 0x10) |
| `0x01` | Escape | leave the menu |

Verified: the menu pass of the attract loop starts at frame ~7 050 and
`--press 7100:1c` starts a 1-player game (the level itself begins at frame 10 048,
`spawn_table=6b82`).  The
windowed frontend sends the same scancodes from `WM_KEYDOWN`/`WM_KEYUP` through
`input_inject()`; the guest thread delivers them in `host_poll()`, so the guest's
`int 9` handler always runs on the guest thread.

> The port extends this menu with one entry, CUSTOM OPTIONS, by rebuilding the glyph
> list the guest renders and giving the rows the same animation state its own text
> builder would (see [enhancements.md](enhancements.md)); the menu keeps its font, its
> marker sprite and its letter-by-letter flight, and the new row arrives with it.
> Keyboard/stick navigation, the repeat delay and the "press to skip the animation"
> fast-forward (`0x7bbd`) all stay the guest's; the mouse's motion no longer reaches it
> on these screens (change 6 draws a real cursor instead, and a click confirms the row
> under it).  The port only takes the confirm
> once its list is up *and standing still*, and only then hides the mouse/gameport
> buttons.  While the text flies in a key or a button is passed straight through, so
> skipping works; `0x844f` gating means a press in that window cannot start a game.  A
> button that is already down when the menu appears is not a press (the port seeds its
> edge detector with the current state, like the guest's own `0x8454 & 0x10` latch), and a
> press the port has taken stays hidden from the guest until it is released - otherwise the
> page it opens (which starts its own animation, so the port briefly stops owning the
> confirm) would read the same press again and confirm row 0.  The examples above still
> start the same games.

The direction bits only reach the menu selection when `DGROUP:0x844f` is 1: the
selection code does `AND CL,0x30` at `0x7b08` otherwise, so the command `0x80df` that
sets the flag decides whether up/down move the highlight.  In the attract loop's menu
pass it is 0, so only confirm and back act there - the demo never navigates its own
menu.  That is the program's behaviour (the oracle agrees frame for frame), not a gap
in the runtime.

The **mouse** is a second, parallel path (`int 33h`, see `0x0fb2`/`0x0fd1`/`0x0fe6` in
the map below).  Every input read calls `FUN_0000_0fe6`, which returns the motion since
the last call in `AX`/`BX` and the button bits `0x10` (left) / `0x20` (right) in `CL` -
the same bits the arrow keys and Enter/Escape produce.  In a game no driver cursor is
ever drawn and the game needs nothing but motion, position and buttons; on the menu
screens the port hides the motion and plays a cursor of its own (change 6 in
[enhancements.md](enhancements.md#6-a-real-cursor-in-the-menus)):

* `--mouse FRAME:DX:DY[:BUTTONS[:HOLD]]` posts motion (and buttons, `1` = left,
  `2` = right, held `HOLD` frames) at a frame; on a menu screen the motion moves the
  port's cursor by guest pixels and the click confirms the row under it.  `--no-mouse`
  reports "no driver".
* The window grabs the pointer for as long as it has the focus, keeps it invisible and
  clips it to the picture.  The motion it forwards is the raw device report
  (`WM_INPUT`): the game integrates it (`FUN_0000_60ba` keeps a leaky velocity, decays
  it with `vel*8/9` and turns the change of the integrated position into the direction
  bits), so it has to be the device movement itself.  A difference of two cursor
  positions is not that: after a `SetCursorPos` - which is how a grabbed pointer is
  normally kept inside the window - the messages already queued still carry the old
  position, and their difference is a bogus step of a few hundred units.  Raw input
  also means no pointer acceleration and no screen edge that clamps the cursor while
  the device keeps moving.  `Ctrl+F10` releases the grab and takes it again;
  `--no-grab` starts released, and then `WM_MOUSEMOVE` is mapped from the letterboxed
  blit rectangle to guest pixels as before.  `WM_LBUTTON*`/`WM_RBUTTON*` and the raw
  button flags set the button bits, and losing the focus releases the pointer and the
  buttons.
* One `fn 0Bh` call hands over at most `MOUSE_STEP_MAX` (512) counts per axis.  Motion
  heaps up while the guest does not poll - level fades, respawns, the menus - and the
  game turns `n` counts into about `n/144` pixels of ship movement in one step, so an
  uncapped delivery of tens of thousands of counts moved the ship by the maximum the
  steering code allows, 255 pixels, in a single frame.  Motion beyond one frame's worth
  is dropped; the ship follows the mouse instead of jumping after a pause.

Verified: `--mouse 14800:0:0:1` starts the 1-player game (level at frame 15 206).  With
a real game (control source 1 = `[SI+0x1ff]`, speed 1) a stream of `--mouse F:3:0`
moves the ship right with `vel_x` 2, 11, 21, 29, ... 53 and `acc_x` 2, 17, 53, 106,
... 918 - one pixel per step, no jump - and `--mouse F:0:3` does the same to `vel_y`
and the ship's Y; when the stream stops the velocity decays 53, 41, 36, 32, 24, ... and
the ship glides to a stop.  A single `--mouse F:0:-20000` is cut to 512 counts and moves
the ship a few pixels instead of the 131 it used to jump.  In the window, `WM_INPUT`
reports reach the guest path: `mouse: 2296 reports, largest step 13,9 units` for a
synthetic 3-unit stream, and the raw reports are the device counts themselves (an
injected step of 5 units arrives as `lLastX` = 5).  The exit report counts the stream
(`mouse: N reports, largest step X,Y units`) and the state dump shows what the guest
took out of fn 0Bh (`motion=CALLS/UNITS`).  `SHIP_WATCH=1` reports any single step of
the player ship larger than 12 pixels with the guest call chain that stored it, the
camera and the steering accumulators - that watchdog is what pinned the teleporting to
the unsigned `IDIV` (see above), and it stays in as a cheap regression check.

The **joystick** is the third path and needs no help from the game: `FUN_0000_0e7c`
probes port `0x201`, keeps the counts of the first probe in `DGROUP:0x5d94` as the
centre and stores `0x0f` in `DGROUP:0x5da4` when the axes respond; every later read
(`FUN_0000_0ebe`) recomputes the counts and turns `(count - centre) >> 3` into the same
bits the keyboard and the mouse produce, plus the two button bits.  The runtime models
the 558 one-shots behind the port (24 us + 11 ns per ohm) and counts one tick per port
read, because the guest measures them with a counting loop (`FUN_0000_0f82`); see
"Verified working".  `--joy FRAME:X:Y[:BUTTONS[:HOLD]]` drives it headlessly and frame
`0` sets the position the boot probe takes as the centre; the window posts a real stick
from `joyGetPosEx` (`--no-joy` keeps it out), calibrated and centred at rest and with its
d-pad and face buttons mapped (change 18 of
[enhancements.md](enhancements.md#18-gamepads-the-stick-the-d-pad-and-the-fire-button));
`TUBULAR_JOY_LOG=1` traces what it posts and what the guest makes of it.

Both ports are modelled: `--joy2 FRAME:X:Y[:BUTTONS[:HOLD]]` is gameport B and the window
reads joystick 2 into it, so two players can each fly with a stick (the OPTIONS page's
Joyport1/Joyport2).  A port nobody reported a stick for keeps its axis bits low and so
times out at once - the headless and oracle builds therefore behave exactly as before
unless `--joy`/`--joy2` is given, and `--mem-hash` is unchanged.  The window reads each
pad on its own thread (~700 a second) and holds every direction, button and `Esc` for
30 ms, because the guest samples the gameport once per frame (70 Hz) and its menus move
on the edge of a bit: read on the presenter's beat the pads got only 31-43 polls a second
and quick taps were lost.  `--mark ADDR` (hex) prints the frame at which a function is
entered and is the quickest way to time input against the front end.

### E. Save games (storage done, flow not verified)

The menu loads `hof.dat` into `DGROUP:0x86be` (`FUN_0000_7d03` -> `0x0800`) and writes
it back from `FUN_0000_7946` at `0x7a1e` through `file_open_write` (`0x082b`: int 21h
`AH=3Dh` with `AL=0x11`, `AH=3Ch` create on failure) plus `dos21_write` with
`CX=0x37` - 55 bytes, the size of the shipped `HOF.DAT`.  That path is only reached
after a name was typed into the hall of fame (`[0x879c]` counts the typed characters),
so the attract loop and a normal game never write.

What the runtime does about it: `assets/install` is read-only.  A create, an
update-open and a delete go to the save overlay (`--saves DIR`, default `saves/`);
the first write seeds the saved copy from the installed file, and a read prefers the
saved copy.  Checked out of band (a small harness against `dos.c`): create + 0x37-byte
write + read-back round-trips inside `saves/`, an update-open of `OPTION.ZMP` copies
the 3 222-byte file there, and `assets/install/HOF.DAT` keeps its hash.

Still open: play a game to a high score and watch `saves/hof.dat` appear (that also
answers whether the entry screen needs more than the keyboard).

### F. Per-function validation: what is left

`tools\oracle\function-diff.ps1` replays every function on its own in both builds and
compares the resulting machine state (see [../README.md](../README.md#validation-coverage)
for the current percentage).  What it cannot validate and why:

* **Five entry points are not code.**  In PART2 `fn_0090cb`, `fn_0099a3` and
  `fn_00ffcb` are a one-byte alignment pad after a `RET`, a one-byte pad in front of
  `0x99a4` and the junk entry point at the end of the image; `fn_0053f9` is the four
  parameter bytes that the routine at `0x53fd` patches at run time (`MOV CS:[0x53f9],BP`
  and `CS:[0x53fb],AX` at `0x543c`/`0x5447`, read back as `ADD SI,CS:[0x53f9]` at
  `0x5571`), so a synthetic entry there runs the patched bytes while the static
  translation runs the image's `00 00 00 00`; in PART1 `fn_000189` starts
  three bytes in front of real code, in the middle of a data table (its third instruction
  is an x87 `FSTP`).  The game never calls any of them (`docs/status.md` "one handler was
  still one byte off" covers the history); they are listed per program in
  `build/fixtures/<target>/data-entries.txt`.
* **`fn_00c112` is the one open divergence.**  It has no callers - it is an object
  handler reachable only through a pointer table - so it was validated from four
  synthetic states: three match byte for byte, one (`build/fixtures/part2/fn_00f887.bin`)
  ends with 11 bytes of a garbage-segment write, one OPL register and the stack
  registers different.  Its body ends in `MOV DX,[SI+0x1c]; CALL DX`, i.e. a computed
  call with an address from a data structure that a real caller would have filled in;
  with a garbage pointer the two builds execute different garbage and stop at a
  different `RET`.  The remaining way to settle it is a *recorded* entry: find the
  pointer table that references `0xc112` and the level/object that spawns it.  Until
  then it is reported, not counted as validated.

### G. Open state divergences (the next things to chase)

* **Nothing is open for the attract loop, the level starts or the outro.**  With the
  original configuration (below) `--mem-hash` is identical for **60 000 frames** of the
  plain attract loop, for the `F1`/`F6`/`F11`/`F12` starts (15 000 frames each, with
  `ORACLE_CHEAT_HOOKS=1`) and for the outro replayed from
  `build\fixtures\part2\fn_00f922.bin`; the replayed fixtures end in a byte-identical
  state too.  The remaining open items are the per-function gap in F (`fn_00c112`, no
  recorded caller) and the 16:9 picture itself, which is verified pixel-wise against the
  4:3 run rather than by machine state (enhancement 5).
* **What the earlier report was.**  The runs that diverged at frame 8 674 (attract),
  7 378 (a level start) and in the outro had the port's own enhancements switched on:
  `build\settings.ini` said `Aspect=16:9` and `Shield=Invul`.  Both change guest state on
  purpose - the wide playfield rewrites the guest's row geometry in the generated C
  (`tools/recomp/patch-wide.py`), the shield writes the player record at `0x5f33` and
  arms the invulnerability timer at `0x6a24` - and the original bytes cannot follow
  either, so the machines differed from the first level start on (RAM only, with the
  picture and the poll counts equal, which reads like a translation bug).  A build from
  the pre-change sources reproduced it simply because those settings were already in
  effect.
* The two "poll placement" clues were artefacts of the same thing:
  * `fn_0007de`'s entry fixture has `clock.polls` 782 in the oracle and 781 in the
    recompiled build because the interpreter polls *before* the `ENTRY()` of a function
    that is also a poll site, while the generated code polls after it.  Comparing the
    poll sequence of the two builds over the first 4 000 polls shows the same count and
    the same outer/inner pattern at every poll; the machine state at those polls is
    identical.
  * the outro's two-byte plane difference at plane offset `0x44d` (frames 7 065/7 066)
    and the four heap-scratch bytes (`0x25c14`, `0x2c544`, `0x2c548`, `0x2c549`) do not
    reproduce on this tree: replaying `fn_00f922` from its fixture is identical frame by
    frame (2 191 frames, 7 065..9 255) both with the pin and with the tree's
    `Aspect=16:9`/`Shield=Invul` before the pin existed.  The values in that report are
    of the family the wide geometry writes (`0x6c` = 108 = 432/4 next to the original's
    `0x50` = 80), so the run that produced them most likely had the wide playfield active.
* **The fix is the configuration, not the runtime.**  A state comparison is only defined
  while the guest runs the original configuration, so the headless frontend pins it
  (`Aspect=4:3`, `Shield=None`) for every comparison mode - `--mem-hash`, `--state`,
  `--state-dir`, `--state-out` - and for an explicit `--parity`, whatever
  `settings.ini` says, and reports it once at boot (`settings: parity run - ... asks for
  Aspect=16:9 Shield=Invul`); nothing is written back.  `shield_hit()` also returns early
  with `Shield=None`, so a shield the *game* hands out no longer arms the port's timer
  when the setting is off.  See
  [oracle.md](oracle.md#state-parity-needs-the-original-configuration).

## Map of the game (verified addresses, PART2)

Addresses are code offsets/segments of the image; `DGROUP` offsets are the operand of
the instruction.  Ghidra shows a data operand as `1000:<offset - 0x30>` (the DATA block
starts at `0x0FFD0`), so a disassembly `refs=1000:8420` is the DGROUP offset `0x8450` -
do not confuse the two when adding runtime reads.

| address | meaning |
|---------|---------|
| `0x0010` | C startup: set DS=DGROUP, shrink memory block, detect sound, init |
| `0x0752` / `0x079a` / `0x07a4` / `0x079e` | OPL2 detect / status read / register write / delay |
| `0x0800` | `file_load(DS:DX name, BX dest segment, CX dest offset)` |
| `0x0882` | own mode-13h setup, then unchain to mode X (SEQ 0x04), CRTC tweaks |
| `0x0903` | `ES = A000`, map mask 0x0F, clear VRAM |
| `0x091d` / `0x0926` / `0x092f` / `0x0938` | retrace waits (bit 3 / bit 0 of 3DAh) |
| `0x0948` | DAC upload (`SI` source, `AL` start index, `CL` count, `OUTSB`) |
| `0x0958` | clear palette tables + upload black |
| `0x0987` | draw text |
| `0x0add` / `0x09ec` | request / step palette slots |
| `0x00ae` / `0x00fc` | `delay()` and its CPU-speed calibration |
| `0x0b24` | timer ISR: EOI, CRTC start address (`0x0855`), retrace wait, PIT divisor (`0x0bfa`), pixel panning (`0x0876`), attr poke (`0x08f6`), callback, `INC [0x5c50]` |
| `0x0855` / `0x0876` / `0x08c5` | CRTC start (`0x0c/0x0d` from scroll/4) / panning (AR `0x13` = `(scroll&3)*2`) / line compare (`0x18`, bits 8-9 in `0x07`/`0x09`) |
| `0x0b7d` | set per-tick callback (`DGROUP:0x5c4a`) |
| `0x0b82` | `set_scroll(DX, AX)`: byte offset `y*320 + x` in `DGROUP:0x5c4c/0x5c4e` |
| `0x0b97` / `0x0bc3` / `0x0be6` | timer start+install / restore / program PIT |
| `0x0c60` | keyboard ISR (reads `0x60`, key-state array at `DGROUP:0x5c56`) |
| `0x0cbd` | install keyboard handler |
| `0x0fb2` / `0x0fd1` / `0x0fe6` | mouse detect+hide cursor (int 33h AX=0/2) / position (AX=3, `/8` units) / motion+buttons (AX=3 + AX=0Bh) |
| `0x0ebe` / `0x0e7c` / `0x0f82` | read gameport / detect it / trigger the one-shots |
| `0x1068` / `0x1528` / `0x13e0` | game run loop / level start / per-frame update |
| `0x13a5` | HUD text: `SI` = the player record (`0x10e`/`0x322`), draws through `0x5e95`/`0x5ed6`/`0x5f09`/`0x5f23` |
| `0x512b` | camera scroll: `DX = high((Y+X)*320)`, `INC DX` on the carry, then `set_scroll` - the level record is at `[0x1d8a]` (`0x0b4b` or `0x536`) |
| `0x5e95` / `0x5ed6` / `0x5f09` / `0x5f23` | decimal digits for the HUD: a 6-digit BCD counter at `[SI+0x1fb]` decremented through the table at `0x7a6e`, `AAA` at `0x5ec5` (needs `AF`), glyph = digit + 7 |
| `0x5646` | level init: `[0x6b70] = table[AL]` from `0x6b72`, clear task records |
| `0xb724` | "create" handler of the spawn records at `DGROUP:0x6b82` (containers in the demo level) |
| `0xad4a` / `0xb582` | text/status box (set `ES` from `[0x77]+0x2940`, then `0x987`) |
| `0x567e` / `0x5998` | task dispatchers (record stride `0x45` / `0x11`) |
| `0x56ea` | spawn task from an 8-byte descriptor `{handler, ?, create, param}` |
| `0x5731` | tile script interpreter (map cell -> spawn or special handler) |
| `0x19c1` / `0x2e9b` / `0x2e1e` / `0x2e8b` | sprite row drawing / row blitters |
| `0x5609` / `0x561c` | "add AH to non-zero bytes" / shift a header off a buffer |
| `0x7946` | main menu (selection index `DGROUP:0x8450`, string pointer `0x8452`, `0x8454` = edge latches, `0x8455` = hold counter) |
| `0x84ca` / `0x876f` / `0x86d1` / `0x86a3` | intro loop, intro timeline, intro render, per-tick callback |
| `0xf887` | intro milestone (picture change) |
| DGROUP `0x0000` | "ERROR: Memory allocation failed!" (not a table!) |
| DGROUP `0x1d8c` / `0x400c` | task records, 128 x `0x45` / 64 x `0x11` |
| DGROUP `0x5c44/0x5c4a/0x5c4c/0x5c4e/0x5c50` | PIT divisor, per-tick callback, scroll offset lo/hi (byte offset `y*320+x`), tick counter |
| DGROUP `0x6b70` | spawn descriptor table base for the current level |
| DGROUP `0x6b72` | per-level spawn descriptor tables (`0x6b82, 0x6c32, 0x6ca2, ...`) |
| DGROUP `0x9142` | action table, 4-byte records `{param, handler}` |
| DGROUP `0x1e2` / `0x4e2` | current / target palette (768 bytes each) |
| DGROUP `0x5bc2`, `0x7e2` | palette slot tables (16 x 8 bytes) |
| DGROUP `0x63b6` | video segment (`A000`) |
| DGROUP `0x103` | game mode / world type (0..7): spawn set and `SONG0<mode>.ZMP` |
| DGROUP `0x52bc` | attract flag (4 = demo loop, drives the mode counter) |
| DGROUP `0x52c2` | number of players, `0x5290` = "AdLib present", `0x5292` = mode |
| DGROUP `0x8450` | menu selection (0 OPTIONS, 1 1 PLAYER, 2 2 PLAYER, 3 EXIT, 4 = the OPTIONS page it switches to) |
| DGROUP `0x5c56` | key-state array, `scancode` -> `0xff` down / `0` up |
| DGROUP `0x5cd6` / `0x5cd8` | keyboard make-code queue (count / 128 bytes) |
| DGROUP `0x5da4` / `0x5da5` / `0x5da6` | gameport axis mask (`0x0f` = detected) / direction+button bits of stick 1 / of stick 2 |
| DGROUP `0x5db0` | mouse driver present (`0xff`, set by `0x0fb2`; clears with `--no-mouse`) |

PART1 has the same graphics/palette library at lower addresses (`0x474` mode set,
`0x53a` DAC upload, `0x764` clear palettes, `0x7f8`/`0x8d1` fade, `0x8e9` fill target).

## Debug toolkit

```
--frames N            stop after N virtual frames (14.27 ms of guest time each, 70.09 Hz)
--dump DIR --every N  write PPM frames
--dump-vram FILE      write the four planes plus the CRTC/sequencer/attr state at exit
--dump-mem L:LEN:FILE write LEN bytes of guest memory at linear L at exit (for state diffs)
--record FILE.wav     write the OPL2 output as a stereo WAV (48 kHz)
--no-sound            make the AdLib probe fail, i.e. behave like a machine without a card
--press F:SCAN[:HOLD] make a key at frame F and break it HOLD frames later (SCAN is hex)
--mouse F:DX:DY[:BTN[:HOLD]]  mouse motion and buttons (BTN 1 = left, 2 = right) at frame F;
                      a menu screen moves the port's cursor and clicks where it points
--no-mouse            make int 33h report "no driver" (the pre-mouse behaviour)
--joy F:X:Y[:BTN[:HOLD]]  gameport A (Joyport1) axes at frame F (0 = left/up, 65535 = right/down;
                          frame 0 = at boot; --joy2 is gameport B / Joyport2)
--no-joy              leave port 201h idle, i.e. behave like a machine without a stick
--saves DIR           writable overlay for saved files (default "saves")
--mark ADDR           print the frame when a function (hex) is entered
--trace               DOS/BIOS/VGA-traffic trace plus DS changes (stderr/stdout); CRTC
                      writes of registers 0x0c/0x0d print the frame and the scroll words
--watchdog            per-second sample of the executing function and video writes
--log-calls N         print the first N function entries with DS and SP
--log-frame N         print the function entries of one frame (both backends)
--mem-hash            one line per frame: hash of guest RAM below the video window plus
                      the whole video-card state, with the running poll and tick count -
                      diff two builds' logs to find the first frame whose state differs
--dump-from N         with --dump/--every: only write frames at or after N
--watch-ds            report the first function entered with a non-DGROUP DS
--quantum US          virtual microseconds per poll cycle (guest CPU speed, default 50)
--wall                pace the virtual clock to the host clock
```

`build\tubular.exe` (the windowed frontend) takes `--scale N` (default 2; the client is
320*N x 240*N and the picture is always fitted to 4:3), `--frames N`
(play N frames, then leave the last picture on screen - this is how the blit path is
tested), `--mute`, `--no-mouse`, `--no-joy`, `--no-grab` (leave the pointer visible and
release it, i.e. map it over the picture instead of capturing it), `--log FILE` (stdout,
i.e. the exit state dump, goes to a file because a window has no console), `--image` and
`--layout`.  `Ctrl+F10` releases and re-takes the mouse grab; `Ctrl+F12` writes a state
capture of the running game to `build\captures` (the function keys `F1`..`F12` themselves
are the main menu's level select of enhancement 7); `Alt+F4` closes the game (the
fullscreen window is a `WS_POPUP` without a system menu, so `DefWindowProc` drops the
`SC_CLOSE` the keyboard driver posts - the port posts it itself and turns every `SC_CLOSE`
into a `WM_CLOSE`); the exit dump names the
grab events (`mouse: grabbed (focus=... capture=...)`) and counts the motion stream
(`mouse: N reports, largest step X,Y units` - the largest single `WM_INPUT` step, so a
value far beyond the device's own reports means something is wrong), while the state
dump's `mouse:` line shows what the guest took out of fn 0Bh (`motion=CALLS/UNITS`).
`TUBULAR_MOUSE_LOG=1` prints every forwarded step (`raw dx dy`), which is how a
steering complaint is pinned to the exact message.

`build\part1-oracle.exe` and `build\part2-oracle.exe` are the same frontend with the original
bytes as the program (see [oracle.md](oracle.md)); they take the same options.  For the
interpreter two environment variables help: `GUEST_WATCH=linear:length[:frame]` and
`GUEST_WATCH_READ=linear:length[:frame]` (both builds) print every write / read in a range
(`addr`, value, `g_fun`, registers), optionally only while the frame counter equals `frame`,
and `CPU86_TRACE=N` traces the first N instructions (`CPU86_MAXINS=N` stops after N and
dumps the state).  `GUEST_SAMPLE[2..4]=linear:length[:from[:to]]`
prints those bytes once per frame (up to four ranges on one line, which is how a
*jump* is seen as opposed to a single write), and `SHIP_WATCH=1` prints any player-ship
step of more than 12 pixels with the guest call chain, the camera, the magnitude and
the steering accumulators behind it.

`--dump-vram` is the fastest way to tell a *drawing* bug from a *display window* bug:
the header line holds `start`, the CRTC start address the renderer applies, and
`crtc18` (line compare) plus `attr13` (panning), and the body is `plane[0..3]` of
64 KiB each.

The runtime prints a full state dump at exit: the guest registers, timer/keyboard vectors,
video mode, palette census, game state (`mode`, players, attract flag, spawn table, level
counter, menu selection), mouse (driver flag, position, buttons, int 33h calls),
joystick (whether a stick is wired up, its position and buttons, the port read count,
the axes mask and direction bytes the game computed, and the centre/current counts it
kept), sound (probe result, OPL write count and status, registers 2 and 4, and - when
the windowed frontend plays through waveOut - the `audio:` line with the device state,
accepted buffers, failed writes, starved buffers and the length of audio handed to the
card), the number
of latched frames and how many of them changed the picture, with the displayed size,
sequencer/graphics-controller registers and a histogram of the VGA write paths
(chained/planar, write mode, ALU, rotate, bit mask, set/reset).  The histogram is the
quickest way to see whether a new screen uses a VGA feature the renderer does not
model.  The windowed frontend additionally reports
`frontend: blits=N new frames=M latched=L changed=C mean gap=... max gap=...`, which
is how a presentation problem (duplicated frames, missed vsync) is told apart from a
game that simply animates at ~26 Hz.

Two reports find analysis gaps: `machine: entry XXXX is not an instruction of
fn_YYYYYY` (a computed call/jump that lands in the middle of an instruction) and
`machine: bad call to XXXX` (a call target that is not a function at all).  Both mean
the analysis is missing an entry point; add it to `tools/ghidra/entries/<target>.txt`
(see [tools/README.md](../tools/README.md)) and re-run the pipeline.  A 60 000 frame run
of the current build prints **no** such report at all; the ones it used to print were
caused by the flag bugs (the tile script read descriptors out of the error string) and
not by missing entry points.

Useful sanity checks for a fresh session (the first argument is the **headerless
image** in `re/import`, not the `.EXE`; passing `PART2.EXE` loads the 0x200 byte MZ
header as code and the program exits with `machine: exit 3 in fn_000941`):

```
build\part1.exe re\import\part1.img re\import\part1.layout.txt --frames 700 --dump build\shots --every 700
# expect: video_mode=12, the logo, then "machine: exit 0 in fn_0005d5" after 639 frames

build\part2.exe re\import\part2.img re\import\part2.layout.txt --frames 60000 --dump build\shots --every 6000
# expect: ivt8=1000:0b24 ivt9=1000:0c60, palette entries set=255, sound present=0001,
#         and the frame sequence intro -> title -> demo level -> title -> intro

build\part2.exe re\import\part2.img re\import\part2.layout.txt --frames 13000 --press 7100:1c --mark 1528
# expect: the menu from frame ~7 050 on, Enter starts the level (mark: fn_001528 at ~10 048),
#         then the level intro and the level itself

build\part2.exe re\import\part2.img re\import\part2.layout.txt --frames 13000 --mouse 7100:0:0:1 --mark 1528
# expect: the same, i.e. a left click confirms the menu entry

build\part2.exe re\import\part2.img re\import\part2.layout.txt --frames 400 --joy 0:32768:32768 --joy 100:0:32768
# expect: joy: active=1 x=0 y=32768 centre=00bf/00bf cur=0008/00bf dir1=04 (left);
#         X 65535 gives dir1=08, Y 0 / 65535 give 01 / 02, buttons 1 / 2 give 10 / 20

build\part2.exe re\import\part2.img re\import\part2.layout.txt --frames 13000 --joy 0:32768:32768 --joy 7100:32768:32768:1 --mark 1528
# expect: the stick's button 1 starts the level (mark: fn_001528 at ~10 048)

powershell -ExecutionPolicy Bypass -File tools\oracle\build-oracle.ps1
build\part2.exe        re\import\part2.img re\import\part2.layout.txt --frames 60000 --mem-hash > a.txt
build\part2-oracle.exe re\import\part2.img re\import\part2.layout.txt --frames 60000 --mem-hash > b.txt
Compare-Object (Get-Content a.txt) (Get-Content b.txt)
# expect: only the "exit ... in fn_XXXXXX", "recent calls" and "functions executed" lines
#         differ (current IP vs last entered function, and the 2e8b mid-function entry);
#         every "hash N ram=... vga=... polls=... ticks=..." line is identical
```

Both need `--install assets\install`; without it the guest cannot open its data files
and exits at once.

## Constraints and gotchas

* Paths: see [.github/copilot-instructions.md](../.github/copilot-instructions.md)
  (`H:\Meine Pgoramme\MSYS2` is spelled that way on purpose).
* PowerShell 5.1 syntax only; write files with `UTF8Encoding($false)` - a BOM breaks
  the Ghidra scripts.
* Ghidra headless needs the project directory to exist and returns a non-zero exit
  code on warnings; `run-ghidra.ps1` builds the whole project from scratch unless
  `-ExportOnly` is given.  `-ExportOnly` re-runs the export scripts on the analysed
  program (the analysis scripts are idempotent), but a full run is the reproducible
  path.
* `re/disasm/`, `re/import/`, `re/ghidra/` and `build/` are generated, not tracked.
* The PSP at `0x0F00` must keep the `int 20h` and `int 21h/retf` stubs - the delay
  calibration divides by what it reads at `ES:[0]`/`ES:[5]`.
* Interrupts are only delivered while `g_iflag` is set and only at loop heads; do
  not move `host_poll()` back in front of a conditional branch (it clobbers flags).
  A loop head is the target of any branch whose target is `<=` the branch address -
  `LOOP $` delay loops (the OPL delay `0x7a1`) depend on that.
* The guest clock is always the virtual one; `--wall` and the windowed frontend only
  *pace* it (`host_pace()` sleeps while the guest is ahead).  Using the host clock as
  the guest clock makes the emulated CPU infinitely fast, and the game's own delay
  loops (the AdLib probe waits ~80 us) then never elapse.
* Audio is rendered on the guest thread in `host_poll()` (`sound_advance()`), so the
  register writes of the music player line up with the samples; the waveOut buffer is
  only ever drained by the same thread (`CALLBACK_NULL`), never by the audio callback.
* The display renderers must read the **latched** snapshot (`vga_frame_poll()` at
  retrace), never the live planes or CRTC: the window thread renders while the guest
  draws and programs the CRTC, and a live read shows a mixture of two frames.  Grab
  `shown_lock` around anything that walks the snapshot; `--dump-vram` is the one place
  that deliberately reports the live state.
* The window must present from a memory DC in one `StretchBlt` and be woken by
  `vga_frame_notify`, not by `WM_TIMER`: drawing into the window DC from a 15.6 ms
  timer tears on scrolling screens and beats against the guest's frame rate (visible
  as flicker/judder even though the emulation is fine).  `DwmFlush()` after the blit
  keeps the present aligned with the compositor.
* `assets/install` is the pristine game data and must stay that way: everything the
  guest writes goes through the save overlay in `dos.c` (`--saves`, default `saves/`).
  Never resolve a write to the install tree - the menu rewrites `HOF.DAT` once a high
  score was entered.
* `int 33h` runs on the guest thread and is the only reader of the mouse state; the
  window thread must go through `mouse_post()` (accumulated under `mouse_lock`) just
  like keyboard input goes through `input_inject()`.
* The gameport one-shots are counted per port read (`joy_ticks`), not against
  `g_vtime`: the guest measures them by loop passes, and the 50 us virtual clock step
  would quantise the counts by +-13 - more than the game's own dead zone.  A trigger
  write (`OUT 201h`) resets the counter, and `FUN_0000_0f82` is the only reader, so a
  read always follows the trigger it is measuring.  A joystick must be posted before
  `machine_boot()` returns (`--joy` frame 0, or `joy_poll()` in `WM_CREATE`), because
  the values the startup probe reads become the stick's centre.
