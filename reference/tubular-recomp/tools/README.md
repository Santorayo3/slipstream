# Tubular Worlds - reverse engineering

The MS-DOS game in `assets/install` is split into two programs:

| file | size | role |
|------|------|------|
| `CHECKMS.EXE` | 8 KB | memory check run by `TUBWORLD.BAT` (third-party TopSpeed C utility, multi-segment) |
| `PART1.EXE` | 5 KB | logo / copyright screen (`LG01.DAT`, `LG02.DAT`) |
| `PART2.EXE` | 115 KB | the game (levels, editor, hall of fame, music via the `*.ZMP` files) |

`TUBWORLD.BAT` runs `checkms`, then `part1`, then `part2`.

## Binary layout

Both game executables are ordinary MZ files whose load module is a small-model
16-bit program. `tools/ghidra/mz-image.ps1` derives this from the header:

```
PART1: header 0x200, code seg 0000:0000..092F, DGROUP 0093:0000 (0x930), SS 011A, SP 0400
PART2: header 0x200, code seg 0000:0000..FFCF, DGROUP 0FFD:0000 (0xFFD0), SS 1C1A, SP 0400
```

* entry point is `0000:0010`, the classic startup sequence: load `DS` with DGROUP,
  shrink the DOS memory block (`int 21h / AH=4Ah`) and switch to VGA mode 12h
* all data lives in DGROUP; the near pointers in the code are plain 16-bit offsets,
  so `linear address = DGROUP*16 + offset`
* the code segment also contains tables, strings and fonts, so the disassembly has
  data between functions
* there are **no stack arguments**: parameters are passed in
  `SI, DI, BP, AX, BX, CX, DX` and the result is returned in `AX`.  The decompiler
  shows these as `in_AX` / `unaff_SI` style variables
* DOS and BIOS services are reached through `int 10h`/`int 21h`; most calls are
  wrapped in tiny functions (`FUN_0000_07f6` = `int 21h AH=48h`, `FUN_0000_083d` =
  `int 21h AH=40h`, `FUN_0000_0f82` = `int 10h`, ...)

## Ghidra pipeline

```
powershell -ExecutionPolicy Bypass -File tools\ghidra\run-ghidra.ps1 -Target all
powershell -ExecutionPolicy Bypass -File tools\ghidra\run-ghidra.ps1 -Target part2 -ExportOnly
```

`run-ghidra.ps1` imports the flat load image at address 0 with the
`x86:LE:16:Real Mode` language (Ghidra's real-mode segment operator is
`base*16 + offset`, so the image maps 1:1 onto the DOS linear address space), then:

| script | purpose |
|--------|---------|
| `MzPrep` (pre) | CODE/DATA/STACK blocks, DS/SS program context, entry function, analyzer options, **complete** disassembly of the CODE block |
| `DisassembleRest` | safety net: code the analyzers still left undefined after auto analysis |
| `FixOrphans` | gives instruction runs outside every function a function (jump-table targets, interrupt handlers) |
| `ExtraEntries` | turns the code entry points listed in `tools/ghidra/entries/<target>.txt` into functions (pointer-table handlers) |
| `NarrowRet` | every function returns in AX, not DX:AX (the 16-bit default breaks the decompiler) |
| `SanitizeSymbols` | symbol names that are not valid C identifiers |
| `NameInterrupts` | name the DOS/BIOS wrappers (`dos21_write`, `bios10_set_mode`, ...) |
| `DecompileAll` | `re/decomp_all/<target>/ALL.c`, `functions/*.c`, `INDEX.txt` |
| `DumpListing` | `re/disasm/<target>.asm`, `.data.txt` |
| `ProgramStats`, `ExportModel` | coverage and `re/model/<target>/*.csv` (functions, globals, strings, xrefs) |
| `EmitC` | `build/recompiled/<target>/recomp.c` - p-code translated to C (the static recompiler) |

MzPrep disassembles every undefined byte of the CODE block **before** the analyzers
run.  Recursive descent alone stops at code that is only reached through the
interrupt vector table (the game installs its timer and keyboard handlers by writing
`0:[0x20]` / `0:[0x24]`) and at long runs of identical instructions; a function body
cut short that way silently loses its epilogue (`POP`/`RET`), which corrupts the
guest stack.  Three helpers are needed for the same reason:

* a call or jump may land in the **middle** of another function body (shared tails).
  `call_near` therefore keeps the offset in `g_entry` and each function re-enters at
  the matching label, so the call behaves like a real tail call.  Every instruction
  address gets such a label, because the program computes some of those targets at run
  time (jump tables, script handlers).
* a branch target that is not an instruction of the enclosing function comes from
  bytes that only look like code; it is translated to `jump_out()` instead of a label.
* code that is only reachable through a **pointer table** cannot be found by any of
  this.  `ExtraEntries.java` reads `tools/ghidra/entries/<target>.txt`:

  ```
  0x90cc               ; one entry point
  range 0xa78f 0xca36  ; every table word pointing into the range is an entry point
  force 0xb724 0xb753  ; one function spans this range (end exclusive)
  ```

  A `range` line only accepts words that sit in a pointer table (at least four words
  of the surrounding 32 bytes also point into code), and it leaves addresses alone
  that already belong to a function, so overlapping false positives are harmless.
  Extend the file when the runtime prints
  `machine: entry XXXX is not an instruction of fn_YYYYYY` or `machine: bad call to
  XXXX`: both mean the analysis is missing an entry point.

  A `force` line re-decodes one function's extent from scratch: it drops whatever the
  linear sweep decoded inside the range (including artifact functions), disassembles
  from `start` again and sweeps bytes the flow cannot reach, the way `MzPrep` does.
  It is for the case that a stray `0x00` alignment byte in front of a function made the
  sweep fold the pad into a fake instruction, so every following instruction sat one or
  two bytes off and the analyzer could not lay out the real body: the function then
  either stayed orphan code no function owns (PART2 `0xad4a`, `0xb582`) or kept only its
  first few instructions, and `EmitC` silently dropped the rest of the handler
  (PART2 `0xb724`, which is why the demo level diverged from the oracle at frame 15 668).
  A function that only *overlaps* the range (the pad-byte artifact in front of the real
  entry) is dropped with its bytes before the range too - that is how `0xe31e`, the
  spawn "create" handler of the last level, replaced the one-byte artifact `fn_00e31d`.
  `EmitC` now also reports a body that ends without a control-flow instruction and is not
  followed by another function, so a truncated body cannot go unnoticed again.

Output for the current analysis: PART1 48 functions, PART2 590 functions (119 of them
recovered from pointer tables), 3 decompilation failures (junk entry points that are
not really code), **0 orphan instruction bytes**.

## Static recompilation

`EmitC` walks the p-code of every function and writes C:

| p-code | C |
|--------|----|
| registers | `R8/R16/R32(offset)` into a flat `g_regs[0x400]` |
| `LOAD`/`STORE` | `MEM8/16/32` through the machine's memory map (VGA window intercepted) |
| `segment` | `base * 16 + inner` |
| `in`/`out` | `port_in`/`port_out` (also for `INSB`/`OUTSB`, whose operand order differs) |
| `INT` | `dos_int(vector)` |
| `CALL`/`CALLIND` | `fn_xxxxxx()` or `call_near(offset)` (see `g_entry` above) |
| `RET`/`IRET` | the RET's stack adjustment, then `return` |
| branches | `goto L_xxxxxx` |
| loop heads | `host_poll()` - where the runtime delivers timer/keyboard interrupts |
| `DIV`/`IDIV` | `div_guard()` so a guest divide by zero reports instead of crashing; it keeps the operand's type, and the emitted quotient/remainder are parenthesised so `IDIV` stays a *signed* divide (the destination cast used to make it unsigned - see [status.md](../docs/status.md)) |

Things worth knowing before changing `EmitC`:

* **The guest stack has to stay balanced.**  Ghidra's `CALL` p-code pushes the return
  address, so the `RET` p-code pops it (`$SP += 2`, plus the operand of `RET n`) and
  that adjustment is emitted before the C `return`.  Without it the guest stack drifted
  two bytes per call and every `PUSH`/`POP` pair around a call restored the wrong slot.
* **Bodies that run off their end continue in the next function** (`FUN_0000_079a`
  falls into `FUN_0000_079e`); the generated code calls the successor instead of
  returning, so the callee's RET pops the return address as usual.
* **Unique varnodes are storage**: Ghidra truncates a temporary by reading the same
  offset at a smaller width, so each offset becomes one C variable of the widest size
  and narrower reads cast it.  Splitting them by size produced uninitialised variables.
* **The code segment of a near call** (`(inst_next >> 4) & 0xF000`) is 0 in the
  imported image; it is emitted as `g_cs`, which is also what the interrupt vector
  installs need.
* **A loop head is the target of a branch that jumps back *or to itself***.  `LOOP $`
  is compiled to a conditional branch to its own address, and the delay loops built
  that way (`0x7a1` inside the OPL delay `FUN_0000_079e`, the CRT waits) are exactly
  where the guest expects time to pass.  With a strict `target < address` test those
  loops never called `host_poll()`, so guest time stood still and no interrupt could
  be delivered: the AdLib probe read the status twice without the timer ever expiring
  and sound was never detected.
* A call target that is not a function entry goes through `call_near()`, never a direct
  `fn_xxxxxx()` call, so the build cannot reference a function that does not exist.
* **A cast binds tighter than a binary operator.**  Every p-code op is emitted with the
  destination cast in front (`(uint8_t)expr`), so an expression that has to be computed
  *before* truncating needs its own parentheses.  This bit three times: `SUBPIECE`
  shifted the truncated value (the high half of every 16-bit `MUL` came out as 0),
  `INT_SRIGHT` did a logical shift (`SAR DX,3` for the joystick direction), and
  `INT_CARRY` compared the truncated 8-bit sum with `0xffff`, i.e. **CF was 0 after every
  `ADD`/`SUB`** - which is what the demo level's camera carry propagation and the
  sprite blitters' `ADC DI,0` relied on.
* **AF is computed here, not by Ghidra.**  `ia.sinc` has `# AF not implemented`, so the
  p-code of `ADD/ADC/SUB/SBB/CMP/INC/DEC/NEG` never writes it and `AAA` (the score's
  decimal carry at `PART2:5ec5`) read a stale value.  `EmitC` emits the auxiliary carry
  itself, exactly like `src/oracle/cpu86.c`: bit 4 of `a ^ b ^ result` gives the carry
  out of bit 3 for addition and subtraction.  The statement goes in front of the
  `INT_CARRY`/`INT_SBORROW`/`INT_SCARRY` helper op Ghidra puts ahead of the arithmetic,
  where both operands are still intact, so `ADC`/`SBB` also see the incoming `CF`.

### The two programs in one binary

`build\tubular.exe` runs the release the way `TUBWORLD.BAT` did - `PART1` (the logo
screen) first, then `PART2` (the game) - so both translations are linked into it.  Every
`fn_xxxxxx` and `call_near` of PART1 would collide with PART2's, so `build.ps1` writes a
prefixed copy of PART1's generated C (`build\recompiled\part1\recomp_ns.c` and
`recomp_ns.h`, `fn_` -> `p1_fn_`, `call_near` -> `p1_call_near`) and links it next to
PART2's `recomp_wide.c`.  `src\recomp\backend_dual.c` is the program side of the machine
for that build: `guest_program_select(1|2)` picks the translation the next boot runs, and
`guest_start`/`guest_call` forward to it (the `p1_` dispatcher is weak, so a build
without PART1's translation still links and the frontend starts with the game).
`machine_reboot()` (in `machine.c`) resets guest RAM, the devices, the DOS layer, the
timers and the input between the two boots; the frontend's `cam_forget_all()` drops the
presentation samples of the program that just exited.  The headless `part1.exe`/`part2.exe`
and the oracle keep the plain `backend_recomp.c` and boot one program, so their frame
numbers and state comparisons are unaffected.

## Runtime (`src/recomp`)

| file | role |
|------|------|
| `cpu16.h` | the ABI between generated code and runtime (registers, memory, ports, `ENTRY`) |
| `machine.c` | memory map, port I/O (PIT, PIC, gameport one-shots, OPL2 register file, keyboard, VGA), virtual clock and pacing, timer/keyboard interrupt delivery, input queue, boot and relocation fixups |
| `vga.c` | mode 12h planar (16 colours), mode 13h chained and mode X planar (256 colours), the graphics-controller write modes 0–3 with the four read latches, CRTC start address / line compare, attribute-controller pixel panning, DAC/attribute palettes, 3DAh status, the frame latched at vertical retrace, PPM/RGBA output, raw plane dump, write-path histogram, `vga_split_row()` (where the status panel starts, for the shield bars of change 8) |
| `opl.c` | OPL2 register model in the synthesiser: nine 2-operator FM channels, waveforms 0-3, envelopes, TL/KSL, tremolo/vibrato, feedback, connection; with `[Sound] Music=Remaster` the key-on of a music note is dropped, the effect slot (channel 0) stays |
| `music.c` | the remastered soundtrack of change 12: which song the guest plays (the `*.ZMP` opens and four player events of the generated hooks), the Ogg Vorbis decoder (`vendor/stb_vorbis.c`), and the mix of the track into the synthesised stream |
| `pack.c` | the data file of a distribution: reads the game data, the program images and the soundtrack out of one archive next to the executable and serves them through `dos.c` and `music.c` |
| `sound.c` | audio output: WAV recording (`--record`) and a waveOut ring for the windowed frontend; asks `music.c` for the remastered track per buffer |
| `dos.c` | `int 21h` (open/read/write/close, memory, exit, date/time, ...), `int 33h` mouse dispatch, the DOS-name to host-file table and the write overlay that keeps `assets/install` read-only |
| `bios.c` | `int 10h` (mode set, cursor, scroll, palette) and `int 16h` |
| `state.c` | the machine-state fixture of the per-function harness: named fields (RLE for memory and the planes), save/load and the byte-level diff of two fixtures |
| `overlay.c` | the port's menu additions: the five-row main menu rebuilt from the guest's glyph list, the selection-marker table, the CUSTOM OPTIONS pages (root, difficulty/lives+shield+renew, display/fullscreen+motion+aspect, audio/music+volumes), the menu cursor of change 6 (position, hover, click translation) and the `F1`..`F11` level select / `F12` final battle of change 7 |
| `settings.c` | `settings.ini`: parse/write/watch the four option words and the port's `[Video]` / `[Gameplay]` / `[Sound] Music` settings |
| `shield.c` | the shield gameplay of change 8: the points the setting gives a player, spending one and dropping the ship's extras (weapon levels, pods, speed) when a hit spends it, arming the game's own invulnerability timer, the three-second blink window, keeping the game's shield-message palette flash (which repaints the ship's own colours) off a shield that lasts a whole level, and `shield_hud_state()` for the bars |
| `wide.c` | the 16:9 playfield hooks (level begin/end, single buffer) and `wide_level_live()`, the "the level paints its HUD" signal of change 8 |
| `tubular.rc`, `winres.h` | the Windows resources of the windowed executable: the game's icon (`TUBULAR_ICON_ID`) compiled by `llvm-rc` from the `.ico` that `tools/recomp/make-icon.py` builds out of `assets/custom/app_icon.png`, and the port's own artwork - the menu pointer (`TUBULAR_CURSOR_ID`), the shield bar (`TUBULAR_SHIELD_ID`) and the 16:9 title background (`TUBULAR_TITLE_ID`) as `RCDATA` - so a distribution without an `assets/custom` directory still draws them |
| `cheat.c` | the debug level select: the pending world/map-letter request and its two hooks in the generated level driver (`0x102f`, `0x106e`); `cheat_available()` is 0 in the oracle build, so the reference build has no level select |
| `main.c` | headless frontend |
| `backend_dual.c` | the program side of the machine for the windowed build: dispatches `guest_start`/`guest_call` to PART1 or PART2, whichever `guest_program_select()` booted last |
| `frontend_win.c` | windowed frontend (`build\tubular.exe`): PART1's logo screen and then the game (both translations, rebooted in between; `--no-logo` skips it), window, the window/taskbar icon (`TUBULAR_ICON_ID` of `tubular.rc`), memory-DC presentation on the compositor's refresh grid (`StretchBlt`, newest guest picture at each deadline), keyboard, mouse, the menu cursor sprite, the shield bars of change 8, the 16:9 title screen of change 16, sound |

```
powershell -ExecutionPolicy Bypass -File tools\recomp\build.ps1            # part1, part2, tubular
powershell -ExecutionPolicy Bypass -File tools\recomp\build.ps1 -NoWindow   # headless only
build\part2.exe re\import\part2.img re\import\part2.layout.txt --frames 1200 --dump build\shots --every 200
```

The windowed build also gives the executable its icon: `tools/recomp/make-icon.py` turns
`assets\custom\app_icon.png` into the multi-size `build\app_icon.ico` (16/20/24/32/40/48/64
as 32-bit BMP entries, 96/128/256 as PNG entries), `llvm-rc` compiles
`src\recomp\tubular.rc` into `build\tubular.res` and the link includes it - Explorer, the
title bar, the taskbar and Alt-Tab then show the game's icon (`frontend_win.c` loads it
with `TUBULAR_ICON_ID` from [winres.h](../src/recomp/winres.h)).  `-Rc PATH` (or the
`LLVM_RC` environment variable) names the resource compiler; it defaults to
`llvm-rc.exe` next to clang.  Without the PNG the window keeps the default icon.

### The distribution (`dist\`)

`Build Distribution.cmd` in the repository root (or `tools\recomp\make-dist.ps1`,
which runs `build.ps1` unless `-NoBuild` is given) writes the self-contained game:

| file | contents |
|------|----------|
| `Tubular Worlds Custom.exe` | the windowed game (`build\tubular.exe`): icon, menu pointer and shield bar embedded, no console |
| `gamedata.bin` | `assets\install` and `re\import` as one archive: category `install` (the DOS files) and `image` (the program images and their layouts) |
| `musicdata.bin` | `assets\music` as one archive, category `music` |

`src\recomp\pack.c` reads an archive whole into memory at startup.  `dos.c` indexes its
`install` entries beside the directory's and reads them through memory-backed DOS
handles (a write still goes to the save overlay, so `HOF.DAT` is copied out of the
archive first); `music.c` opens a packed track with `stb_vorbis_open_memory`; the
frontend boots `image\part1.img` / `part2.img` with `machine_boot_image()`.  The archive
is 8 bytes `TWCPACK1`, a `uint32` entry count, and per entry a `uint8` category length,
`uint8` name length, `uint16` reserved, `uint64` offset, `uint64` size, then the
category and name (ASCII, little endian), followed by the data;
`tools/recomp/make-pack.py` writes it.

The executable looks for `gamedata.bin` and `musicdata.bin` beside itself (`--pack` /
`--music-pack` name other files), so the three files can be copied anywhere together
and started by double-clicking the `.exe`, from any working directory.  In that mode
`saves\` and `settings.ini` are created beside the executable (a missing `settings.ini`
is written with the defaults on the first start, fullscreen among them), and deleting
`musicdata.bin` makes the game play its own AdLib music again.  The directory lookups
still work, which is why a development tree needs nothing from an archive.

Options: `--install DIR` (game files, default `assets/install`), `--saves DIR` (writable
overlay for what the game saves, default `saves`), `--music DIR` (the remastered `.OGG`
tracks, default `assets/music`), `--pack FILE` (read the game data, the program images
and the soundtrack out of a data archive instead - see
[the distribution below](#the-distribution-dist)), `--music-pack FILE` (an archive that
only carries the soundtrack), `--frames N`,
`--dump DIR --every N` (PPM frames, rendered from the picture latched at the last
vertical retrace), `--dump-vram FILE` (the four live planes plus the CRTC/sequencer/
attribute state at exit), `--record FILE.wav` (the mixed output - OPL2 plus the remastered
track, if it is on - as a 48 kHz stereo WAV),
`--no-sound` (make the AdLib probe fail), `--press FRAME:SCAN[:HOLD]` (keyboard input,
make code plus break code), `--press-poll POLLS:SCAN[:HOLD]` (the same, but fired at an
exact poll count instead of at a frame boundary, which is how an input-timing bug that
only shows up in the window is pinned down deterministically), `--mouse
FRAME:DX:DY[:BUTTONS[:HOLD]]` (mouse motion in guest pixels - on a menu screen it moves
the port's cursor and a button clicks the row under it, in a game it steers the ship;
`BUTTONS` is `1` = left / `2` = right), `--no-mouse` (int 33h reports "no driver"), `--joy
FRAME:X:Y[:BUTTONS[:HOLD]]` (gameport A - the OPTIONS page's Joyport1 - axes `0..65535`,
`0` = left/up, `BUTTONS` is `1` = button 1 / `2` = button 2; frame `0` posts before the
game probes the port, which is what fixes the stick's centre), `--joy2` (the same for
gameport B / Joyport2), `--no-joy`, `--mark ADDR` (print the frame a function is
entered), `--wall` (pace the virtual clock to the host clock), `--quantum US` (virtual
time per poll cycle, i.e. how fast the emulated machine is), `--dump-mem
linear:length:path` (guest memory at exit), `--trace`, `--watchdog` (print the function
the guest is in, its video-write count and the return addresses on its stack once a
second, together with the last few entries the program itself made), `--log-calls N`,
`--log-frame N` (the function entries of one frame, for a two-build diff), `--watch-ds`,
`--mem-hash` (one line per frame: a hash of guest RAM below the video window plus the
whole video-card state, and the running poll/tick count - diff two builds' logs to find
the first frame whose *machine state* differs), `--parity` (run with the original
configuration - `Aspect=4:3`, `Shield=None` - whatever `settings.ini` says; the state
comparison switches `--mem-hash` and `--state*` turn it on by themselves, because a
comparison with the original bytes is only defined for that configuration),
`--dump-from N` (only write PPM frames at or after N, so one frame range can be dumped
every frame).

The exit report separates the two call traces: `recent calls` is every function entry,
including the ones the timer and keyboard handlers make from inside `host_poll()`, and
`outer calls` is only what the program itself entered.  When a guest spins inside one
function without calling anything the first one is full of interrupt-handler entries,
so the second is what names the loop it is stuck in; `--watchdog` prints the same value
as `outer=` every second.

The windowed frontend runs PART1 and then PART2, fullscreen by default (`[Video]
Fullscreen`; windowed shows the 320x200 picture at `[Video] Scale`, 1x..5x - the exact
zoom in screen pixels, so 2x is a 640x480 window and 5x one of 1600x1200; the `SCALE`
row of `CUSTOM OPTIONS` -> `DISPLAY`, default 2x, `--scale N` overrides it for one run)
with sound, keyboard, mouse and a real joystick, and takes `--frames N` to stop after N
frames (14.27 ms of guest time each, 70.09 Hz) and leave the last picture on screen,
`--log FILE` to write the exit state dump
to a file (a window has no console), `--watchdog`, `--no-mouse`, `--no-joy` and
`--no-grab` (keep the pointer, see below).  `--no-logo` starts with the game, and
`--logo-image`/`--logo-layout` point at another translation of PART1 (default
`re\import\part1.img` / `re\import\part1.layout.txt`); `--frames`, `--press`, `--mouse`
and `--joy` frame numbers count from the boot of the game, because the machine reboots
when the logo has played (`frontend: PART1 (part1.img) runs first` ... `frontend: PART1
exited, rebooting into PART2` in the log).  It composes each frame in a memory DC and
presents it with one `StretchBlt`, and it does so on the compositor's own refresh grid:
`DwmGetCompositionTimingInfo` says when the next vertical blank is due, the presenter
sleeps until the measured cost of one compose before it and puts the newest picture
there (`vga_frame_notify` only wakes it).  Drawing straight into the window DC from a
15.6 ms timer tears on the scrolling screens and duplicates/skips frames, and
presenting *on* the guest's latch instead of on the refresh shows a picture that is up
to a whole guest frame older than the one the machine had at that moment (measured
22.4 ms mean age against 9.6 ms now, see
[docs/enhancements.md](../docs/enhancements.md#3-60-hz-presentation-every-refresh-shows-the-freshest-game-state)).
The guest produces 70.09 pictures a second, a 60 Hz compositor takes 60 of them
(`blits`, `new frames` and the mean/max gap are printed at exit), which is the
frame-dropping a real 70 Hz VGA also forces on a 60 Hz display; a refresh with no newer
picture is simply skipped, so a 144 Hz screen shows every guest picture exactly once.
The letterbox bars are painted only when the picture geometry changes, so a present is
a single drawing operation - filling the client black and blitting the picture
afterwards let a composition land between the two and showed an all-black frame.

Change 16 makes the menus wide: in 16:9 the playfield fills the window, but the game's
own menu screens are 320x200 and used to stay pillarboxed in the middle of it.  `assets\custom\title_16_9.png` is that title picture's backdrop carried
out to 432x200 (`assets/export/menu_background_16x9.png` is the export it came from),
and in 16:9 that artwork *is* the picture: it is drawn over the whole frame, and the
game's own drawing - the logo, the menu's rows, the copyright - is laid on top of it.
So the title screen looks exactly like the original and simply fills the width.  Telling
that drawing from the backdrop is a key against `assets\export\menu_background.png`, the
same picture at its original 320x200 with nothing drawn on it (embedded as RCDATA 105):
a pixel the backdrop does not explain is a pixel the game drew.  The same fit gives the
brightness the artwork is drawn at, so the whole picture fades as one - the background
is never brighter than the screen it belongs to.  Nothing of it reaches guest RAM or the
video card, exactly like the bars.
A 320x200 picture in 16:9 no longer takes the camera path (it has no camera), so
`blit()` presents these screens; the pointer and the port's menu cursor are mapped into
the guest's 320x200 part of the wide picture.

The mouse is a relative device for the game (int 33h fn 0Bh; the driver cursor is
hidden at startup and no guest code reads the cursor position), so the window grabs it
while it has the focus, keeps it invisible and clips it to the picture.  The motion
forwarded to the guest is the **raw device report** (`WM_INPUT`), because the game
*integrates* it: `FUN_0000_60ba` accumulates the counts into a velocity (decayed by
8/9 per poll), turns the accumulated position into a step and steers with it, and
`0x6169`-`0x6182` flip the sign of a step of 256 or more - one bogus step does not
just drift the ship, it throws it across the picture the other way.  A difference of
two cursor positions cannot deliver that safely: after a `SetCursorPos` (which is how
a grabbed pointer is normally kept inside the window) the messages that were already
queued still carry the old position, and the difference of those two is such a bogus
step of a few hundred units.  Raw input is the device movement itself, so Windows
neither scales it with the pointer acceleration nor clamps it at a screen edge, and no
warping is needed.  `Ctrl+F10` drops the grab (the pointer and the arrow come back) and
takes it again; released that way or started with `--no-grab`, the pointer is mapped
from the letterboxed blit rectangle to guest pixels with `WM_MOUSEMOVE` deltas as
before.  One `fn 0Bh` call hands over at most 512 counts per axis (`MOUSE_STEP_MAX`):
motion heaps up while the guest is not polling (level fades, respawns, the menus) and
the game turns `n` counts into about `n/144` pixels of ship movement *in one step*, so
an uncapped delivery moved the ship by the 255-pixel maximum in a single frame.  The
exit report summarises the stream (`mouse: N reports, largest step X,Y units`); the
state dump adds what the guest took out of fn 0Bh (`motion=CALLS/UNITS`), so motion
that was posted but never handed over (the guest was not polling) is easy to tell from
units that are too large for one poll, and `SHIP_WATCH=1` reports any single ship step
over 12 pixels with the guest call chain that stored it.

The menus are the exception (change 6 in [docs/enhancements.md](../docs/enhancements.md#6-a-real-cursor-in-the-menus)):
on the screens where the original selects an entry with the mouse's motion - the main
menu, the guest's OPTIONS page and the port's CUSTOM OPTIONS pages - the motion is not
handed to the guest at all (`int 33h` fn 0Bh returns 0,0 while one of them is up).
Instead the window feeds it to the port's own pointer in 1/16 guest pixels (one device
count is one client pixel, divided by the picture's scale; a released window sets the
mapped system-pointer position directly), the port homes it on the
selected row, hovers the row under it and turns a click into that row's confirm through
the guest's own `0x8450`/Enter path.  `build\tubular.exe` composes the cursor from
`assets\custom\mouse_cursor.png` (GDI+ decodes it once) directly into the 320x200 frame
buffer, so it is 32x32 *game* pixels and is scaled by the picture's own `StretchBlt`
(same grid, same 4:3 aspect), and presents such a menu as the whole latched picture so
the rows cannot be slid out from under it.  A game keeps the raw motion for the ship.
`TUBULAR_CURSOR` loads another sprite, `TUBULAR_CURSOR_LOG=1` prints one line per guest
frame with the cursor's state, and the exit report line names whether it was up, where,
and how many moves/hovers/clicks it saw.

Time is virtual by default: the guest advances it itself, so a headless run is
deterministic and finishes in a fraction of real time (`--frames 1500` takes about a
third of a second).  Hardware interrupts are delivered from `host_poll()`, which the
generated code calls at every loop head and which the runtime also hooks into 3DAh
reads, so a guest that spins on a memory flag still sees the timer.  `--wall` and the
windowed frontend keep that clock but sleep while the guest is ahead of the wall
clock; the emulated machine therefore keeps its own (1994) speed instead of turning
into an infinitely fast CPU, which the game's own delay loops depend on.

Hardware that the guest *measures* needs a finer resolution than the 50 us clock step,
so the gameport one-shots count port reads instead of virtual microseconds: one read is
one pass of the game's timing loop (`FUN_0000_0f82`) and one count of the value it
stores.  Timing them against `g_vtime` quantised the counts by the clock step (+-13
counts, wider than the dead zone the game applies to a centred stick).

The video status register and the PIT counter are a second case of the same problem, and
the one that decides the game's speed, because the game *calibrates its timer* from them:
`FUN_0000_0c38` times 398 display-enable periods (`3DAh` bit 0, `FUN_0000_092f`/`0938`)
with the PIT counter and stores the result in `DGROUP:0x5c44`, which the timer ISR then
uses as the PIT divisor (`FUN_0000_0bfa`).  A real adapter's scanline is ~32 us, finer
than the 50 us clock step, so sampling the display-enable bit from `g_vtime` aliased: the
count came out anywhere between 1028 and 63994 depending on the phase the measurement
started in, and at the low end the ISR is re-armed faster than it can finish (every tick
waits for the next vertical retrace) so the guest spent all its time inside the
interrupt and the program stopped dead on a black fade.

The fix is to model the adapter instead of the symptom: the beam (`src/recomp/vga.c`) now
comes out of the CRTC registers the way a real VGA derives it - 100 characters of 8 dots
at 25.175 MHz (31.78 us per scanline) and 449 scanlines per frame in mode 13h/X, i.e. a
**70.09 Hz** frame - and `3DAh` bit 0 is the blanking output the hardware produces: one
pulse per scanline, held high for the whole vertical blanking interval.  The counter
honours the 8253 latch command the game issues before reading its two bytes, and
`guest_time_fine()` (the same clock with the poll resolution kept, one poll =
`--quantum`/64) feeds both, so the guest's own measurement is the hardware's: 398 pulses
plus the vertical blanking it starts in give ~16 500 counts (13.8 ms), just under one
frame.

That number is what sets the game's speed, and the runtime now delivers the tick from the
counter's *phase* rather than from a free-running rate: the PIT raises IRQ0 once per
programmed period, the game's handler waits for the vertical retrace (`FUN_0000_091d`) and
only then re-arms the divisor, so the next period starts at the top of a frame.  The
divisor being a little under one frame makes every tick land on a retrace: **one game
step per displayed frame**, 70.09 Hz, which is what the game was written for.  (The
earlier model - a synthetic 100 us display-enable period, a 60 Hz frame and a
free-running tick rate - gave 49 900 counts and 23.9 Hz, i.e. the game moved at about a
third of its real speed; it was the only thing that had ever been tuned to a symptom
here.)  Verified against DOSBox-X 2024.07.01: its title/menu appears at 96 s where this
build reaches the same picture at frame 7 000 (99.9 s), and its demo level at 160 s where
this build's frame 11 200 (159.8 s) shows the same level at the same point - the few
seconds are DOSBox's boot and loading time.

The graphics controller is modelled the same way.  `vga_write8()` keeps the adapter's four
**latches** - a CPU read of video memory loads all four from the planes at that address -
and the write modes use them: write mode 1 copies the latches to the planes (only the
memory plane write enable applies, as in DOSBox's `ModeOperation()`), while modes 0/2/3
feed them to the ALU and the bit mask.  The game's intro uses exactly this: `FUN_0000_1ca0`
sets `MOV AH,1` / `CALL 0x868` (`GC reg 5 = 0x41`), copies a row with `REP MOVSB` and
restores mode 0.  Treating that copy as a mode-0 write took the one byte the read-map
register selected and stored it in all four planes, which showed the level intro's
backdrop as a 4x horizontal stretch of a single plane (the blocky rocks on the cliff);
with the latches the row is the 4-plane copy the hardware makes.

## Music capture (`tools/music`)

The `.ZMP` songs are rendered by the recompiled guest player itself, not by a
separate reimplementation: `part2.exe --render-song FILE.ZMP --record OUT.wav`
loads the file into guest memory, calls `FUN_0000_00ae` / `FUN_0000_f860` /
`FUN_0000_0471` exactly as the level loader does, and records the OPL2 output
through `src/recomp/opl.c`.  See [music/README.md](music/README.md) for the
track-mute rule and the MP3 encoding step.

## Current state

* `PART1.EXE` boots, loads its data files, switches to mode 12h, plays the
  "Dongleware SELECTIONS" / "CREATIVE GAME DESIGN" logo with its palette fades and then
  exits to DOS by itself (that is what `TUBWORLD.BAT` runs before the game).
* `PART2.EXE` boots, allocates memory, loads `TEDIT/CHAR/CHAR95.VGA`,
  `SCON/VGA/INTRO.SHP`, `TEDIT/MAP/MAP95.DAT` and `SCON/COL/INTRO.COL`, installs its
  timer (int 8) and keyboard (int 9) handlers and runs the whole attract loop: the
  intro's monitor wall, the title picture, the menu and help pages, and a scrollable
  demo level with the object engine, then back to the intro.  The graphics are drawn in
  mode X (the game unchains mode 13h), scrolled through the CRTC start address plus the
  attribute-controller panning register, and the palette comes from the `.COL` files.
* The AdLib probe succeeds, so the game runs its nine-channel OPL2 music player and the
  runtime synthesises it (`opl.c`); `--record` captures the result as a WAV and the
  windowed frontend plays the same stream through the waveOut ring in `sound.c` (four
  40 ms buffers, prepared once at open and refilled as the driver marks them done).  The
  exit dump's `audio:` line reports `out`/`writes`/`errors`/`starved`/`played`.
  With `[Sound] Music=Remaster` (the default) `music.c` replaces the OPL2 music with the
  `.OGG` of the same name from `assets/music` and mixes it into the same stream
  (docs/enhancements.md #12); `--parity` and `--render-song` always play `Original`.
  `[Sound] SFXFix` (docs/enhancements.md #11) keeps interrupted effects on extra
  synthesiser voices; `TUBULAR_SFX_LOG=1` (stderr) or `TUBULAR_SFX_LOG=<file>` prints one
  line per kept note, per effect copy and per copy deadline, with the guest and mixer
  clocks.
* Keyboard input works: `--press 24000:1c` (Enter) at the main menu starts a 1-player
  game ("HERE WE GO!", the level intro and the level itself).  The windowed frontend
  sends the same scancodes from `WM_KEYDOWN`/`WM_KEYUP`.
* The mouse works: the game detects the int 33h driver (`0x0fb2`), hides the driver
  cursor and polls position/buttons (fn 3) and relative motion (fn 0Bh) in
  `FUN_0000_0fe6`; in a game the motion becomes the same up/down/left/right and
  confirm/back bits the keys produce, so the ship follows the pointer.  On the menu
  screens the motion is replaced by the port's own cursor (click the entry, see above
  and `docs/enhancements.md` #6); `--mouse` drives it headlessly.  The window treats the
  mouse as a captured relative device (the pointer is grabbed, clipped to the picture and
  invisible, and the motion comes from raw input; `Ctrl+F10` releases it), so a stroke is
  not bounded by the window edge.  Player 1's default control source is the mouse
  (`DGROUP:0x86f9` = 1, `FUN_0000_146c` -> `FUN_0000_5e1e` sets `[SI+0x1ff]` = 1), so
  `FUN_0000_60ba` steers the ship from the same motion counters; the options page can
  switch the player to the keys or a stick.
* The joystick works: port 201h models the four 558 one-shots (24 us plus 11 ns per ohm
  of the pot) against a counter that advances once per port read, because the game
  measures an axis by counting the passes of `FUN_0000_0f82`.  `FUN_0000_0e7c` takes
  the first probe as the stick's centre and `FUN_0000_0ebe` turns the deltas into the
  same up/down/left/right/confirm bits the mouse and the arrow keys produce, so a
  deflection steers the ship and the buttons act as fire/back.  The window reads a real
  stick with `joyGetPosEx` and hands the guest a calibrated, exactly centred one (rest
  position from `JOYCAPS`, Microsoft's thumb-stick dead zone, the d-pad on the same two
  axes, fire on any of the four face buttons or either shoulder, Start on `Esc` - and,
  while PART1's logos run, *any* button on `Esc` too, since that program has no joystick
  support; `TUBULAR_JOY_LOG=1` traces it), and `--joy` does the same headlessly; on the test
  machine the window reported `joy: active=1 x=32768 y=32768 ... centre=00bf/00bf
  cur=00bf/00bf`, a stick that is centred at rest, so the real stick is picked up and
  no longer drifts (change 18 of
  [docs/enhancements.md](../docs/enhancements.md#18-gamepads-the-stick-the-d-pad-and-the-fire-button)).
  Two pads are read at once: joystick 1 is gameport A (Joyport1), joystick 2 gameport B
  (Joyport2, `--joy2` headlessly), so two players can each fly with a stick; a port no
  pad was reported for keeps timing out at once, so the headless/oracle path is
  unchanged.  Each pad is read on its own thread (~700 reads a second, because the guest
  samples the stick once per frame at 70 Hz and its menus move on the *edge* of a
  direction bit) and a direction, button or `Esc` is held 30 ms before it is released, so
  a quick tap always registers; an empty joystick slot is parked because reading it costs
  ~18 ms.  A first start that finds no saved control choice puts player 1 on the
  first pad (otherwise on the mouse) and player 2 on the second pad (otherwise on the
  keyboard), and writes that to `settings.ini` (change 19).
* The picture the frontend shows is latched at the start of vertical retrace
  (`vga_frame_poll()`), so a render never mixes two frames even though the guest keeps
  drawing and the window thread renders concurrently; the window is woken by that latch
  and presents a memory-DC frame with one vsync-aligned `StretchBlt`.
* Saves land in `saves/` (`--saves`, default `saves`): the int 21h create/update/delete
  paths write there and a read prefers the saved copy, so `assets/install` keeps the
  original 1994 files untouched.
* Open issues and the next steps are in [../docs/status.md](../docs/status.md) - the odd
  game modes whose spawn table is zero, the hall-of-fame entry flow (the write path
  exists, the game has to be played to a high score to reach it) and the parts of the
  OPL2 not modelled yet (rhythm mode, exact envelope tables).


## Oracle: the original bytes as ground truth

A second build runs `re\import\<target>.img` through a real-mode interpreter on the same
runtime objects, so the two binaries differ only in the program side:

```
powershell -ExecutionPolicy Bypass -File tools\oracle\build-oracle.ps1
build\part2-oracle.exe re\import\part2.img re\import\part2.layout.txt --frames 600
```

`src\oracle\cpu86.c` implements the 74 mnemonics the game actually uses (all 16-bit) and fails
loudly on anything else.  `cpu16.h` names the three functions the runtime needs from the
program side (`guest_start`, `guest_call`, `guest_reset`), implemented by
`src\recomp\backend_recomp.c` (generated C) or `src\oracle\backend.c` (interpreter).

Two invariants keep guest time identical: the interpreter calls `host_poll()` at exactly the
loop heads EmitC recorded (`tools\oracle\gen-poll-sites.ps1` exports them from `recomp.c`),
and a `REP` string operation polls once per element, like the generated C loop.
`--mem-hash` (a hash of guest RAM plus the video state per frame) finds the first frame whose
machine state differs, `--dump-mem` and `GUEST_WATCH` / `GUEST_WATCH_READ` (writes and reads
of an address range, optionally limited to a single frame) localise it to a byte and the
instruction that touched it, `GUEST_SAMPLE[2..4]` prints a set of bytes once per frame (the
only way to see a *jump* rather than a write) and `SHIP_WATCH=1` reports any implausible
step of the player ship with the guest call chain behind it; the `CPU86_*` variables do the
same for the interpreter.
That state diff is the *only* acceptable evidence: a screenshot is a quick orientation at
best, never a validation, and a runtime model is never tweaked because a picture looks
wrong.  The design, the method, the parity reached and the open issues are in
[../docs/oracle.md](../docs/oracle.md).

### Per-function harness

The whole-run diff proves parity for the frames the attract loop and a played game reach.
`tools\oracle\function-diff.ps1` cuts the run into functions, so the rest of the code can
be compared too and the coverage is a number that can be tracked:

```
powershell -ExecutionPolicy Bypass -File tools\oracle\function-diff.ps1            # record + replay + synthetic
powershell -ExecutionPolicy Bypass -File tools\oracle\function-diff.ps1 -ReplayOnly
powershell -ExecutionPolicy Bypass -File tools\oracle\function-diff.ps1 -Target part1 -Frames 700
powershell -ExecutionPolicy Bypass -File tools\oracle\function-diff.ps1 -Only 512b
```

| step | command | what it does |
|------|---------|--------------|
| record | `partN-oracle.exe ... --frames N --state-dir DIR` | writes `DIR\fn_XXXXXX.bin` the first time the program enters each function: registers, guest RAM, the four planes and every video register, the PIT/OPL/clock phase, the DOS handles/heap and the BIOS cursor (`src/recomp/state.c`).  An existing fixture is never overwritten, so several runs accumulate. |
| replay | `partN.exe ... --state F --state-out G [--call ADDR] [--call-polls N]` | restores the fixture and calls that one function; stops at the first `RET`/`IRET` the function itself executes (the same thing the generated code turns into a C `return`) or after `N` polls (default 2 000 000), prints `replay: fn=... cause=ret\|budget\|exit polls=... sp=... code=...` and writes the resulting state.  `--call` replays a function other than the one the fixture was recorded at ("synthetic entry"). |
| compare | `--diff-state A --diff-state B` | decodes both fixtures and prints every difference: registers by name, memory by linear address, the video planes per plane, every other field by name |

Both backends record and replay through the same runtime, so a fixture recorded in one
build replays in the other - and recording the same function in both builds produces
byte-identical files, which is a useful check of the container itself.  Every function is
classified: *validated* (identical result), *data entry point* (the interpreter refuses
its first bytes - a table or font the pre-disassembly turned into a function, listed in
`build/fixtures/<target>/data-entries.txt`), *self-modifying* (`code=N` > 0: the call
overwrote its own code segment, which the interpreter follows and the generated C cannot)
or *diverging* (a real difference - the one thing to look at).

It also rewrites the validation-coverage block of [../README.md](../README.md) on every
run, so the percentage there is always the last measured one.

## Recompiled C code base

```
powershell -ExecutionPolicy Bypass -File tools\recomp\gen-c.ps1 -Target part2
```

`gen-c.ps1` turns the Ghidra export into a compilable translation unit:

* `src/compat/dos16.h` - the execution model: `undefinedN` types, the 1 MiB DOS
  memory image (`dos_mem`, `DOS_AT(addr)`), `swi`/`in`/`out`, and the value helpers
  (`CONCAT11`, `SEXT14`, ...) the decompiler emits
* `build/recomp/<target>/<target>.h` - one declaration per referenced symbol,
  e.g. `#define DAT_1000_5290 (*(uint16_t *)DOS_AT(0x15290))`
* `build/recomp/<target>/<target>.c` - the decompiled program itself

The result is checked with clang (MSYS2 clang64) in syntax-only mode and **compiles
without errors** for both programs (PART1 20 functions, PART2 467).  Functions whose
bytes turned out to be data (tables and fonts that the analyzers made into
instructions, and the two junk entry points) are emitted as documented stubs, and a
name that is used both as a function and as a static variable in the code segment is
renamed.  That tree is the *readable* C base for studying the game, while `EmitC`
produces the *runnable* C used by the static recompilation.
