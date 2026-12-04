# The DOS oracle

A second build of the game that executes the **original bytes** of `PART1.EXE` / `PART2.EXE`
(the flat images in `re/import`) on the **same runtime** as the recompiled build.  It is the
ground truth for the static recompilation: a difference between the two is a translation or
analysis bug by construction, because memory, ports, DOS/BIOS, the VGA/OPL models, the
virtual clock and the input scripts are literally the same `src/recomp/*.c` objects.

This is the DOS counterpart of the Amiga differential in `icftd-recomp` (`docs/harness.md`):
there a vendored 68000 core plus a small interpreter ran one original function on a pinned
state and dumped registers + changed bytes.  Here the runtime already exists, so only the
CPU side had to be written.

## The rule: state, never pictures

A bug is always a difference between the original program and our implementation, and the
only honest way to find it is to make the two machines' *state* disagree and look at the
first place they do.  Concretely:

* A rendered frame is **not** evidence.  It is a quick orientation at best - it tells you
  "this is the level intro and not the menu" - because the picture is a function of the
  palette, the CRTC start address, the line-compare split, the pixel panning and the
  retrace latch, and it says nothing about which byte is wrong.  Screenshots also invite
  guessing ("the scroll looks off by a few pixels") that cannot be proven.
* What is evidence is a byte at an address: guest RAM (image, DGROUP, task records, stack),
  the four VGA planes, the CRTC/sequencer/graphics/attribute registers and the DAC, plus
  the poll and tick counters.  Both builds share every runtime object, so any difference
  there is a translation or analysis bug by construction.
* A divergence is then closed by comparing the implementation with the original, not by
  tuning the model: the generated C of the guilty function against the original bytes in
  `re/disasm`.  Every bug found so far was one wrong expression in one statement (a cast
  binding tighter than an operator, a shift, a missing flag, a wrong width) or one function
  whose body was cut short - never "the model needs a fudge factor".

So: never validate by playing the game or by looking at a screen capture, and never change
a runtime model because the picture looks wrong.  Run `--mem-hash` (below) until the state
is identical for the whole run; the picture is then identical by construction.  Play only
afterwards, and only for what state cannot show (presentation, input feel) - and if a
glitch appears while playing, go back to the state diff.

## State parity needs the original configuration

A comparison is only defined while the guest runs the original configuration.  Two port
settings deliberately change guest state, and the original bytes cannot follow either:

| setting | what the port does to the guest |
|---|---|
| `[Video] Aspect=16:9` | `tools/recomp/patch-wide.py` replaces the playfield row geometry in the generated C with `g_pf_w`/`g_pf_row` (432/108), so level tables and DGROUP records hold the wide stride.  In 4:3 the globals are 320/80 and every expression computes the original value. |
| `[Gameplay] Shield` | the port writes the shield points into the player record at `0x5f33` and arms the invulnerability timer at `0x6a24`; the original bytes do neither (only a respawn arms that timer). |

`settings.ini` sits next to the executable and holds whatever the last played game
selected, so a saved 16:9/Invul game would make the machines differ from the first level
start on - *RAM only, with the picture and the poll counts equal*, which is exactly what
looks like a translation bug.  The headless frontend therefore pins the original
configuration itself for every state comparison (`--mem-hash`, `--state`, `--state-dir`,
`--state-out`) and for an explicit `--parity`, and says so once at boot:

```
settings: parity run - Aspect=4:3 and Shield=None keep the guest comparable with the
oracle; ...\build\settings.ini asks for Aspect=16:9 Shield=Invul
```

Nothing is written back to the file, and the pin only covers those two host-only
settings: the game's own options (difficulty, controls, sound) stay as the file says,
because both builds apply them the same way.  The `[Sound] Music` choice does not touch
guest state either, but a parity run pins it to `Original` too, so a comparison also
sounds like the original machine and `--render-song` keeps rendering the OPL2 stream.  A
run that dumps pictures (`--dump`) or the windowed build is untouched, so the 16:9 and
shield verification runs keep working.

## Why not DOSBox-X as the oracle

DOSBox-X is accurate, but a diff against it mixes three things: the translation, the
runtime models (VGA, PIT, OPL, BIOS) and DOSBox's own behaviour.  It also cannot run *one
function* from a pinned state, which is what localises a bug to a byte.

The oracle is therefore triangular:

| comparison | what a difference proves |
|---|---|
| recompiled C ↔ interpreted original (same runtime) | **translation / analysis bug** |
| interpreted original ↔ DOSBox-X | **machine-model bug** (VGA, PIT, OPL, BIOS/DOS) |
| recompiled C ↔ DOSBox-X | end-to-end symptom |

DOSBox-X is used only as a *state* reference (registers/RAM at a synchronised guest tick)
when a model is in doubt.

## Files

| file | role |
|------|------|
| `src/oracle/cpu86.c`, `cpu86.h` | real-mode 8086/186 interpreter |
| `src/oracle/backend.c` | `guest_start` / `guest_call` / `guest_reset` for the interpreter |
| `src/recomp/backend_recomp.c` | the same three functions for the generated C |
| `tools/oracle/gen-poll-sites.ps1` | derives `guest_poll_sites[]` / `guest_func_sites[]` from `recomp.c` |
| `tools/oracle/build-oracle.ps1` | builds `build\part1-oracle.exe`, `build\part2-oracle.exe` |
| `tools/oracle/function-diff.ps1` | records the state at every function entry, replays each function in both builds, diffs the result and writes the coverage table into `README.md` |
| `src/recomp/state.c`, `state.h` | the fixture container: named fields, RLE for memory and the video planes, and the state diff |

`cpu16.h` now names the program side of the machine (`guest_start`, `guest_call`,
`guest_reset`); `machine.c` calls those instead of `RECOMP_ENTRY` / `call_near`, so the
runtime is shared.  `jump_out()` is compiled only for the recompiled build.

## Build and run

```
powershell -ExecutionPolicy Bypass -File tools\recomp\build.ps1 -NoWindow      # generated C
powershell -ExecutionPolicy Bypass -File tools\oracle\build-oracle.ps1         # original bytes

build\part1.exe        re\import\part1.img re\import\part1.layout.txt --frames 700
build\part1-oracle.exe re\import\part1.img re\import\part1.layout.txt --frames 700

build\part2.exe        re\import\part2.img re\import\part2.layout.txt --frames 600
build\part2-oracle.exe re\import\part2.img re\import\part2.layout.txt --frames 600
```

The command line is the headless frontend's, so a run is repeated verbatim on both sides:
`--frames`, `--dump`, `--press`, `--mouse`, `--joy`, `--record`, `--log-calls`, `--mark`,
`--saves`, `--wall`.

## Two invariants the interpreter must keep

Both are about *when guest time advances*, and both were found the hard way:

1. **Poll at the same guest instructions.**  `EmitC` calls `host_poll()` at the branch
   targets it recorded (loop heads).  `gen-poll-sites.ps1` exports exactly those offsets;
   the interpreter polls before executing the instruction at such an offset.  If it polled
   elsewhere, timer interrupts would arrive at different points and the two machines could
   not be compared.
2. **String operations poll per element.**  `EmitC` lowers `REP STOSW` etc. to a C loop
   whose head is the instruction itself, so the generated code polls once per word (and
   once more for the final `CX == 0` test).  The interpreter must spend the same virtual
   time.  Without this the 64 KiB VRAM clear at `PART1:050c` finished "instantly" and every
   later frame boundary shifted.

Two deliberate deviations from real hardware, both matching the recompiled model:

* A hardware interrupt delivered by the runtime (`int 8` / `int 9`) does **not** push
  `FLAGS:CS:IP`; `machine.c` calls the handler like a near function and the handler's `IRET`
  returns.  The guest-visible stack effect is the same as on a real PC.
* `POPF` updates the `IF` flag byte but not `g_iflag`, exactly like the generated code
  (`EmitC` turns only `CLI`/`STI` into an explicit `g_iflag` statement).

`AF` is implemented for real, unlike Ghidra (see "Known gaps").

## Debug aids

These are in the shared runtime / interpreter and are the tools that localise a divergence:

| tool | use |
|------|-----|
| `--log-calls N` | prints the first N function entries with `DS`/`SP` — diff the two builds' logs |
| `--log-frame N` | prints the function entries of one frame on both sides (the interpreter drops repeated entries to the same function, so collapse consecutive duplicates of the generated build before diffing) |
| `--mem-hash` | one line per frame: `hash N ram=<fnv> vga=<fnv> polls=<n> ticks=<n>`.  `ram` covers the first 640 KiB (image, DGROUP, stack), `vga` the four planes plus the CRTC/sequencer/graphics/attribute registers and the DAC.  Diff the two logs and the first differing line names the frame whose machine state differs — the fastest way in, and it never looks at a picture.  Also pins the original configuration (see above). |
| `--parity` | pins `Aspect=4:3`, `Shield=None` and `Music=Original` for a run that is not a state comparison but has to be comparable (implied by `--mem-hash`/`--state*`) |
| `--dump-from N --every M` | with `--dump`, write PPM frames only from frame `N` on, so a range around a divergence can be dumped frame by frame |
| `--dump-mem linear:length:path` | raw guest memory at exit, for byte diffs |
| `--dump-vram path` | live four planes + CRTC/sequencer/attribute state |
| `--dump DIR --every N` | rendered PPM frames (the *latched* picture) |
| `--state-dir DIR` | record the machine state at the first entry of every function of a run (`fn_XXXXXX.bin`, see the per-function harness) |
| `--state FILE` / `--state-out FILE` | replay a function from a fixture / write the state it produced |
| `--call ADDR` | with `--state`: replay that function instead of the one the fixture recorded (a synthetic entry) |
| `--call-polls N` | the replay stops after N polls (default 2 000 000) - what a function that waits for the timer or a key hits |
| `--diff-state A --diff-state B` | print every difference between two fixtures: registers by name, memory by address, planes per plane |
| `GUEST_WATCH=linear:length[:frame]` | prints every write in a range with `addr`, value, `g_fun`, `ds/es/si/di`, optionally only while the frame counter equals `frame` |
| `GUEST_WATCH_READ=linear:length[:frame]` | the same for reads: the value a build reads and the registers at that moment, which is how an input-dependent divergence is pinned down |
| `CPU86_TRACE=N` | first N instructions of the interpreter, with registers and flags |
| `CPU86_TRACE_FROM=N` | start that trace at instruction N, so a divergence deep inside a replay can be inspected without a huge file |
| `CPU86_MAXINS=N` | stop the interpreter after N instructions and print the state dump |
| `CPU86_DUMP_AT=off` + `CPU86_DUMP_MEM=seg:off:len` | dump guest memory at the first arrival at a code offset |
| `ORACLE_CHEAT_HOOKS=1` | enables the port's `F1`..`F12` menu keys in the oracle: `cheat_available()` reports 1 and the interpreter calls `cheat_level_loop()`/`cheat_level_begin()` at `0x102f`/`0x106e`, the two instructions where the generated build's hooks sit, so the levels 2..12 and the final battle (world 7) start identically in both builds.  Unset (the default), the oracle keeps the original bytes' behaviour |

A typical session:

1. `--mem-hash` on both builds over the whole run and diff the logs: the first differing
   line is the first frame whose machine state differs, and nothing before it can be
   wrong.  Note that the write that causes it is usually attributed to the *previous*
   frame number, because the frame counter ticks after the interrupt that runs at a poll.
2. `--dump-mem 0:0x120000:...` at that frame on both sides and diff: the differing bytes
   name the variable (the score digits at `DGROUP:0x518`/`0x636a`, the scroll word at
   `DGROUP:0x5c4c`).
3. `GUEST_WATCH` on that range gives the function that writes it; `GUEST_WATCH_READ` on
   the values it consumes shows whether it read something different.
4. Compare the generated C of that function with the original bytes in
   `re/disasm/<target>.asm`: the difference *is* the bug.  Every recompiler bug found so
   far was a wrong expression in one statement (a cast, a shift, a missing flag), never a
   wrong algorithm.

### Comparing a level a scripted run starts

The recompiled build's `F1`..`F11` level select is a host-side patch; the oracle runs the
original bytes and has no such patch.  Setting `ORACLE_CHEAT_HOOKS=1` makes
`cheat_available()` report 1 (so the same menu key handling runs) and has `cpu86.c` apply
the same hooks at the same instructions, so both builds start the same level from the same
script and their state stays comparable.  Level 12 from the attract loop's menu:

```powershell
$env:ORACLE_CHEAT_HOOKS='1'
build\part2-oracle.exe re\import\part2.img re\import\part2.layout.txt --frames 15000 `
    --press 7000:57 --press 7300:1c --mem-hash > build\lv12_oracle.log
build\part2.exe re\import\part2.img re\import\part2.layout.txt --frames 15000 `
    --press 7000:57 --press 7300:1c --mem-hash > build\lv12_recomp.log
Remove-Item Env:\ORACLE_CHEAT_HOOKS
```

(`F11` is scancode `0x57`; `Enter` at 7 300 skips the world's "download data" intro.)
`F12` (`0x58`) runs the same two hooks with world 7 map A, so it compares the final
battle level; the outro `0xf922` is only reached after that battle, when `0x1016` returns
`0x1267`, and is compared by replaying `fn_00f922` from its fixture (see "Verified
parity").  `--mem-hash` pins the original configuration for the run, so the saved
`settings.ini` cannot turn the comparison into a false alarm.  This is how
the `0xe31e` spawn-handler bug in [status.md](status.md#what-was-wrong-fixed-over-the-sessions-so-far)
was found and closed: the pre-fix build first differed from the oracle at frame 8 858,
the fixed one has an identical `--mem-hash` line for all 15 000 frames.

## Found so far

Interpreter bugs (the oracle itself):

* `CMP` (kind 7 of the ALU) stored its result, so `CMP ES:[DI],CH` corrupted the loaded
  file buffer.  Fixed: `alu_ea8/16()` only store for kinds 0-6.
* `MOV moffs,AX` (opcodes `A2`/`A3`) used `ES:`; `MOV [disp16],AX` is `DS:`-relative.
  This left the destination segment `[0x99]` un-advanced and the decoder overwrote its own
  buffer.
* `TEST AL,imm8` (`A8`/`A9`) was missing; the interpreter now fails loudly on any opcode it
  does not implement, which is how this was found.
* `REP` string ops did not poll per element (invariant 2 above).

Recompiler bugs (found by the oracle, fixed in `EmitC.java` / the entry list):

* `OUT imm8,AL` was emitted as `port_out(AL, imm8)` because the "out" heuristic picked the
  16-bit operand as the port.  The game programs the PIT with `OUT 0x43,AL` / `OUT 0x40,AL`,
  so the recompiled build never changed the timer divisor and ran at 18.2 Hz instead of the
  game's 24.4 Hz.  The heuristic now picks the constant/register operand as the port.
* `SUBPIECE` shifted the wrong value: `EmitC` wrote `(uint16_t)(uint64_t)x >> n`, and the
  destination cast binds tighter than `>>`, so it truncated *before* the shift and the high
  half of every 16-bit `MUL` (DX) came out as 0 - 31 sites in PART2, none in PART1.
  `FUN_0000_512b` computes the scroll offset as `y * 320 + x` and keeps the carry of the
  product in DX, so the CRTC start address lost 0x4000 and the demo level scrolled
  differently.  First symptom: at frame 21 the four planes and `[0x5c4e]` matched but
  `CRTC 0x0c` was `3d` (recompiled) vs `7d` (oracle).  The shift is parenthesised now.
* **A function body that the analyzer cut short was emitted truncated.**  The compiler pads
  functions to even addresses with one `0x00`; where that byte follows a `RET` the
  pre-disassembly sweep folded it into a fake instruction, every following instruction sat
  one or two bytes off, and `ExtraEntries` could only keep the first three instructions of
  the spawn "create" handler `0xb724` (its body ran to `0xb752`).  `EmitC` walks the
  function *body*, so the handler's `CALL 0x6bcb` and the six field stores after it were
  missing from the C: the demo level's containers were never initialised, which is the
  frame 15 484 divergence.  The entry list now has `force ADDR END` lines that re-decode a
  function's whole extent (`0xb724`, and `0xad4a`/`0xb582`, which were not functions at all
  although the code `CALL`s them).  PART2 has **0 orphan instruction bytes** now, and
  `EmitC` reports any body that ends without control flow and without a successor function.
* **AF was never written.**  Ghidra's `ia.sinc` says `# AF not implemented`, so
  `ADD/ADC/SUB/SBB/CMP/INC/DEC/NEG` left `R8(0x204)` alone and the score's decimal carry
  (`AAA` at `PART2:5ec5`) used whatever the last `POPF`/`AAA` had left there.  First
  symptom: at frame 15 669 four bytes of two score digit records (`DGROUP:0x518`,
  `DGROUP:0x636a`) were 7 too high.  `EmitC` now emits AF itself, exactly like `cpu86.c`
  (bit 4 of `a ^ b ^ result`), in front of the carry helper op so `ADC`/`SBB` still see the
  incoming CF.
* **`CF` was always 0 after an `ADD`/`SUB`.**  `INT_CARRY` was emitted as
  `R8(0x200) = (uint8_t)((uint64_t)a + b) > 0xffffULL;` - the destination cast binds
  tighter than `>`, so the comparison saw the *truncated 8-bit* sum and never fired.
  Symptom: at frame 16 605 the level's camera scroll word `DGROUP:0x5c4c` was 1 instead of
  2, because `FUN_0000_512b` propagates the carry of `y*320 + x` with `JNC`/`INC DX` and
  the recompiled build never took the `INC`.  The comparison is parenthesised now (same
  cast-precedence family as the `SUBPIECE` and `SAR` bugs).

## Verified parity

* **PART1**: every one of the 639 frames has an identical state hash (RAM below the video
  window + the whole video card); the full exit state dump matches (639 frames, 438270 VGA
  writes, 13674705 polls, 13056 DAC writes, IVT, palettes, sequencer).  Only *reporting*
  lines differ: `g_fun` is the current IP in the interpreter and the last entered function
  in the generated code.
* **PART2, whole attract loop**: `--mem-hash` agrees on **all 60 000 frames** - guest RAM
  (image, DGROUP, task records, stack) *and* the four VGA planes with the CRTC, sequencer,
  graphics-controller, attribute and DAC state, every frame.  At frame 60 000 the full
  guest RAM (`--dump-mem 0:0x120000`) and the live VRAM/register dump (`--dump-vram`) are
  byte-identical too, as are the run counters: 59 813 timer ticks, 194 051 031 VGA writes
  and 1 095 791 936 polls.  (This is measured with the tree's `build\settings.ini` set to
  `Aspect=16:9`/`Shield=Invul`: the comparison pins the original configuration by itself,
  see "State parity needs the original configuration".)
* **PART2, the level select**: with `ORACLE_CHEAT_HOOKS=1`, `--press 7000:<scan>` +
  `--press 7300:1c` gives an identical `--mem-hash` for all 15 000 frames of the runs
  started with `F1`, `F6`, `F11` and `F12` (level 2, 7, 12 and the world-7 battle).
* **PART2, the outro**: replaying `fn_00f922` from `build\fixtures\part2\fn_00f922.bin`
  (`--state ... --state-out ... --call-polls 40000000 --mem-hash`) runs 2 191 frames
  (7 065..9 255) with identical RAM and video hashes on every frame and ends in a
  byte-identical state (`--diff-state`: `identical`).
* **PART2 with input**: the same holds for a run driven by `--press`/`--mouse` (Enter at
  frame 7 100 starts the level) and for a mixed run (mouse motion, mouse click, arrow
  key) - 15 600 frames, no difference.  Both builds start a level from the menu at the
  same frame.
* **PART2 rendered frames**: with the state equal every frame, the rendered pictures are
  equal as well; the earlier sampling (every 100th frame through 20 000) no longer finds a
  single differing frame.
* **Runtime reports**: a 60 000 frame run prints no `entry ... is not an instruction` and no
  `bad call` line at all.  The ones it used to print (the ASCII words of the "ERROR: Memory
  allocation failed!" string at `DGROUP:0x0000`) came from the tile script reading spawn
  descriptors with the broken flags, not from missing entry points.

The three divergences found so far, in the order they were removed (frame numbers are where
`--mem-hash` first differed):

| frame | difference | cause |
|---|---|---|
| 15 484 | registers and then everything | truncated body of the spawn handler `0xb724` (analysis) |
| 15 669 | 8 bytes of two score records | `AF` never written (`AAA` at `0x5ec5`) |
| 16 605 | one byte, the camera scroll word | `CF` always 0 after `ADD`/`SUB` (`INC DX` at `0x513e`) |

## Known gaps

* **`AF` is still not lifted by Ghidra**, but `EmitC` computes it for the eight
  flag-setting arithmetic mnemonics, so the recompiled build no longer needs the language
  patch.  What is not covered is `AF` from `MUL`/`DIV` (undefined on real hardware, the
  oracle leaves it unchanged as well) and any instruction Ghidra lifts into a shape
  without the `INT_CARRY`/`INT_SBORROW`/`INT_SCARRY` helper op; a future Ghidra version
  that does implement AF would make the emitted statement redundant (and harmless).
* The interpreter implements only the instruction set the game uses (74 mnemonics, all
  16-bit) and fails loudly on anything else.  `ARPL`/`OUTSD`/`FS:` occur only in data that
  the pre-disassembly treated as code.
* The interpreter has not yet been cross-checked against an independent x86 core.  The plan
  is a randomized single-step differential against Unicorn plus the public 8086
  SingleStepTests, so the oracle itself is trusted before its diffs are acted on.

## Per-function harness

The whole-run comparison localises a bug to a frame, then to an address.  The harness
does the same for a single function, so branches that the attract loop happens not to
take can be verified as well - without playing the game:

```
powershell -ExecutionPolicy Bypass -File tools\oracle\function-diff.ps1
```

1. **Record.**  `build\part2-oracle.exe ... --frames 60000 --state-dir DIR` runs the
   original bytes and writes a *fixture* the first time the program enters each
   function.  `DIR\fn_XXXXXX.bin` holds the whole machine state at that moment:
   registers, guest RAM, the four planes and every video register, the PIT/OPL/clock
   phase, the DOS handles/heap and the BIOS cursor (`src/recomp/state.c`, one named
   field each, `mem` and the planes RLE-compressed - about 0.55 MB per function).  A
   fixture that already exists is not overwritten, so several runs (the attract loop, a
   played game, ...) accumulate coverage.
2. **Replay.**  `build\part2.exe ... --state DIR\fn_XXXXXX.bin --state-out OUT`
   restores the fixture and calls that one function - the generated C in one build,
   the interpreter in the other.  The replay ends at the first `RET`/`IRET` the
   function executes at its own level (the generated code turns those into a C
   `return`; `CALL`s inside the body nest, an injected hardware handler's own `RET`s
   do not count), or when `--call-polls` (default 2 000 000) is spent, which is what
   a function that waits for the timer, the retrace or a key hits.  It prints one line
   `replay: fn=XXXXXX cause=ret|budget|exit exit=N polls=N ticks=N frames=N sp=XXXX code=N`
   and writes the resulting state to `--state-out`.  `code=` is the number of bytes the
   call wrote into the program's own code segment.
3. **Compare.**  `--diff-state A --diff-state B` decodes both fixtures and prints every
   difference: registers by name, guest memory by linear address, the video planes per
   plane and offset, every other field by name, and the entry SP from the header.  A
   difference is a translation or analysis bug in that one function.

Two kinds of replay prove nothing and are reported as such instead of as a failure:

* **self-modifying code** - a function that writes into the code segment (`code=N` with
  N > 0).  The interpreter then executes the bytes it just wrote, the generated C
  cannot, so the two machines stop agreeing for a reason that is inherent to static
  recompilation.  In a recorded run the flag stays 0; it only shows up when a synthetic
  entry hands a function a garbage pointer, and a real divergence with `code=0` is a
  bug.
* **data entry points** - a "function" whose first bytes are a table or a font.  The
  interpreter refuses them as instructions (or the recompiler emitted a `bad_call`
  because the range holds no instruction at all), and the game never calls it.  One of
  them is neither: `fn_0053f9` holds the four parameter bytes that `0x53fd` patches at
  run time (`MOV CS:[0x53f9]`/`CS:[0x53fb]` at `0x543c`/`0x5447`, read back at
  `0x5571`), so a synthetic entry executes whatever the base state left there while the
  static translation runs the image's `00 00 00 00`.  The harness lists those entry
  points explicitly (`$dataEntries` in `function-diff.ps1`); they are excluded from the
  coverage denominator and recorded in `build\fixtures\<target>\data-entries.txt`.

`--call ADDR` replays a function other than the one the fixture was recorded at
("synthetic entry"), which is how code the shipped data never runs is compared - from
several base states spread over the run, so the branches that depend on the arguments
are taken too.

Both backends record and replay through the same runtime, so a fixture recorded in one
build replays in the other; recording the same function in both builds produces
byte-identical files, which is a useful check of the container itself.

What the fixture deliberately leaves out, because it cannot reach the guest: the
latched (displayed) copy of the frame, the counters behind `--mem-hash`/the exit
report, and the synthesiser's internal envelope/lfo phase.  File *contents* are not
part of the state either - a handle is reopened by its DOS name and seek position, so a
replayed function that writes is expected to run against its own `--saves` directory.

The harness also introduced two interpreter aids that stay useful: `CPU86_TRACE_FROM=N`
starts the instruction trace at instruction N (so a divergence two million instructions
into a replay can be inspected without a two-million-line file), and `cpu86_replay()`
is the depth-aware single-function run described above.

The coverage this reaches - validated functions as a percentage of the functions that are
code - is in [../README.md](../README.md) and is rewritten by the harness on every run.

Two harness bugs were found while building it, both of the "the instrument lies" kind and
both now fixed: the replay used to stop when the stack pointer left the entry frame, which
is wrong for a tail entry like `POPA; STC; RET` (`0x1525`) or the shared blitter tail at
`0x2e8c` - their first `POPA` lifts the SP above the entry value, so the interpreter stopped
several instructions early and "diverged"; and an `IRET` outside an injected handler was a
hard error, so an interrupt handler could not be replayed at all (the generated code turns
`IRET` into a plain C `return` and the runtime never pushes an interrupt frame, so that is
what the replay does too).  A third artefact is real and cannot be fixed: a function handed
a garbage pointer can overwrite its own code segment, which the interpreter follows and the
generated C cannot - that is what `code=N` reports.
