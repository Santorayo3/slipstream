# Slipstream 5000 â€” recompilation toolchain (starting point)

This tree is the toolchain of the **Tubular Worlds** recompilation
([`../reference/tubular-recomp/`](../reference/tubular-recomp/), MIT) copied into the
Slipstream 5000 project as a starting point.  That project recompiled a **16-bit
real-mode** MS-DOS game to native C; Slipstream 5000 is a **32-bit protected-mode**
Watcom/DOS/4GW game and the target front end is Unity, so the pipeline has to be
adapted.  This file records what was copied, what applies as-is, what does not, and
what the first new pieces are.

The copied code is MIT-licensed â€” see
[`../reference/tubular-recomp/LICENSE`](../reference/tubular-recomp/LICENSE).

## The target (verified from the binaries)

`res/game/` is the GOG release (git-ignored).  `SLIP.BAT` runs `logo.exe`,
`playgdv intro.gdv`, `slipstrm 5000`.

| file | size | format |
|------|------|--------|
| `SLIPSTRM.EXE` | 744 703 | MZ stub + **DOS/4GW LE**, Watcom C/C++32 (1994 runtime) |
| `PLAYGDV.EXE` | 335 936 | MZ stub + DOS/4GW LE (the GDV video player) |
| `LOGO.EXE` | 305 312 | MZ stub + DOS/4GW LE (the logo screen) |
| `LOADPATS.EXE` | 49 194 | plain 16-bit MZ (entry `0000:0000`, header 0x800 bytes / 128 paragraphs, 330 relocations) |
| `INSTALL.EXE` | 151 264 | plain 16-bit MZ (entry `0000:0000`, header 0x1E00 bytes / 480 paragraphs, 1517 relocations) |

`SLIPSTRM.RES` (58.7 MB, plus `SLIPMED.RES`, `SLIPCD.RES`, `SLIPMIN.RES`) is the game
data; `*.GDV` are Gremlin Digital Video files used by `PLAYGDV.EXE`.

### LE layout (SLIPSTRM.EXE) â€” measured, not assumed

Header fields that matter (offsets relative to the `LE` signature; every one below was
cross-checked against the data it points at):

| offset | field | SLIPSTRM |
|--------|-------|----------|
| 0x14 | module pages | 105 |
| 0x18 | eip object | 1 |
| 0x1C | eip | 0x53978 |
| 0x20 | esp object | 3 |
| 0x24 | esp | 0xA6A0 |
| 0x28 | page size | 0x1000 |
| 0x2C | last page bytes | 0x4AB |
| 0x30 | fixup section size | 0x24390 |
| 0x38 | loader section size | 0x24589 |
| 0x40 | object table | 0xC4 |
| 0x44 | object count | 3 |
| 0x48 | object page map | 0x10C |
| 0x58 | resident name table | 0x2B0 (`slipstrm`) |
| 0x68 | fixup page table | 0x2BD |
| 0x6C | fixup record table | 0x465 |
| 0x70 | imported module table | 0x2464C |
| 0x78 | imported proc table | 0x2464C |
| 0x80 | data pages | 0x27200 â€” **wrong for this file**, see below |
| 0x94 | automatic data object | 3 |

```
obj1  vsize 0x5D4C4  vbase 0x10000  flags 0x2045 (code)        94 pages
obj2  vsize 0x486    vbase 0x70000  flags 0x0045                1 page
obj3  vsize 0xA6A0   vbase 0x80000  flags 0x2043 (data/stack)  10 pages
ESP 0x80000:0xA6A0
```

**Page area.** An object page map entry is a *big-endian* dword: the last byte is the
page flags (0 legal, 1 iterated, 2 invalid, 3 zero-filled), the upper 24 bits are the
1-based number of the file page holding it.  For SLIPSTRM the 105 pages are file pages
1..105 in map order and they live at

```
file offset of file page n = LE + 0x247B0 + (n - 1) * 0x1000
```

That offset is **not in the header**: `e32_datapage` (0x27200) points 0x2A50 bytes past
the end of the file, and the fixup section ends at 0x2464C.  It is found by *testing*
candidate offsets against the fixup records â€” every record names the 32-bit value it
expects at the location it patches, and only 0x247B0 makes all 17,665 of them agree.  Two
independent corroborations: the pages then end exactly at the last byte of the file, and
the first object page decodes as Watcom code (`CC EB FD 90â€¦` then a `push ebx/ecx/ebp`
prologue).

**Fixups.** The fixup page table is 106 dwords at `LE+0x2BD` (its last entry is the record
table size, 0x241E7); the records start at `LE+0x465`, 7 or 9 bytes each.  All 17,665 of
SLIPSTRM's are source type 7 (OFFSET32) with an internal target: 5,521 with a 16-bit target
offset, 12,144 with a 32-bit one.  The value stored in the file at a fixup location is the
plain *target offset*; the loader adds the target object's base and the module load address.
`le-image.ps1` adds the object base, i.e. it produces the program "loaded at address 0".

**Source type 8 (32-bit self-relative) is the cross-object `CALL`/`JMP`, and it has to be
applied too.**  PLAYGDV.EXE has 91 of them (90 after the straddling duplicate); the file
stores `E8 00 00 00 00` at each and the loader writes `target - (field + 4)`.  An image that
skips them (as `le-image.ps1` did, because "only offset32 occurs") turns every cross-object
call into a call to its own next instruction: the pushed return address is never popped and
later `RET`s return into whatever the stack holds.  In PLAYGDV that hid the entire video
**codec**: object 2 (`0x30000`) was only ever reached through two such calls
(`0x11709 → 0x30000`, `0x1171D → 0x30071`), so the codec read as unreachable data.  The
first one to fix is `0x10344`, which must be `E8 EB FC 02 00` (`CALL 0x40034`, the screen
driver's VESA wrapper).  A self-relative record's stored value is *not* the target offset
(PLAYGDV's are all 0), which is why the page-area locator only uses offset32 records as
evidence.

The **source offset is a signed 16-bit displacement from the page start**, and ten records
use that: a 32-bit field whose last bytes fall past the page end is recorded twice, once in
the page it starts in and once in the page after it with a negative offset (page 36 offset
`0xFFD` also appears as page 37 offset `0xFFFD`).  Both name the same address and the field
is patched **once** - DOS/4GW's own relocated memory has the file's bytes at all ten of
those addresses (checked against the memory dump, see below).  Treating the negative copy
as a plain page offset put it a whole `0x10000` past the field and its carry rewrote the two
bytes behind it; the worst of the ten was the `CALL` at `0x44FFB`, which then read
`E8 ED FC FE 00` (target `0x01034CED`, outside the module) instead of `E8 ED FC FE FF`
(target `0x34CED`, a real function entry).  12 bytes in 10 windows were wrong in an image that had
been accepted as "verified byte for byte" - the dump below is what caught it, and the acceptance test
is now the ten addresses `0x3EFFE 0x42FFF 0x44FFD 0x49FFF 0x4DFFE 0x53FFE 0x55FFF 0x59FFD
0x69FFF 0x6DFFE`.

**Object bases at run time.** DOS/4GW does not place the objects where `e32_vbase` says.
Measured in a running program: obj1 at 0x10000 (as stored), obj2 at **0x6F000**, obj3 at
**0x70000**.  Evidence: obj2's interrupt handler (`push ax; push bx; push cx; push dx;
sti; mov al,20h; out 20h,al; â€¦`, bytes at obj2+0x21E) is at load+0x6F21E, obj3's data
(`"Slipstream will not â€¦"`) starts at load+0x70000, and ESP = 0x70000 + 0xA6A0 is exactly
the top of obj3 â€” the automatic data object sits at the next 64 KB boundary after the
code object and the small object just below it.  Pass them explicitly:
`-ObjectBase '0x10000,0x6F000,0x70000'` (the default is the header's values, which are
wrong for this file but right for PLAYGDV/LOGO as far as is known).

**Entry.** `eip` 0x53978 in obj1 â†’ image **0x63978**, which is `EB 76` followed by
"WATCOM C/C++32 Run-Time library. Copyrightâ€¦" â€” the Watcom startup stub that jumps over
its own banner; the first runtime instruction is at 0x639F0.

PLAYGDV: 4 objects at bases 0x10000/0x30000/0x40000/0x50000, entry 0x10000:0x405C,
stack top 0x55A00, 23 pages.
LOGO: 4 objects at bases 0x10000/0x20000/0x30000/0x40000, entry 0x10000:0x38EC,
stack top 0x46920, 16 pages.

### Verification against a running program

[`ghidra/verify-image.ps1`](ghidra/verify-image.ps1) compares a built image with a memory
dump of the running game and separates the two kinds of difference: bytes the loader
relocated (`dump == image + load base`) and bytes the program changed itself at run time.
For SLIPSTRM at load base **0x1DC000** (found by locating the Watcom banner in the dump,
`load base = dump offset - image offset`):

```
obj1: 39076 differ, 35238 are relocated slots,  3838 unexplained  (all inside the
      zero-filled part of the code object, i.e. the program's own variables)
obj2: 0 differ
obj3: 963 differ, 66 relocated, 897 unexplained  (C:\\SLIPCD.RES and other strings the
      program rewrites from its config)
```

That is what a correct layout looks like: the code object is byte-identical except where
the loader patched it and where the program wrote to its own data.

How to take a dump (DOSBox-X 2024.07.01, the copy in `H:\Spiele\DosBox\DosBox-X`):

1. start the game (`SLIPSTRM.EXE 5000`) with the game directory mounted;
2. **Alt+Pause** opens the debugger (Ctrl+Pause does not);
3. `SELINFO cs` â€” CS is a *flat* selector (base `00000000`, limit `FFFFFFFF`), so linear
   addresses are what the code uses;
4. `MEMDUMPBIN cs:0 600000` writes `MEMDUMP.BIN` into the process working directory
   (`MEMDUMPBIN seg:off len` â€” there is no filename argument).

An earlier version of this file read the same dump as proof that the fixup tables were
"loaded as object data" at the start of the code object, i.e. that page data starts one
page after the LE header.  That came from the wrong page offset: with the pages at
0x247B0 the fixup tables are outside the image, the code object starts as Watcom code and
the comparison above is clean.  The lesson is the one this project runs on â€” the dump is
ground truth, an interpretation of it is not.

### What the game needs from the machine

* **x87 FPU** â€” the EXE contains `Maths coprocessor required.` and `floating-point
  support not loaded`; the 3D engine is floating point.  The recompiled code and the
  oracle both need x87 semantics (Ghidra emits `FLOAT_*` p-code for these instructions).
* **DPMI** â€” `DOS4GW Int031h function 0500h/0502h` calls (DOS memory allocation through
  INT 31h) besides the usual `INT 21h`.
* **VESA/VGA** â€” `VesaInstall`; assume banked/linear framebuffer modes in addition to
  mode 13h/mode X.
* **Watcom calling convention** â€” `__watcall` (register arguments EAX/EDX/EBX/ECX,
  return EAX/EDX, caller-saved); set this in Ghidra so the decompiler and `EmitC`
  see the right argument locations.
* Sound: AdLib/OPL2, Sound Blaster (IRQ/DMA strings), Roland â€” the old `opl.c` model is
  a useful starting point.

## What is here

| path | contents |
|------|----------|
| `formats/res-read.ps1`, `formats/track-read.ps1`, `formats/records.ps1` | readers for the `.RES` container, a track's `.TRD`/`.TRC` pair and the driver/entity record arrays; byte maps and the proofs are in [../docs/formats/](../docs/formats/README.md) |
| `simdiff/simdiff.c`, `simdiff/build-simdiff.ps1` | `build32\simdiff.exe`: compares two simulation-state streams field by field by name; the contract is [../docs/sim-contract.md](../docs/sim-contract.md) |
| `simstub/` | the worked example of that contract: a C# stub that links `Slipstream 5000\Assets\Scripts\Sim\SimulationState.cs` and reproduces a known step, `dotnet run --project tools\simstub -- out.simrec` |
| `ghidra/scripts/` | the 18 Ghidra Java scripts, copied verbatim |
| `ghidra/mz-image.ps1` | MZ load-image splitter (16-bit; works for LOADPATS/INSTALL) |
| `ghidra/le-info.ps1` | reports the LE header, object table and page map of the DOS/4GW exes (verified on all three) |
| `ghidra/le-image.ps1` | builds the flat image (objects at their run-time base, page area located and verified through the fixup records, fixups applied) plus the layout file the pre-script reads |
| `ghidra/verify-image.ps1` | compares a built image with a memory dump of the running game (relocated slots vs. run-time changes) |
| `ghidra/run-ghidra-32bit.ps1` | the whole pipeline for one LE executable in one command (image -> LePrep -> analysis -> LeClean -> DecompileAll/DumpListing/ExportModel) |
| `ghidra/scripts/LePrep.java` | pre-script for the LE image: CODE/DATA blocks, entry function, analyzer options |
| `ghidra/scripts/LeClean.java` | post-script: drops the code the aggressive scanner invents inside GAP/DATA |
| `ghidra/scripts/EmitC32.java` | the 32-bit code emitter: p-code -> C for the whole program (see below) |
| `ghidra/extra32.txt` | addresses the running program proved to be code that the analysis left without an instruction; `EmitC32` decodes each one (a `guest: call to 0xXXXXXXXX, which is not inside any translated function` report names the next entry) |
| `ghidra/scripts/DumpCode.java` | "what does the analysis think is at this address": the code units of a range, any that straddle it, and the function body that contains it - the first question when an emitted body stops in the middle of real code |
| `ghidra/scripts/ExtraEntries32.java` | recovers functions that are only reachable through pointer tables or code addresses loaded as immediates |
| `ghidra/scripts/Survey32.java` | inventory of what an emitter has to handle (x87, INT, indirect, code outside functions) |
| `ghidra/scripts/PcodeSurvey32.java` | the p-code shapes: opcodes, spaces, register map, CALLOTHER and FLOAT forms |
| `ghidra/scripts/DumpInsn32.java` | complete p-code of an address range with register names (x87/INT debugging) |
| `recomp32/recomp32.h` | the machine contract the generated C is written against |
| `recomp32/runtime32.c` | headless runtime: flat ram, registers, ports, DOS/DPMI entry points, x87 helpers, the state-parity harness |
| `recomp32/simstate.h`, `recomp32/tape.h` | the wire formats: the simulation-state contract (v2) and the input/time tape (v1) |
| `recomp32/dos32.c` | DOS/DPMI/BIOS service models: file I/O, descriptors, memory blocks, the PSP and its environment |
| `recomp32/i386.c` | the 386 interpreter: it runs the driver modules the program loads at run time *and*, with `--oracle`, the whole program - the differential oracle (see below) |
| `recomp32/sb16.c` | Sound Blaster 16 DSP + mixer model: the documented SB16 command lengths (0x41 takes 2 bytes and carries the rate itself, 0xB0..0xCF take 3), the transfer the driver starts (length from the command, source from the 8237), completion on the poll clock and the terminal-count IRQ; `sb16_dma_consumed()` reports how much of the block the card has played, which is what the driver polls |
| `recomp32/dma32.c` | the 8237 DMA controller: per-channel address/count (two bytes through the shared flip-flop), page, mode and mask; `dma_source()` resolves the armed transfer so the card model - and the harness - can name the block the guest is playing; a read of a channel register answers the **live** position while the card is playing (`dma_current_registers`), because the SOS driver mixes from it |
| `recomp32/vga.c` | the VGA: the status register at 0x3DA (vertical retrace) on a poll-driven raster, the mode state (INT 10h 00h/0Fh/13h), the DAC at 0x3C7..0x3C9, and the mode 13h framebuffer - the guest's own bytes in guest RAM, dumpable through the DAC it programmed |
| `recomp32/pit.c` | the 8253's channel 0 (0x40/0x43), the counter the guest's delay loops latch and read - ported from the 16-bit project's timer, on the poll clock |
| `recomp32/intr.c` | the 8259A pair (mask/request/in-service, EOI, 0x20/0x21/0xA0/0xA1) and the vector table the guest installs, so the timer tick reaches its handler |
| `recomp32/oracle32.c` | the oracle's plumbing: the poll-site/body tables (gen-oracle-tables.ps1 regenerates uild32\oracle_tables.c from the emitted C on every build), --state*/--diff-state option parsing, fixture recording |
| `recomp32/state32.c` | the fixture container and the state diff: registers, x87 stack, RLE-packed 64 MiB RAM, every device model, the clock |
| `recomp32/gen-oracle-tables.ps1` | derives the 3 833 body ranges and the poll sites from the emitted C (the interpreter's clock, exactly) |
| `recomp32/build32.ps1` | compiles `re\recomp32` + `runtime32.c` + the generated tables into `build32\slipstrm32.exe` (MSVC x86); it stops at a compile error instead of linking the previous run's objects, which is how a broken `runtime32.c` once shipped a stale `.exe` |
| `recomp32/le32.c`, `recomp32/le32.h` | `le-image.ps1`'s loader in C, so the machine can build its flat image from the user's own `SLIPSTRM.EXE` at run time; `tools/machinecheck` proves the output byte-identical to `re\import\slipstrm.img` |
| `recomp32/plugin32.c`, `recomp32/plugin32.h` | the host that runs the translation *as the Unity player's native plugin*: a guest thread that parks at its own retrace boundary, one original frame per call, the player's keys through the INT 15h hook, and the frame's state as a version-2 record |
| `recomp32/build-plugin.ps1` | builds `re\recomp32` + the machine + the host into `build64plugin\slipstream_native.dll` (x64, `-DSLIP_PLUGIN_NO_MAIN`) and copies it to `Slipstream 5000\Assets\Plugins\x86_64`, where Unity loads it; `-SkipInstall` builds only, so the machine can be iterated on with `machinecheck --plugin build64plugin` while the editor holds the installed DLL. Uses MSVC x64 when `vcvars64.bat` is present and falls back to MSYS2 Clang (`clang64`, x86_64-w64-windows-gnu; pass `-Clang <path>`) when Visual Studio is not installed |
| `machinecheck/` | the proof of the plugin: the image, then every frame's record against a harness run taken at the same retrace edge (`SLIP_SIM_FRAME=1`) |
| `replayrec/` | records the debug replay (docs/formats/results.md §1.3): a race flown by the program's own AI (`[0x5440E]` = 1, `[0x50254]` = 1), saved with `slip_replay_save` to `build32\debug-replay.slipreplay`, then played back on a fresh fixture through `slip_replay_load` and compared frame for frame with the race (`--baseline` also runs the results screen's own Replay on the machine that ran it, for comparison).  The Unity Editor's F9 key loads that file (`Slipstream.Game.DebugReplay`) |
| `ghidra/scripts/DisasmBlob.java` | disassembles a loaded driver blob the binary loader left as data |
| `ghidra/scripts/ProbeAddr.java` | "which function body covers this address, and is it a decoded instruction?" - the two facts the emitter needs when a computed call finds nothing to enter |
| `ghidra/run-ghidra-16bit.ps1` | the old 16-bit runner â€” the template for the new one |
| `ghidra/entries/example-part2.txt` | example of the extra-entry-point list format |
| `oracle/*.ps1` | differential-oracle harness: `function-diff.ps1` (16-bit) and `function-diff32.ps1` (this port - per-function replay, synthetic entries, state diff) |
| `recomp/*.ps1`, `recomp/*.py` | code-emission/build/package helpers |

## The machine as the player's plugin (2026-12-09)

The Unity game executes the original's gameplay (docs/unity-plan.md §0b).  Three pieces make that a
game and not a batch run:

* **`le32.c`** - the DOS/4GW loader in C.  It is `le-image.ps1`'s algorithm (the LE header found by
  scanning, the object bases DOS/4GW really uses, the page area located through the offset32 fixup
  records, both fixup kinds applied), so a player who supplies `SLIPSTRM.EXE` gets the image the
  analysis was made from - no derived file ships.  Checked: 501 408 bytes, identical to
  `re\import\slipstrm.img`.
* **`plugin32.c`** - the host.  The guest is a recursive C call stack and cannot be paused from
  outside, so it runs on a thread of its own and **parks itself at its frame boundary**: the rising
  edge of the retrace bit, which is exactly what `FUN_0002CB82` waits for
  (`g_frame_hook`, called from `port_in`).  The caller wakes it for one frame and waits for the next
  park; a parked guest adds no time to the machine (the virtual clock advances in `host_poll`).
  `slip_run_until_ms` runs whole frames until the *original's own clock* reaches a millisecond, which
  is D1: a render frame sees 0, 1 or N frames.  The player's keys enter the way IRQ1 does - `guest_key`
  calls the guest's INT 15h hook, then the BIOS buffer - and are applied at the frame boundary, so the
  frame about to run samples them.
* **`machinecheck`** - the proof, and the only thing that may be called parity:  `dotnet run --project tools\machinecheck -- --mode single --frames 400`.  It rebuilds the image,
  boots the plugin through the measured front end, then compares each frame's version-2 record with a
  harness run of the same script under `SLIP_SIM_FRAME=1` (one record per retrace edge instead of per
  N polls), matched by the machine's poll clock.  Measured: 400 Single-Race frames and 60 Practice
  frames **identical** in clock, axes, PRNG and all driver and entity records.

`--sessions N` opens **N machines in one process**, one after the other, each checked the same way.
That is the game's own life cycle - a Unity play session does not unload the DLL, so the second race
opens a machine whose predecessor is still parked in the same statics - and it is the guard for the
whole class of bug in "a new session is not a new process" (see below).

The report also answers *how far* a run got: every driver record that finishes is listed with the
original's own total time, and a run that stops before its frame budget says why (`the run ended after
N frame(s) at poll P`).  Measured 2026-12-10, with the program's own AI switch set
(`SLIP_POKE=3200000:50254:2:1,3200000:5440e:2:1`,`--polls 0x20000000 --frames 1400`): **1308 frames of a
whole six-lap race, `parity: identical` against the harness, nine driver records finishing between
63 543 ms and 104 943 ms**.  The run stops at poll ~190 M because the program then leaves the retrace
wait for the post-race screen, which waits on the keyboard - see docs/unity-plan.md, Step 4, item 1.

## A machine per session, not per process

`slip_machine_open` has to leave the process as if it had just started, because the plugin is never
unloaded.  What that costs was measured the hard way on 2026-12-10: the second play session of an
editor loaded no opponents, because the machine faulted (`call to 0x0000fea5 ... in_isr=1`), and
`RaceSession` correctly fell back to its one-record capture.  Two pieces of state had survived:

* **`dos32.c`'s real-mode alias cache** (`rm_alias`) mapped a segment to a *selector*; the descriptors
  are renumbered by `dos32_init()` on every boot, so the second session's `F000:FEA5` (the BIOS tick,
  `MACHINE_BIOS_TICK`) resolved with a stale selector whose base was 0 - the chain landed on
  `0x0000FEA5`.  It now lives at file scope and is cleared by `dos32_init()`.
* **`pit.c`'s counter phase** (epoch, wraps) belongs to the previous boot's clock: with the plugin
  restarting the virtual clock at zero, `pit_ticks(now) - pit_epoch_ticks` underflowed and read as a
  wrap - a phantom IRQ0 during initialisation.  `pit_init()` is called from `machine_prepare()`.
* **The scheduled-input lists** (`g_press`, `g_poke`, `g_mouse_ev`) only ever grew: `press_init()` and
  its siblings *added* the env's entries without clearing the previous session's.  `MAX_PRESSES` is 16
  and a front-end script is a dozen presses, so the third play session of one editor had a list with no
  room left, scheduled nothing, never walked the front end and never reached a race - with no fault to
  point at it (polls just kept climbing).  Each init clears its list now: a session's script is its
  own.  `machinecheck --sessions 4` is the guard (four machines, 200 frames each, all at the same
  poll count).

The rule for anything added to the machine: **state that is not the guest's own must be reset in
`machine_prepare()`** (which already calls `sb16_init`, `dma_init`, `intr_init`, `dos32_init`,
`vga_boot`).  A function-local `static` inside a device model is process state by construction; it may
cache only things that do not name guest memory or a descriptor.  `vga.c`'s VESA OEM block had a
one-shot flag guarding bytes it writes into `g_mem` (rebuilt every session) and now writes them every
time.

Two diagnostics came out of that session and stay:

* `slip_error()` - the machine's own reason for stopping, current after a successful open, which
  `MachineHost.Error` and `machinecheck` now report (before it, everything said "machine: stopped").
* The session log is the *guest's* stream: `slip_machine_open` saves the host's `stderr` and
  `slip_machine_close` restores it, so a host's own error output does not disappear into the log.

**A frame is not a fixed number of milliseconds.**  `slip_step`'s wait used to be a flat 5 s, which
is right for a frame and wrong for the frames around a load: the slowest measured (the first frames
after a race loads) took up to 10 s on a busy box, and the wait timed out, the host read it as a dead
machine and the scene fell back to its capture - "no opponents" again, with nothing wrong with the
program.  The wait is now decided by the machine's own progress: as long as its poll clock moves the
guest is working and the wait goes on; a guest that has not polled for 5 s is reported as stopped, and
one that polls but reaches no boundary in 30 s is reported as *being on a screen that does not wait
for the display* (the standings screen - docs/unity-plan.md, Step 4, item 1).

`SLIP_SIM_FRAME=1` also flushes the input tape at the same edge, so a frame-boundary capture is a
complete reference; `SLIP_TRACE_FAR` and `SLIP_TRACE_CPU` turn back on the two banners (far calls into
loaded modules, the interpreter's entry/return) that used to be unconditional.

A Unity play session does not unload this DLL, so the host treats the machine as a process-wide
resource: `slip_machine_open` parks and closes any thread a previous session left behind (a thread
whose session is not the current one parks for good in the frame hook), and the managed side owns the
lifecycle in one place (`Slipstream.Game.MachineHost`, which joins the boot thread before closing).

**Working on the plugin with the editor open.**  The build itself succeeds while the editor runs
(`build-plugin.ps1` replaces the DLL under `Assets\Plugins\x86_64`), but Unity keeps the module it
mapped at startup: a play session after a **native** rebuild still runs the old binary, and once the
file on disk is newer the `DllImport` resolution fails altogether (`DllNotFoundException`, measured).
So the loop is: build, quit the editor, reopen.  Loading a copy from somewhere else does not avoid
this - Unity's Mono resolves a `DllImport` only against the plugins it registered at startup, not
against the loader's search path (measured, with the copy loaded by full path and its directory added
with `AddDllDirectory`).  Managed (C#) changes need no restart at all.

**Nothing the guest does may end the host.**  `runtime32.c` ends the run with `exit()` where the
harness must stop - a guest memory fault, an unmodelled INT, the DOS termination, a budget.  Inside the
plugin that would kill the whole editor (measured: the process went into a shutdown that never
finished and had to be terminated), so those sites go through `END_RUN`, which hands the reason to
`g_plugin_terminate`: the guest thread parks for good, `slip_ended()` is true, and `MachineHost.Error`
names the reason.  The guest's own messages (`fprintf(stderr)`) go to
`%USERPROFILE%\AppData\LocalLow\<company>\<product>\slipstream-machine.log` (unbuffered, truncated per
session) - without that file a fault inside a player is invisible.

## Booting into a race from a fixture (docs/unity-plan.md §0c Phase 1, 2026-12-10)

The plugin's scripted front end walk (37 223 520 polls, ~10 s per race start) is a bridge, not the
design.  §0c replaces it with a recorded machine fixture plus a measured configuration.  Phase 1 is
the proof that a resumed run *is* the walked run, and it is green:

* **The capture.**  `--state-entry ADDR:FILE` writes the fixture container at the **first entry of
  one named body** - not `--state-dir`, which would write one for every body in the run.  The race
  fixture is taken at the first entry of `FUN_000586F2`, the body every race path enters to build
  and then run the race (the mode branch of `FUN_000557B6` calls it through `FUN_0005A7F8` for a
  Single Race / Championship, and directly at `0x55AD0` for Practice).
* **The replay.**  `--state FILE` restores the fixture and *enters* the recorded entry instead of
  the program entry.  Script inputs (`SLIP_PRESS`/`SLIP_MOUSE`/`SLIP_POKE`) whose poll is already
  in the past are dropped (`input_skip_before()`): the fixture was recorded from a machine that had
  already delivered them, and re-delivering them at the first poll re-walks the menu inside the
  race.  A press still held across the start keeps only its break.
* **The verdict.**  Both runs write the version-2 stream (`SLIP_SIM_FRAME=1`,
  `SLIP_SIM_SNAPSHOT=<path>`), and `simdiff A B -from <poll>` aligns them at the fixture's poll
  before comparing field by field (`-from` advances each stream to its first record at or after
  that poll; `step` is context, so a stream that starts mid-run may number its first record 0).

Measured 2026-12-10 (Single Race, Arizona, player record 0, vehicle 7):

```
# 1. the reference: the walked run, frame records at every retrace edge
dotnet run --project tools\machinecheck -- --frames 200 --polls 0x4400000
#    -> build32\reference-singlerace.simrec (1 664 records)
# 2. the fixture, from the same walk (SLIP_PRESS / SLIP_MOUSE from `machinecheck --print-script`)
build32\slipstrm32.exe re\import\slipstrm.img --polls 0x4400000 --state-entry 586f2:build32\race.slips32
#    -> "state: wrote build32\race.slips32 at the first entry of 000586f2 (poll 34718480)"
# 3. the replay, same script, frame records from the fixture on
SLIP_SIM_FRAME=1 SLIP_SIM_SNAPSHOT=build32\resumed.simrec build32\slipstrm32.exe re\import\slipstrm.img `
    --polls 0x4400000 --state build32\race.slips32
# 4. the comparison
build32\simdiff.exe build32\reference-singlerace.simrec build32\resumed.simrec -from 34718480
#    -> "simdiff: identical - 404 step(s), 22 field(s) in the table"
```

404 frame records (37 223 520 -> 71 291 472 polls, the whole race the reference run covers) are
identical in the clock, the axes, the PRNG, all ten driver records and all twenty entity records.
`machinecheck --sessions 2` stays green on the same build, so the walked path is unchanged.

**What the fixture did not carry, found by the gate and fixed** (each one a difference that only
shows up when a run starts mid-machine):

| gap | symptom | fix |
|---|---|---|
| file handles were saved **compacted** (`files[k]` = the k-th open file, not its DOS handle) | the first seek after the replay read the wrong handle: "LoadFile - attempted to load a file which is missing", and the program exited 12 000 polls in | the DOS block stores `handle` and reopens each file at that same slot (`dos32_state_load`) |
| the **selector half** of each interrupt vector (`g_ivt_sel`) was not saved | the SB16's IRQ7 handler was entered with selector 0, so `machine_enter` took the flat path and `bad_call` stopped the run at `0x00800680` | `ivt_sel[256]` is part of the DOS block |
| the real-mode segment -> selector alias cache was not saved | the first chained BIOS tick would allocate a *new* selector, so the frame names one the guest never saw | the alias table is part of the DOS block |
| the input schedule is host state | every script event whose poll had passed was delivered again at the replay's first poll | `input_skip_before(polls)` after `state_apply()` |

**What the fixture cannot carry, measured: the config words are consumed before it.**  At the
`FUN_000586F2` entry the front end has already written the record count and built the driver
records (`FUN_00058448` at `0x55B68`), so `[0x543F8]` written *after* the fixture changes the
console and the `0x5842C` lookups but **not** the player's car.  `[0x543FC]` (track id) and
`[0x54444]` (record count) are read *after* it (by `FUN_0004B298` and the record walk), so those do
change the race.  Phase 2 therefore either captures the fixture a body earlier (`FUN_00058448`'s
entry, entering it with the vehicle in `AX` and `ESI = 0x54444`) or calls that builder after writing
the words; `docs/formats/race-config.md` carries the table and the constraint.

**The plugin side (Phase 2, also 2026-12-10).**  `slip_machine_open_state(exe, res, fixture)`
prepares the machine, applies the fixture and leaves the guest thread unstarted (it starts at the
first `slip_run_*`/`slip_step`, entering the recorded entry); `slip_race_config_set(&cfg, err,
len)` writes the words while the guest has not run - the track (row, and the id derived from the
guest's own `byte[0x54E0F+row]`) is settable, the mode and the vehicle are *checked* against the
fixture and refused when they differ (those words were consumed before the recorded entry), and a
row/id pair that disagrees with the guest's table is refused too.  With `has_loadout` set, the
same call writes the garage's loadout into the player's driver record (cash `+0x04`, pod weapon
ids and rounds, turbo `+0x42`, systems mask `+0x46`); `slip_loadout_set` writes the same fields on
a parked machine for the front-end-walk fallback, which has no fixture to write them earlier.
`slip_championship_set(records, 10, round, roster_known, ...)` installs a Championship series
(docs/formats/results.md section 1.4): it sets the mode word `[0x543F0] = 0x13`, the round
`[0x543FE]`, the ten-record field and each record's carried vehicle, slot, cash, points,
standing, grid and AI class, rebuilding AI weapons from `0x58675`/`0x5869D`; it is called
**before** `slip_race_config_set`, which then sees mode `0x13` and applies the round's track and
the loadout.  For a new series (`roster_known = 0`) the fixture's own roster is kept and the
showroom's vehicle is swapped into record 0.  Measured: race at
37 223 520 polls in **2.0 s** per session (walked path: 7.2 s), `parity: identical` over 200 frames
for two sessions in one process, and the same fixture with row 2 loads track 1, no script.

The Unity side is `Slipstream.Sim.RaceConfig` (the typed mirror of the table: `Fixture(mode)`,
`Track(mode, id)`, `Row(mode, row)`) and `MachineHost.StartFromFixture`, which `RaceSession` prefers
over the walk - looked for at `SLIP_RACE_FIXTURE` or
`<persistentDataPath>/race-0x<mode>.slips32`, one file per mode because the mode is consumed before
the fixture's entry and a mismatch is refused rather than guessed.  When that file is missing the
game produces it with `FixtureBuilder`: `slip_machine_open_capture(exe, res, entry, out)` arms an
`oracle_arm_state_entry` capture at `0x586F2` (or `0x57A79` for the preview), the
`OriginalRaceScript` walk supplies the menu clicks, and `slip_run_until_capture(max_frames)` runs
until the fixture has been written (the plugin writes the same `SLIPST32` container as
`--state-entry`, atomically moved into place by the managed side).  Championship uses the measured
`es_champr` route (Single Race clicks plus pokes forcing `[0x543F0] = 0x13`, `[0x543EF] = 0x13`
and round `[0x543FE] = 1`).  Verified in play mode: track 6 and track 1 (`trackId` 1) in Single
Race and Practice from `race-0x11.slips32`,`race-0x12.slips32`, `race-0x13.slips32` and
`preview.slips32` generated on demand, `Source = Original` in each; the walk stays as the fallback
when the machine cannot run (plan section 0c, item 5).

**Adopt the race at the machine's own park.**  A boot is ~2 s: 40-60 ms of open and 2.5 M polls of
the original's own loader to the race's first frame.  The host must look for the race *there* -
`slip_run_to_race()` checks after the machine's first park and after every frame, and the plugin
logs both instants (`plugin: first frame boundary at poll ...`, `race: phase 0x12 at poll ...`).
Stepping one frame before looking is not neutral: the race screen's first frame is 5.4 M polls, so
a "200 frames per chunk" boot loop adopted the race at poll 42.7 M instead of 37.2 M and made a
correct 2 s boot look like 6-11 s.  `MachineHost` now runs `RunToRaceFrames(200)` rounds and adopts
between them.

**Adopting at the park means adopting before the spawn pass.**  The state read at that instant still
carries zero entity handles: a driver record names its entity through `+0x1A`, which the original's
own spawn pass writes, so all ten records are 0 there and the field is empty.  `machinecheck` never
saw this because it compares *frames* - its first compared frame is one boundary later, and its own
report names an entity for every record there (record 0 -> entity 10, record 9 -> entity 1).  A scene
driven by the
adopted state therefore has to be able to add a craft when its record starts naming one: `RaceSession`
does it in an idempotent `EnsureCrafts()` that runs before every placement, and the diagnosis is the
session's own boot line (`session: adopted 10 driver record(s) at poll 37223520 (SingleRace)`)
followed by one craft root per record rather than none.

One more trap for a fixture boot: the editor inherits its launcher's environment, so a
`SLIP_PRESS`/`SLIP_MOUSE`/`SLIP_POKE` script left in the shell that ran `unity open` is delivered
*into the resumed race* (the events after the fixture's poll are still ahead of it).  Start the
editor from a clean shell when measuring a boot.

Until Phase 2 the walk stays, and afterwards it stays as the fallback and as the way a fixture is
recorded.

**Runtime hot paths (2026-12-19).**  The ~10 s fixture boot was measured to be 43 ms of
`slip_machine_open_state` + 3.05 s loader + 6.32 s first race frame, all host-side overhead in the
translated runtime rather than disk or RAM (`runtime32.c`): `getenv("SLIP_TRACE_REP")` was called on
every REP instruction (`host_rep_charge`), the cross-TU runtime calls were not inlined (the build had
no `/GL`+`/LTCG`), and the per-access access ring/watchpoints, per-entry bookkeeping and
`host_call_check` ran even in a plain run.  Phase 1 caches the trace flags, computes `g_diag` once in
`machine_prepare` from all trace/watch/state/simulation/script options (the full bookkeeping runs
when any is set; a plain run skips it) and builds with `/GL` + `/LTCG` in both `build-plugin.ps1` and
`build32.ps1` (MSVC; the Clang fallback builds `-O2`).  Measured on the installed plugin (`--fixture build32\race.slips32`, same polls and
`guest_ms`): open **42 ms**, loader **129 ms**, first frame **202 ms** - about **0.38 s to the race**
where the same machine took ~9.4 s - and later frames **9-10 ms**.  Verified: `machinecheck` 200
frames Single Race and 100 frames Practice (`parity: identical`), plus a diagnostics-enabled smoke
run reaching the same polls.  Phase 2 (event-driven `host_poll`) remains; a prototype measured
~0.2 s total.

## Memory: what went wrong, and what guards it now

A full pipeline run once took the machine down: Windows Event 2004
(Resource-Exhaustion-Detector) names **`decompile.exe` at 125 344 641 024 bytes** while
`java.exe` held 1.5 GB, and `E:\pagefile.sys` peaked at **66.5 GB** before the 101 GB
commit limit was reached. Two conclusions, both measured:

* **`-Xmx` is not the bound.** Ghidra's native decompiler runs outside the JVM heap, one
  process per CPU core (11 were counted on this 16-core box), and `Decompiler.jar`
  exposes no option to cap them. What exhausts Windows is the **commit charge**, and most
  of it is paged out - which is why a process list showed ~2 GB per process while the
  machine sat at 99 %.
* **The trigger was the input, not the settings.** The blow-up only happened after the
  entry-recovery pass had created ~1 000 extra functions, many decoded from data; the
  decompiler then tried to build data-flow for all of them.

What is in place now:

| guard | effect |
|---|---|
| [`ghidra/run-guarded.ps1`](ghidra/run-guarded.ps1) | wraps every `analyzeHeadless` launch, sums **commit over the whole process tree** (java + all decompile.exe), kills the tree at `-LimitMB` (default 12 000) and exits 99. Verified: 775 MB against a 250 MB cap was killed in one second; a child's exit code 7 is propagated |
| `run-ghidra-32bit.ps1` | one guarded JVM per pass, `-Xmx3G`, `-MemoryLimitMB`, per-pass log `re\ghidra-passN-*.log` with the peak; a memory kill aborts the pipeline |
| `-NoExport` | `DecompileAll`/`DumpListing`/`ExportModel` are opt-in - they are the passes that need the native decompiler |
| `ExtraEntries32` filters | immediates only from instructions **inside a function**; a recovered body must **end in a control transfer** (RET/JMP/HLT/INT3) and be 3..0x4000 bytes; per-run cap 2 000 |

Measured after the change: import+analysis **2.0 GB peak**, entries 1.1 GB, analysis2
1.0 GB, clean 0.3 GB, stats 0.5 GB. Window's commit stayed near 10 GB with RAM free.

## The 32-bit code emitter (`EmitC32.java`)

The 16-bit `EmitC.java` is kept next to it as the reference; `EmitC32` translates the
whole program (3 285 bodies, 120 097 instructions, 856 051 p-code ops) into C.  C rather
than C# on purpose: the runtime that has to answer for these
addresses is the *machine* (VGA/VESA, PIT/PIC, OPL2, DOS/DPMI), the 16-bit project's
models for it are C, and the differential oracle has to be able to run the original bytes
against the same objects.  The Unity side consumes this translation later - the same
`recomp32.h` contract can be implemented natively and P/Invoked, or the C transliterated
once the state parity is clean.

What changes from the 16-bit emitter, and why:

| topic | 16-bit `EmitC` | 32-bit `EmitC32` |
|---|---|---|
| addressing | `segment*16 + offset` at run time | one flat space; a `ram` varnode in an operand position *is* memory (`COPY out=ram:0x71882`, `FLOAT2FLOAT in=ram:0x23534`), so it becomes `MEMn`/`MEMWn`, never a segment operator |
| memory widths | 8/16 | 8/16/32 plus 48-bit (the far pointer a `CALLF` reads) through `mem_read_n` |
| calling convention | args on the stack | `__watcall`: arguments already in EAX/EDX/EBX/ECX in the p-code, so nothing is marshalled; what *is* emitted is the stack traffic - the `CALL` p-code pushes the return address, the callee's `RET n` pops it plus the register-spill arguments (`RET 0x8` -> `ESP += 12`), so both sides stay balanced |
| `INT` | `dos_int(vector)` from the mnemonic | the same, but it has to drop the p-code: Ghidra lifts `INT n` to `CALLOTHER swi(n)` plus a `CALLIND` **through the real-mode IVT**, which is meaningless in the flat image |
| `CALL FAR` | - | `call_far(pointer)` - DOS/4GW's real-mode callback path (45 sites) |
| p-code-internal branches | - | an instruction the SLEIGH spec writes with labels (BSR/BSF/CMPXCHG use `<start>`/`<done>`) arrives as a `BRANCH`/`CBRANCH` whose target is in the **constant** space: the value is the position of the labelled p-code operation *relative to the branching op* (BSR's three branches are at ops 3/6/8 and name +6, +3 and -4, i.e. ops 9, 9 and 4). Those become labels in the instruction's emitted body (`L_<insn>_<op>`); treating them as addresses sent the first `BSR` in `FUN_00033668` to `0xfffffffc`. 9 instructions use them |
| x87 | - | `ST0..ST7` are storage `g_st[]` (Ghidra expands the stack rotation into COPYs); the arithmetic goes through `fpu_*` helpers |
| AF | computed from `a ^ b ^ result` | same rule (`R8(0x204)`), 37 596 carry helpers emitted |
| code the analysis left undefined | - | a function body can be *shorter than its own address set*: `FUN_0005bc2a`'s body covers `0x5BC81..0x5BC85` and those bytes are still `??`.  Before collecting bodies the emitter linear-sweeps every undefined byte of an executable, initialised block (`fillCodeHoles()`), stepping over bytes that do not decode and leaving every defined code unit alone.  This only fills holes; it never re-interprets the analysis.  2 499 instructions come back in the `CODE` blocks |
| a decode the analyser refuses | - | `DisassembleCommand` reports success and creates *nothing* when an instruction that starts inside the bytes the frontier needs is already there, and such an instruction was decoded from a wrong seed.  Ghidra's `0x29C66` (`3D 8B 35 F8 9A` - "CMP EAX,0x9AF8358B") is one byte early, so the real `MOV ESI,[0x29AF8]` at `0x29C67` never got an instruction and `FUN_00029C58` looked like a 15-byte function that returns in its middle.  The fill now drops a blocking instruction (never one a function owns) and asks again: 1 991 recovered |
| a short body | a body is `fn_XXXX()` | a body that ends without a control transfer emits `g_tail = <next instruction>; return;` so the machine continues where it would: `bodies cut short : 114 continue at the next instruction, 636 have nothing to continue in (591 of them the end of an orphan run - a fragment, not a function body - so 45 function bodies end without a continuation)` (the raw count was 983, then 638).  A body that continues in *nothing* is a defect when it had pushes on the stack: `SLIP_TRACE_STACK` measures the result (see the harness section).  The 591 orphan ends are where a linear sweep's fragment runs into data (the sweep decodes tables and strings as instructions, 27 603 of them are in no function body); of the ends that land on *undefined* bytes only a handful still decode, ~229 are bytes that do not decode at all and ~226 are one-byte gaps in front of an instruction a function owns, i.e. the analysis decoded the previous instruction one byte short - an analysis repair, not a missing entry |
| addresses the analysis missed entirely | - | one hex address per line in `ghidra/extra32.txt` (`extraEntries()`): the address is cleared and decoded, and a `guest: call to 0xXXXXXXXX, which is not inside any translated function` report names the next one to add.  The list is **authoritative**: it now re-decodes even where an instruction already exists (the hole filler's boundary is not the program's - it decoded `2E 00` in front of `0x26DE6` as a `CS:`-prefixed instruction and swallowed the `JMP`), and it keeps decoding until the 31-byte window has no undefined byte left, because one `DisassembleCommand` stops at the first control transfer and the code behind it (0x136B8's `PUSHAD` prologue and the `CALL 0x26F35` that fills EBX) would then be silently deleted.  Two entries can be needed for one routine: a byte that refuses to decode from a sweep does decode as an entry of its own (0x26DE8, 0x1FE21).  12 entries; the same list also carries the *stack* defects (0x12639, 0x249A6), where a body was cut short in the middle of a push sequence.  The last five came the same way, from the track choice of 2026-12-14: `FUN_0003F2C8` dispatches a command byte through the pointer tables at `0x3F080` and `0x3F10C`, and the Single Race on EGYPT (track id 9) stopped on `call to 0x0003ff2c, which is not inside any translated function` - command 4, which neither Arizona nor Amazon issues.  `0x3FF2C` and `0x40522` (the one-byte `RET` command beside it) now have entries; `0x40AB8`, `0x3FA5C` and `0x41756` were added with them and turned out to be re-entries inside `fn_00040a00` and `fn_0003f8e8`, which the machine accepts as such |
| a body whose *head* the analysis left as data | - | a function's first instruction is not always at its entry: `FUN_00023538`'s body started at `0x23539` and the entry byte (`56` = `PUSH ESI`) was data, so entering the function pushed nothing and its `POP ESI` took the return address - the caller's `ESI` became a data address and four bytes of the guest stack were lost per call.  `FUN_00047150`'s head is `PUSHAD` with `0x47151` inside an instruction the analysis had decoded from before the entry, so its body was one instruction and the `POPAD` lived in another body (-36 bytes per call).  `fillBodyHeads()` gives every such entry the entry list's treatment - clear the window, decode it linearly, stop at the body's own first instruction - and `run()` prepends the result to the body; the analysis' address set is left alone.  **The entry list outranks the function entry**: when the entry has no instruction and lies *inside* an instruction that starts at an `extra32.txt` address, nothing is cleared - the body is re-based onto that address instead (`body head: 0x35f0f re-based on the entry 0x35f0b inside it`).  At `0x35F0F` the analysis started four bytes late, inside the `MOV EBP,[EDI+0xD0]` the entry list decodes at `0x35F0B`; clearing and decoding from the entry both invented an `ADD [EAX],AL` out of the instruction's tail and destroyed the boundary the program ran, which left `fn_00035ED0` - the body that falls through into it - with nothing to continue in (Single Race stopped at poll 45 274 102).  With the re-base the fall-through is a `g_tail` into `fn_00035f0b`.  16 entries (0x15c38, 0x16d6e, 0x17220, 0x20a87, 0x2124f, 0x23538, 0x44812, 0x458c8, 0x47150, 0x49d12, 0x4c6fe, 0x5135e, 0x53da9, 0x5c06d, 0x639f0 - the program entry's `STI` - plus 0x35f0f re-based onto 0x35f0b) |
| re-emitting | - | `-readOnly` in `emit32.args` keeps every model mutation of the run *transient*.  Without it headless saves the program, the fills accumulate (1 006 -> 1 309 -> 692 in three runs) and the emitted code stops being reproducible from the analysis |
| calls and jumps | `CALL`/`JMP` to another function | **every** call goes through `call_near()`, because the callee may end in a jump: a jump is a tail transfer, so the body stores the target in `g_tail` and returns, and the frame that can observe `g_tail` resolves the chain (`jump_to()`, one C frame per chain instead of one per transfer).  The program dispatches through tables of 2-byte `JMP` stubs (`0x5BBD9 + 3*i`), 15 600 transfers in a single poll, which nested the host stack until it overflowed |
| far jumps | - | `JMPF` transfers through a 48-bit pointer whose bytes are part of the instruction - and the program patches them: the SOS timer handler writes the vector it saved into the operand of its own `JMPF 0000:00000000` at `0x28AD9` and chains to it.  So `emitFarJump()` emits `R16(0x102) = MEM16(sel slot)` and `g_tail = seg_base(CS) + MEM32(off slot)` - the same bytes the CPU fetches - instead of the constant Ghidra lifted from the image (that constant turned the chain into a jump to 0, and every tick then leaked twelve bytes of guest stack) |
| non-contiguous bodies | a body is one contiguous range | Ghidra's bodies are address *sets*, and the entry is not necessarily in the first range: `FUN_0005BC74` is `[[0x5BC14,0x5BC18],[0x5BC74,0x5BC79]]`.  Emitted in address order, *entering* the function ran the `0x5BC14` block (`JMP 0x5BB8F`) and the entry's own `SAR EDX,1 / JNC` came after it, unreachable - the dispatch loop's counter register was never shifted, so it never terminated.  `splitRanges()` emits one body per contiguous run with the run holding the entry first (cutting it at the entry if the entry is inside), so a CALL always starts at the address the machine calls: 4 171 bodies instead of 3 285 |
| entry | `fn_XXXX()` | `call_near(RECOMP_ENTRY_ADDR)`: the entry at `0x63978` is itself a jump thunk to `0x639F0` |
| a REP string instruction | (its p-code loop polled per element) | one *instruction* on the CPU: Ghidra lifts `MOVSB.REP` as a loop inside it, and the loop-head rule ("a backward branch is where guest time passes") put a `host_poll()` at that internal label - one poll, i.e. one microsecond, per byte.  A 64 KiB background blit then cost 64 ms of guest time, the game measured its own frame at seven retraces (`[0x12d6c]` = 100 ms) and its 100 ms-granularity fade loop never terminated.  REP instructions are now left out of the loop-head set and charged once, after the loop, for the elements they consumed: `host_rep_charge(start - R32(ECX), width)` at 8 bytes per poll (a 486 moves ~11 bytes/Âµs; a poll is one backward branch, 20-40 cycles).  140 sites; the consumed count matters because the runtime's `strlen` is `repne scasb` with a count of `0xFFFFFFFF` |
| output | one `recomp.c` | 18 parts of 192 bodies plus a dispatch unit, so a 40 MB translation compiles and stays readable |

### What the analysis says the emitter must handle

`Survey32.java` and `PcodeSurvey32.java` (outputs in `re\survey`, `re\pcode32`):

* **x87 - 30 instructions in the whole listing**, 19 of them inside four function bodies
  (`FUN_00021255` 3, `FUN_000233bd` 4, `FUN_00023452` 11, `FUN_0004dffd` 1), the other 11
  in code that is not in any function.  The p-code is 3 `INT2FLOAT`, 3 `FLOAT_SQRT`,
  6 `ROUND`, 3 `TRUNC`, 2 `FLOAT2FLOAT`, one `FLOAT_ADD`, one `fscale` and one `ffree` -
  i.e. a 64-bit integer square root (`FILD qword / FSQRT / FRNDINT / FISTP`), one
  `FNINIT/FSTCW/FLDCW` probe and two compares.  **There is no floating-point 3D maths**:
  the engine is fixed point.  `"Maths coprocessor required."` is the Watcom runtime's own
  message.  *(Superseded 2026-12-07: that count reads a partial export.  The audit in
  [docs/formats/x87-audit.md](../../docs/formats/x87-audit.md) lists all 46 sites from the
  translation's own instruction set - 18 in the three real math bodies, 28 in data regions no
  run enters - and shows the simulation is integer-only.)*
* **INT - 184 instructions in the listing, 166 inside functions**: `0x10` 5, `0x11` 1,
  `0x16` 6, `0x21` 72, `0x2F` 5, `0x31` 71, `0x33` 3, `0x4B` 2, `0x3` 1 (plus `INT3` 12,
  `INT1` 1 and `INTO` 1 in the listing, 19 INT in code outside functions).  Every one is
  `CALLOTHER swi(n)` + `CALLIND` through the IVT, so all of them are modelled services.
* **Indirect - 374 `CALLIND` in function bodies, of which 166 are the INT dispatch**.  Of
  the 208 real indirect calls, 163 go through a register or a pointer table (emitted as
  `call_near`) and 45 are `CALL FAR` through a 48-bit pointer.  **51 computed jumps**
  (`BRANCHIND`), from 47 `JMP reg` and 11 `JMP [mem]` in the listing; exactly one is an
  indexed table (`JMP dword ptr CS:[EAX*4+0x10CB8]`), one is a 128-entry table of code
  labels (`&PTR_LAB_0003f10C[EBX & 0x7F]`), and the decompiler recovered **no `switch`
  statements at all** - so every computed jump is a `jump_to(address)`.
* **Code outside functions - was 108 207 bytes in 652 runs, is 43 543 bytes in 698 runs.**
  The code that recursive descent cannot reach is reached through pointers: a table entry
  (`&PTR_LAB_0003f10C[EBX & 0x7F]`, the 6-byte dispatcher records at `0x79494`, the
  `MOV EAX,0x6A0B7` callback addresses) and never through a straight `CALL rel32`.
  `scripts/ExtraEntries32.java` scans the image for both kinds of pointer - *unaligned*
  dwords, because a 6-byte record puts its callback at an offset like `0x79496` that a
  four-byte stride never visits - keeps a pointer only when four or more of its neighbours
  in a 128-byte window also point into the code object, and makes the target a function
  when its first byte follows a `RET`/`JMP` or alignment padding or starts with the Watcom
  prologue.  `run-ghidra-32bit.ps1` runs it after `LeClean` and then **analyses again**, so
  the seeds get proper bodies and their own callees; a second `LeClean` drops the code the
  sweep invents in the gaps.    Result on SLIPSTRM: 2 381 functions, **94.4 % code coverage** (360 748 bytes),
  92 427 instructions inside bodies - 47.7 KB in 701 fragments remain (alignment pads,
  jump-table and string data between functions, and bodies the analysis still truncates).
  The heuristic keeps a few dozen data blobs it mistook for functions; they are
  unreachable, only add code, and the emitter reports every body that ends without a
  terminator ("bodies cut short"), so they cannot hide a real gap.

### Build and first run

```
# one command rebuilds the analysis, the recovered entries and the exports (~25 min)
powershell -ExecutionPolicy Bypass -File tools\ghidra\run-ghidra-32bit.ps1 `
    -ObjectBase '0x10000,0x6F000,0x70000'

# emit (re\recomp32\*.c, ~5 min)
& "$env:GHIDRA_HOME\support\analyzeHeadless.bat" re\ghidra slipstream `
    -scriptPath tools\ghidra\scripts -process slipstrm.img -noanalysis -readOnly `
    -postScript EmitC32.java re\recomp32 slipstrm 0x63978 192

# compile + link with the MSVC x86 toolchain (the only 32-bit C compiler on this box)
powershell -ExecutionPolicy Bypass -File tools\recomp32\build32.ps1
build32\slipstrm32.exe --polls 300000
```

The translation compiles and links without warnings and runs: the machine loads the flat
image, the entry thunk jumps to the Watcom startup at `0x639F0`, and the guest then runs
its own code - DPMI heap setup, interrupt vectors, `CONFIG.INI` read (it gets
`SoundCard=0xE015` = SB16/AWE32 and `MusicCard=0xA002` = AdLib out of it, the values of
the GOG install), `HMIDRV.386` opened, the loader walks the file's driver records until
one carries the requested device id `0xE015`, allocates a DPMI block, builds a
descriptor for it and reads the module (`0x6F2` bytes, "HMI DMA Driver For SB16 8
Mono") into it.  It then enters the driver with `CALLF [EBP+8]` at `0x64E2F` - and stops
there (`541` entries, `call_far`), because the target of that call is a **second
program**, not part of the translated image.

Two harness rules learned here: `INT 21h 4Ch` must end the run (a real DOS process never
returns from it, and continuing executed the bytes after the INT until the guest stack was
destroyed), and a fault reporter that reads the guest stack must not fault itself.

### The state-parity harness (`runtime32.c`)

The oracle compares state, never pictures, so the run has to be able to say *which byte*
differs.  Until the PIT gives the guest a frame clock, the poll counter is the clock: a
hash is taken every N polls and at exit.

```
build32\slipstrm32.exe --mem-hash            # hash at exit only
build32\slipstrm32.exe --mem-hash 1000       # ... and every 1000 polls
    --oracle                                 # run the program in the interpreter, not the
                                             #   generated C (the other half of every diff)
    --state-dir DIR                          # --oracle + record a fixture per body entry
    --state FILE [--oracle] --state-out FILE # replay one fixture and write what it produced
    --state-entry ADDR:FILE                  # the same fixture, at the FIRST entry of one body
    --state-at N:FILE                        # ... or at the Nth entry of the run
    --call ADDR                              # ... entering at ADDR instead of the recorded EIP
    --diff-state A --diff-state B            # diff two states, byte by byte (exit 1 if they differ)
    --bodies-report                          # (--oracle) how many of the 3 833 bodies were entered
    --hash-range 0:800000                    # narrow the RAM the hash covers (hex lo:hi)
    --dump-mem 800000:6f2:block.bin          # dump start:len:path (hex, repeatable)
    --dump-at 540                            # ... also dump when entry 540 is reached
    --dump-regs regs.bin                     # the register file + x87 stack at exit
GUEST_WATCH=70b84:6                          # report writes into a range
GUEST_WATCH_READ=71a64:8                     # ... and reads
SLIP_WATCH_VALUE=a0a00000:a0afffff           # report stores *of* a value in a range
SLIP_WATCH_MAX=8                             # print only the first 8 hits (the count keeps going)
SLIP_FILL_LOG=31c0000:3210000                # the renderer's own fill path, in a poll window (hex lo:hi)
SLIP_FILL_MAX=240                            # ... how many lines (default 200)
                                             # the same window also traces the strip fills:
                                             #   `pat:` the mode's pass table and the slots' records,
                                             #   `gen:`/`genw:` FUN_0001DCF7's count and source words,
                                             #   `rec:`/`rA:`/`rB:` the projected slot block itself
SLIP_AUTO_PATH="69.2,16.7,67;72.5,17.1,73.9"  # keyboard driver: the course line, x,y,z per point
SLIP_AUTO_SLOTS=1eb2,87a,858,...             # ... or a slot route: follow the track's slot graph
SLIP_AUTO_AT=2400000                         # ... first poll (default 2400000)
SLIP_AUTO_EVERY=8000                         # ... controller period in polls
SLIP_AUTO_NEAR=0.8                           # ... how close counts as reaching a path point
SLIP_AUTO_DEAD=0.05                          # ... heading dead band (radians)
SLIP_AUTO_TURN=3.15                          # ... release the throttle above this heading error
SLIP_AUTO_LOG=1                              # ... print every decision
SLIP_AI_LOG=1                                # the opponents' 16.16 positions every SLIP_AI_EVERY polls
SLIP_COUNT=42a9a,586f2                       # how often those body starts are entered (both builds)
SLIP_SOUNDLOG=1                              # the sound module's play pass: every registered voice
                                             #   (`sfx:` id/mode/object/position) and the listener it
                                             #   resolves distances against (`sfxlistener:`), one line
                                             #   per pass - the oracle side of RaceAudio, see
                                             #   docs/race-sounds.md
SLIP_OPLLOG=build32\opl.bin                   # every OPL2 register write as {u64 poll, u16 port, u8
                                             #   value}: the music driver's stream, replayed to see
                                             #   where it loops (docs/formats/hmp.md)
SLIP_ENTRY_SET=build32\es.txt                 # write every body start entered, one hex line each,
                                             #   at exit (see "Coverage", below)
SLIP_SIM_SNAPSHOT=build32\s.simrec:1000000    # write the simulation-state stream (record every
                                             #   N polls; docs/sim-contract.md)
SLIP_TAPE=build32\s.tape:1000000             # write the input/time tape alongside it (the same
                                             #   cadence; delta + key/mouse events + key table)
SLIP_TRACE_POLL=125090:125110                # the poll-site address of every poll in a range
SLIP_TRACE_REP=1                             # every REP charge (elements, bytes, polls, hint)
SLIP_TRACE_FAR=1                             # every far transfer the interpreter takes
SLIP_TRACE_ENTER=1                           # where each interpreter handler entry ended
SLIP_TRACE_DPMI=1                            # every descriptor/block the guest builds
SLIP_TRACE_DOS=1                             # every DOS open, read and seek
SLIP_TRACE_JUMP=lo:hi                        # the previous entry when a transfer lands in a range
SLIP_TRACE_VEC=1                             # every interrupt-vector write with the selector's base
SLIP_CPU_STEPS=3000000                       # stop the driver interpreter after N steps
SLIP_ENTRY=0x1405C                           # run *another* LE image: its entry (see "a second
SLIP_ESP=0x55A00                             #   executable", below) and its stack top
SLIP_EXE_PATH=C:\SLIP5000\PLAYGDV.EXE        # ... the path the guest sees as its own (PSP env)
SLIP_CMDLINE=' INTRO.GDV'                    # ... and its command tail (PSP:0x80)
--dump-every 500000                          # --dump-mem's ranges again every N polls, the sequence
                                             #   number appended to the path (<path>.000000)
SLIP_DUMP_LOG=1                              # ... one line per sequence dump
SLIP_TRACE_ENTRY=20000                       # every function entry (address, esp, eax)
SLIP_TRACE_ENTRY=192700:40                   # ... or a window: 40 entries starting at 192700
SLIP_TRACE_REGS=1                            # ... and the whole register file, per entry
SLIP_RUN_AT=0x5bb6e                          # run that region in the interpreter instead
--port-report                                # the twelve busiest ports at exit
SLIP_TRACE_SB16=1                            # every DSP/mixer port access and each block the card starts
SLIP_TRACE_DMA=1                             # the 8237 registers the driver programs (mode/page/address/count/mask)
SLIP_DMA_CAPTURE=build32\dma\cap             # write each block the card is given (<prefix>-NNN.bin) and a log
SLIP_DMA_MAX=64                              # ... at most this many blocks (default 64)
SLIP_SMP_HEAP=build32\smp-proof\heap.bin      # where SoundSampleTests looks for the guest-RAM proof dump
--dump-fb fb.ppm                             # the mode 13h framebuffer through the DAC
```

`SLIP_AUTO_PATH` / `SLIP_AUTO_SLOTS` is a **closed-loop keyboard driver**.  The harness has no
window, so a lap has to be flown from the machine's own state: the controller reads the car's 16.16
world position out of the race's entity list (`[0x26628] + 0xAE + 0x14/0x18/0x1c`), takes the heading
over its last six samples (so a wall bounce cannot flip it), and presses left/right/up/down/space
itself through the same `machine_key()` path the scripted presses use.  Nothing in the guest is
written, so it is still *input*: both builds compute the same keys from the same state and a parity
run stays a parity run.  Measured with it - a left hold takes the car to -x and a right hold to +x from
the same state (68.385/66.280 against 70.284/67.272 after `0x200000` polls of the key from
`0x2500000`).

Two ways to give it a course, both measured:

* `SLIP_AUTO_SLOTS` lists the lap as **slot offsets of the track's own graph** (`[0x33D40]` +
  offset).  The driver lifts each slot's origin and box out of guest memory, steers at the origin of
  the next slot, and advances when its own copy of the game's containment test
  (`FUN_000384ed`/`FUN_00038524`: position minus origin against six signed 1/1024-unit bounds) says
  the car has entered that slot, so a wall contact cannot make it lose its place.
* `SLIP_AUTO_PATH` lists the lap as a **line of x,y,z points** (world units).  It aims at the next
  point and advances when it arrives (or is past it), which is what a recorded lap needs; the y of
  each point matters - the corridor's height is not constant, and a craft 1 unit low cannot enter a
  doorway whose box starts at y = 17.09.

Both were used to fly the craft round the course; see the section on the course and the lap counter
below for what they reach and where they still stop.

A body that has no instruction at its end and no body to continue in returns to its caller, and the
emitted C says so on stderr (`guest: body fell off the end at 0x0003bdab (polls=â€¦ entries=â€¦ pc=â€¦)`,
once per address).  That line is how the driving run named its last two analysis holes without a
build-and-run cycle each: the body's end *is* the address the entry list needs.

### The course, the lap counter and the Practice mode (measured, 2026-12)

**The lap is a slot graph, and the counter is decided on one transition of it.**  `[0x33D40]` is the
slot array, `[0x33D44]` the box table.  A slot record names its box at +2, up to three neighbours at
`+4`/`+8`/`+0xC` (offsets into the same array, 0 = none) and its own 16.16 origin at
`+0x12`/`+0x16`/`+0x1A`; a box has a validity word at +4 and six signed 1/1024-unit bounds at
`+8..+0x12`.  `FUN_000384ED` subtracts the origin from the position and `FUN_00038524` compares the
result with those bounds - that is the game's "which slot am I in", and `FUN_0003A99B` is the cell
grid that proposes candidate slots to it.  The car carries the slot it is in as a pointer at +0xD0
(the word offset is that pointer minus `[0x33D40]`, which is what `FUN_00034BE0` returns after
subtracting).

Walking the neighbours from the first slot closes a chain of **59 slots** whose first and last box
touch exactly at the finish line.  `FUN_0005A4EC` runs once per frame over the driver records
(`[0x592D0]` = `0x54444`, a u16 count at +0 and the records from **`0x54446`**, stride 0x4E) and
compares the new slot with the stored one at `+0x28`: first->last sets the flag at `+0x22` (a bounce
backwards over the line, and it is swallowed), last->first is a lap.  The record itself (**offsets
are relative to the first record, `0x54446`**; the values below were recorded before the slot
offsets were re-derived, see *A lap completed* for the current ones):

| offset | meaning | first measured value |
|---|---|---|
| `+0x0E` | lap time (ms) | 5 315 at 42 M polls |
| `+0x12` | total time (ms) | 5 315 |
| `+0x16` | best lap (ms) | 0 |
| `+0x1A` | racer handle (entity byte offset) | 0x00AE |
| `+0x1C` | progress (from `FUN_0003BD0D`) | 0x00EBFD07 |
| `+0x20` | **lap counter** | 0, then 1 at the line |
| `+0x22` | backwards-over-the-line flag | 0 |
| `+0x24`/`+0x26` | rank | 1 |
| `+0x28` | current slot | `0x1EB2` (last) at boot, `0x087A` (first) after the line |
| `+0x2A`/`+0x2E` | engine / control damage (16.16) | 0.0, then 2.0/1.0 per contact |

Measured writes (translation build, `GUEST_WATCH=54466:a`): poll 32 114 912 initialises the record
(`0x54466 <- 0`, `0x5446E <- 0x1EB2`); poll **39 614 179** writes `0x5446E <- 0x087A` and
`0x54466 <- 1`; from there the `INC` at 0x5A62F increments the counter on every further last->first
transition.  Those two offsets are the **track's** finish pair, not the loader's placement: they
are `0x087A`/`0x1EB2` on track id 6 and `0x067A`/`0x069C` on track id 4 (see *Tracks: one format,
two datasets measured*).  A second lap had never been produced at the time: the autopilot flew the
chain in order
and could not get through the doorway between slots `0x1068` and `0x1234` on every attempt.  That is
now closed - see *A lap completed, and the four readings that unblocked the driver* below, which
also records that the door was not the geometry but the entity index, the axis ramp and Space.

**The opponent cars are frozen because the session is Practice.**  The race type is `[0x543F0]`.
The menu texts in `res/game/SLIPCD.RES` name the one-player modes and the menu code at `0x4CEAC`
maps them: `OP11..Practice` -> 0x11, `OP12..Single Race` -> 0x12, `OP13..Championship` -> 0x13
(German: `Training`, `Einzelrennen`, `Meisterschaft`).  The scripted walk selects item 0, so
`0x543F0 = 0x11` is written at poll 15 049 277 - Practice.  Consequences, all measured:

* `FUN_0005A4EC` skips its race-over tail for 0x11 (`CMP [0x543F0],0x11; JZ` at 0x5A662), and the
  race loop never sets the phase word `[0x54408]` to 5 (0x58AD7 is skipped, 0x58AFA stores 0).
* the 14 opponent entities still exist (handler `0x42BD5`, stride 0xAE) and still take the spawn
  positions of the table at `[[0x592D6]*4+0x5502C] = 0x55058`, count **14**, 16-byte records of
  (x, y, z, session) - but their 16.16 positions never change: `SLIP_AI_LOG` sampled all 14 every
  262 144 polls for 230 s of race time and every path is 0.0 units long.  `SLIP_COUNT` shows the AI
  creator `FUN_00042A9A` *is* entered 14 times, so the craft exist; their per-frame drive is only
  reached in Single Race or Championship.

Steering the menu to Single Race (`0x543F0 = 0x12`) reaches code the Practice session never runs and
named a new boundary: at poll 45 271 438 the run reported
`guest: body fell off the end at 0x00035477` and then `call to 0x31bd3a47, which is not inside any
translated function`.  `0x35467` is the tail of `FUN_0003544F`, which the analyser cut at its
`CALL 0x36E57` (the emitted C even says `body cut short at 0x00035467 - continue there` and emitted
it as an ORPHAN, so the harness could not follow it); the bytes there are `MOV EDI,[EDI+0xD0]`
(8B BF D0 00 00 00) then the box lookup.  With `35467` in the entry list the path ran on to `0x35F0B`
(`MOV EBP,[EDI+0xD0]`), where the entry list alone could not help because `fillBodyHeads()` deleted
the instruction the list had just decoded - see the re-base row in the emitter table.  With that
fixed the path is clean:

* `[0x543F0] = 0x12` at poll **38 643 376** (the `cf0000:50:60000` Down step in the script),
* the race phase `[0x54408]` reaches **5** at poll **44 935 756** (the value Practice never sets) and
  then counts down **4, 3, 2, 1, 0** at 46.5 M / 47.4 M / 48.4 M / 49.4 M / **50 348 081** - the start
  countdown, which never ran in Practice,
* **no `body fell off the end`, no `call to 0x...`, no fault at all** in 5 033 164 800 polls
  (199 026 034 entries), and none in the 149 946 368-poll run either,
* and the corrected target really is entered: `SLIP_COUNT=34ced,44fb4,44ccc,35f0b` over 100 M polls
  reports **186 / 176 / 0 / 765** entries - the call at `0x44FFB` runs `fn_00034ced` 186 times, the
  body `0x35F0B` the earlier fix re-based is entered 765 times, and the neighbouring `0x44CCC` (the
  one Ghidra decoded `0x44CED` inside) is never entered at all,
* and the opponents move and stay in parity: `SLIP_AI_LOG=1` samples the records at `[0x26628]`, and
  all 182 positions at the 13 sample polls the `--oracle` build also reaches are **identical** on
  both builds (entities 2..10 each take 11 distinct positions, entity 2 from `37.839 2.929 76.466`
  through `21.318 1.565 94.275`, `47.536 0.860 121.384`, `74.230 1.398 109.325` and back to
  `36.773 1.610 96.820` at poll 134.2 M, after which both builds hold it).  In Practice the same 14
  records held one constant position for 230 s.  The trace is the autopilot's missing racing line.

**The race window is at parity** (`--polls 0x9000000 --mem-hash 0x800000 --hash-range
0x1000:0x520000`, the same press script on both builds): 19 hash points, **0 real differences** (18
differ only in `entries=`), the same exit `ram=407ea3d1a06ef36a all=b7ca135ab6ada3c5` at `pc=0x6382b`,
ports 21.0 M in / 357 K out on both.  That covers the mode write, the countdown, the opponents'
whole 76 M-poll run and the point where they stop - i.e. the code the Practice session never
reaches is now as faithful as the code it does.

**The blocker after that was the image, and the reference dump settled it.**  The run used to stop at
80 408 927 polls on `call to 0x01034ced`.  The `CALL` at `0x44FFB` read `E8 ED FC FE 00` from
`re\import\slipstrm.img`, while `SLIPSTRM.EXE` holds `E8 ED FC FE FF` there - a near call to
`0x34CED`.  Ten of the 17 665 fixup records give their source offset as a **negative 16-bit page
displacement** (page 37 offset `0xFFFD` = the field starts 3 bytes before that page): the linker
records a 32-bit field that straddles a page end in both pages it touches.  `le-image.ps1` treated
the negative copy as a plain page offset, so it landed `0x10000` past the field and its carry
rewrote the two bytes behind it.  DOS/4GW's own relocated memory (a `MEMDUMPBIN` dump of the running
program, load base `0x1DC000`) holds the file's bytes at all ten addresses, so the fix is measured:
the offset is signed and a field already patched is skipped.  With the corrected image the call is a
near call to `0x34CED` - a real function entry, `fn_00034ced` `0x34CED..0x34D8E` - and the run covers
**149 946 368 polls with no fault, no fall-off and no bad call** (34 613 617 entries, 41 s).
The ten addresses to check an image against on any re-generation are `0x3EFFE 0x42FFF 0x44FFD
0x49FFF 0x4DFFE 0x53FFE 0x55FFF 0x59FFD 0x69FFF 0x6DFFE`.

**Parity of the flown course** (`--polls 0x8000000 --mem-hash 0x40000 --port-report`, the same
script on both builds): 511 hash points, **0 real differences**, 479 differing only in `entries=`,
32 identical in every field; exit `ram=bd3321e7e6a40ce2 all=d131be6d81816846` at `pc=0x32c2d` on
both, ports 19 878 134 in / 511 126 out, coverage 1 256 of 3 835 (32.8 %) from the oracle build.  The
lap-counter write at 39 614 179 falls inside that window, so the one counter step this port has
produced is identical on both builds.
Two of those grew during the mouse hunt: `SLIP_TRACE_ENTRY=<from>:<count>` prints a *window*
into the entry stream (a fault names the entry it happened at, and the 32-entry ring is far too
short to show the chain that led there), and a watch line now ends with `polls=`, so a store can
be placed in time instead of only in the code.

The **boot/menu baseline** is the acceptance test that must not move on any emitter or image change:
`--polls 0x520000 --mem-hash 0x1000 --hash-range 0x1000:0x520000` gives 1 314 hash points with
**0 real differences** (2 differ only in `entries=`), the same exit
`ram=9f9bb74dceccade6 all=d75b12fe994a55e0` at `pc=0x2cb8d` on both builds, `entries=29288`.  The
hashes are the ones the *current* image produces - the ten fixup corrections changed 12 bytes of
guest RAM, so an older recording of this line is not comparable.

`SLIP_RUN_AT` is the second implementation of the ISA applied to the *program's own* code:
`i386.c` executes the bytes at that linear address from a clean register file (segments base 0,
the real stack top with a sentinel return address) and reports what it leaves behind, without
the translation being involved.  Aligning its instruction trace against the entry trace of a
translated run address by address is what named the non-contiguous-body bug: the interpreter's
`SAR EDX,1` halved EDX six times and returned, the translation's EDX never changed.

`hash N <why> ram=â€¦ all=â€¦ polls=â€¦ entries=â€¦ pc=â€¦` hashes guest RAM on its own (`ram`) and
together with the register file and the x87 stack (`all`), so a differing line says
whether memory moved or the two builds are simply at different instructions.  A watch line
`watch: #n write 00800000 (4) <- e9e20100 at pc=0006c0b6 â€¦` names the address, the value
and the function that produced it (`pc` is the last function entry, which is what the
emitted code records; inside a sound driver it is the driver's own linear address, because
the interpreter reports the instruction it is about to run).  The two runs must be
identical: with the same image and the same `res/game`, `--mem-hash` prints the same line
on every run.

Four things the harness learned while chasing the tick's twelve lost bytes:

* **A delivery must give the guest stack back.**  `deliver_vector` compares the ESP it
  pushed the interrupt frame at with the ESP the handler returned with and reports
  `intr: vector 08 returned with esp â€¦, entered with â€¦ (12 bytes leaked)` - the state that
  names a handler whose IRETD never ran.  Measuring 12 bytes per tick instead of
  subtracting `esp` at two points eight million polls apart is what turned a wild pointer
  into a one-line report.
* **A fault must keep its evidence.**  `--dump-mem` windows are written on the fault path
  too (they used to be written only at exit, i.e. never, because a fault exits).
* **The access ring has to tell reads from writes.**  `mem_check()` stamped every entry as
  a read, so a store past the end of memory looked like a load; it now records the kind,
  and `guest_bad_mem()` prints 32 dwords of the guest stack, which is the call chain (the
  emitted CALL pushes its return address there).
* **`--polls` ends a run with the same report an exit does** (`atexit(report)`), plus the
  last 64 entries, so a healthy run is as diagnosable as a faulting one.  `--dump-mem` is
  bounds-checked against RAM: an 8-digit address that is a typo for a 7-digit one used to
  crash the host instead of reporting it.

Two things the harness had to learn for the 32-bit program:

* **A watchpoint has to see every store.**  `g_mem` is also written by the 386
  interpreter (`i386.c`) and by the DOS read service, which both bypass `mem_write32`;
  they now report through `guest_store()`/`guest_touch()`/`guest_load()`, so `GUEST_WATCH`
  and `SLIP_WATCH_VALUE` cover them.  Without that, the store that corrupts a heap node is
  exactly the one the watch cannot see.
* **A watchpoint has to see every *byte* of a store.**  The range test compared the store's
  start address only, so a 64 KiB resource read into `0x861508` was invisible to a watch on
  `0x86B020` - and that read is what had put a dash line where the allocator expected a
  pointer.  The test is now an overlap (`a < hi && a + n > lo`).
* **A store of a *value* is a different question from a store at an *address*.**  When a
  pointer goes wild, the address is only known after the fact; `SLIP_WATCH_VALUE` names the
  instruction that *wrote* the bad value (it is how the nine `0x48` stamps the FM driver
  puts on the structures it converts were found, and so which buffers it actually walked).
  It covers every store width now - the 16-bit store that put a heap flag word into the
  front end's track global (`value: 000543fc <- 000009f2 at pc=00025c09`) was invisible
  while only `mem_write32()` reported.
* `SLIP_CPU_STEPS` stops a driver mid-loop and prints the last 16 instructions, which turns
  "the module needs 7 M steps" into "it is inside this loop of its own code".
* **A handler must leave the interrupted code's registers alone.**  The CPU saves no
  general register, so `deliver_vector` snapshots all eight before the delivery and reports
  the first one that comes back different (`intr: vector 08 left ecx=000004a9 (was
  00000000)`).  That one line was the whole of a wild-pointer hunt: the timer callback
  `fn_00029c58` returned in its middle, so its `POP EDI/POP ESI/POP ECX/POP EBX/POP EAX`
  never ran and the page blit it interrupted continued with the driver's pointers.  The
  mouse delivery carries the same two checks (registers and the stack pointer), because a
  handler's `RETF` pops a frame the *driver* pushed: `machine_mouse()` had called it with no
  frame, so every button event took eight bytes of the interrupted code's frame and the
  blit's pops read their neighbours' saved register values.
* **The access ring records the caller, not the last function entry.**  `guest_pc()` only
  knows the body that was entered, which is useless when the fault is 2 KB into a body;
  `mem_check()` now takes `_ReturnAddress()`, and `build32.ps1` links with `/MAP` and
  `/OPT:NOICF /OPT:NOREF` so the address can be named as `fn_XXXXXXXX` (identical-code
  folding otherwise points several bodies at one symbol).
* **A call has to give the guest stack back.**  `call_near()` captures ESP before it enters
  the callee and hands it to `host_call_check()`, which reports the calls that come back with the
  caller's frame gone (`SLIP_TRACE_STACK=lo:hi[,lo:hi...]` narrows it to target ranges, a bare
  value is a single target).  Only *unexplained* drifts are reported: the reference is
  `esp_in + 4` (the emitted CALL pushes the return address and the callee's `RET` pops it), and a
  positive drift is left alone because the interrupt delivery's `IRETD` gives back twelve bytes
  through a four-byte frame (+8) and a `ret n` gives back its arguments.  What is left is a
  callee that returns *below* where it was entered - a body that ran off its own end with its
  pushes still on the stack.  `stack: call 0125f4 from 027474 returned with esp=07bd50 (entered
  07bd58, -12)` and later `call 0249a0 ... -28` were each the whole of a hunt that had shown up as
  a wild pointer many frames away; the entry that ends a long hunt is the largest drift, and the
  innermost report under it is the defect.
* **`_ReturnAddress()` is not always an instruction boundary**, and a map that names a body
  is not a witness: the guest stack is.  When the two disagreed, the stack (the return
  addresses the emitted `CALL`s push) named the routine, and the emitted C for that routine
  named the instruction.  The map also only names anything when the image loads where the
  linker put it: `build32.ps1` now links `/DYNAMICBASE:NO`.  With ASLR on, the same
  instruction printed a different `caller=` on every run and the lookup named whatever
  function happened to land on that offset (a `malloc` fault was once resolved to
  `fn_00043708 + 0xb54`).
* **The watch prints the caller now.**  `watch: write 7155d (2) <- 00000407 ... caller=0xâ€¦`
  names the instruction that stored, which is what turned "some pointer is wrong" into "the
  program registered its own callback as `(CS, 0x672BB)` at `0x61D45`": the `pc` hint said
  only `0x5db74`, the entry of the routine, and the routine writes four different pointers.


### A lap completed, and the four readings that unblocked the driver (measured, 2026-12)

> **Correction (measured later, same notes).**  The lap below is a real lap of the race loop and
> it is at parity, but **the craft was not driven by the `SLIP_AUTO` driver: the game's autopilot
> flew it.**  The press script never drove the front end, so the front end idled into the attract
> race, and that race enables the autopilot switch:
>
> * `GUEST_WATCH=543f0:4` on the step-1 script reports **`write 000543f0 <- 00000012 at
>   pc=00055843`** - inside `FUN_000557B6`, whose prologue sets `[0x54410]=1` (0x5582F),
>   `[0x54414]=1` (0x55839), `[0x50254]=1` (0x55843) and `[0x543F0]=0x12` (0x5584C).  It is not the
>   menu path, which writes the mode from `pc=0x25C09` (the scripted front end) at poll 15 049 277.
> * the same run's front-end block reads `[0x5440E] = 1` (one lap), `[0x54410] = [0x54414] = 1`
>   and `[0x50254] = 1`.  A real Single Race keeps `[0x5440E] = 6` and leaves all three flags 0.
> * `FUN_000512D9` is what feeds the physics, and with `[0x50254] != 0` it returns
>   `FUN_0005135E`'s triple instead of the stick at `[0x54420]`.  The driver's key presses still
>   move the axis words (measured: `[0x54420] = -0x4000` while `0x4B` is held), but nothing reads
>   them: the autopilot never reads `0x54420` either, so its output is unaffected.
> * with **no driver at all** (`SLIP_AI_LOG=1 SLIP_AI_ENTS=9`, the step-1 press script, no
>   `SLIP_AUTO_*`) entity 10 - the player, handle `0x6CC` - leaves `42.969 2.929 74.757` at poll
>   54.5 M and flies the circuit by itself (`23.002 1.696 81.284`, `36.459 1.611 97.276`,
>   `58.690 2.217 87.326`, ...).  The 182 "opponent" positions quoted below, entities 2..10, include
>   that autopilot-flown craft.
>
> So the first lap proves the race loop, the lap bookkeeping, the finish rule and the parity of the
> new code - it does not prove that an input-driven craft can be flown, and it does not prove that
> "the craft accelerates by itself; there is no throttle key" (that sentence is retracted below).
> The attract race is also the cheapest way to reach a *moving* craft and the whole race-over
> tail: it sets `[0x5440E]=1`, so one lap finishes it.

Step 1 of [PLAN.md](../../PLAN.md) is done: `[0x54466]` (the lap counter) reaches **2**, the best
lap is set from the first lap, and the whole run is fault-free.  Four measurements got there, and
three of them correct a belief that had been in these notes.

**1. The driver list is `[0x592D0] = 0x54444`, and the first record starts at `0x54446`.**
`FUN_0005A4EC` is the lap logic and it says so itself: `MOVZX ECX,[ESI]` (a u16 count at +0),
`ADD EDI,2` (records at +2), then `ADD EDI,0x4E` per iteration.  So the *list object* is a
two-byte header followed by the records: `[0x592D0] + 0x20` is the lap counter of record 0, which
is `0x54466` - the address the harness has been watching all along.  **Every field offset in the
table above is relative to `0x54446`, not to `0x54444`**; the count is `word[0x54444]` (= 10 in a
Single Race, always 10 - the player plus nine opponents).  `0x54440`/`0x54442` are a different
structure.  Decoded, record 0 (the player) reads: `+2` type 0 (1 = player 2, 2 = opponent,
3 = ...), `+0xC` pause, `+0xD` finished, `+0xE` lap time (ms), `+0x12` total time (ms), `+0x16` best
lap (ms), `+0x1A` handle, `+0x1C` progress, `+0x20` lap counter, `+0x22` backwards flag,
`+0x24`/`+0x26` rank, `+0x28` current slot, `+0x2A`/`+0x2E` damage (16.16).

**2. The simulation is time-based, not frame-based, and the clock is a 70 Hz PIT counter.**
`FUN_00012D80` installs a 70 Hz timer (rate clamped to `0x46`) whose ISR (`0x12E3A`) adds
`[0x12D64] = 0x49240000` (fraction) and `[0x12D60] = 14` (integer ms) to `[0x12E54]` per tick.
Once per frame `FUN_00058B17` calls `FUN_00012E5C`+`FUN_00012E7B`, which measures the *frame
delta* from that counter, clamps it to `[14, 1000]` ms and stores it at `[0x12D6C]`; `FUN_00012F2C`
then derives `[0x12D68] = 1000/delta` and `[0x12D70] = ((delta>>2)<<16)/1000` (= delta*16.384
truncated - measured: 458 for delta 28, 1114 for delta 71).  `FUN_00012F03` returns the triple and
`FUN_00012F15` the third member, and gameplay multiplies by it: the entity integrator
`FUN_00026A97` does `speed * [0x12D70]` then `SHRD …,14` and adds it to the 16.16 position, and the
vehicle update (`0x50EA8`, `0x50F16`, …) does the same for every control surface.  Measured frame
deltas in one run: 28, 29 and 71 ms - a *variable* step, so a fixed-step rewrite has to reproduce
the delta sequence, not a constant (see the open question in PLAN.md).

**3. The craft is entity 10, not entity 1, and the driver must find it through the record.**
The handle at record `+0x1A` is the entity's **byte offset** into `[0x26628]` (`0xAE` per entity):
the player's is `0x6CC` (entity 10), the nine opponents are `0xAE`…`0x61E` (entities 1…9).  A
driver that reads `[0x26628] + 0xAE` is watching an opponent, which in Practice never moves -
that alone explains "the autopilot flies 95 % of the circuit" from a stationary craft and a route
index that advanced on its own.

**4. The controls are two analogue axes plus three button bits.**  `FUN_00059904` reads the
binding record at `0x492BA` (player 1; `0x492CA` = player 2): scheme 0, keys `4B 4D 48 50`
(left, right, up, down) on two axes, plus `39 38 1D` (space, alt, ctrl) as three button bits.
`FUN_00059A05` ramps an axis by `[0x12D70]<<2` per frame **in both directions** - toward ±0x4000
while the key is held and back to 0 when it is released (measured; the earlier "sticky" reading
was wrong, see *Controls and input* below).  The live axes are readable at
`[0x54420]`/`[0x54422]` (±0x4000 = ±1) and `[0x54424]` is the button mask, so a driver servos the
axis instead of pressing a key blindly.  Two more measured facts: `0x48` drives the second axis
negative and `0x50` positive, and **Space is the throttle** (mask bit 0, gate at `0x51BB6`);
holding it does *not* end the race - the tests at `0x58D3A` read the button bitmap `[0x1FC0C]`
(id `0x39`/`0x80`), not the key table.  ~~The craft accelerates by itself; there is no throttle
key.~~  **Retracted** - that was measured in the attract race, where `FUN_0005135E` provides the
whole input triple, thrust included.  In a real race (`[0x50254]=0`) with **no key held** the craft
does not move (measured: entity 10 frozen at `69.506 16.683 52.462` for the whole race while the
opponents fly); with Space held it accelerates (power `0x22EF6`, speed 1.09, `+27` units of travel
in 14.7 M polls), and the thrust rule is named in *Controls and input* below.

**The route.**  `SLIP_DUMP_SLOTS=<poll>[:<file>]` walks the slot graph and writes the route.  The
graph is *not* a chain: `[0x33D40]`'s header names the finish pair (first slot at +4, last at +6 -
`0x067A` and `0x069C` in this track), a slot names its box at +2 and up to three neighbours at
`+4`/`+8`/`+0xC`, and the two forward fields are ordered *geometrically*, so which one is "ahead"
flips with the local direction (at `0x0860` the previous slot is +8, at `0x083E` it is +4).  Near
`0x1E5E` the track forks into two drivable continuations that rejoin at `0x1ACE`, and around
`0x0B1A`/`0x081C` two parallel two-slot lanes sit between the same pair.  The walk therefore takes,
at every slot, the neighbour whose origin lies furthest along the direction the walk is travelling
and prefers one it has not visited, which closes a **59-slot** circuit and reproduces the 51-slot
line the opponents actually fly (they take the other side of the fork).  The route is committed as
[tools/recomp32/routes/course-1.slots](recomp32/routes/course-1.slots):

```
SLIP_DUMP_SLOTS=0x2800000:tools\recomp32\routes\course-1.slots
slots: array 008a5dd8 boxes 008a8da4 w0=2faa w2=000a first=067a last=069c -> 59 slot(s), closed
```

The array is only valid once the track has loaded (poll 40 456 020 in a Practice/Single-Race run:
`[0x33D40]` is written by the resource loader `FUN_000344DB`, and only after `FUN_000586F2` has
been entered), so both the dump and the driver wait for the header to name the finish pair instead
of caching a zeroed array.

**The lap, measured** (Single Race, the practice press script, `SLIP_AUTO_SLOTS` = the route,
`SLIP_AUTO_AT=0x2800000`): the craft is released at poll 50 348 081 (after the `[0x54408]` 5→0
countdown), leaves the spawn slot `0x069C` at ~50 M, and the route originals carry it once round
the circuit in **74 785 ms**; at `--polls 0x9000000` (150 994 944) the player's record reads

| field | value |
|---|---|
| `+0x0D` finished | **1** (the race is one lap: `[0x5440E]` reached) |
| `+0x0E` lap time | 5 086 (ms of the lap in progress when the flag was set) |
| `+0x12` total time | **74 785** |
| `+0x16` best lap | **74 785** - set from the first completed lap |
| `+0x20` lap counter | **2** (0→1 at the start line, 1→2 after one lap) |
| `+0x28` slot | `0x1E3C` |

and the run reports **no `body fell off the end`, no `call to 0x…`, no fault** in 150 994 944
polls (34 648 947 entries); `SLIP_COUNT=586f2,5a4ec` gives **989 / 988** frame iterations, i.e. the
lap logic ran once per frame for the whole race.  The craft is *halted* at `+0x0D` = 1: position
frozen, input ignored, speed 3.26 - the finished state, not a wedge.

**The same run on `--oracle` is at parity**: `--polls 0x9000000 --mem-hash 0x40000` gives 576 hash
points, **0 real differences** (544 differ only in `entries=`), and both builds exit on the same
state - `ram=151193c810d78141 all=5fd6ee935d9cf826` at `pc=0x6382b`, 150 994 944 polls, ports
21 011 956 in / 356 770 out.  So the doorway the autopilot used to lose, the fork, the finish line,
the lap bookkeeping and the finish flag are all reached with the two builds byte-identical.

**`SLIP_AUTO_LOOK`** is the new driver knob (metres of look-ahead, default 6).  The driver now
projects the craft onto the route polyline and steers at a point `look` metres further along it
(`route_carrot()` in `runtime32.c`), which starts a corner early enough that the `0x1E5E` fork is
taken at 3.8 m/s where "steer at the next slot centre" overshot and circled.


### Tracks: one format, two datasets measured (plan step 4, 2026-12)

The front end's **Choose Track** screen (drawn by `FUN_00059E90`/`FUN_00059F89` from the list at
`0x5A25C`) lists **ten** tracks - Arizona, Chicago, Amazon, London, Norway, Egypt, France, Hawaii,
Tokyo, New York - and the row's field `+4` is what the screen stores into `[0x543FC]` when it
confirms (`0x5A1EF`).  Everything downstream (the globe loader, the palette table, the resource
loader, the race build) reads that id, so a track is selected by a **number, not by a name and
not by the row it is drawn in**: the first row is id **6** in this release, and the attract race
- which randomises the id (`EAX=9; CALL 0x242C0; INC EAX` at `0x55860`) - landed on id **4** in
every run so far.  Two ids therefore give two datasets for the same loader:

| | track **6** (chosen from the menu) | track **4** (the attract race's pick) |
|---|---|---|
| `[0x543FC]` | 6 | 4 |
| race type `[0x543F0]` | `0x11` (Practice) | `0x12` (Single Race, autopiloted) |
| slot array / box table | `0x947C50` / `0x94AAD8` | `0x8A5DD8` / `0x8A8DA4` |
| array header (first 10 words) | `2e66 000a 087a 1eb2 1ef6 0018 00c0 006c 0086 0022` | `2faa 000a 067a 069c 1f40 0012 02aa 015c 01c6 0022` |
| finish pair `+4`/`+6` | first `0x087A`, last `0x1EB2` | first `0x067A`, last `0x069C` |
| slot pool end `+8` | `0x1EF6` (= highest slot + `0x22`) | `0x1F40` (= highest slot + `0x22`) |
| the two finish slots | `087A` type 2 box `6543` n=[`0858` `1EB2` 0] origin (69.228,16.747,67.003); `1EB2` type 0 box `6120` n=[`087A` `1ED4` 0] origin (68.788,16.684,57.563) | `067A` type 1 box `50CA` n=[`069C` `1F1E` 0] origin (34.080,1.865,75.775); `069C` type 2 box `52B0` n=[`0658` `067A` `06BE`] origin (39.988,2.939,75.746) |
| route | 75 slots on the greedy walk, dead end at `0x10CE` (a side lane off `0x1068`) | 59 slots, **closed** - [routes/course-1.slots](recomp32/routes/course-1.slots) |
| craft | spawns at the `last` slot (`+0x28` = `0x1EB2`), drives with Space | spawns, the autopilot flies it |
| opponents | 14 `0x42BD5` entities, **parked** (speed 0 - Practice) | nine AI opponents fly the 51-slot line and finish (step 3) |
| parity | **201 of 201** hash points (`--mem-hash 0x40000` to 52 428 800 polls, exit `ram=13cd140dac76a613 all=b4db622ff21f4894`) | 576 points, 0 differences (step 1) |

**The slot array** (`[0x33D40]`; boxes `[0x33D44]`) is a header followed by fixed-size records:

```
header  +0   word  size of the array in bytes            (0x2E66 / 0x2FAA)
        +2   word  0x000A in both datasets
        +4   word  first finish slot offset              (0x087A / 0x067A)
        +6   word  last finish slot offset               (0x1EB2 / 0x069C)
        +8   word  slot pool end (highest slot + 0x22)   (0x1EF6 / 0x1F40)
        +A..+10     three words written by the loader    (0x18,0xC0,0x6C / 0x12,0x2AA,0x15C) - meaning not established
        +12  word  0x0022 = the slot record size (both)
slot    +0   word  type 0..5 (the box geometry's kind, not the race logic)
        +2   word  box offset into [0x33D44]
        +4   word  neighbour 1 offset (0 = none)   +6 word its box offset
        +8   word  neighbour 2                     +A word its box offset
        +C   word  neighbour 3                     +E word its box offset
        +12/+16/1A  dword  origin x/y/z, 16.16 world units
        +1E..+21    padding (0x22 bytes per slot)
box     +4   word  validity (non-zero = the six bounds are meaningful)
        +8   word  x low      +A  x high
        +C   y low            +E  y high
        +10  z low            +12  z high          (signed, 1/1024 world units)
```

Both datasets obey that layout byte for byte; the six contiguous box words are exactly what
`SLIP_AUTO_SLOTS` reads (the dump walk printed the same six numbers under interleaved names).

**How to reproduce each dataset.**

```powershell
# track 6 - click the first Choose Track row (the click itself is the last mouse event)
$env:SLIP_PRESS='400000:1c:100000,600000:39:100000,800000:1c:100000,e00000:1c:100000,1100000:1c:100000'
$env:SLIP_MOUSE='c90000:1:-100:-67,cb0000:2:0:0,cd0000:4:0:0,1300000:1:-15:62,1310000:2:0:0,' +
  '1320000:4:0:0,1580000:1:225:78,1590000:2:0:0,15a0000:4:0:0,1700000:1:-120:-73,' +
  '1710000:2:0:0,1720000:4:0:0,1800000:1:108:55,1810000:2:0:0,1820000:4:0:0,' +
  '1b00000:1:-8:-122,1b10000:2:0:0,1b20000:4:0:0'
# track 4 - no mouse: Enter, Space, Enter on the front end idles into the attract race
```

`SLIP_DUMP_SLOTS=0x2400000:track6.slots` (track 6, the array is installed at poll 31 841 829) or
`SLIP_DUMP_SLOTS=0x2800000:idle.slots` (track 4, at 41.9 M) writes the route each walk finds.

**What the second dataset proves, and what it does not.**  The loader builds each track's slot
graph, box table and spawn from that track's own data - the header, the record size and the box
layout are identical while every value differs - which is the format step 6 has to write down.
It also shows that the *route* the walk derives is a heuristic: on track 6 the greedy walk goes
75 slots and dead-ends at `0x10CE`, a leaf whose only neighbour is the slot it came from
(`0x108A`), because at `0x1068` it took the side lane instead of the main line - `0x1068` names
`0x108A`, `0x1234` and `0x12BC` as neighbours, and the walk preferred `0x108A`'s origin.  That
is a limitation of `slots_dump`, not of the track data, and it is why a driver on this track would
need a better policy than "furthest along the current direction".

### Why the player's craft does not move in a real Single Race (measured, 2026-12)

The attract race above flies the player's craft; a *real* Single Race does not.  What is measured
so far, all on the translation build (`--polls 0x6000000` = 100 663 296):

> **Resolved (plan step 3b).**  With **Space** held the same real race moves the craft: power
> `+0x6C` rises to `0x22EF6`, speed `+0x2C` to 1.09 and the position travels 27 units in
> 14.7 M polls.  Space is the throttle because it is the key bound to button 0 of the profile
> (`0x492BA+0xA`), and the vehicle update branches on that bit at `0x51BB6`.  The arrows only
> ramp the two axes (heading), which is why a real race with arrows alone never moves.  The
> measurements below were made with **no key held** and are correct as such.  Full chain:
> *Controls and input* below.

* the race is running: mode `0x12`, 10 records, the player is record 0 (type 0, handle `0x6CC` =
  entity 10), `[0x5440E] = 6`, `[0x5440C] = -1`, and `SLIP_COUNT` shows the loop
  `586f2` 864 / `5a4ec` 863 and the per-record drive `512d9` 863, `51b0a` 8599, `51ec4` 8662,
  `271c3` 16905 - i.e. ~10 record drives per frame, the same shape as the attract race.
* the *entity* never integrates.  Entity layout, from the dumps and `FUN_00026a97`: `+0x14/+0x18/
  +0x1c` position (16.16), `+0x2c` **speed** (dword; the integrator returns at once when it is 0),
  `+0x54/+0x56/+0x58` previous direction, `+0x5a/+0x5c/+0x5e` direction, `+0xae` stride.
  `GUEST_WATCH=<base>+0x6cc+0x14:0x1c` (i.e. `8c39d0:1c`) over the whole race shows the position written **once**, at
  the spawn (poll 34 964 678, `69.5056 16.6824 52.4620`), and the speed written **864 times, always
  zero**, all from one instruction inside `fn_000271c3`.
* in the attract race the *same* instruction writes `0x41d40`, `0x41cf8`, `0x41dc8`, `0x41f60` - the
  craft accelerating to 4.12 m/s.  So the code runs in both flows and the difference is data, not
  coverage.
* the table base is per-load: `[0x26628]` = `0x008C32F0` in the menu flow, `0x03FA2004` in the
  attract flow.  `FUN_00026f95` returns `[0x26628] + SI + 0x60`, so the entity of handle `H` is at
  `[0x26628] + H`; `FUN_0002723a` is a **memcpy** of 0x12 bytes from `[0x26628] + SI + 0x48` into
  `0x27254` (it is not a lookup and returns nothing).
* the only structural differences found in the entity so far are the live velocity triple
  `+0x20/+0x24/+0x28`, the position, and the churn word `+0x02` - which the watch shows toggling
  1/2/3 every frame (`0x2227b`, `0x26a75`, `0x26c15`), so it is not a "held" flag.
* record `+0x2c`/`+0x30` read `2`/`6` in the attract race and `0`/`0` here; the attract values are
  written at race start (poll 54 133 517) by `pc=0x520d7`, inside the scripted front end - they are
  demo bookkeeping, not equipment ids.

**Tool note that made this possible:** `GUEST_WATCH`/`GUEST_WATCH_READ` print `caller=`, which is
the *host* instruction that performed the access.  [build32/slipstrm32.map](../build32/slipstrm32.map)
(reserved by `/MAP`, `/OPT:NOICF /OPT:NOREF /DYNAMICBASE:NO`) resolves it: take the greatest
`_fn_XXXXXXXX` whose address is `<=` the caller.  That names the generated body for any access
without guessing from the guest pc, which is only a stale "current pc".

### The attract race: what it is, and exactly what starts it (measured, 2026-12)

There is no separate demo module.  `FUN_000557b6` (the only caller is `FUN_0005bb6e`) is the **main
front-end loop**, and the auto-piloted race is one branch of it:

```
000557d1  CALL 0x2425a / 0x20bf3 / 0x21255     ; per-iteration housekeeping
000557e5  CMP dword[0x54004],0                 ; "skip the menus" flag
000557ec  JNZ 0x5581a                          ; -> straight to the race prologue
000557fd  CALL 0x4cd6b                         ; *** the race-type menu ***
00055802  CMP EAX,-1
00055805  JNZ 0x55912                          ; a mode was chosen -> jump table at 0x5591b
                                               ; A -1 FALLS THROUGH into the prologue:
0005581a  AX=[0x5440e]; [0x55919]=AX           ; save the lap count
00055826  word[0x5440e]=1                      ; force ONE lap
0005582f  dword[0x54410]=1
00055839  dword[0x54414]=1
00055843  word[0x50254]=1                      ; player 1 is on AI
0005584c  dword[0x543f0]=0x12                  ; Single Race
00055856  dword[0x543f4]=0                     ; one player
00055860  EAX=9; CALL 0x242c0; INC EAX; CMP AX,[0x543fc]; JZ repeat; [0x543fc]=AX
0005587a  same for [0x543f8]                   ; random, always != the current value
00055894  word[0x543fa]=0
0005589d  word[0x54444]=word[0x54440]          ; the record count
000558b7  CALL 0x58448                         ; build the race (vehicle/track record)
000558d1  CALL 0x5a7f8                         ; *** run it ***
000558d9  if AX==0 -> JMP 0x55843              ; repeat the same race
000558e5  [0x5440e]=[0x55919]                  ; restore, clear all four flags, back to the menu
```

**The trigger is a 30-second idle timeout on the race-type menu.**  The menu is the list widget
`FUN_0004cf09`, which starts a timer and decrements it by the frame delta:

```
0004cf0f  MOV dword[0x4d376],0x7530            ; 30 000 ms
0004d224  SUB dword[0x4d376],EAX               ; EAX = frame delta from FUN_00012f03
0004d22a  JNS 0x4d237                          ; time left -> keep going
0004d22c  MOV word[0x4d430],0xffff             ; expired -> result = -1
```

so leaving the race-type menu alone for 30 s returns `-1`, and `FUN_0004cd6b` passes that on
(`CMP EAX,-1; JZ 0x4cef8`), which is the fall-through above.  Two other ways in exist and are not
timeouts: `[0x54004] != 0` skips the menu entirely (it is set at `0x107a9` by the scripted front
end, from the token at `0x70328`), and `[0x53fd0] != 0` skips the race-type menu and forces
`[0x543f0]=0x12` at `0x4cd85`.

Consequences worth knowing: the lap count is forced to 1, so **one lap finishes that race** and the
race-over tail runs - which is what the step-1 "lap" was.  The racer and track indices are random
(`CALL 0x242c0`, 1..9, never the current value), so two runs are not the same race unless the RNG
stream matches.  And `[0x50254]` is set *only* here, which is why `FUN_000512d9` returning
`FUN_0005135e`'s triple is indistinguishable from a scripted demo: it is the same switch.

**To see it in DOSBox:** leave the race-type menu (Training / Einzelrennen / Meisterschaft) alone
for 30 seconds.  The machine flies a one-lap Single Race and returns to the menu.

### SLIP_POKE: reaching state the harness cannot script

`SLIP_POKE=<poll>:<addr>:<len>:<value>[, ...]` writes `len` bytes (1..4) of `value`, little-endian,
into guest RAM once, the first time the poll count reaches `poll`; `SLIP_TRACE_POKE=1` prints each
write.  It is applied to **both** builds from the same command line, so a parity run stays a parity
run, and it is how the race-over/results state machine is reached while the player's craft still
cannot be driven with the keyboard:

```
SLIP_POKE=3200000:50254:2:1,3200000:5440e:2:1
```

turns the player's record over to `FUN_0005135e` (the same controller the opponents use) and makes
the race one lap.  Measured on the translation build (real Single Race, no keys held): entity 10
starts moving at poll 54 525 953 - `69.123 16.563 54.733`, `70.018 16.984 68.317`,
`74.530 17.259 77.185` - where without the poke it never moves at all.

### Plan step 3: the opponents do not "stop", they finish (measured, 2026-12)

The note that the opponents "stop dead at poll 134.2 M" was read in the **attract** race, whose
prologue forces `[0x5440e] = 1` - a one-lap race.  Nothing stops; the cars complete the lap.

* Reproduced with `SLIP_AI_LOG`: entity 2 holds `36.773 1.610 96.820` from poll **134 217 729**
  onwards.  Each car freezes at its *own* crossing, not all at one poll.
* Dumping all ten driver records at poll 146 800 640 shows every one of them with
  **`+0x0d` finished = 1** and **`+0x20` lap counter = 2**, ranks 1..10 filled in.
* The flag is one write in `FUN_0005a4ec`, at the line:

```
0005a62b  AX = word[EDI+0x20] ; INC AX ; word[EDI+0x20] = AX   ; the counter goes 0->1 at the start
0005a662  CMP dword[0x543f0],0x11 ; JZ skip                    ; Practice never runs this tail
0005a66b  DEC AX                                               ; AX = laps completed
0005a66d  CMP AX,word[0x5440e] ; JL skip                       ; fewer than the race's laps -> keep going
0005a676  MOV byte[EDI+0x0d],1                                 ; *** finished ***
0005a67a  … count the finished records -> word[EDI+0x24] = rank
```

* The controller honours it.  `FUN_0005135e` (the AI, and therefore also the attract driver):

```
00051546  MOV EBX,[entity+0x20]                 ; the driver record ([entity+0x80] we measured)
00051549  CMP byte[EBX+0x0d],0
0005154d  JNZ 0x00051587                        ; finished -> no steering this frame
```

so a finished record gets no control triple, `entity+0x2c` (speed) stays 0, and `FUN_00026a97`
returns before touching `+0x14/+0x18/+0x1c` - the position is simply never written again.  That is
the same rule, and the same symptom, as the player's craft parked after its own finish.

**Conclusion:** `finished = completed_laps >= [0x5440e]`, set at `0x5a676`, tested at `0x51549`.
It is a design rule, not a defect, and in a real six-lap Single Race the opponents would carry on -
so there is nothing to fix and nothing that steps 1-2 have to be re-run for.  The only trap is that
the attract race's lap count of 1 makes the whole field finish after one circuit.

### Plan step 2: the results screen, reached (measured, 2026-12)

The chain from a finished race to the standings is now complete and measured.  The race is entered
through the real Single Race handler (`0x55bc4 CALL 0x5a7f8`), with the player's record handed to
the game's own controller (`[0x50254]=1`) and one lap (`[0x5440e]=1`), so it finishes for real:
`+0x0d` finished = 1, lap 5 057 ms, total = best 109 050 ms, `+0x20` counter 2, rank 9, slot
`0x0836`, and `FUN_0005a461` runs once at `0x591e6`.

What follows the race is where it used to stop:

```
000591d9  ESI=[0x592d0]; EAX=word[0x592d6]; CALL 0x5a461 ; normal end
000591eb  word[0x592d4]=0                                ; (the quit path 0x591ce sets it 1 instead)
000591f4  … teardown: sprites, sound, 4b41f, 5300b, 2865e, 1718e, 1695d, 43de3, 4f342,
                       5bff4, 4a27d, 42a86, 59808 …
0005928b  MOV AX,[0x592d4]; RET                          ; FUN_0005a7f8 hands that back
00055bc9  CALL 0x20104; OR AX,AX; JNZ 0x55bff            ; non-zero = no results
00055bdf  CALL 0x5a820                                   ; *** the results screen ***
```

**Why it stalled there.**  `FUN_0004b41f` (called from the teardown at `0x5922a`) ends in

```
0004b459  CALL 0x000114bc
0004b45e  OR EAX,EAX
0004b460  JNZ 0x0004b459          ; spin until it returns 0
```

and `FUN_000114bc` returns 0 only when `[0x70840]` or `[0x54084]` is 0; otherwise it calls
`FUN_00063804`, which walks 32 far pointers per block (`0x70d28 + 0xc0*arg + 6*i`) and counts the
objects whose `word GS:[obj+0x30]` has bit 7 set - i.e. it waits for 32 **voices/objects to go
idle**.  In this harness they never do (sound output is not modelled), so the wait spins forever:
**632 772** iterations of `FUN_000114bc` in 42 M polls, identically on both builds.  That is a model
gap, not a translation bug - the oracle spins too.

**The release.**  `[0x54084]` arms that wait, and clearing it once makes `FUN_000114bc` return
immediately.  With

```
SLIP_POKE=3200000:50254:2:1,3200000:5440e:2:1,9400000:54084:4:0
```

the teardown completes (`4b41f` 1, `114bc` 1 instead of 632 772, `5bff4` 1, `59808` 1) and the
results screen runs (`5a820` 1).  The screen is ***Race Results - Arizona***, the ten racers in
rank order with their times, the player (*Cobra*) 9th at **1'48"98**, and the buttons `Replay` /
`Continue`.

So step 2's target - race-over **and** the results - is reached.  Two honest caveats, both recorded
in [PLAN.md](../../PLAN.md): the craft is flown by the game's controller rather than by input (the
keyboard cannot produce thrust yet, see the section above), and the wait for voices has to be
released by the poke because the harness does not model sound completion.

**At parity.**  The same command line on `--oracle` gives the same counters (`586f2` 1387, `5a461` 1,
`4b41f` 1, `114bc` 1, `5bff4` 1, `59808` 1, `5a820` 1), the same ports (21 889 227 / 594 403) and
a **byte-identical framebuffer** - both dumps hash to
`1a83c062ed615634c40a99b0796a3e54230175ca235206bb0d371d132d8b0154` - so the standings table, the
rank order and the times it prints come out of the original code and our translation the same way.

### Coverage: which bodies the runs reach, per module (plan step 5, 2026-12)

Step 5 asks a mechanical question - of the 3 829 translated bodies, which ones has a run actually
entered, module by module - and the harness now answers it: `SLIP_ENTRY_SET=<path>` marks the address
in a 1 MiB bitmap (one bit per address) for every body start entered (`guest_entry()`), and
`report()` writes the marked
addresses at exit as one 8-digit hex line each, ascending, plus a count on stderr.  The list is
aligned with `build32\oracle_tables.c` (`g_oracle_bodies[]`, 3 829 entries), which is also what
`--bodies-report` counts against, so the two agree by construction.

Ten runs, each with its own file; the union of the ten lists is the coverage set:

| run | what it is | bodies |
|---|---|---|
| `es_boot` | the boot run, no input | 284 |
| `es_menu` | five `Enter`s: credits, main menu, race type, SELECT YOUR VEHICLE | 1 087 |
| `es_race6` | the step-3b track-6 Practice race, Space/arrows/Alt/Ctrl held | 1 273 |
| `es_attract` | the 30-second idle timeout: the auto-piloted one-lap attract race | 1 325 |
| `es_singlerace` | a **real Single Race** through the menus (below), AI on the player, one lap, 805 306 368 polls | 1 388 |
| `es_results3` | the same, 161 480 704 polls, plus the teardown-release poke -> **the standings** | 1 413 |
| `es_menu55`, `es_menu73`, `es_menu92`, `es_menu109` | the other four main-menu entries clicked and then abandoned (Two Players / Saved Game / Configuration / Best Drivers) | 498 / 528 / 498 / 529 |

Union: **1 505 of 3 829 bodies (39.3 %)**, 2 324 not entered.  The module boundaries below are the
regions the docs' own entry points delimit; a page at a boundary can hold a helper of its neighbour.

| module | range | entered / bodies | |
|---|---|---|---|
| startup: DOS/DPMI, archive, sound-card init | `0x10000-0x1b000` | 267 / 531 | 50.3 % |
| runtime helpers: string, memory, maths glue | `0x1b000-0x1ce38` | 38 / 45 | 84.4 % |
| input: keyboard hook, BIOS buffer, INT 33h, cursor, axes | `0x1ce38-0x21000` | 107 / 228 | 46.9 % |
| entity, driver record, allocator, sprite records | `0x21000-0x2c000` | 294 / 527 | 55.8 % |
| timer, retrace, mode 13h, DAC, blits, sound wrappers | `0x2c000-0x33000` | 62 / 135 | 45.9 % |
| course: slot graph, boxes, route walk, lap counting | `0x33000-0x39000` | 147 / 274 | 53.6 % |
| strings, maths, resource and file helpers | `0x39000-0x41da2` | 134 / 372 | 36.0 % |
| front end: menus, lists, config, driver records | `0x41da2-0x4d500` | 124 / 426 | 29.1 % |
| vehicle: physics, weapons, AI controller | `0x4d500-0x54500` | 64 / 263 | 24.3 % |
| race: front-end race family, start, over, standings | `0x54500-0x5b48b` | 52 / 270 | 19.3 % |
| dispatch stubs, Watcom runtime, x87/INT helpers | `0x5b48b-0x70000` | 216 / 758 | 28.5 % |

**Every documented gameplay entry point is in the set** - `0x4cf09`/`0x4cd6b` (list widget, race-type
menu), `0x557b6` (front-end loop), `0x5a7f8`/`0x5a4ec`/`0x5a461`/`0x5a820` (race runner, lap and
finish rule, normal end, standings), `0x51363`/`0x51b0a`/`0x512d9`/`0x51248`/`0x52035` (AI, vehicle
update, drive dispatch, weapon select, contacts), `0x59904`/`0x59a05` (mask and axis ramps),
`0x344db`/`0x384ed`/`0x38524`/`0x3a99b`/`0x354ea` (course and route), `0x26f95` (entity accessor),
`0x2cb82` (retrace), `0x12f03` (frame delta), `0x5bb6e` (dispatch) - with two exceptions:

* `0x55bc4` is *not* a body start: it lies inside body `0x55adf`, which is entered, so the Single
  Race handler itself is covered.
* the front-end screen family at `0x4e000-0x4efff` (**69 bodies, none entered**, sole caller
  `0x4d485`, e.g. `0x4e4a8`, `0x4e751`) is a screen the script never opens.

**The standings screen was missing for a model reason, not an input reason.**  Two runs of 301 989 888
and 805 306 368 polls reached the normal end (`0x5a461`, `[0x592d4]=0` written at `pc=0x5a476`, poll
156 567 264) and then entered no new body at all: the teardown waits for 32 sound voices to go idle
(`FUN_000114bc` -> `FUN_00063804`, the section on step 2 above), and sound output is not modelled, so
it spins.  Clearing `[0x54084]` (`9600000:54084:4:0`, i.e. after the finish) releases it and the same
run enters `0x5a820` once - the standings table.

**A real Single Race through the menus** (needed for the two runs above; the click geometry is the
part that has to be exact):

```
SLIP_PRESS=400000:1c:100000,600000:39:100000,800000:1c:100000,e00000:1c:100000,
           1100000:1c:100000,1600000:1c:100000,1d00000:1c:100000,2200000:1c:100000
SLIP_MOUSE=c90000:1:-100:-67,cb0000:2:0:0,cd0000:4:0:0,           # One Player (60,33)
           d00000:1:0:22,                                        # -> (60,55) = **Single Race**
           e00000:2:0:0,e40000:4:0:0,                            # Enter confirms the race type
           1500000:1:-15:40,1510000:2:0:0,1520000:4:0:0,        # the blue vehicle (45,95)
           1a00000:1:213:60,1a10000:2:0:0,1a20000:4:0:0,        # Accept on the Cobra card (258,155)
           1c00000:1:-25:-122,1c10000:2:0:0,1c20000:4:0:0,      # Arizona (233,33)
           2100000:1:-173:143,2110000:2:0:0,2120000:4:0:0       # Start Race (60,176)
SLIP_POKE=3200000:50254:2:1,3200000:5440e:2:1[,9600000:54084:4:0]
```

The race-type list is the same list widget as the main menu: the entry under the pointer is taken, so
the *pointer* picks the row and `Enter` confirms it.  Measured on the same script: (60,33) -> the mode
word `[0x543f0]` = `0x11` (Training/Practice), (60,55) -> `0x12` (Single Race), (60,73) -> `0x13`
(Championship); the write itself is at poll 15 049 277.

**Where the other 2 324 bodies are, and why** (the gate of step 5 is *not* met; here is the list):

* **Front end, 302 bodies** (`0x41da2-0x4d500` and the `0x4e000` family): the screens the script
  never opens.  The main menu is 5 rows - One Player (60,33), Two Players (60,55), Saved Game
  (60,73), Configuration (60,92), Best Drivers (60,109) - and the four runs that click the other four
  rows reach only ~500 bodies each because the screens they open need input the script does not
  give.  The garage screen (Weapons / Turbo / Systems / Start Race) was entered only through
  *Start Race*, so the three sub-screens are cold, and so are the `View` description panel and the
  ten-track list's other eight rows.
* **Vehicle, 199 bodies**: the turbo and weapon systems (never bought - the profile shows `CASH:
  $750` and `EMPTY` slots), the second player's craft, the per-vehicle damage/control models.
* **Race, 218 bodies**: the two-player race (mode `0x12` with two players, `[0x54440]=2`/`0xa`), the
  championship series (mode `0x13`), the replay button on the standings, and the race-family screens
  at `0x55xxx` that no scripted path selected.
* **Course, 127 bodies**: eight of the ten tracks were never loaded (only ids 4 and 6), so their
  route/side-lane branches are cold; the route walk takes one branch per junction.
* **Startup, 264 bodies**: the sound configurations other than SB16 + AdLib (no card, GUS, the
  `CONFIG.INI` branches), joystick calibration and the VESA modes.
* **Runtime and stubs, 542 bodies**: Watcom runtime paths the game never takes (`printf`, the
  `exit` variants, float conversions) and the 15 600 dispatch stubs (`0x5bb6e`), of which only the
  ones the taken paths use are executed.
* **Input, 121 bodies, entity, 233, video/sound, 73, helpers, 238**: the joystick and second-player
  bindings, the INT 33h subfunctions other than 0000/0003/000B, the opponent records' sprite and
  sound variants, and the maths/resource helpers only reachable from the cold screens above.

What would move the number cheapest, in order: the four main-menu screens with a click script that
finishes them (Configuration and Best Drivers are pure menu paths), the garage's three sub-screens,
the other eight track rows (each is a click into one of the ten rects at `x=182..313`,
`y=25+17*i .. 39+17*i`), and a Championship race.

### Step 0: the v1 gaps, measured (2026-12-07)

Step 0 of [docs/unity-plan.md](../../docs/unity-plan.md) asks for those gaps to be closed.  Here
is what a scripted run reaches, and what it does not - the numbers are the entry sets of the
runs, the parity is `--mem-hash 0x40000` on the translation and on `--oracle`:

| run | script | polls | bodies | parity |
|---|---|---|---|---|
| `es_bestdrv` | main menu -> **Best Drivers** (60,109) | 33.5 M | 527 | 129 of 129, `ram=`/`all=` identical |
| `es_config` | **Configuration** (60,92) -> the Sound panel -> its four rows -> Ok | 33.5 M | 500 | 129 of 129, `ram=`/`all=` identical |
| `es_garage2` | the race script, then the garage: Weapons -> Left Pod -> a weapon -> Ok -> Turbo -> a turbine -> Systems -> a unit -> **Start Race** | 66.1 M | 1 263 | 169 of 169, `ram=`/`all=` identical |
| `es_champ2` | race type **Championship** (60,73) -> vehicle -> track -> Start Race | 134.2 M | 1 004 | 225 of 225, `ram=`/`all=` identical |
| `es_champr` | the single-race script with `SLIP_POKE` forcing `[0x543F0] = [0x543EF] = 0x13` before the load - the championship **race** without the series | 58.7 M | 1 243 | 225 of 225, `ram=`/`all=` identical |
| `es_practice` | main menu -> **Practice** (60,38) -> vehicle -> Accept -> track -> Start Race: mode `0x11`, **no countdown** | 58.7 M | 1 109 | 225 of 225, `ram=`/`all=` identical |
| `es_track0` | the race script with Choose Track row 1 (returns track 6) | 58.7 M | 1 243 | 225 of 225, `ram=`/`all=` identical |
| `es_track1`..`es_track9` | the same script with rows 2..10, `SLIP_POKE` opening the confirm gate | 58.7 M | 1 247 - 1 294 each | 225 of 225, `ram=`/`all=` identical |
| union of the eleven runs above and the step-5 ten | | | **1 591 of 3 829 (41.6 %)** | |

The ten rows return the ten *different* tracks `6, 1, 7, 8, 4, 9, 5, 2, 3, 10` (see the gate
below), so every v1 track is now loaded, entered and raced.  The +86 bodies over the step-5 union
include the **countdown state machine `0x57A79`** (never entered before), the championship front end
(`0x41DA2`, `0x41F..`, `0x5787B`, `0x57EFF`, `0x581..`), the weapon / turbo / systems lists
(`0x4BF26`, `0x4C0EA`, `0x4C476`, `0x5C06D`, `0x5C0B3`) and, per track, its own route walk, its
side-lane branches and its scenery loader.

**The geometry, measured.**  The garage's four rows sit between the separators at
`y = 83/111/139/167`, so their centres are **97 (Weapons), 125 (Turbo), 153 (Systems), 181 (Start
Race)**; the visible text baseline is ~12 px above the row centre (a click at 86 or 108 selects the
row *above* the label you are looking at - which is why the first attempt covered nothing).  The
Weapons panel reuses the same four rows for Load / Left Pod / Right Pod / Ok, and a row click there
opens the weapon, turbine or systems grid.

**The Choose Track gate, measured - why every row after the first looked dead.**  The list is a rect
table at `0x5B360`: a `u16` count (`10`) followed by ten 8-byte records `x1,y1,x2,y2` (`u16` each),
filled at run time, all with `x 182..313` and `y 25+17*i .. 39+17*i` for row `i=0..9`.  The hit test
`FUN_0005B84E` returns the 1-based row under the mouse and the caller stores it in `[0x5B35E]`
(measured: `(233,33)->1`, `(233,49)->2`, `(233,66)->3`, ...).  The confirm is at `0x5B1AD`:

```
0x5B1AD  call 0x5B339                      ; FUN_0005B339: [0x543F4] ? 0x0A : FUN_00049A23()
0x5B1B6  cmp  ax, [0x5B35E]                ; the row *this* routine returns
0x5B1B9  jne  exit-the-confirm             ; only equal -> confirmed
0x5B1BB  mov  [0x5B358], ax                ; the exit path maps it through the table below
```

`FUN_00049A23` returns `[0x54008]` (or `[0x493E6]` when that word is 0).  With `[0x543F4]` zero -
which the race setup writes, so the gate is live in the single-player front end - the confirm
therefore requires the row under the mouse to *equal* `[0x54008]`, and while the track list is on
screen that word holds **1**, so only row 1 confirms.  `[0x54008]` is also the address the boot path
(`0x104FC`) uses for the `%i` config entry it validates against `1..10` and writes back under the
key `allowedtrack` (`0x70228`), i.e. "the allowed track" - but it is a shared scratch word rather
than a dedicated flag: it reads 0 at other points of the same run (measured at 35.6 M polls), and
adding `AllowedTrack=5` to `CONFIG.INI` (either spelling) does **not** change the value the list
sees, so the front end overwrites it.  That is why the runs open the gate with `SLIP_POKE` instead
of a config file, and why both builds behave identically - it is a property of the program, not of
the translation.  The exit value is `byte[0x54E0F + row]`:

| row | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 10 |
|---|---|---|---|---|---|---|---|---|---|---|
| track id | 6 | 1 | 7 | 8 | 4 | 9 | 5 | 2 | 3 | 10 |

a permutation, so the ten rows cover ten distinct tracks.  The runs open the gate with the harness
input `SLIP_POKE=1b00000:0x54008:4:<row>` (applied to *both* builds, so the parity points stay
parity points) and click row `r` at `(233, 32 + 17*(r-1))`.

**What is still not reached** (and therefore not claimed):

* **the Championship series.**  The cutscene plays and the **countdown runs** (`0x57A79`, 17 entries
  in a 40 M-poll run), and then the run hangs: the countdown's part at `0x57F91` calls
  `FUN_0004B41F`, which spins on `while (FUN_000114BC() == 0)`.  That pump returns 0 unless
  `[0x70840] != 0` *and* `[0x54084] != 0` *and* `FUN_00063804([0x79650])` counts at least one *busy*
  slot; `FUN_00063804` walks the 32 far pointers at `0x70D28` (selector `0x427`, 0x6C-byte records,
  a status word at `+0x30`) and counts those with bit 15 set.  At the stall `[0x70840] = 1`,
  `[0x54084] = 0xE015` (the sound-card type), `[0x79650] = 0` and the count is **0** - nothing is
  busy, so it spins forever (400 M polls, ~95 s of game time, do not move it).  The wait is enabled
  by `[0x4AEB9]`, set to 1 at `0x4B386`; the single race never calls `0x4B41F` at all, which is why
  it is unaffected.  Both builds park at the same pc with identical state, so this is the program,
  not the translation - but which slot is supposed to go busy, and why, is unresolved.
  *What this does not block:* the championship **race** (mode `0x13`) itself, which is reachable by
  forcing the mode word before the load (the `es_champr` run below, at parity).  What is still
  uncovered is the series around it - rounds, standings, the field of drivers.
* **the Configuration screen's other three panels.**  Configuration opens straight onto a panel
  titled **Sound** - four toggle rows (Sound Effects `On`, Engine Sounds `Quiet`, Speech `On`,
  Music `Quiet`) and `Ok` - and the four rows are where the picture puts them (the row bands are
  `y 46..60, 64..78, 83..96, 100..114`; a click at `y=90` turned Speech `On` -> `Off` in the state).
  That panel and its rows are covered.  The **Controls / Detailed / Difficulty** panels were never
  reached: the screen shows one panel at a time and no tab or arrow control was found, so the way
  they are selected is still unknown.

**Parity of the new runs.**  Every point of every run has identical `ram=`/`all=`; two points differ
only in the `pc` hint (`0x1FED6` in the translation against `0x1FF21` in the interpreter, during a
mouse delivery - `pc` is context, like `entries=`, which also drifts by a few per million polls).

**The v1 parity matrix.**  One line per v1 gameplay module: the run that reaches it, and whether
every hash point of that run is identical between the translation and the interpreter (`ram=` is
64 MiB of guest RAM, `all=` adds the register file and the x87 stack; `pc=`/`entries=` are context
and are not compared).

| v1 module | run | polls | bodies | points | identical |
|---|---|---|---|---|---|
| boot, logo, attract loop | `es_boot`, `es_attract` | 2.1 M / 40.9 M | 284 / 1 325 | the step-5 table above | yes |
| main menu, Best Drivers | `es_bestdrv` | 33.5 M | 527 | 129 | yes |
| **Practice** (mode `0x11`, no countdown) | `es_practice` | 58.7 M | 1 109 | 225 | yes |
| Configuration + its Sound panel | `es_config` | 33.5 M | 500 | 129 | yes |
| garage: Weapons / Turbo / Systems + Start Race | `es_garage2` | 66.1 M | 1 263 | 169 | yes |
| Championship front end + cutscene + countdown | `es_champ2` | 134.2 M | 1 004 | 225 | yes |
| the championship **race** (mode `0x13`) | `es_champr` | 58.7 M | 1 243 | 225 | yes |
| the race itself (all ten tracks) | `es_track0`..`es_track9` | 58.7 M each | 1 243 - 1 294 | 155 - 225 | yes |
| race results | `es_results3` | 134.2 M | 1 413 | the step-5 table above | yes |

The one thing that is *not* comparable is the hash taken at the DOS exit: when a script clicks
something that quits the game, both builds reach the exit at the same poll with the same `ram=`, but
their register files differ because the harness stops them at different instructions of the
teardown, and one build reports `pc=000204f5` while the other reports `pc=00047d4e`.  Truncating the
same script just before that click (25 231 360 polls) makes all 97 points identical, so the
divergence is the exit boundary, not game state.  Row 6 (track 9) leaves the race through that exit
at 40.6 M polls in both builds, with every point up to it identical.


**A note on "Practice".**  The front end stores the mode from the *selected menu item's record*
(`0x59C76`: mode = `word[item+6]`, players = `word[item+8]`), so the three main-menu entries really
do give `0x11`, `0x12` and `0x13` - measured: Practice at `(60,38)` → `[0x543F0] = 0x11`, and the
`es_practice` run races at parity with **no countdown** (`0x57A79` is never entered).  See
[docs/formats/constants.md](../../docs/formats/constants.md) §9a.

### Step 1: the Unity skeleton, the headless runner and the time base (2026-12-07)

The assemblies and the scenes are described in [docs/unity-plan.md](../../docs/unity-plan.md);
what belongs here is how the simulation time base was pinned down, because it came out of the
harness and the tape:

* **The clock is two words, not a float.**  The retrace ISR (`FUN_00012E3A`) adds `0x49240000` to
  the low dword at `0x12E58` and `14 + carry` to the millisecond dword at `0x12E54`; the frame rule
  (`FUN_00012E7C`) subtracts, clamps to `[14, 1000]` and derives `delta_scale` and `inverse_delta`.
  Replaying that model over a 10-second front-end tape reproduces **all 704 recorded accumulators**
  and all 697 running deltas - `dotnet run --project tools/simrun -- --verify build32\fe.tape build32\fe.simrec`.
* **The tape is enough to check the model without the emulator.**  `tools/simrun --check <tape>`
  re-derives every step's `delta_scale` and `inverse_delta` from the delta alone; the reference tape
  gives 691/691 and the expected histogram (14 ms x343, 15 x131, 28 x70, 29 x87, 42 x8, 43 x44,
  57 x7, 58 x1).
* **The capture cadence is not the frame cadence.**  A snapshot step covers 4 or 5 retraces while
  the game's own frame is 1-4, so only 459 of the 697 deltas can be read as "the frame that ended at
  this capture" - that is a property of the harness cadence, not of the model, and the tool reports
  it rather than failing on it.
* `tools/simtests` (`dotnet test`, 28 tests) carries the clock, tape, integer-sqrt and state-writer
  assertions and links the
  Unity project's `Sim` sources with **no Unity assemblies**, so a `UnityEngine` reference in the
  simulation layer breaks the build here first.


### Step 2: the content pipeline's first slice (2026-12-07)

The readers, the source picker, the cache, the id registry and the build audit are described in
[docs/content-pipeline.md](../../docs/content-pipeline.md).  What belongs here is how they were
checked against the real archives and what doing it corrected:

* **`.RES`** - `tools/contenttests` reads `res\game\SLIPCD.RES` (58 778 788 bytes, directory
  `0x37FD8DC`, 2 448 entries) and holds every entry to the file: the payload is flat and ends at the
  directory, every one of the ten tracks' `.TRD`/`.TRC` and sampled other entries are byte-identical
  to an independent seek+read, and the only `.BIN` entry (`MATHS   `, 40 972 bytes at `0xDD1806`)
  equals `GameplayTables.Generate().ToMathsBin()` byte for byte.  Sixteen deliberate corruptions
  (trailer, count, gap, last entry, name, key, extension, duplicate, type, size) each come back with
  their own error code and a message naming the entry.
* **`.TRD`/`.TRC`** - the C# walk reproduces the NORWAY route that was recorded out of the running
  game's memory (`067a,1f1e,...,069c`, 59 slots) and CAN ends at `0x10CE`.  Two byte-map corrections
  came out of doing it: the slot type runs to 31 (not 5), and HAWAII's `.TRC` header word is
  `0x2EEA` where the other nine carry `0x000A`.  It is recorded, not gated, because HAWAII's boxes
  parse with the same layout and every referenced box sits below its pool end.
* **`0x4E`/`0xAE` records** - the layouts follow `docs/formats/records.md`; `+0xD0` turned out to lie
  past the `0xAE` stride, so the reader does not expose it until it is re-measured.
* **The cache** - `SLIP_CONTENT` names the root, the archive's SHA-256 names the subdirectory, and
  the manifest lists all 2 448 entries plus the 70 extracted files (61 required + the nine `.ANN`).
  A second run is a no-op (manifest text and timestamp unchanged), a truncated entry is repaired, and
  a missing `MATHS.BIN` fails with its name before anything is written.
* **The audit** - `Slipstream.Editor.BuildAudit` scans the tracked files, `Assets/`, the last
  `BuildReport` and every `*_Data` player directory.  It is clean on this repository (every tracked
  file and every file under `Assets/` - the baked tree included - plus the player data) and it names a
  planted `SLIPMIN.RES` in `Assets/`, a *renamed* copy by its
  structure, and one planted in `build/Slipstream_Data` as
  `player-data-archive: ... - the file parses as a .RES archive with 2 entries`.

```powershell
dotnet test tools\contenttests                                   # 68 reader/cache/registry tests
unity command test run --project-path "<proj>" --mode EditMode   # 19 tests, 11 of them content
unity command script eval --file <file> --project-path "<proj>"  # Slipstream.Editor.BuildAudit.Run()
```

#### Step 2, second slice: `.SHP` and `.MAT` (2026-12-07)

The two asset decoders are described in [docs/formats/shp.md](../../docs/formats/shp.md) and
[docs/formats/mat.md](../../docs/formats/mat.md).  The reference dumps the tests compare against are
made like this (all three files stay in `build32/`, which is git-ignored):

```powershell
cd build32
$env:SLIP_RES='..\res\game'
$env:SLIP_PRESS='400000:1c:100000,600000:39:100000,800000:1c:100000'
# every mesh the attract race loaded (RACER0 at 0x8BF430 among them)
.\slipstrm32.exe ..\re\import\slipstrm.img --polls 50000000 --dump-mem 8b0000:300000:ship_mesh_dump.bin
# NORWAY.MAT exactly as the DOS read left it (0x8A4634 in this run), and the runtime material table
.\slipstrm32.exe ..\re\import\slipstrm.img --polls 50000000 --dump-mem 8a4634:900:norway_mat_dump.bin
.\slipstrm32.exe ..\re\import\slipstrm.img --polls 50000000 --dump-mem 3f8b5dc:11f0:mat_table_dump.bin
```

`.SPR` - the entry in RAM, the pixel reads, and the frame the tests compare against (run these from
`build32` with `SLIP_RES='..\res\game'`, or from the repository root with `re\import\slipstrm.img`):

```powershell
# the entry is copied verbatim: GREMLOGO.SPR at 0x835B30 at the end of the attract run
.\slipstrm32.exe ..\re\import\slipstrm.img --polls 50000000 --dump-mem 835b30:fd0c:gremlogo.spr.bin
# who reads the pixels (pc=0x32941 is the rep movsb that copies them)
$env:GUEST_WATCH_READ='835b40:8'; .\slipstrm32.exe ..\re\import\slipstrm.img --polls 50000000
# the logo on screen: mode 13h at 0xA0000, 64000 bytes, byte-identical to the decoded pixels
.\slipstrm32.exe ..\re\import\slipstrm.img --polls 1000000 --dump-mem a0000:fa00:gremlogo_frame.bin
```

Note the two dumps go through different runs on purpose: the 50 M-poll run has the entry in RAM,
the 1 M-poll run ends with the logo still on screen.

What building them corrected or proved:

* the header word `+0x10` is **not** the end of the faces (although it always equals it): it starts the
  vertex pool, a `u16` count and six-byte `i16 x,y,z` positions in 1/64 world units;
* the `+0x20` words are the pool's bounds times `2^(+0x02)` - measured on all 280 entries, 1 680 of
  1 681 fields exact (one `TOKBR` field is clamped to `-32767`);
* the face record's `+0x02..+0x06` is the face normal and the per-vertex records carry a normal (bit
  14) and/or a texture coordinate (bit 15) after the pool index;
* the geometry pass is **not** `FUN_00026020`/`FUN_0001E240` (that is only the stride); the drawing
  path is `FUN_00025D80` -> `FUN_00026242`, which reads the pool count and hands the pool and the
  six-byte stride to `FUN_0001DCF7`.  Watching the whole `.SHP` entry shows no vertex reads for a ship
  that is off screen and 33 828 of them for the one that is drawn - knowing which mesh is *drawn* is
  half of the experiment;
* `.MAT` is a two-word header (count, version 1) and 46-byte records; the loader builds 0x54-byte
  entries whose `+0x14` is `(R + clamp(G-R, 0..0x70)) - (2^shift - 1)`, which is why a naive "the table
  is the file widened" reading disagrees on 26 of 50 NORWAY materials.


### The differential oracle for *this* port (`i386.c` as the ground truth)

The 16-bit project settled this question and the answer carries over unchanged: **ground truth is
the original bytes running on the same machine model**, not DOSBox.  A custom oracle shares
`g_mem`, the port hooks, the virtual clock and every video/PIT/SB16/OPL model with the generated
C, so *any* difference between the two is a translation or analysis bug.  A DOSBox comparison
shares nothing, so every difference is first a *model* difference - the one thing
`reference/tubular-recomp/docs/status.md` forbids debugging from.

**It is built and it reaches parity.**  [`i386.c`](recomp32/i386.c) now runs the *whole program*
from the same bytes on the same machine (`--oracle`), and after 2 097 152 polls the two builds
are byte-identical in all 64 MiB of guest RAM, in the whole register file and in the x87 stack:

```
tr : run: 2097152 polls, 21755 function entries, ports in/out 658152/36559
     hash 0 exit ram=93cd51d3ec870225 all=9e17ca82fb387124 polls=2097152 entries=21755 pc=0002cb8d
ora: run: 2097152 polls, 21755 function entries, ports in/out 658152/36559
     hash 0 exit ram=93cd51d3ec870225 all=9e17ca82fb387124 polls=2097152 entries=21755 pc=0002cb8d
```

(`ram` is guest RAM alone, `all` adds `g_regs` and the x87 stack.  `--mem-hash 1 --hash-range
0:1000` compares poll for poll; `--dump-mem 0:0x4000000:f.bin` on both builds and a byte diff of
the two files is the ground-level check - both were used to get here.  A longer run holds up too:
at 6 553 600 polls both builds print `ram=8c61017cb0f3e98f all=d3a6cfa5281ce96a`, 32 000 entries,
`pc=0x2CBB3`.)

**The translation is host-width independent.**  Built with `vcvars64.bat` instead of `vcvars32.bat`
(`build32.ps1 -VcVars ...\vcvars64.bat -Out build64`) the same sources print the *same* two lines -
`ram=93cd51d3ec870225 all=9e17ca82fb387124` - for the translation and for `--oracle`.  That is
what makes the x64 native plugin for the Unity player possible: `g_mem` is one flat 64 MiB array
and every guest address in the emitted C is a `uint32_t`, so nothing in it depends on the host's
pointer width.

**Coverage, measured** (`--bodies-report` counts the distinct translated bodies a run enters):

| run | polls | bodies entered | entries |
|---|---|---|---|
| boot, no input (logo/attract loop) | 2 097 152 | 284 of 3 833 (7.4 %) | 21 755 |
| keyboard walk to the menu (Enter/Space/Enter...) | 8 388 608 | 432 of 3 833 (11.3 %) | 370 288 |
| clicks to the vehicle screen, no race (`SLIP_MOUSE`, script in [Where the run stands](#where-the-run-stands-measured)) | 31 457 280 | 610 of 3 833 (15.9 %) | 1 039 212 |
| ... + the View-click, Accept and a track (Arizona): **Choose Track**, the track loader and the race itself | 67 108 864 | **1 127 of 3 833 (29.4 %)** | 10 459 712 |
| ... + the throttle held (space) from just after the track loads: the car **drives** (602 km/h, clock running, lap 1) | 40 894 464 | **1 204 of 3 832 (31.4 %)** | 2 437 528 |
| ... + Ctrl (select weapon) and Alt (fire) during the drive | 46 137 344 | 1 219 of 3 832 (31.8 %) | 3 731 631 |
| ... + Alt held *without* Ctrl, so the **BLASTER fires**: two projectile entities are created in the race's entity list and fly | 46 137 344 | **1 257 of 3 833 (32.8 %)** | 3 738 608 |
| ... the same script run to 134.2 M polls: fifteen **wall contacts** (the HUD's engine/control damage step to 30.0/15.0), two new boundaries (`0x40074`, `0x4A399`) and still no lap | 134 217 728 | **1 260 of 3 835 (32.9 %)** | 28 858 984 |
| the autopilot course (`SLIP_AUTO_PATH`, 277 points) to 134.2 M polls: three quarters of a lap flown, the **lap counter 0 -> 1** at the line, and 0 real parity differences | 134 217 728 | **1 256 of 3 835 (32.8 %)** | 27 475 965 / 27 620 228 |

(The denominator is the number of translated bodies, and it grows by one for every address added to
`tools/ghidra/extra32.txt`, so the rows above it were measured against 3 832, 3 833 or 3 835.)

So the oracle validates the machine and the ISA completely, and the scripted race now covers
nearly a third of the program - the largest single step so far, because the race loop pulls in the
cockpit renderer, the track/collision code and the music tick at once.  Driving adds another 77
bodies in *fewer* polls than the parked run took, because the moving car reaches the physics, the
fixed-point transforms and the object-message dispatcher the parked one never calls.  The rest
(69 %) is what the race has not needed yet: the other vehicle types, the two-player split screen,
the other nine tracks, the pickups and the weapon ids no run has fired yet, and the
results/save screens.

A body that a run *enters* is validated by construction (the two builds must agree byte for byte);
one it never enters is translated but unvalidated, and the tool for that is the synthetic-entry
sweep of the per-function harness, which enters a body from another body's recorded state.  It is
the honest answer to "is the code we never drove correct", and it is a background batch, not
something a scripted run gives for free.

**`all=` does not hash the segment-base caches.**  `R32(0x110)`/`R32(0x114)` are where the
emitted code keeps `seg_base()` results for FS/GS (Ghidra lifts `FS:[x]` to base + offset and
keeps the base in a variable of its own); the interpreter resolves the base through the
descriptor and never writes them.  They are *derived* state, recomputed from the selector, so
hashing them made `all=` differ for the whole race path while every byte of RAM agreed - which
hides what the hash is for.  `hash_report()` now skips them; a wrong base still shows up as RAM,
because that is what it is used for.  With that, the scripted run below has `ram=` **and**
`all=` identical at all 242 hash points.


The four steps, as they closed:

| step | what it took | how it showed the gap was closed |
|---|---|---|
| 1. runner | `run_begin`/`run_loop`/`body_enter`: boot the same machine (`dos32_init`, image, ESP `0x7A6A0`, flat CS, `EIP = 0x63978`), poll at exactly the addresses the emitted `host_poll()` sites name (`gen-oracle-tables.ps1` derives the address set *and* the 3 833 body ranges from the emitted C into `build32\oracle_tables.c` on every build), and reproduce the four facts the translation has: `ENTRY(body start)`, a call is an entry, a jump out of the body is an entry, a RET returns | the entry trace agreed line for line, then the RAM hash agreed poll for poll |
| 2. instruction completeness | the families the program uses (x87 D8-DF through the `fpu_*` helpers, `0F 8x`, `MOVZX/MOVSX`, `SHRD/SHLD`, `IMUL`, `BSR/BSF`, `BT*`, `SETcc`, `LGS/LFS/LSS`, `PUSH/POP FS/GS`, BCD, `ARPL`, `BOUND`, `LAR/LSL/LTR/SLDT/STR`, `CPU` flag composition, `PUSHFD/POPFD`, REP strings with `host_rep_charge`) | a full run prints **zero** `unsupported opcode` lines, and the remaining text is data |
| 3. frame parity | `--mem-hash`, `--dump-mem`, `GUEST_WATCH[_READ]`, `SLIP_TRACE_REP`/`_POLL`/`_FAR`/`_ENTER`/`_VEC`, `--dump-regs`; the first differing *poll* names the window, the first differing *byte* names the variable, a watch names the instruction | RAM identical to the end of the run (see above) |
| 4. per-function differential | `--state-dir` records the whole machine state (registers, x87, RLE-packed 64 MiB RAM, every device model, the clock) the first time the run enters each body; `--state F` replays one in either build, `--state-out` writes the result, `--diff-state A B` diffs two states byte by byte ([`state32.c`](recomp32/state32.c)); [`tools/oracle/function-diff32.ps1`](oracle/function-diff32.ps1) is the 16-bit harness's flow, ported | `function-diff32.ps1 -ReplayOnly` replays every fixture in both builds and names the functions that differ |

What the oracle found, in the order it named them (each line is the evidence, not the symptom):

* **The REP charge was captured inside the p-code loop.**  Ghidra's rep-string loop branches back
  to the instruction's own label, so the "elements consumed" capture re-ran every iteration and
  the charge only covered the last one - a 4-byte `rep movsb` charged nothing at all, and a 64 KiB
  blit cost 64 ms of guest time in the interpreter and one iteration in the translation.  The
  emitter now captures before a `_reploop` label and charges on the `_repdone` exit path.
* **`PUSH <segment>` left the upper half of the 4-byte slot alone.**  The CPU zero-extends the
  selector, the p-code stores two bytes; the difference was two bytes of guest stack
  (`ram 0007a562 00 != 07`) that changed the state hash from that poll on.  Same fix for the
  `CS` slot of a far call (`CALLF`), which is the frame a driver's `RETF` pops.
* **`MOV r32, Sreg` must clear the upper half.**  Writing only the low half left the old bits
  16..23 in the register: `MOV EBX,DS` at `0x5F887` produced `0x00070000` instead of `0`, that
  value went into a driver call record and onto the stack, and every later `PUSH ECX` of the
  wrapper carried it.  (A *memory* destination is different - `MOV [0x209D6],ES` at `0x20ABF`
  stays 16 bits, or it would zero the program's own word at `0x209D8`.)
* **`DIV`/`IDIV r/m16` had AX and DX swapped.**  `IDIV CX` at `0x336E9` is the integer
  square-root/slope helper: the remainder went where the quotient belongs, so every direction
  table came out ~5 % off (`Â±11006` where the exact value is `16384*cos 45 = 11585`).
* **The BIOS-tick stand-in updated the machine, not the CPU.**  `guest_machine_handler()` writes
  `g_regs` (that is what the translation's registers *are*), and the interpreter's own copy
  overwrote the ESP it had just popped - every chained tick leaked the 12-byte interrupt frame
  and the run died a thousand polls later in a driver.  `cpu_store()` before the stand-in,
  `cpu_reload()` after.
* **An interrupt's pushed IP came from a stale hint.**  The translation only knew the last poll
  site (or the last module instruction); the oracle knows the exact instruction.  The emitter now
  emits `guest_pc(<site>)` at every poll site and `guest_pc(<rep>)` before a REP charge, and
  `host_rep_charge()` restores the hint around its polls, so a delivery inside a long REP names
  the string instruction in both builds.
* **`i386_enter()` has to ask `guest_machine_handler()` first**, exactly as the generated
  `enter()` does: the first timer tick otherwise stopped with "call to 0x000ffea5, which is not
  inside any translated function".
* **`POPFD`/`IRETD` never reached the condition codes.**  Ghidra models `EFLAGS` as one dword
  register, so a handler's `IRETD` wrote `R32(0x280)` and left the bytes the emitted code
  actually tests (`R8(0x200..0x20b)`) alone - invisible in the whole run, because
  `deliver_vector()` restores the interrupted flags from its own snapshot, but a replayed handler
  showed it at once (`fn_000289D7`: `pf 01 != 00`, `af 00 != 01`, `zf 01 != 00`).  The emitter
  now emits `set_guest_flags(R32(0x280))` after every write to the EFLAGS dword (57 of them,
  `RET`/`IRET` included - that path had its own op loop), and `set_guest_flags()` covers TF and
  the `R8(0x209)` IF byte as well.

### What the two builds are allowed to differ in (and why)

A handful of places where the *translation* has to do something the original machine does not,
and the oracle therefore does not.  They are not bugs; they show up in a per-function diff as
these fields, and nowhere else (RAM stays identical):

* **The driver record pointer.**  `call_far()` converts a module's DS-relative record pointer to a
  linear address (`R32(0x008) += base`, resume addresses `0x64E32` and `0x699C4`) because the
  emitted code addresses memory absolutely and Ghidra folded the `LDS`/`LES`/`LFS` base to 0.  The
  interpreter resolves DS through the descriptor itself, so the same pointer is already an offset:
  the per-function diff of `fn_00064E1A`/`fn_000699AC` reports `edx 00000076 != 00800076` and
  nothing else, and the record copy reads the same bytes in both builds.
* **The cached segment bases.**  The emitted code keeps `seg_base()` results in `regs[0x110]`,
  `regs[0x114]`, ... for the FS/GS overrides it cannot fold; the interpreter keeps the base in its
  own `cpu`.
* **The shadow `EFLAGS`/`EIP` words** (`R32(0x280)`, `R32(0x284)`) are only written by
  `PUSHFD/POPFD/IRET/RET` in the translation, so they are only written there in the interpreter
  too - the interpreter's live copies live in its `cpu` struct.
* **`LAR`/`LSL`/`LTR`** are mirrored rather than read from descriptors (`LAR` = `rm & 0xffff00`,
  `LSL` = `0xffffffff`, `LTR` = no-op), because the guest's own descriptors live in a table the
  model does not build; and the PSP is kept at linear 0 with `ENV_SEG 0x2f` at `0x2F0`.

### Running the per-function harness

```powershell
# record one fixture per body from an interpreted run, then replay all of them
powershell -ExecutionPolicy Bypass -File tools\oracle\function-diff32.ps1
powershell -ExecutionPolicy Bypass -File tools\oracle\function-diff32.ps1 -ReplayOnly -SyntheticBases 0
powershell -ExecutionPolicy Bypass -File tools\oracle\function-diff32.ps1 -Only 00064e1a -ReplayOnly
Remove-Item -Recurse build32\fixtures       # start the recording over
```

`--state-dir` records a body the *first* time a run enters it, which is not always the call that
matters: `0x22734` is entered in a loop, so its fixture is from a call millions of polls before
the one a hash divergence points at.  `--state-at N:FILE` writes the same container at the Nth
entry of the run instead, and that fixture replays in both builds like any other:

```powershell
# lift the state at entry 1 196 070 out of a run, then replay it in both builds
.\build32\slipstrm32.exe re\import\slipstrm.img --polls 0x1EA08FA --state-at 1196070:build32\at.bin
.\build32\slipstrm32.exe re\import\slipstrm.img --state build32\at.bin --polls 30000 --state-out build32\a.bin
.\build32\slipstrm32.exe re\import\slipstrm.img --state build32\at.bin --polls 30000 --state-out build32\b.bin --oracle
.\build32\slipstrm32.exe re\import\slipstrm.img --diff-state build32\a.bin --diff-state build32\b.bin
```

Verdicts: `ok`, `differs` (the state after the replay differs - the report names the first
differing byte or register), `budget` (the function waits on the clock, so the two replays stopped
at different depths and the comparison cannot say anything - raise `-Budget`), `data` (the entry
has no instructions), `interp` (the interpreter refused the bytes) and `wildjump` (a synthetic
entry handed a function garbage).

Measured result for the 2 097 152-poll recording (284 fixtures, one per body the run enters):

```
slipstrm: 280 of 3824 functions validated (7,3 % of the 3824 that are code); 284 fixtures replayed
      3540 not reached yet, 2 diverging, 2 waits on the clock, 0 data entry points
      diverging: fn_00064e1a fn_000699ac
      waits on the clock (raise -Budget): fn_00025939 fn_0005bbcb
```

The two that still differ are the documented module-record-pointer deviation and nothing else
(`state diff: edx 00000076 != 00800076`, and `00000073 != 00807073` for the AdLib one); the two
that wait need a budget larger than 200 000 polls.  The 3 540 "not reached" are what the
synthetic-entry sweep is for: it enters a function from *another* function's recorded state, which
answers "does this body compute the same thing in both builds" without the program ever running
it.

Measured result for the **race** recording (the script in
[Where the run stands](#where-the-run-stands-measured), 37 748 736 polls, 1 121 fixtures):

```
slipstrm: 1 102 of 3827 functions validated (28,8 % of the 3827 that are code); 1121 fixtures replayed
      2712 not reached yet, 10 diverging, 3 waits on the clock, 6 data entry points
      diverging: fn_00011298 fn_000112d8 fn_0001148c fn_00034c05 fn_0004ae4f fn_00062d31
                 fn_000631ac fn_00063625 fn_00064e1a fn_000699ac
```

Seven of the ten are the documented `regs[0114]` deviation (the GS base cache the emitted code
keeps and the interpreter does not: `00801000 != 00000000`), two are the module-record pointer
(`fn_00064e1a`, `fn_000699ac`), and `fn_00034c05` is a message *string* the diverged run called -
i.e. **no undiverged body differs**.  So every body the race enters computes the same thing in
both builds; the 2 712 not reached are what the synthetic-entry sweep would have to answer for.

Cost, measured: a fixture is ~790 KB (64 MiB of RAM, RLE-packed); a replay with the default
200 000-poll budget costs 0.16 s in the translation and 0.34 s in the interpreter when the
function burns the budget, ~60 ms when it returns; and the synthetic-entry sweep is
`missing functions x -SyntheticBases x 2` replays, so its budget is a separate, much smaller
`-SynthBudget` (20 000).  With `-SyntheticBases 4` and a 200 000-poll budget the sweep alone is
several hours - that was the first default, which is why it is now 1 base / 20 000 polls.

The oracle is also the referee for what comes after the front end: 8237 DMA + IRQ5, CRTC/planar
modes and VESA are *machine models*, and a model that is merely plausible produces a picture that
"looks right" - state parity is the only thing that says so.

### What the sound probe actually is (measured, 2026-12)

The note that "every probe believes a device is present because `port_in` answers 0xFF"
does not describe this program.  `SLIPSTRM.EXE` performs **no port I/O at all** before it
hands the job to the driver (`run: â€¦ ports in/out 0/0`), and it never asks for General
MIDI: the music card in `CONFIG.INI` is AdLib (`0xA002`), so the MPU-401/GM path is not
taken and the executable does not touch `0x388`/`0x389` either.  The hardware questions
are asked by the **loaded driver module**, which is why they cannot be answered yet:

| what | evidence |
|---|---|
| the executable reads its devices from `CONFIG.INI` | guest globals `0x54084` = `0xE015`, `0x54088` = `0xA002`, exactly the file's `SoundCard`/`MusicCard` |
| the loader searches `HMIDRV.386` for a record with that id | the record walk at `0x69BF5` (0x2c-byte header reads + lseek) compares `[0x71A64]` with `0xE015` and `[0x71A69] & 0x80` |
| the module is data until it is loaded | `HMIDRV.386` at file offset `0x166FB`: `E9 E2 01 00 00 15 E0 00 80 0D` then "   HMI DMA Driver For SB16 8 Mono", size `0x6F2`, id `0xE015` |
| the machine state is the original's up to the call | the block at `0x800000` holds those bytes, descriptor `0x47` has base `0x800000`, the SOS table at `0x70B88` holds `{offset 0, sel 0x47}` and `0x70BA6` `{0, 0x4F}` |
| the driver, not the executable, touches the hardware | 43 port-I/O opcodes inside the 0x6F2-byte module; none in `SLIPSTRM.EXE` before the call |

So "get past the sound probe" means running that module.  It is **32-bit code** (`E9 E2 01 00
00` = JMP rel32 to +0x1E7, then `66 8C 1D <disp32>` = `MOV [0xBA],DS`), entered at offset 0,
with a service dispatcher at +0x1E7 - `AX` selects a dword offset from the table at +0x100
and `CALL EBX` enters it.  Its addressing is *segment-relative*: the table holds offsets, the
data references mean "offset in DS", and the far call the loader makes sets both CS and DS to
descriptors based at the block.  That is why it cannot be part of the translated image (whose
code carries absolute addresses because every selector it uses has base 0), and why it is run
by an interpreter instead: `tools/recomp32/i386.c`, a 386 core with real segment bases taken
from the DPMI descriptor table, sharing `g_mem`, the stack, the port hooks and `--mem-hash`
with the translation.  `call_far` enters it when the selector has a base of its own.

The two module records are extracted and disassembled with the same pair the translation uses:
`re\model\hmidrv-sb16.bin` (0x6F2 bytes, base 0x800000, `re\model\import32.args`) and
`re\model\fmmidi.bin` (12776 bytes = 0x31EC, the OPL2 module at HMIMDRV.386 +0x5C, base
0x807000, `re\model\import-opl2.args`); `DisasmBlob.java` decodes the block and `DumpListing`
writes `hmidrv-sb16.asm` / `fmmidi.asm` next to it.

Two things this needed from the rest of the machine, both verified against the guest:

* **The card.** The driver was written for the SB16 (`SoundCard=0xE015`), and it performs the
  standard dialogue: DSP reset on 0x226 â†’ 0xAA, version with 0xE1, sample rate with 0x41,
  transfer with 0x14/0x24, mixer through 0x224/0x225, and the 8237 DMA controller written
  directly.  `tools/recomp32/sb16.c` models the DSP's read/write buffers, its command parser
  and the mixer register file; with it the card's handshake succeeds where it succeeds on
  hardware (6.7 M polled reads and 6 writes before the model, 1748/130 after - the bounded
  `LOOP 0xFFFF` reset waits now exit on the first 0xAA instead of timing out).
* **Segment bases in the *translation*.** Ghidra lifts `FS:[x]` to `base + offset` and keeps
  the base in a variable of its own (FS_OFFSET 0x110, GS_OFFSET 0x114), but nothing loaded
  that variable when a selector was loaded, so `MOV EAX,FS:[ESI]` read linear ESI.  `EmitC32`
  now emits `R32(0x110/0x114) = seg_base(sel)` after any store to FS/GS, and resolves the
  `segment` userop through the descriptor table instead of `sel*16` (which read the PSP at
  0x240 instead of linear 0 - the startup keeps it at linear 0 because ES is folded to base 0).

What the stage *after* sound costs can be measured without the driver by pointing `SLIP_RES`
at a copy of `CONFIG.INI` with `SoundCard=0`/`MusicCard=0` (the installer's own "NoAudio"
choice, so the machine is still one the original supports).  The guest then skips the whole
SOS install (`FUN_00010AA4` returns 0 immediately for a zero card id) and goes on to
`ResInstall`, which loads `SLIPSTRM.RES` through the DPMI allocator:

* `FUN_00025507` (`INT 31h 0500h`, free memory) and `FUN_00025577` (`0501h`, allocate)
  ask for the whole free pool and retry 0x20 times in 4 KiB steps;
* `FUN_000256CA` probes with `INT 31h 0100h BX=0xFFFF` (1 MiB of *DOS* memory) and reports
  "ResInstall - DOS memory damaged" if that **succeeds** - the check exists because a real
  machine cannot give it away.  A model that answers "here is 1 MiB" fails the check, which
  is what `0100h` did until the DOS pool was given a size (512 KiB from paragraph 0x100).
  With that fixed the guest opens `SLIPSTRM.RES` and reads it.

### Where the run stands (measured)

> **The 8237 and the sample path (2026-12-08).**  The measurements above ("the 8237 is written but
> idle", "the SB16 only ever sees its reset port") are what the machine said before the controller
> existed.  It does now: `recomp32/dma32.c` holds the channel registers the driver programs, and
> `sb16.c` uses the documented SB16 command lengths - the previous table gave `0x41` one parameter
> where the card takes two (`0x41 <hi> <lo>`, the rate itself), so every byte after it was
> consumed as a command and the transfer command never arrived.  With both fixed the driver's
> dialogue completes (rate `0x2B11` = 11 025 Hz, then `0xC4 00 FF 03` = an 8-bit auto-init
> transfer of 1 024 bytes) and the card plays the block it is given: the source is the 8237 page
> and address, the length the command's count, and completion is charged against the poll clock
> so the terminal-count IRQ arrives after `len / rate` seconds of guest time.  The IRQ handler is
> module code, so delivery enters the interpreter at the selector-relative offset (`i386_call_handler`)
> instead of `call_near`; the pushed frame still carries the interrupted CS/EIP/EFLAGS and the
> handler's IRETD returns through it.  That is what unblocked `.SMP` (docs/formats/smp.md) - the
> game's own copies in RAM and the card's blocks are now comparable byte for byte.

> **The 8237 answers its position, not just its programming (2026-12-12).**  The card's block
> completion was modelled, and the terminal-count IRQ was delivered, but a driver that *polls* the
> controller still learned nothing: reads of ports `0x00..0x07` were not answered at all (`0xFF`), and
> the current address/count only moved when a block ended.  The SOS mixer depends on exactly that
> value: the HMI module's per-callback mixer (`0x8027A0` in the driver image at `0x800000`, one of the
> five callbacks at `0x2871C`) clears the flip-flop (`out 0x0C`) and reads channel 1's count register
> (`in 0x03` twice) to learn how many bytes it may mix - 2 328 such polls in one 48.8 M-poll race run,
> while the IRQ7 handler at `0x800680` only acknowledges the DSP and sends the EOI.  With the register
> frozen the mixer mixed nothing, so a one-shot sample never reported finished: every `.SMP` play
> handle stayed `0x1000C` and the race played one opponent comment and then dropped every later one
> (`FUN_000530B8`'s retire loop aborts while any record is busy).  Both registers now answer the live
> position derived from the card's own clock, wrapped at the block length for auto-init transfers;
> measured after the fix, the voice's descriptor advances and its remaining count runs down
> (`0xB5A9 -> 0x9485`), `[0x52EF4]` clears 4.3 s after the comment starts, and a second comment plays.
> The 8237's status port (`0x08`) still reports no terminal counts: nothing in this program reads it.


With the SB16 selected - the configuration the GOG install ships - the guest now:

1. reads `CONFIG.INI` and gets `SoundCard=0xE015`, `MusicCard=0xA002`;
2. loads the SB16 module out of `HMIDRV.386`, builds its descriptors, calls service 8 and
   copies the 0x6A-byte driver record into its own table;
3. loads a second module (selector 0x67 at 0x801000, the DSP "detect" body) and calls it;
4. performs the DSP reset, mixer and DMA programming - the SB16 model answers;
5. loads the AdLib module out of `HMIMDRV.386` (selector 0x7F at 0x807000, record id
   0xA002), copies its 0x40-byte record, and *calls the entry points the record names*
   (`far 0x54A:0x7F` and `0x5AE:0x7F` = the module's service 4 and 6 bodies);
6. then derives its resource path from the **program path in the DOS environment block**
   (`FUN_0001EF74`: INT 21h 6200h â†’ PSP â†’ environment â†’ the string after the terminating
   NUL), which needed a real environment (`COMSPEC` and `PATH`, then the count word and
   `C:\SLIP5000\SLIPSTRM.EXE` - the walk skips exactly to the empty entry, so the block must
   have the layout DOS produces), and opens `C:\SLIP5000\SLIPSTRM.RES`;
7. reads the archive trailer (lseek âˆ’4 from the end), seeks to the directory it names and
   reads **0x10BA4 bytes** - 2447 entries Ã— 0x1C - into a malloc'd block, XOR-decrypting the
   first 16 bytes of each entry with `SOFTWAREFINERY` because the count word has bit 31 set;
8. opens `SLIPCD.RES` (the installer's "full CD" archive, preferred over `SLIPSTRM.RES` for
   the 68 544-byte directory), loads two 5404-byte AdLib patch banks (`ADLIB-` header, 128 â†’
   126 records of 0x1E bytes at +0x61C) out of `SLIPSTRM.RES`, and calls the FM driver's
   service 0x60C twice, which walks and repacks those tables in place (`FUN_00807D37` in the
   module) and initialises the OPL2 (`out 388 <- 01`, `out 389 <- 20`, then 0xB0..0xB8 = 0,
   0xBD = 0xC0);
9. then enters its frame loop: it calls the vertical-retrace wait `FUN_0002CB82` (`IN AL,3DA`
   until bit 3 rises), sets **mode 13h** (`INT 10h 0013h`), programs the DAC through
   0x3C8/0x3C9, reads the mouse (`INT 33h ax=0000`, still unmodelled), saves and installs the
   protected-mode vector 08h, builds its shading tables and draws into 0xA0000 - and it now
   stays there **with the timer live**: 60 000 000 polls, 119 485 function entries, `pc`
   in the retrace wait (`0x2CB82`) and the per-frame work, the state changing on every hash,
   the tick reaching the game's own 64-bit time accumulator at `0x12E3A`.  `--dump-fb` shows
   the publisher logo in the framebuffer, decoded through the DAC the guest wrote (orientation
   only - the state is the evidence).  The Watcom heap fault that used to end this run at
   630 413 polls (`malloc` writing to `0xa0a06404` after the FM driver's record walk ran past
   the second patch bank) was a symptom of the non-contiguous-body bug below, not of the
   driver - though whether the driver's own walk is correct is still unchecked.

Two divergences were closed on the way there, both with the state as the evidence:

* **The archive read came back short.**  `INT 21h 3Fh` was modelled with DOS's 16-bit `CX`,
  so the directory read returned 0xBA4 of the 0x10BA4 bytes it asked for; the short-read test
  at `0x1EF4C` set CF, `FUN_0001F01A` stored error 3 at `0x209D8` and the program exited 1.
  DOS/4GW's protected-mode handler uses the *full 32-bit ECX* for 3Fh/40h - the game's own
  helper `FUN_0001EF2A` requires `EAX == ECX` with CF clear and the Watcom runtime's `_read`
  (`0x6C014`) loads the 32-bit count into ECX before the INT - so the model now takes the
  transfer length from ECX (`dos32.c`, `xfer_count()`).
* **`BSR` jumped to `0xfffffffc`.**  Ghidra lifts `BSR`/`BSF`/`CMPXCHG` from labelled SLEIGH
  templates, and the intra-instruction branches arrive in the p-code as constant-space
  targets; `EmitC32` emitted them as addresses, so the first `BSR` in the integer-sqrt helper
  `FUN_00033668` left the function.  They are p-code-op-relative offsets and are now emitted
  as labels inside the instruction's body (see the emitter table above).

Two more came out of running the same program with the sound cards *disabled*
(`CONFIG.INI` `SoundCard=0`, `MusicCard=0`, a scratch copy of `res\game`):

* **A body can be shorter than its own address set.**  The guest calls `0x5BC81` - an entry of
  the 3-byte jump table at `0x5BBD9 + 3*i` - and `FUN_0005bc2a`'s *body* covers that address
  while the listing left the bytes undefined, so nothing was emitted there and the run died on
  "call to 0x0005bc81, which is not inside any translated function".  `fillCodeHoles()` now
  decodes the undefined bytes of the two `CODE` blocks (1 006 instructions) before the bodies
  are collected.  A label can now also name an instruction that emits no C, so it is followed
  by a null statement.
* **A jump chain nested one C frame per transfer.**  Past that point the guest dispatches
  through the 2-byte `JMP` stubs in `0x5BB6E..0x5BC85` (15 600 entries in a single poll,
  `pc=0005bc74`), and `jump_to()` recursed for each one: the run ended in a host stack
  overflow (`0xC00000FD`).  A jump is a tail transfer - the body now stores its target in
  `g_tail` and returns, `jump_to()` walks the chain in one frame, and every call goes through
  `call_near()` so that a callee which tails away is resolved before its caller continues.
* **A body emitted in address order, not from its entry.**  With the stack no longer
  overflowing, the dispatch loop still never terminated - and the whole state *cycled*
  (`polls=640000 entries=291756 pc=0005bc74`, the `ram` hash repeating).  The loop is a
  bit-scan: `0x5BC74 SAR EDX,1 / JNC` walks down a power of two in EDX and exits when the
  bit shifted out is 1.  EDX stayed `0x20` every pass, and the reason was in the emitter:
  `FUN_0005BC74`'s body is two ranges, `[[0x5BC14,0x5BC18],[0x5BC74,0x5BC79]]`, and the
  instructions were emitted by address - so *calling* the function ran the `0x5BC14` block
  (`JMP 0x5BB8F`) and the entry's own `SAR` came after it, unreachable.  Found by running the
  same bytes twice: `SLIP_RUN_AT=0x5bb6e` executes the region in `i386.c` from the image state,
  and the two instruction traces were aligned address by address (the interpreter halved EDX
  0x20,0x10,8,4,2,1 and returned after 6 passes; the translation never changed it).
  `splitRanges()` now emits one body per contiguous run with the run holding the entry first,
  so a CALL always starts at the address the machine calls (4 171 bodies, 18 of them keep a
  declared entry one or two bytes *before* the first instruction the analysis has).
* **A self-modifying far jump was translated as a constant.**  The SOS timer handler chains to
  the tick handler that was installed before it by writing that vector into the operand of its
  own `JMPF 0000:00000000` (`0x28ADA`/`0x28ADE`) - and the translation had the image's `0:0`
  baked in, so the chain became a jump to 0 and the handler returned without its IRETD.  Every
  tick then leaked twelve bytes of guest stack; the interrupted `PUSH EBX`/`POP EBX` of the
  video-init table builder's loop counter picked up the leftovers, the loop restarted, and EDI
  walked past the top of RAM (`0x04000014`).  `emitFarJump()` reads the pointer from the
  instruction's bytes and adds the selector's base (see the emitter table); the harness now
  checks that a delivered handler gives the guest stack back, which is what named the leak.
* **The machine had no default tick handler.**  Vector 08h's *previous* handler is the BIOS
  tick (`F000:FEA5`): 18.2 Hz into `0x0040:006C`, INT 1Ch, the EOI, IRET.  It is the machine's,
  so `dos32_init()` installs it as vector 08h's initial value, `INT 31h 0204h` /
  `INT 21h 3508h` report it through a selector over real-mode segment F000 (the handler saves
  the pair and reloads DS from it), and the dispatcher hands the address
  `MACHINE_BIOS_TICK` to `guest_machine_handler()` instead of a translated body.

Both paths are reproducible and no longer stop (2 runs identical).  Measured with the
current build; `fb` is `--hash-range a0000:a7d00` (the mode-13h framebuffer through the DAC),
`all` is the whole of RAM:

| configuration | polls | framebuffer | whole RAM | entries |
|---|---|---|---|---|
| SB16 + AdLib, timer live, no input | 18 874 368 | `e0bebe30dd354a06` | `d7ffbee5d8806eb0` | 60 350 |
| ... the task's script to the vehicle screen (SELECT YOUR VEHICLE, the blue vehicle, the **Cobra** profile): `ram=` and `all=` identical in both builds at all 242 hash points | 31 457 280 | - | `706ddcc1d2bcb1b7` | 1 039 337 |
| ... + a click that closes the **View** panel, then Accept: the front end's **Choose Track** screen (globe + ten tracks) | 28 311 552 | `e7952a23cff9ebdb` | - | 1 043 079 |
| ... + click Arizona: the **track loader** and then **the race** (cockpit view, race clock running): `ram=` and `all=` identical in both builds at all 290 hash points to 37.7 M polls, all 257 to 67.1 M | 67 108 864 | `41009667293bc33d` | `d8ff11b207f90dd1` | 10 484 086 |
| sound disabled (`SoundCard=0`, `SLIP_RES=re\noaudio`), timer live *(earlier build)* | 4 194 304 | - | `576025edfef5af9a` | 25 031 |
| SB16 + AdLib, `SLIP_NO_IRQ=1` *(earlier build)* | 4 194 304 | - | `07f86a9f1a7e23d6` | 21 014 |

The rows above the two marked ones were re-measured after the mouse-context, AF and flag fixes
below (all move guest state, so the old hashes for the input rows are superseded).  The
**framebuffer** hash of Choose Track is unchanged (`e7952a23cff9ebdb`) - the picture is a weak
check, but it is a check that the video path did not move while the input path did.  The race's
own framebuffer hash (`41009667293bc33d`, `--hash-range a0000:a7d00`) is the same in both builds.

The task's script (polls are hex): `SLIP_PRESS=400000:1c:100000,600000:39:100000,
800000:1c:100000,e00000:1c:100000,1100000:1c:100000` (Enter, Space, Enter, Enter, Enter - credits,
main menu, race type, SELECT YOUR VEHICLE, then cancel) and
`SLIP_MOUSE=c90000:1:-100:-67,cb0000:2:0:0,cd0000:4:0:0,1300000:1:-15:62,1310000:2:0:0,
1320000:4:0:0,1580000:1:225:78,1590000:2:0:0,15a0000:4:0:0,1800000:1:-12:-18,1810000:2:0:0,
1820000:4:0:0,1b00000:1:-8:-122,1b10000:2:0:0,1b20000:4:0:0` - move and click One Player at
(60,33), the blue vehicle at (45,95), View at (270,173), Accept at (258,155), Arizona at (250,33).
A press needs an explicit `hold` (100 000 polls here): the 8-poll default is shorter than the
guest's own key scan.

That script stops at 25 296 923 polls in an earlier build.  The click on **View** opens the
Cobra description panel, so the click the script calls "Accept" only *closes* it: reaching
**Choose Track** and the race needs one more click first, and past that click the driver's own
cursor is at (270,173), so the next delta is measured from there:

```powershell
$env:SLIP_MOUSE='c90000:1:-100:-67,cb0000:2:0:0,cd0000:4:0:0,' +   # One Player
  '1300000:1:-15:62,1310000:2:0:0,1320000:4:0:0,' +                # the blue vehicle
  '1580000:1:225:78,1590000:2:0:0,15a0000:4:0:0,' +                # View
  '1700000:1:-120:-73,1710000:2:0:0,1720000:4:0:0,' +              # close the View panel
  '1800000:1:108:55,1810000:2:0:0,1820000:4:0:0,' +                # Accept, (270,173) -> (378,228)
  '1b00000:1:-8:-122,1b10000:2:0:0,1b20000:4:0:0'                  # Arizona
```

That is script geometry, not machine state - but a click whose delta is off simply misses the
control, so the deltas are part of the reproduction.

### What closed the stops in the front end and in the race (measured, 2026-12)

Three divergences, each named by a byte of machine state:

* **The mouse delivery handed the interrupted code the driver's arguments.**  `machine_mouse()`
  loaded AX = event, BX = buttons, CX = x, DX = y for the callback and never put the
  *interrupted* register file back - but on the machine the mouse driver calls its client from
  its own ISR, which saves the whole file (and the flags its IRET gives back) before it loads
  the arguments.  A button-up delivered inside the timer handler's prologue, before its
  `PUSH EBX/ECX/EDX`, left `dx=0000009b` (the cursor row) and `bx=0` (no buttons) in
  `fn_0002CB95`'s dirty-rectangle blit, whose `SUB EDI,EBX`/`ADD EDI,EDX` then aimed the copy
  at the top of guest RAM instead of the framebuffer: `memory access out of range: 0x03ffffff +
  4`, ESI `03ffff68`, EDI `04000003`, at 25 296 923 polls.  `machine_mouse()` now snapshots all
  eight registers and the flags before loading the arguments and restores them after the
  handler returns; the arguments' own preservation is still reported (a canary for a body that
  was cut short).
* **AF was never computed for the string compares.**  `auxCarryKind()` is keyed on the
  mnemonic, and Ghidra reports `CMPSW.REPE`/`CMPSD.REPNE`/`SCASD.REP` - never `CMP` - so all
  29 string compares left `R8(0x204)` stale.  The first differing byte of the whole scripted
  run: `0x7A5AC: 06 != 16` - one byte of guest stack, the AFLAGS slot of an interrupt frame
  pushed by the REP charge after the last comparison of the `CMPSW.REPE` at `0x1F392`.
  `auxCarryKind()` now maps `CMPS*`/`SCAS*` to `AUX_SUB` (AF helpers 37 552 -> 37 586).
* **`INT_MULT` widened its operands unsignedly.**  The p-code for `IMUL r/m16` sign-extends
  both operands to four bytes first, so a negative operand is `0xFFFFFFFF`; widening that with
  `(uint64_t)` turns -1 into 4 294 967 295 and corrupts the *high* half of every signed product
  (the low half stays right, which is why it hid).  `EmitC32` now multiplies as
  `(int64_t)(int32_t)(a) * (int64_t)(int32_t)(b)`, which also keeps a zero-extended operand
  (an unsigned `MUL`) correct; at eight bytes the low 64 bits are the same either way.
* **The interpreter's `XCHG eAX, r32` ignored the operand-size prefix.**  `66 93` is
  `XCHG AX,BX` - the low halves only - and the raised registers keep whatever their upper halves
  held.  `i386.c` swapped the whole 32-bit registers for opcodes `0x91`-`0x97` regardless of
  `c->os`, which is state the program *reads*: `FUN_0002260A` does `MOV BX,CX / XCHG AX,BX /
  NEG BX` and hands EAX/EBX to the fixed-point transform `FUN_00022407`.  Found by diffing the
  two builds' entry streams with `SLIP_TRACE_REGS=1` at the poll of the first differing byte
  (`0x2245E`, EBP at `0x2240A`): at the entry to `0x22826` the translation had `eax=00443f9e
  ebx=001006f0` (the 16-bit result) and the oracle `eax=00103f9e ebx=004406f0` - the upper
  halves 0x0044/0x0010 in each other's registers, which is exactly a 32-bit exchange.  The
  *translation* was right here; the oracle was not.  With the fix the register files agree at
  that poll and every byte of RAM agrees at 0x1E9E000, 0x1EA0000, 0x1EA0500 and 0x1EA0700.

With those, the scripted run has `ram=` **and** `all=` identical in both builds at all 242 hash
points over 31 457 280 polls, the same port counts, and 15 of 15 mouse events delivered.  The
`entries=` counter still drifts (`1 039 337` against `1 039 212` at that poll, one entry at
poll 0x820000): the run logs `entry 0006794e ... re-enter=00068408` where the oracle goes
straight on to `entry 00010f08`, i.e. the two builds call a different address at that instant
and converge again - an accounting difference of transfers into a body's middle, not state.

**The race loads and runs.**  Clicking Arizona runs the track loader (`TrackDraw` ->
`TrackInitDoors` -> `TrackSlotAdd` at `0x348D0`) and then the track itself; the run now ends
where the harness stops it, in the cockpit view with the race clock counting, and not on the
program's own check.  Reaching it closed two interpreter flag defects and six analysis
boundaries, each named by state:

* **`ADC`/`SBB` chained the carry as a second operation, not as a modified operand.**  `alu()` in
  `i386.c` computed `b2 = b + cf` and then the flags of `a Â± b2`; the CPU performs two adds and
  ORs the carries, which is what the emitted C does (`add1 ^ add2`).  `b + cf` can carry out of
  bit 3 or into the sign bit, so AF/OF/CF then differ.  Measured against the machine's own
  `SBB`/`ADC` instruction (inline asm, EFLAGS read directly) over every 16-bit operand pair and
  both carries - 33 554 432 cases - the folded form is wrong 1 048 576 times and the two-step
  form never.  The per-function harness named the three functions whose diff was exactly this:
  `fn_00022ca6`, `fn_00022f48`, `fn_00023538` (`of 01 != 00` after `ADC DX,BP`).
* **`SHLD`/`SHRD` with a count other than 1.**  The ISA defines OF for a count of 1 only, and
  Ghidra's p-code computes the *inverse* of that for it (a SLEIGH defect); for any other count the
  real CPU leaves a microcode-dependent value.  The two builds may not disagree, so
  `double_shift()` now evaluates the same expression the emitted C does.  The program's 529
  `SHLD`/`SHRD` opcodes all carry immediates 2..0x1e, so no architecturally defined flag value is
  affected.
* **Six instructions the analysis left inside another unit** (`extra32.txt`), all of them the
  same shape - a dword pointer table decoded as code with the code it points at starting 1..4
  bytes later, or a dropped operand-size prefix:
  * `0x3BA74` - `MOV BX,[EDI+0xe]` (`66 8B 5F 0E`); the analysis decoded from `0x3BA75` without
    the `66`.  The body that ends at `0x3BA70` therefore *returned* where the machine goes on to
    `CALL 0x22407`.  Found by bisecting the hashes to poll `0x1EA08FA` (32 114 938) and reading
    the two entry streams: the translation called `0x26F95` from `0x2245C` while the oracle ran
    `0x22407` from `0x3BA80`, so the scratch word `0x3BACC`/`0x3BAD8` the caller then reads was
    stale - the collision extent the loader rejects.
  * `0x42BD5` - the accessor thunk behind `0x42BCB`.
  * `0x3B478`, `0x4A098`, `0x4B848`, `0x4BAEE` - four `PUSHAD`/`CMP byte [...]` bodies behind
    table dwords, each a direct call target in the listing, which is how the run reported them:
    `guest: call to 0x0003b478, which is not inside any translated function`.

**`--state-at N:FILE` lifts the state out of a running build.**  A body's *first* entry is often
millions of polls before the call whose state a hash divergence points at (`0x22734` is entered
in a loop), so `--state-dir` cannot record it.  The new option writes the same fixture container
at the Nth entry of the run; replaying it in both builds (`--state F --state-out O`) then asks
"does this call compute the same thing" for that exact call - which is how the ADC/SBB pair was
confirmed after the per-function verdict arrived.

With those, the race script has `ram=` **and** `all=` identical in both builds at **290 of 290**
hash points to 37 748 736 polls (`--mem-hash 0x20000`) and **257 of 257** to 67 108 864 polls
(`--mem-hash 0x40000`), the same port counts (`10 109 621/247 876` on the longer run) and the same
`pc` at exit.  The `entries=` counter still drifts (`10 484 086` against `10 459 712`, +0.23 %):
an accounting difference of transfers into a body's middle, not state - the RAM, the register
file, the ports and the frame timing all agree.

**What the race asks of the machine:** still not the device models.  The race loop's own port
report over 67.1 M polls (`--port-report`):

```
3dah 8690258   388h 1144601  389h 276283   20h 65776   40h 65536   43h 32767
3c9h 39297     3c8h 12843    03h 18994     0ch 9498    201h 1613   22ch 14
```

- the retrace wait (`0x3DA`) - the loop is vsync-bound, which is what makes the race clock
  advance (0'01"05 at 37.7 M polls, 0'30"45 at 67.1 M) - and the PIT/PIC that drive it;
- the OPL2 stream has grown by an order of magnitude (`0x388` 1 144 601) - the AdLib *music*
  driver is playing the race music, through the same latched-register model;
- the 8237 is **written but idle**: 18 994 accesses of channel 1's address register and 9 498 of
  the flip-flop, no transfer started, IRQ5 never raised, the SB16 only ever sees its reset port
  (`0x22C`, 14).  So the engine/sample path is not what the race is waiting for yet;
- the video mode stays 13h.

The vehicle does not move (0 km/h) because nothing holds the throttle: the script never presses a
driving control, which is input scripting, not state.

**The driving run (`space` held), measured.**  The manual's keyboard mapping is the key to the
script: *cursor keys pitch/steer, **SPACE accelerate**, ALT fire, CTRL select weapon*, so the earlier
up-arrow press ramped the stick's Y axis (`0x54422` reached `0xC000`) and moved nothing.  Holding
space from just after the track loads (`SLIP_PRESS=â€¦,2400000:39:900000`) turns the parked cockpit
into a car at **353 km/h** (40.4 M polls) and **602 km/h** (46.1 M polls), with 3 741 708 function
entries against 716 846 for 44.0 M polls parked; the race clock (`0x54454`/`0x54458`, ms) goes
4 257 -> 9 500 across the interval and the HUD reads `LAP 1`.  State parity holds while it moves:
**157 of 157** hash points over 40 894 464 polls (`--mem-hash 0x40000`) have the same `ram=` and
`all=`, the same ports (`7 388 216/154 629`) and the same `pc` (`0x2cb8d`); `entries=` drifts
2 441 483 against 2 437 528 (+0.16 %).  Coverage 1 204 of 3 832 bodies (31.4 %).

The same port report over the driving run says the car still needs no device:

```
3dah 7013266   388h 256998   389h 62034    40h 65536   20h 40035   43h 32767
03h 12702      0ch 6352     3c9h 39297    3c8h 12843  201h 984    22ch 14
```

- the retrace wait still dominates (7.0 M) - the loop stays vsync-bound while driving;
- the OPL2 stream is smaller than the parked run's (257 k against 1.14 M) simply because the
  driving run is shorter (40.9 M polls against 67.1 M): the same music path, less of it;
- the 8237 is written and still idle (12 702/6 352), IRQ5 never rises, the SB16 sees only `0x22C`.
  Firing (ALT) was the obvious next script for exactly that reason - a shot is where a *sample*
  stream would start - and it did not: the fire run programs the 8237 more often but still starts
  no transfer, so the shot is made of geometry and the driver copes without the device.  See
  *The projectile, measured* below.
- the video mode stays 13h.

**The weapons, measured.**  Ctrl and Alt are the manual's *select weapon* and *fire*, and the run
uses both: the HUD switches `BLASTER` -> `TURBO` on the Ctrl press (the race loop's
`TEST word [0x54424],8` toggles `0x592DA` between three weapon ids) and the five Alt presses reach
the car's message handler (`TEST EAX,0x4` -> `CALL 0x51248`, `CALL 0x440CA`).  Firing programmes
the 8237 more often (`0x03` 12 702 -> 13 962, `0x0C` 6 352 -> 6 982) but still starts no transfer,
and the SB16 still only ever sees its reset port - so the shot's *sample* is the first thing that
will need the DMA channel and IRQ5, and the driver survives its absence by polling.

That run also closed the last state divergence on this path, and it was one byte wide: the machine's
`guest_flags()`/`set_guest_flags()` saved and restored the condition codes up to OF, but the emitter
decomposes a whole-EFLAGS write into `R8(0x20D)` (NT) and `R8(0x211â€¦0x214)` as well, so those five
bytes were stale after any delivery or key hook.  At poll 38 798 336 (the first shot) the register
files differed in exactly `0x20D` - 1 against 0 - while both shadows said `EFLAGS=0x203`; the words
it fed (`0x29960`, `0x29AD4`) then differed by `0x4000` until they were rewritten, which is why the
hashes parted at 41.2 M polls and met again at exit.  With the five bytes carried, the run has
**177 of 177** hash points identical (`--mem-hash 0x40000` to 46 137 344 polls, coverage
1 219 of 3 832 = 31.8 %).

**The projectile, measured.**  Alt pressed *alone* (no Ctrl, so the HUD keeps `BLASTER`) is the
shot, and the shot is in the state, not in the picture.  `0x5C407` loads the handler address
(`MOV EDI,0x5C481` â€¦ `CALL 0x26CC5`, with `XOR EDX`/`XOR EBP` for its two other arguments); the
allocator pairs `fn_00026c25` (find a free record) with `fn_00026cc5` (fill it: `+0x14/+0x18/+0x1C`
= the creator's EAX/EBX/ECX, `+0x30/+0x38/+0x3C` = EBP/handler/EDX) and posts message `0x101`, which
`fn_000269a5` dispatches through `+0x38`.  The race's entity list is a doubly-linked list based at
`0x8C32F0` (`[0x26628]`), stride `0xAE`, `+0` = a live count, `+4` = next, `+8` = previous, and it
reads exactly as the game's world:

| slot | handler | what the record is |
|---|---|---|
| 0 | â€“ | the list head (count, first) at `0x8C32F0` |
| 1 | `0x5047C` | the player's car - the only record the trigger changes (`+0x90` 0 -> `0x1F4`, `+0x9C` 0 -> 1) |
| 2-15 | `0x42BD5` | the fourteen AI opponents (`+0x30` takes four values, `0x156`-`0x159`) |
| 16 | `0x4A3B2` | one more entity (`+0x30` is a pointer, `0x92DD3C`) |
| 17, 18 | **`0x5C481`** | the shot: two projectiles, one per barrel |

In a no-fire run at the same poll (38 928 384) slot 16's `+4` is 0 and slots 17/18 still hold the
renderer's scratch span table (increasing 16-bit y values); with the trigger held, slot 16 -> 17 ->
18 and both new records carry `0x5C481` at `+0x38` with their position at `+0x14/+0x18/+0x1C`.  The
tail of the fire run's entry trace names the bodies in order: `fn_00026cc5` twice (create),
`fn_0005c481` four times (the `0x101` message plus one dispatch per frame) and `fn_0003d4e9` twice
(the per-frame update, which falls off its end into `0x3D4EC`).  Both bodies are in `extra32.txt`
now; before them the run faulted on `call to 0x0005c481, which is not inside any translated
function (ret=00026d27)` and then on `body fell off the end at 0x0003d4e9`.  And the shot *travels*:
131 072 polls (1.9 frames) after the dump above both positions have moved by exactly the same delta
(`z +0x1092E`, `x -0x1CEC`, 16.16 fixed point) - a projectile, not a decoration.

`0x5C741` (`MOV EDI,0x5C741` at `0x5C6C7`) is the same shape and is deliberately **not** in the list
yet: no run reaches it, and an entry that nothing executes is a guessed body, not a translated one.
Parity on the fire script is **149 of 149** hash points identical to 38 928 384 polls, and at the
full 46 137 344 polls it enters **1 257 of 3 833** bodies (32.8 %) - 38 more than the Ctrl+Alt run
at the same length, all of them the shot.

Driving into new code named four holes, two tooling defects and one stale flag byte, all of the
family the later entries in `tools/ghidra/extra32.txt` record: `0x42B99` and `0x42BB6` (the callback
`0x42AB1` registers and the `CMP dword [0x53FE8],0` behind it), `0x3BDAB` (`CALL 0x2329D`) and
`0x3BDE9` (`MOV [0x3BE9C],AX`, its `0x9C` decoded as `PUSHFD`).  The first differing byte of the
whole accelerating run was the store the third of them had skipped - `0x3BE9A` held `3FFB` in the
interpreter and `0` in the translation - which is what a state diff is for.  Two defects were in
the tooling: `extra32.txt` windows (31 bytes each) could erase each other's decoded instructions
because the file was processed in its own order, so the list is now sorted; and a body that falls
off its end now emits `host_fell_off(0xâ€¦)`, which the runtime prints once per address the program
actually walks into, so one run lists every hole the new path reaches instead of naming one per
build-and-run cycle.

**The race's moving counters, measured (what they are not).**  The driving script extended to
**134 217 728 polls** keeps the two builds byte-identical - **512 of 512** hash points
(`--mem-hash 0x40000`) with the same `ram=` and `all=`, exit `ram=888c5c98fedcdbec
all=c35c478b8195bc6d` at `pc=0x2e3d0`, ports 20 537 672/511 126, **1 260 of 3 835** bodies (32.9 %) -
but the two 16.16 fields that move during it are the cockpit's **damage gauges**, and the program's
own code says so:

* the player car's message handler `FUN_00052035` (entered for the car's two handler ids,
  `0x5047C` and `0x51293`) reaches the record through the entity's `+0x20` (`0x8C339E` -> `0x54446`),
  *adds* the contact's `EAX`/`EBX` arguments into `+0x2A`/`+0x2E` (`+2.0`/`+1.0`) and clamps both at
  `0x640000` (100.0);
* the accessor `FUN_0005219D` hands that pair to its callers, saturating the second at 100.0 when the
  car's flags `+0x26`/`+0x2C` say it is out;
* `FUN_00044557` shifts each down by 16 - the integer part of the 16.16 value - and calls
  `FUN_000572F2` twice, which fills a bar between `x=0x18..0x43` (y `0xB8`) and `x=0xFC..0x127`
  (y `0xBA`): the **ENGINE DAMAGE** and **CONTROL DAMAGE** bars at the bottom of the picture.

The first writes are at 40 389 924 and 47 527 770 polls (`+0x2E` 0 -> 1.0 -> 2.0, `+0x2A` 0 -> 2.0 ->
4.0), `GUEST_WATCH=54470:8` names them, and a right-stick variant moves the first to 40 263 666
polls - so they follow the craft's position (wall contacts), not a lap.  Five whole-RAM dumps (40.0,
44.8, 48.2, 109.1 and 124.1 M polls, `--dump-mem 0:4000000`) contain exactly one 16.16 dword that
advances by an equal positive step across the contacts (`+0x2E` at `0x54474`) and exactly one small
integer (`0x8BCB98`, 73 -> 74 -> 75 - inside a sprite buffer whose neighbours are the renderer's
`0xE1E1E1E1` fill, not a game variable), so the lap counter is not something a straight-line drive
moves: a throttle held all the way to 134 217 728 polls (97 s of race time) leaves the gauges at
30.0/15.0 (fifteen contacts, `entries=28 858 984`) with no other counter moved.  The craft crawls (its
own 16.16 position advances 1.4-3.2 units per million polls) and the keyboard stick
(`FUN_00059A05`: `min(dt*4, 0x4000)` per call toward `Â±0x4000`, back to 0 when released) has to be
driven along a course that is not decoded yet (the track cell grid at `[0x33F08]`, 12 x 4 x 20, and
the minimap's polyline are the two candidates).

Getting the drive that far named two more boundaries, the same shape as the earlier ones and both in
`tools/ghidra/extra32.txt` now: `0x40074` (`CMP EAX,0x17D400`, behind a float table - the translation
stopped at 121 622 328 polls with `call to 0x00040074, which is not inside any translated function`)
and `0x4A399` (`CALL 0x11E2F`, the second method - `CALL dword [obj+0x3c]` from `0x37E53` - of the
object whose message handler is `0x4A3B2`; stopped at 124 091 790 polls).  With both in, the
134.2 M-poll drive runs without a hole and the body count is **3 835**.

Every row reproduces byte for byte across runs.  The framebuffer hash of the logo
(`e0bebe30dd354a06`) has not moved across the whole far-jump, short-body, interpreter,
selector, mouse, `REP` and entry-list work below - nor across the body-head work: the picture is
a weak check, but it is a check that the video path did not change while the machine model did.
The **whole-RAM** hashes did move with the body heads, and that is the fix showing: the STI at
the program entry and the pushes of 13 other prologues are now executed, so registers, flags and
everything derived from them differ from the runs that skipped them.

Past the dispatch region the guest starts its **frame loop**: it loads the resource, then calls
`FUN_0002CB82`, the classic vertical-retrace wait

```
MOV DX,0x3DA / IN AL,DX / AND AL,8 / JNZ $-3     (wait until retrace ends)
MOV DX,0x3DA / IN AL,DX / AND AL,8 / JZ  $-3     (wait until retrace starts)
```

and with port 0x3DA unmodelled (open bus) the RAM hash froze at `polls=800000 pc=0002cb82`
with 1.49 M port reads and not one memory byte changing.  `tools/recomp32/vga.c` now answers
that register: bit 3 = vertical retrace, bit 0 = display enable, on a poll-driven raster (32
polls per frame, the last 3 in retrace - the PIT does not exist yet, so the poll clock is the
only time base there is).  With it the run advances for as long as it is allowed to:
40 000 000 polls, 29 855 entries, `pc` alternating with `0x2cb95` (the retrace wait) and
`0x25a23`, ports in/out 201031/33859.  The guest is no longer waiting for a machine it does not
have - it is *doing work*, and the next divergences will be in what it does with the results.

The guest is now **drawing**.  `INT 10h 0013h` sets mode 13h, the DAC is programmed through
0x3C8/0x3C9 (256 index writes, 1 536 data writes), and the frame loop writes
0xA0000..0xA7CFF - `--dump-fb` decodes those bytes through the DAC the guest itself wrote and
the result is the publisher's logo (`Gremlin Interactive`, 320x200, correct colours with the
centred crest and the red wordmark).  That is *orientation*, exactly what a picture is good
for: it says the mode, the palette and the framebuffer geometry are coherent, and that the
frame loop is running; it proves no state.

The port report then names the next machine model from the guest's own traffic (20 M polls,
timer live):

| port | accesses in 20 M polls | what it is |
|---|---|---|
| 0x3DA | 462 877 | the retrace bit - the frame loop waits on it |
| 0x040 | 65 536 | 8253 channel 0 - the driver's calibration reads and the delay loops |
| 0x043 | 32 767 | its command register (latch / mode set) |
| 0x020 | 19 518 | the master PIC's EOI - the tick handler sends one per tick it completes |
| 0x003 / 0x00C | 9 342 / 4 672 | the 8237 pair (channel 1 address, clear-flip-flop): the SB16's DMA is *not* modelled, so these read exactly as the driver's own code wrote them |
| 0x3C8 / 0x3C9 | 256 / 1 536 | the DAC (the palette) |
| 0x388/0x389 | 609 / 147 | YM3812 |
| 0x201 | 482 | the gameport probe |

The 8237 pair is the next machine model the guest asks for: the SB16 driver programs a DMA
transfer and then waits for IRQ5, which `intr.c` can raise but nothing does yet.

`tools/recomp32/pit.c` is that timer, ported from the 16-bit project's `machine.c` with the
poll counter as its clock (there is no real-time source yet): channels 0..2 register writes
with their low/high byte phases, the latch command a read-the-counter sequence issues, and the
live count.  With it the delay loops terminate by counting polls instead of spinning on open
bus, and the 0x201 reads the guest used to do 131 070 times collapse to 14.

### Interrupt delivery (new, and where it stands)

The program installs its own handlers - `INT 21h 2508h` puts `0x289d7` on vector 08h (the
music tick), `INT 31h 0205h` puts `0x000533` on vector 15h, and `INT 21h 25xx` fills 07h, 0Fh,
23h, 24h, 2Fh - and then waits for the timer.  `tools/recomp32/intr.c` has the 8259A pair
(mask/request/in-service registers, EOI, the 0x20/0x21/0xA0/0xA1 ports) and `dos32.c` now
stores the vectors (DPMI 0204h/0205h and the DOS 25h/35h calls share one table).

**The tick does not come through the PIC** - and the run says why: the SOS driver reads 0x21
(0xFF), sets both masks to 0xFF and never unmasks, so IRQ0 stays masked for the whole run while
vector 08h is installed.  That is DOS/4GW's arrangement: the extender keeps the 8259 masked,
hooks the real-mode tick itself and reflects it to the protected-mode vector the client set.
So the model delivers vector 08h from the PIT wrap, independent of the IMR, and everything else
through the PIC - which is also what the 16-bit project's `machine.c` does (it calls the
handler at the real-mode IVT entry and never touches the mask).

Delivery itself is a *call into the translated program*: the translation has no single EIP, so
delivery pushes the guest's frame (EFLAGS, CS, EIP as **three dwords** - a 16-bit CS slot made
every IRETD leak two bytes of the guest stack, which showed up as `00000202` on the stack and a
wild pointer 1.5 M polls later), calls the handler, and restores the interrupted flags from the
frame afterwards, because the handler's own instructions have overwritten the condition codes.

With it the handler runs - `intr: vector 08h -> 0x000289d7`, the driver's `BTS [0x28ae4],0` /
`OUT 0x20` / `IRETD` path, its private stack at 0x29ae8 saved and restored - and each tick also
enters the Watcom 64-bit helpers: the entry stream per tick is `0x289d7, 0x33757, 0x337bf,
0x33668, 0x33507` (the music tick does a division and an integer square root).

**The clock had to become a real one.**  The first version gave the 8253 counter *one tick per
poll*, and a poll is a loop iteration, not a duration: the guest calibrates its own rate by
latching the counter at `0x28908` (32 767 latch commands, 65 534 byte reads, and only two
writes of the divisor - it never reprograms the counter for a delay, it only measures it), so a
counter that shares the poll count with the raster gives a calibration off by whatever the chain
length happens to be.  `runtime32.c` now advances a virtual clock by `VIRTUAL_US_PER_POLL`
(1 us) per poll, and the models derive their real rates from it: the 8253 at 1.193182 MHz (1.19
counts per poll), the VGA raster at 70.09 Hz with a ~1.2 ms retrace (~14 300 polls per frame).
1 us keeps the machine at a period-plausible clock: a translated body between two polls is a
handful of guest instructions, so ~1-5 M instructions per second.  At 10 us the tick's duty
cycle was wrong (a 1 kHz tick fired every ~100 polls while the handler's own loops polled about
as often, and the guest never got back to its frame loop).

With the real clock the run reached 184 018 function entries and then diverged:
`memory access out of range: 0x04000014` at 3 837 803 polls, `in_isr=0`, EDI=`0x03FFFFDC`,
inside the video init's table builder.  That divergence is **closed**; it was two bugs, and the
state named both:

* **A far jump's operand was baked in as a constant.**  The SOS timer handler is a converted
  real-mode one: `INT 31h 0204h` (and, on the branch it actually takes, `INT 21h 3508h`) gives
  it the vector that was installed *before* its own, and at `0x28896`/`0x2889D` it overwrites
  the operand of its own `JMPF 0000:00000000` at `0x28AD9` (`0x28ADA` = offset, `0x28ADE` =
  selector) with it.  When its countdown has not expired it sends no EOI and chains to that
  handler, which is what completes the tick.  Ghidra had lifted the branch from the *image's*
  bytes (`0:0`), so the emitted code was `g_tail = 0` - the chain never happened, the handler
  fell off the end of its body, and the IRETD that gives the interrupt frame back never ran.
  `emitFarJump()` now reads the pointer from the instruction's own bytes, exactly as the CPU
  does, and adds the selector's base (base 0 for the program's flat selectors, so nothing else
  changes).  The harness's new invariant named it immediately: `deliver_vector` compares the
  guest ESP it pushed the frame at with the ESP the handler returned with, and the run said
  `intr: vector 08 returned with esp 0007a624, entered with 0007a630 (12 bytes leaked)` on
  every tick - 67 times in 3.8 s, 12 bytes each, exactly the drift that corrupted the
  interrupted `PUSH EBX`/`POP EBX` of the table builder's loop counter.
* **The machine had no default tick handler to chain to.**  Vector 08h's *previous* handler is
  the BIOS tick, and that belongs to the machine, not to the program: it counts 18.2 Hz into
  the BIOS data area, calls the user hook at INT 1Ch, sends the EOI the client delegated, and
  IRETs.  `dos32_init()` now installs it as vector 08h's initial value (before the program
  installs its own), `INT 31h 0204h` / `INT 21h 3508h` report it as the far pointer
  `F000:FEA5` through a selector over real-mode segment F000 (the handler saves the pair and
  reloads DS from it, so it has to be a selector), and the dispatcher asks
  `guest_machine_handler()` before it looks for a body, so entering the address
  `MACHINE_BIOS_TICK` (`0x000FFEA5`) runs the machine's tick instead of a translation.

With both, the interrupted code no longer drifts: **0 leaks in 60 M polls**, the BIOS tick
counter at `0x0040:006C` equals the number of chained ticks (1 091 in 60 s = 18.2 Hz), and the
tick now reaches the game's own time accumulator (`0x12E3A`: `[0x12E58] += [0x12D64]`,
`[0x12E54] += [0x12D60]` - a 64-bit game clock) through the guest-to-guest part of the chain
(the FM driver's `0x64835` â†’ the SOS driver's `0x289d7` â†’ the BIOS tick).

The countdown also shows the driver is right about its own rate: the guest programs the 8253
with divisor 1193 (1 kHz) and ~98 % of the ticks take the driver's own path (58 795 `OUT 0x20`
EOIs in 60 s); every ~55th one chains, i.e. 18.2 a second - the rate its music clock actually
needs.

**Where the next divergence was.**  The guest was not stuck: with the tick live the game's own
64-bit time accumulator advanced and it kept re-entering the retrace wait, but hashing only the
framebuffer gave `e0bebe30dd354a06` at 4 M polls and at 40 M polls while the register hash
differed at every sample.  So the logo was drawn once and then the program waited, inside its own
loop, for input.  That was the next thing to model, and it is modelled now - see below.

The logo's framebuffer hash is still `e0bebe30dd354a06` after the mouse-frame and REP fixes
(18 874 368 polls, 60 377 entries, no input) - the picture never changed, only the guest's time
did, so the whole-RAM hash moved (`a5ce5e023fc73776`).  Keys are scheduled with an explicit hold
because a press eight polls long is shorter than the guest's key scan: `SLIP_PRESS=400000:1c`
does nothing, `SLIP_PRESS=400000:1c:100000` shows the credits screen (1 428 079 entries), and
`1c,39,1c` at 4 M/6 M/8 M polls reaches the main menu (`bee7f042bbfbe0ff`, 475 196 entries).

### Input: the keyboard hook, the BIOS buffer and the mouse

The program does not read port 0x60.  It allocates a DOS block (`INT 31h 0100h`, 0x18
paragraphs â†’ segment 0x349), copies a 0x171-byte real-mode template from `0x6f2c0` into it and
installs it as the real-mode `INT 15h` handler at `0x349:0x109`.  That hook is the machine's
keyboard intercept: it consumes scan codes delivered with `AH=4F` and sets bits 0 and 1 of its
own table at `0x3490 + scancode` (make) or clears them (break, the scan code with bit 7 set),
discarding the BIOS buffer on the way; the protected-mode side then scans that table
(`get_key` `0x2029B` / `peek_key` `0x20309`) or falls back to `INT 16h` when the marker
`[0x3490+0x100]` is nonzero.  So the machine delivers a key the way IRQ1 does - through the
program's own hook - and only what the hook declines (CF on return) goes into the BIOS buffer at
`0x400` that `INT 16h` reads.

Measured, not assumed: `SLIP_PRESS=<poll>:<scan>[:<hold>]` schedules presses in the harness,
`SLIP_TRACE_KEY=1` prints what the delivery found, and watching the table byte shows the make
writing `3` to `0x34AD` for Ctrl (`0x3490+0x1D`) and the break clearing it.  `INT 33h` is
modelled as well (present, two buttons, position, delta, event mask, handler at 000Ch,
`SLIP_MOUSE=<poll>:<event>:<dx>:<dy>` to script events, `SLIP_TRACE_MOUSE=1` to trace - it prints
the driver's **absolute position** with every event, which is what makes a script's click geometry
checkable: the screen coordinates in the scripts above are exactly the numbers it prints); the
program installs its handler at `0x1FED6` and the mouse buttons map to its pseudo-key 0x80.

Three findings on this path are worth keeping:

* **`OR AL,AL` at `0x139` was `OR DL,AL`.**  The 386 interpreter took the ALU destination
  register from the *opcode's* low three bits (`op & 7`) instead of the modrm `reg` field, so
  every `r8/r16/r32, r/m` form (opcodes 0x02/0x0A/0x12/0x1A/0x22/0x2A/0x32/0x3A) computed on
  DL/CL/BL.  In the hook that made the "is this a break?" test read `0x97 | 0x1D = 0x9F`, SF
  came out set, and every make code took the break path: the key table was never set and the
  intro could not advance.  Found with `SLIP_TRACE_CPU_AT=<lo>:<hi>` (trace only instructions in
  a range) plus `SLIP_TRACE_REGS=1`, which showed EDX change across an instruction that cannot
  touch it.
* **A handler returned in the middle of a real function.**  `FUN_00029C58` (a timer callback)
  is 0x52 bytes and the analysis had it as 15, because one instruction had been decoded from a
  bad seed and the emission stopped at the hole; the callback returned before its
  `POP EDI/ESI/ECX/EBX/EAX`, so the page blit it interrupted continued with the driver's
  pointers and read `0x07F7ADBA`.  The `deliver_vector` register snapshot named the clobber
  (`intr: vector 08 left ecx=000004a9 (was 00000000)`) and the fixed hole fill named the cause.
* **A direct call into a string.**  The `guest: call to 0x00024779, which is not inside any
  translated function` report is the emitter's own gap detector: 0x24779 is `PUSHAD`, one byte
  past the terminator of the "ResAddType - insufficient space ..." string that sits inside the
  code object, and the analysis had decoded the string's tail as instructions.  The address now
  lives in `tools/ghidra/extra32.txt` and `extraEntries()` decodes it.

**With the key path working, a key press advances the intro.**  One Enter at poll 0x400000 takes
the run from 49 381 function entries (the logo sitting still) to 563 381, and `--dump-fb` shows
the *Software Refinery* credits screen with its "Lipsynch / Wai-Ming Yuen" line - the first time
the state leaves the first screen.  `ram=511ae46082572d77` and `all=daf05c9bc237d43a` reproduce
exactly across runs.  Enter, Space, Enter walks on to the game's **main menu** ("One Player /
Two Players / Saved Game / Configuration / Best Drivers"), 221 745 entries, and one more Enter
opens the race-type submenu ("Practice / Single Race / Championship"), 220 898 entries - both
reproducible, both following the program's own logic.

Getting past the credits needed one more machine-model correction, and the program's own
arithmetic named it.  Once a key moves the program on, it calls the driver-service table entry it
registered as `(CS, 0x672BB)` and our run stopped at
`CALL FAR 000672bb:0407 -> linear 000772bb, bytes 00 00 00 00`.  `0x672BB` is a *linear* address
in the image (the routine's bytes are right there: `PUSH EBX; PUSH ECX; ...`), and the program
builds its far pointers that way at two independent sites - `MOV EBX,0x10F08; MOV ECX,CS` at
`0x10FE1` and `MOV EAX,0x672BB; MOV EDX,CS` at `0x61D29` - so the client's code selector is
**flat**, as DOS/4GW's flat model makes it.  Our boot CS was instead an alias of real-mode
segment 0x1000 (base 0x10000), which meant +0x10000 on every such pointer.  That alias existed
for one reason: the mouse registration `PUSH CS; POP ES; MOV EDX,0x1FED6; INT 33h 000Ch` stores
`ES:DX` = `CS:0xFED6`, which only reaches the handler at linear 0x1FED6 if CS carries the code
object's base - the two conventions cannot both hold, and the 16-bit truncation says the mouse
path was never exercised on a PM client.  So the model now boots with a flat CS
(`dos32_flat_selector()`), `INT 33h` reports **no driver installed** unless `SLIP_MOUSE` asks for
one (a machine without a mouse driver is a real machine, and the program then skips the handler
it cannot express), and `call_far()` treats a far pointer whose selector is one of ours and whose
base is 0 as a call into the *translated* program (`call_near`) instead of an unmodelled
real-mode callback - the emitted CALLF has already pushed CS and the return offset, which is
exactly what the callee's far RET pops.

Scheduling more presses now walks through the whole intro instead of stopping: Enter, Space, Enter
reaches the main menu, one more Enter the race-type submenu, and one more the **SELECT YOUR
VEHICLE** screen - where the keyboard does nothing.  That screen is not hung: it polls `get_key`
every frame (the watch on the key table shows `0x2029b` scanning it), keeps its frame loop and
its music running (`0x3DA` 690 762, `0x388` 29 580, `0x20` 18 412 accesses in 18.9 M polls) and
waits for a **mouse**.

So the mouse driver is modelled now, and the interesting part is how its handler is reached.  The
program registers it with `PUSH CS; POP ES; MOV EDX,0x1FED6; INT 33h 000Ch` (0x1FD5E) - a 16-bit
*offset* under its own code selector, for a handler that lives at linear 0x1FED6.  A protected-mode
client whose mouse driver is a real-mode TSR can only express that through the extender's
real-mode window over one of its objects, which is what `dos32_mouse_handler()` builds:
`DOS32_CODE_WINDOW + offset` when the selector is one of ours and the offset is 16-bit.  The
result is the same linear address the original machine computes, so the state can agree on it.
`INT 33h` reports a driver again (two buttons), the game polls it a few hundred times a run and draws its
own cursor (`--dump-fb` shows the pointer over the menu), and scripted events reach the program's
handler: `SLIP_MOUSE=<poll>:<event>:<dx>:<dy>`, event 1 = movement, 2 = left down, 4 = left up.
The table holds 64 events and 16 presses; a script longer than that used to be cut off silently
(three event-dropping runs were spent on that), so both now print a `truncated at N` line.

A click on the vehicle screen makes the program leave it, which also flushed out another analysis
hole - the emitter's own report named it:

```
guest: call to 0x0001eb68, which is not inside any translated function
```

`0x1EB68` is `CMP dword [0x1EB3C],0`, real code the analysis had left as data, so it went into
`tools/ghidra/extra32.txt` next to 0x24779 (`extra32: 0x1eb68 decoded CMP dword ptr
[0x0001eb3c],0x0`).  With it the click is handled and the run completes 18.9 M polls with the
program back at the main menu, its own cursor drawn at the position the model reported.

**The mouse handler's far-call frame.**  Past that point the run faulted in the Watcom allocator
at 13 511 724 polls (`memory access out of range: 0x5a5b5a76 + 2`, `pc=00025a23`,
`eax=5a5b5a5a`, `esi=0086b020`), with a dash line drawn into the framebuffer on the way.  The
`SLIP_WATCH_VALUE` store and the `ADD reg,0x2D2D2D2D` disassembly were a red herring (that is the
saved-game panel drawing text); the bad pointer is *computed*, and the state says where from.
`GUEST_WATCH` on the node range missed the write because the watch compared only the *start*
address of a store - the node at `0x86B020` had been filled by a 64 764-byte resource read that
began at `0x861508` (`watch: write 00861508 (64764) <- ... at pc=0001ef2a`).  What the allocator
walked as a free-list node was resource data.

The real divergence named itself once the writes were visible: `machine_mouse()` called the
client's handler with `call_near()` and no frame, but the handler at `0x1FED6` ends in `RETF`
(`0x1FF21`), and a 32-bit far return pops **eight** bytes (EIP and CS as dwords).  Each delivered
button event therefore ate eight bytes of the interrupted code's stack: after the two events of a
click the row blit's `POP EDI`/`POP ESI`/`POP ECX` at `0x4D36A` read each other's slots, the blit
freed a pointer it had computed from the wrong table entry, and the allocator walked into the
resource buffer.  `machine_mouse()` now pushes the frame the driver pushes (CS then EIP as
dwords) and carries the same two invariants `deliver_vector()` has: the handler must return with
the guest stack pointer it was entered with, and it must not leave a general register changed
(both are reported, with the handler address and the poll).  Verified in both directions: with the
frame the run reaches 33.5 M polls with no report; with four bytes pushed instead of eight the
harness prints `mouse: handler 0001fed6 returned with esp 0007a678, entered with 0007a674 (-4
bytes leaked)` at the delivery that broke it.

**A `REP` string instruction is one instruction, not one poll per element.**  With the stack
whole, the click reached the saved-game panel and then hung: `pc` spinning in a 18-byte body
(`0x12f03`, the frame-delta getter) and the guest's own frame clock stuck at `[0x12d6c] = 100`.
The loop at `0x4719c` is the game's fade timer - `[0x457ea] += delta; while (x >= 100) { step();
x -= 100; }` - and with a delta of exactly 100 the add and the subtract cancel, so it never
terminates.  The delta was 100 ms because *one frame of the vehicle screen took 100 ms of guest
time*: `[0x12e54]` is a 70 Hz millisecond counter (it advances 14.2857 ms per retrace) and the
frame spanned seven retraces.  The cause is in the emitter: Ghidra lifts `MOVSB.REP` as a loop
*inside* the instruction, the poll rule ("a backward branch is where time passes") put a
`host_poll()` at that internal label, and the 64 KiB background blit therefore cost 64 000 polls -
one microsecond per byte.  On the real CPU a `rep movsb` has no backward branch at all and runs at
about 3 cycles a byte (~11 bytes/Âµs at 33 MHz).  The emitter now leaves REP instructions out of
the loop-head set and charges their hardware time once, *after* the loop and for the elements the
loop actually consumed (`host_rep_charge(start_count - R32(ECX), width)`, 8 bytes per poll): the
consumed count matters because the runtime's `strlen` is `repne scasb` with a count of
0xFFFFFFFF.  140 REP instructions are charged this way and the emitter reports the count.
Measured: the vehicle screen's frame delta went from `0x64` (100 ms, 10 fps) to `0x1d` (29 ms),
a plain 18.9 M-poll run's `0x3DA` reads from 690 762 to 7 077 722 (the guest is now vsync-bound,
as it should be), and the fade loop no longer spins.

With the two fixes the click path walks the program's own menus (all scripted through
`SLIP_MOUSE`, 320x199 coordinates): One Player -> Enter -> **SELECT YOUR VEHICLE** -> Enter ->
**PLAYER ONE** -> click the blue vehicle -> the driver profile ("Cobra", Accept / Cancel / View) ->
Accept.  That last click reaches a routine the analysis had left undecoded in two pieces - the
report named `call to 0x000125f4` and then `0x00012618`, and both (plus the branch target
0x12701) are now in `extra32.txt`.  The run then stopped on
`memory access out of range: 0x5f193a9a + 2` at `0x273c8`, poll 23 353 434, which is the
divergence below.

**A body that falls off the end leaves the guest stack unbalanced.**  `0x273c8` is a
resource-dictionary walker that calls a client callback (`CALL dword [0x27390]`) with the node in
ESI; it was reached with `esi=00027463`, the *return address of its own `CALL 0x273c8`* at
`0x2745E`, so it read `word [0x27473]` out of the code object as a node.  A code address where a
node belongs is a stack problem, and a stack problem has a measurement: `SLIP_TRACE_STACK` (see
the harness section) on the callback and the walker printed

```
stack: call 0125f4 from 027474 returned with esp=07bd50 (entered 07bd58, -12) at entry 507399
```

- twelve bytes = the two pushes the callback had made (`PUSH ESI` at `0x12621`, `PUSH EBP` at
`0x12632`) plus the return address of the walker's indirect call, none of them ever popped.  The
routine at `0x125F4` is one of the pieces the analysis split (that is why 0x125F4/0x12618/0x12701
are in `extra32.txt`), and its `BX == 1` half ended at the `CALL 0x1DBBE` at `0x12634`: the
analysis had **no unit at `0x12639`** (`PUSH dword [0x25C44]`, `FF 35 44 5C 02 00`) and a
misaligned one at `0x1263B` (`INC ESP; POP ESP; ...`, i.e. a decode starting one byte into that
instruction), so the emitter had nothing to continue in and emitted
`/* falls off the end at 0x00012639 without a function to continue in */` - the body returned to
the walker with ESP twelve bytes low instead of running on to the pops at `0x126A2..0x126FF`.
`0x12639` in `extra32.txt` closes it (`extra32: 0x12639 decoded PUSH dword ptr [0x00025c44]`),
the callback returns balanced, and the click-through run completes 41.9 M polls with no report.

**The entry list is authoritative, even where an instruction exists.**  The next screen (after
Accept, driven with Enter) stopped on
`guest: call to 0x00026de8, which is not inside any translated function`, and 0x26DE8 *had* an
instruction in the saved analysis - but no body, because the hole filler had decoded the two
bytes in front of the `JMP 0x26E5F` at `0x26DE6` (`2E 00`, a `CS:`-prefixed instruction) and
swallowed it, which left the filler's own boundaries (0x26DE4, 0x26DF0) straddling the real code.
`extraEntries()` used to skip an address that already had an instruction; it now clears the
31-byte window and decodes from the entry as well, because a boundary the program ran is the
program's, not the filler's.  Clearing alone was not enough either: one `DisassembleCommand`
stops at the first control transfer, so decoding from 0x136A7 restored its 12-byte thunk and left
the `PUSHAD` prologue of the function it calls (0x136B8) without instructions - the prologue and
the `CALL 0x26F35` that fills EBX were silently gone and the run then unlinked a node at
`pool + 1` (`memory access out of range: 0xd003f8e8 + 4`, `0x136f2 MOV [EDI+8],ESI` with
`EDI = 0xd003f8e0` read from a misaligned node).  The window is now decoded until it has no
undefined byte left, and a byte that refuses to decode from a sweep gets its own line (0x26DE8,
0x1FE21) because it does decode as an entry.  `0x12701` then decodes as `MOV ESI,0x1270B` - the
"ArticShapeDrawSortNode - child problem" message and its `JMP` to the message printer - instead
of the filler's guess.

**The cancel path runs the program's shutdown to completion.**  The fifth Enter (from SELECT
YOUR VEHICLE with nothing selected) leaves through the resource-free path, and that path used to
stop at `call to 0x000136a7` - a 12-byte thunk (`OR SI,SI / JZ / TEST AX,1 / JZ /
CALL 0x136B8 / RET`) hidden behind the "... COOLBUG2.DAT" string - and then at `0x1FE04`, the
mouse-driver shutdown (`PUSHAD / CMP byte [0x1FBB4],0 / ... / INT 33h AX=000Ch / INT 31h 0205h`),
whose first half ended where `MOV EAX,0xC` was swallowed by the same kind of misaligned unit.
With those four entries the run **exits** instead of faulting: 41 036 580 polls, the PIC masked
(`imr=ff/ff`), vector 08h handed back to the BIOS tick (`0x0000FEA5`), 977 INT 33h calls, and
`INT 21h 4Ch` ends it - the first time the translation has taken a program that started in the
game's menus all the way back to DOS.

**Where it stops now.**  The Accept *click* (rather than Enter) reaches the same shutdown with a
timer still installed and stops on `guest: call to 0x0000fea5, which is not inside any translated
function` at poll 23 418 998.  0x0000FEA5 is the BIOS tick at base 0 - the machine owns
0x000FFEA5 (`MACHINE_BIOS_TICK`, the address `guest_machine_handler` answers), and the guest
stack at the transfer holds the alias selector that would make it 0xFFEA5 (`0001e136 00000407
00000202 ...`, 0x407 = the LDT alias of real-mode F000 that `INT 31h 0204h` hands out for vector
08h).  So the next question is how that pair is transferred: whether the program rebuilt the
vector as a flat `0:FEA5` (its own selectors are all base 0) and the machine should recognise the
BIOS tick there too, or whether the far transfer at `0x28AD9` resolved with the wrong base - and
whether a *call* to the tick (a 4-byte return address, not an interrupt frame) needs the handler
to give back 4 bytes where the IRET gives back 12.

**The vector restore needs the selector's base.**  The timer driver's uninstall puts the previous
handler back with `INT 21h 25h` and hands it the pair `INT 31h 0204h` gave it: `DS = 0x457` (the
alias of real-mode `F000`, base `0xF0000`) and `EDX = 0xFEA5` - the machine's tick at `0xFFEA5`.
The model stored the bare `EDX`, which is right for the *flat* convention the same program uses to
install its own handler (`DS` base 0, `0x289D7`), and wrong here: vector 08h became `0xFEA5`, the
next tick was delivered to the middle of nothing and the run stopped on
`guest: call to 0x0000fea5, which is not inside any translated function`.  DOS resolves a segment,
so `25h` now stores `dos32_seg_base(DS()) + EDX` and both callers land where they mean to.  A new
`SLIP_TRACE_VEC` prints every vector write with the base the model believed the selector had
(`vec: INT 21h 25h 08 <- 0457:0000fea5 (base 000f0000) -> 000ffea5 (was 000289d7)`).

**A body cut short at an undefined byte, 128 bytes away.**  `SLIP_TRACE_STACK` named the next one
at the largest drift it had seen: `call 05ad44 from 055a6f returned with esp=07be20 (entered
07be9c, -128)`.  The innermost report was `call 0249a0 ... -28`: `FUN_000249A0` is six `PUSH`es
followed by `0x249A6 MOVZX ESI,SI`, the analysis had no unit at `0x249A6` and had decoded `0x249A7`
one byte late (`MOV BH,0xF6`), so the emitted body was six pushes and nothing else - every call
returned with 24 bytes of its own frame still on the stack.  The caller's pops then read return
addresses as data, and the front end's resource free wrote a heap flag word over its own track
global at `0x543FC`, which the next screen read as a track index of 2546 and used to index a table
of 30 palette names (`0xbf930005`).  `0x249A6` in `extra32.txt` closes it.

That divergence was closed, and it was not a value in the front end at all: it was **a function
whose head the analysis had left as data**.  Following the values backwards named it exactly:
`0x594B3` (the globe loader) was called with a track index of 2546 from `[0x543FC]`, which the
front-end event loop (the orphan body `0x55A60`) stores from the return value of `0x5AD44`; that
init had taken the resource-error path (`0x4A86C`), so it returned `0x209F2` instead of an index.
`SLIP_TRACE_STACK` then named the stack, and the stack named the code: `call 0458c8 ... -6660`,
`call 05ad44 ... -72`, `call 047150 ... -36`.  The `-36` is a `PUSHAD` plus a return:
`FUN_00047150`'s body began at `0x47152` because its entry byte (`0x47150 PUSHAD`) and the byte
behind it (`0x47151 CMP [0x543F4],1`, inside an instruction the analysis decoded from before the
entry) were not instructions - so entering it pushed nothing and its `POPAD` lived in the next
body.  `FUN_00023538` had the same shape (`0x23538 PUSH ESI`), and that is what had put
`0x5B4BE`, its caller's `EDI`, into the resource-handle lookup in the first place.  `EmitC32`
now decodes each such head the way `extra32.txt` treats an address the program ran
(`fillBodyHeads`) and prepends it to the body; 15 entries had it, including the program entry's
own `STI` at `0x639F0`.

With the guest stack whole the Accept click reaches the front end's **Choose Track** screen -
`GLOBE.MAT`/`CHICAGO.PAL`, the globe and the ten tracks - and stays there drawing: 41 943 040
polls, 2 481 490 entries, framebuffer `e7952a23cff9ebdb`, no stack drift, no fault, byte-identical
across runs.  The next divergence is the track click: `Arizona` at (250,33) faults at 27 328 707
polls inside the timer/music chain that interrupts the mouse handler (the last entry is `0x3194B`,
and `0x1FED6` is below it on the stack), reading a dword inside the *code* block and dereferencing
it (`0x518a0dc8 + 1`).

The menu's own mouse handling is solid: clicking "Two Players" on the main menu opens the
"Split Screen / Serial / Modem / Network" submenu instead of "Practice / Single Race /
Championship", i.e. the click reaches the program's hit test with the position the model reported.

### Controls and input: the chain, measured (plan step 3b, 2026-12)

Every number below comes from a **real one-player race**, not the attract race: the front end
writes the mode from `pc=0x25C09` (`[0x543F0] = 0x11`, Practice), `[0x50254]` is never written
and reads **0** at exit, and the axis state block is empty when no key is held - so
`FUN_000512D9` takes the stick branch and the craft is driven by the keys, not by
`FUN_0005135E`.  Each probe is an A/B pair of runs that differ in one held key only, with the
entity, the driver record and the input words dumped at exit.

**The bindings.**  The profile record is `0x492BA` (player 1; `0x492CA` player 2) and it reads

```
+0  word   0     scheme: 0 = Keyboard, 1 = Joystick 1, 2 = Joystick 2, 3 = Mouse
+2  word   0x4B  axis 1 negative   (left arrow)
+4  word   0x4D  axis 1 positive   (right arrow)
+6  word   0x48  axis 2 negative   (up arrow)
+8  word   0x50  axis 2 positive   (down arrow)
+A  word   0x39  button 0 (space) -> mask bit 0
+C  word   0x38  button 1 (alt)   -> mask bit 1
+E  word   0x1D  button 2 (ctrl)  -> mask bit 2
```

The image's own P1 record is Joystick 1 with `82/83/1F` (`J1B1/J1B2/S`); the keyboard record above
is what `FUN_0004989C` writes at startup when no joystick answers.  The Configuration screen's
Controls dialogs (`FUN_0004827E`, `FUN_00048B22`, `FUN_000487FE`, `FUN_0004858A`) read and rebind
these same words using the key-name table at `0x201BF`; the port transcribes them in
`ControlBinding`/`ConfigurationScreen` and samples both records in `InputRouter`.  The port also
recognises four gamepad shoulder/trigger codes per joystick port beyond the image's table:
`J1LB/J1RB/J1LT/J1RT` (`0x86..0x89`) and `J2LB/J2RB/J2LT/J2RT` (`0x8A..0x8D`), plus the other
two face buttons `J1B3/J1B4` (`0x8E..0x8F`) and `J2B3/J2B4` (`0x90..0x91`).

Measured: each key, pressed, writes **3** (bits 0 and 1 = make) into the hook's byte at
`0x3490 + scancode` (`0x34C9` for space, `0x34DB` left, `0x34C8` alt, `0x34AD` ctrl); the break
clears it.  The input module mirrors that into the word bitmap `[0x1FC0C + id]`, whose bit 0
`FUN_00020514` tests.

**The chain, once per race frame.**  `FUN_00059869` runs `FUN_00059904` with the profile pointer
and the **axis state block** `0x54438`:

1. `FUN_00059904` builds the **button mask** from the three bound buttons (`+A/+C/+E` -> bits
   0/1/2) and returns it in EAX; in scheme 0 it also puts the four bound direction keys into a
   bitmap (`+2/+4` -> bits 0/1, `+6/+8` -> bits 2/3) and hands that to the ramp.
2. `FUN_00059A05` ramps **both axes** of the state block: one step of `[0x12D70] << 2` (the same
   frame-delta fixed point gameplay integrates with) per frame toward `±0x4000` while the key is
   held, back toward 0 at the same step when it is released, clamped to `[-0x4000, +0x4000]`.
3. `FUN_00059869` copies the two axes and the mask out with three word stores -
   `[0x54420]` = axis 1, `[0x54422]` = axis 2, `[0x54424]` = button mask - which are the only
   writes to those three words in a race.

**Scheme 3 (Mouse)** is the branch at `FUN_00059904` `0x5999C..0x599E3` and does not use the
ramp.  The timer hook `FUN_00020068` calls `INT 33h` `AX=0Bh` and adds the counts to
`[0x1FBC8]`/`[0x1FBCA]`; the branch calls `FUN_000200B0` (`XCHG` with zero - the drain), then
adds `dx << 5` to the state block's axis 1 and `dy << 6` to axis 2 in 16-bit registers and
clamps each signed word to `±0x4000` (`0xC000`/`0x4000`).  There is no decay and no return to
centre: the deflection holds until the mouse moves back, and axis 2 positive is down.  The race
setup `FUN_0005983D` (called by `FUN_000586F2`) clears both state blocks (`0x54438`/`0x5443C`)
and drains the counters, and the pause popup's resume path calls the same drain at `0x58D9D`.
The popup's pointer bracket is the same pair: entering pause calls `FUN_00020104` at `0x58DC4`
(software pointer on, `[0x1FBB5] = 1`, drawn by the timer hook at `0x1FE9D` via `0x32DA1`) and
returning to the race calls `FUN_00020111` at `0x58D93` (pointer off, `0x32D6B` restores the
pixels under it).  The port gates the Mouse scheme to `RaceSession.PlayerInControl` (past the
countdown, not paused/menus/attract/AI/replay), so pointer motion in those states is neither
accumulated nor sampled, and clears the host and parked guest mouse axes/counters on entering
control so countdown or menu motion cannot veer the start; that clearing is the port's rule
(see `docs/formats/configuration.md`).

`FUN_000512D9` reads them (`[0x543F4] = 0`: player 1 at `0x54420`, player 2 at `0x5442C`) and
returns the **control triple** `(buttons, axis 1, axis 2)`; the per-record drive (`0x511xx`)
clears bit 0 when `[0x53FF4] != 0` (`0x51156`), and while the start countdown `[0x54408]` is
non-zero clears bits 0 and 1 and zeroes both axes (`0x51169`), then calls `FUN_00051B0A`, the
vehicle update.

**The thrust rule (the rule that was unexplained).**

* `0x51B75` stores the incoming **buttons** word at `[0x51EBE]`.
* `0x51BB6` is `test word [0x51EBE], 1`: bit 0 selects the drive branch; without it the power
  target is the negative table value at table `+8` (coast/brake), so the power decays instead of
  growing.
* `0x51D6B` stores the result - `dword [entity+0x6C]` (and the paired word at `+0x70`), through
  the `0x26F95` accessor, which returns `[0x26628] + handle + 0x60`.
* bit 0 of the keyboard mask comes **only** from the key bound at profile `+A` - Space.  The
  four direction keys feed the two axes and never bit 0, which is exactly why "the power stays 0
  while a key is held" was true for every arrow probe (any of `4B`/`4D`/`48`/`50`) and false
  for Space: the arrows are attitude, the button is throttle.
* the AI path satisfies it **unconditionally**: `FUN_00051363` sets the control word to **1** at
  `0x513A2`, then ORs `2` at `0x5157E` and `4` at `0x51565` (its trigger/shoot decisions; the
  shoot one is a draw from `FUN_0002428D < 0x2000`, i.e. a random source the physics sees).
  So an autopiloted craft accelerates with the very same gate.

**Measured input -> state table.**  One held key per run (plus Space where the craft has to be
moving), pressed after the countdown unless stated, positions are entity `+0x14/+0x18/+0x1C` in
world units, `power` is `+0x6C`, `speed` is `+0x2C`; the right column is the state at
52 428 800 polls with the key held from 37 748 736:

| input (scancode) | first variable written | downstream | measured end state |
|---|---|---|---|
| none | - | - | `68.135 16.683 62.277`, power 0, speed 0 |
| Space `39` | key table `0x34C9` <- 3 | `[0x54424]` = 1 (next frame) -> `[0x51EBE]` bit 0 -> power `0x51D6B` | power `0x22EF6`, speed 1.09, `69.710 17.127 89.470`, lap counter 1 |
| left `4B` | `0x34DB` <- 3 | `[0x54420]` ramps 0 -> `-0x4000` (`0xF1AC`, `0xE358`, `0xD0EC`, ...) | power 0, speed 0; heading (`+0x5A..5E`) `1990 216 -16261` |
| right `4D` | `0x34DD` <- 3 | `[0x54420]` -> `+0x4000` | heading `1806 207 -16283` |
| up `48` | `0x34D8` <- 3 | `[0x54422]` -> `-0x4000` | heading `-1065 -13459 9282` (nose up) |
| down `50` | `0x34E0` <- 3 | `[0x54422]` -> `+0x4000` | heading `-1577 13529 9107` (nose down) |
| Space+left | as above | axes + thrust | `66.837 16.673 62.178`, power `0x124E9`, 2 contacts |
| Space+right | as above | axes + thrust | `69.957 16.682 62.834`, power `0x16C5B`, 2 contacts |
| alt `38` (+Space) | `0x34C8` <- 3 | `[0x54424]` = 3 -> the drive's `word & 2` branch (`0x511B7`, its only reader) -> the shot | **two projectiles per shot**: pool records with handler `0x5C481` beside the craft, `0x5C481` entered 686 times (0 without the key) |
| ctrl `1D` (+Space) | `0x34AD` <- 3 | `[0x54424]` = 5 -> `word & 4` -> `FUN_00051248` (weapon state at accessor `+0x14`) + `FUN_000440CA` | `0x51248` entered once per press; **no** projectile |
| left, released at 41.9 M | `0x34DB` <- 3 | `[0x54420]` decays `0xC000 -> 0xCE54 -> 0xDCA8 -> 0xEAFC -> 0xF950 -> 0` | axis back to 0 |
| Enter `1C` / Esc `01` | key table set | nothing in a race | race loop unchanged (233 frames), no pause (`+0xC` 0), no race-over (`0x5A662` 0) |

Two corrections to older notes fall out of the table:

* **the stick is not sticky.**  Releasing the key ramps the axis back to centre at the same
  `[0x12D70] << 2` per frame (the numbers in the row above).  The bang-bang driver spiralled
  because the ramp is *fast* (~5 frames to full deflection), not because the axis latched.
* **Space does not end a race.**  Holding it for 233-281 frames leaves the loop, the pause word
  and the race-over tail untouched.  The three tests at `0x58D3A`/`0x58D46`/`0x58D58` are
  `FUN_000204F5` (test **and clear**) on the button bitmap `[0x1FC0C]` for ids `0x39` and `0x80`,
  plus `[0x54424] & 8`, and in this binding no keyboard key produces bit 3 - Space (bit 0) is the
  throttle and nothing else.

**The countdown gates the drive.**  Holding Space from before the race load (34.6 M polls) keeps
the power at **0** until the frame after `[0x54408]` reaches 0 (poll 36 460 867), then it steps
`0x1131`, `0x271A`, `0x37F2`, ... with that frame's delta; the code clears bits 0 and 1 and
zeroes both axes on the same condition (bit 2, the weapon select, is not gated).  A rewrite must
read the countdown before it applies throttle or attitude.

**Collisions are in the same chain.**  A steering run writes the driver record's damage pair
`+0x2A`/`+0x2E` (16.16, +2.0 and +1.0 per contact) from `FUN_00052035` at `pc=0x520D7`; the
handler is entered 2-6 times per run, and the thrust+steer+fire script below ends with 4.0/2.0
and 3 entries.

**Parity.**  One script holds Space from the race start, steers left for 4 M polls, right for 4 M,
then presses Alt (fire) and Ctrl (weapon):

```powershell
$env:SLIP_PRESS='400000:1c:100000,600000:39:100000,800000:1c:100000,e00000:1c:100000,' +
  '1100000:1c:100000,2400000:39:e00000,2400000:4b:400000,2a00000:4d:400000,' +
  '2e00000:38:200000,3100000:1d:200000'
# the mouse script that reaches a track is the one in "What closed the stops ..."
slipstrm32 --polls 0x3200000 --mem-hash 0x40000            # and again with --oracle
```

Both builds agree at **201 of 201** hash points, exit `ram=24b167535e282a07
all=58e5a9fbec66ccfe` at 52 428 800 polls, and the run enters every link of the chain:
`0x51B0A` 170, `0x5C481` 500, `0x51248` 1, `0x52035` 3, damage 4.0/2.0.

**For the step-7 snapshot.**  The input state is the axis pair `[0x54420]`/`[0x54422]`, the
button mask `[0x54424]`, the countdown `[0x54408]`, and per entity the engine power
`+0x6C`/`+0x70` and the weapon state (accessor `+0x14`).  The axis block at `0x54438` is the
ramp's own accumulator - derived state, but it must be carried if a snapshot is taken between the
ramp and the copy.

### Memory: what the guest asks for, and what it does with it

The guest sizes its buffers from **INT 31h 0500h** ("largest free memory block"), not from a
constant: it reports the free block, the guest allocates *all of it* (`0x37E4000` on a 64 MiB
machine, at base `0x0080B000`, inside which the Watcom heap lives), and `dos32.c` reserves
`DPMI_RESERVE` (64 KiB) from the reported block, as an extender does.  The heap *is* that block
(the arena base `0x0080B000` and size `0x37E4000` sit in its own globals at `0x2433C`/`0x24324`)
and it cannot grow afterwards: the growth path (`0x25507`: 0500h, minus `[0x24334]` and
`[0x2432c]`, rounded down to 64 KiB) finds no block large enough, exactly as on a machine whose
extender has already given the client everything.

The ~`0x1014`-byte overrun that used to end every run was a *symptom*, not a sizing problem:
the last block the video init allocates (`0x8000` bytes for the shading tables, requested at
`0x33316`) lands at `0x03FA641C`, and its builder advances EDI by 0x40 per entry until `EBX`
passes `0xFA80`.  While the tick leaked twelve bytes per delivery, the interrupted
`PUSH EBX`/`POP EBX` of that loop counter returned the interrupt frame's leftovers instead of
the counter, the loop restarted at `0x80`, and EDI walked past the top of RAM.  With the leak
gone the loop runs its 501 iterations and EDI stops at `0x03FAE29C`, inside its block.

`GUEST_RAM_SIZE` is 64 MiB so that the guest's 56 MiB allocation has room after it; the cost is
that `--mem-hash` covers 64 MiB (use `--hash-range` to narrow it on long runs).

### What is deliberately not modelled yet

* **Sound hardware.**  `tools/recomp32/sb16.c` answers the DSP's status/command ports, its
  reset and the version query, and stores the mixer registers; it does not synthesise sound or
  run the DMA channels (the 8237 is written, not modelled).  `tools/recomp32/opl.c` is the
  YM3812 at 0x388/0x389: the address/data latch, the 256-byte register image and the status
  register with the two timers (preset in registers 2/3, masks/IRQ-reset/start bits in 4).
  The timers' time base is the poll counter, because the PIT does not exist yet, and no run so
  far starts one - register 4 is never written - so that part is the chip's structure without
  a measurement behind it; there is still no synthesiser, so the register stream is latched
  and not rendered.
* **Video.**  `tools/recomp32/vga.c` has the status register at 0x3DA (bit 3 vertical
  retrace, bit 0 display enable) on a raster that advances with the poll clock, the mode state
  (INT 10h 00h/0Fh/13h, DAC block writes through 10h/1012h), the DAC itself (0x3C7..0x3C9),
  and mode 13h's linear framebuffer at 0xA0000 - the guest's own bytes, so `--mem-hash` and
  `GUEST_WATCH` cover them.  What is *not* there: the CRTC, sequencer and graphics-controller
  register files, planar modes (only mode 13h has a meaning), text output, INT 10h output
  functions (scroll, write character, read/write pixel) and the unchain/linear framebuffer
  modes a VESA driver would set up.
* **PIT and interrupts.**  `tools/recomp32/pit.c` is the 8253 channel 0 counter with the poll
  clock as its time base (gate inputs, BCD counting and channels 1/2 are not modelled), and
  `tools/recomp32/intr.c` is the 8259A pair and the vector table.  The timer is delivered as
  DOS/4GW delivers it (directly to vector 08h, the PIC stays masked as the extender leaves it);
  the handler's *chain* to the previous vector now works, all the way down to the machine's own
  BIOS tick (`guest_machine_handler()`, `MACHINE_BIOS_TICK`), which counts `0x0040:006C`, runs
  INT 1Ch and gives the interrupt frame back.  **Still missing:** the chained handler's EOI is
  only sent when the model actually has IRQ0 in service, which the DOS/4GW-style delivery never
  does (so the PIC's in-service register is not exercised by the tick); IRQ5 for the SB16's DMA
  completion is *not* raised by anything yet (the 8237 is written, not modelled); nothing in
  real mode runs - `INT 21h 25h` also accepts a selector:offset pair (the SOS driver restores
  the tick vector through it on uninstall) but a chain into a *real-mode* handler would need the
  interpreter.  A pending request is dropped if the guest is inside a handler or has IF clear,
  where the real machine would hold it until the next STI.
* `dos_int` reports the vector and its registers and returns: `INT 21h` (0x3000, 0x4400,
  file I/O, ...), `INT 31h` (DPMI 0500h/0501h/0502h, 0100h, 0300h) and `INT 16h/33h/4Bh/67h`
  need real service models before the guest gets any further.  Handles 0/1/2 are the
  console (a character device, so the runtime does not try to seek them), and the DOS
  memory pool that `INT 31h 0100h` hands out is 512 KiB from paragraph 0x100, because a
  program can (and this one does) test for "no DOS memory left" by asking for 1 MiB.  The
  exchange size of a file transfer is DOS/4GW's (the full ECX, see above).
* Descriptors are modelled as far as the program uses them: `INT 31h 0000h` hands out a
  selector, `0001h` frees it, `0006h/0007h` reports and sets the base, `0008h/0009h` take the
  limit and the rights, and `0600h/0601h` are **lock/unlock linear region** (BX:CX = start,
  SI:DI = size) - the SOS installer walks 17 regions with them and only a failure is fatal, so
  both report success.  (Earlier they were aliased onto the 0006h/0007h base queries, which
  let the installer write garbage bases into every selector it mentioned.)  A loaded module
  resolves its own bases inside the interpreter; the *translated* code resolves FS/GS through
  `seg_base()` and treats DS/ES/SS as base 0, which is what the loader gives the program's own
  selectors.
* `call_far` enters a module when the selector has a base of its own; a far pointer whose
  selector has no base is still reported as an unmodelled real-mode callback.
* x87: `fpu_t` is `long double` where the compiler has one and `double` under MSVC
  (`_MSC_VER`); `FRNDINT` uses round-to-nearest and does not consult `FLDCW` yet.  With
  one integer-square-root helper in the whole program this is noted, not worked around.
  The fixture container nevertheless stores `g_st[]` as eight IEEE doubles (64 bytes) on
  every compiler, so clang- and MSVC-built tools read the same `SLIPST32` files.
* The tag word is only touched by `FFREE`; the p-code does not maintain it, so
  `FSTENV`/`FNSAVE` (1 site, in untranslated code) would be wrong.

## Reuse matrix


| piece | verdict |
|-------|---------|
| `DecompileAll`, `DumpListing`, `ExportModel`, `ProgramStats`, `PcodeStats`, `Evidence`, `SanitizeSymbols`, `DumpPcode`, `DumpRegs`, `DumpOptions`, `DisassembleRest`, `FixOrphans`, `ApplyNames` | **reuse as-is**; they only use Ghidra's API |
| `ExtraEntries` | 16-bit version; the 32-bit game needs its own, and has plenty of pointer tables/vtables - done as `ExtraEntries32.java` (unaligned dword tables, code addresses loaded as immediates, transfer-target fixpoint) |
| `NameInterrupts` | adapt: add DPMI `INT 31h` and the Watcom runtime services |
| `MzPrep` | 16-bit only (DGROUP, entry 0x10, `DS`/`SS` context).  Reuse for LOADPATS/INSTALL after parameterizing the layout; replace with a `LePrep` for the LE exes |
| `NarrowRet` | 16-bit (functions return in `AX`, not `DX:AX`); irrelevant for 32-bit returns |
| `EmitC` | the 16-bit emitter; kept as the reference.  **Ported**: `EmitC32.java` (see "The 32-bit code emitter") |
| `mz-image.ps1` | reuse for the two 16-bit installers; the LE exes need an `le-image.ps1` |
| `oracle/cpu86.c` | an 8086/186 **16-bit** interpreter.  For this port the ISA side is `tools/recomp32/i386.c` (386, real segment bases, same `g_mem`/hooks/models); what is *reused* from `cpu86.c` is the structure and the fixture flow - see "The differential oracle for *this* port" |
| `oracle/function-diff.ps1` | the template for the port's per-function differential (record entry states, replay in both builds, diff byte for byte); it needs the `--state-dir`/`--state`/`--diff-state` modes described above |
| `oracle/function-diff.ps1` | the harness flow is reusable; the CLI and fixture format follow the new machine |
| `oracle/build-oracle.ps1`, `recomp/build.ps1`, `recomp/gen-c.ps1` | build wiring is reusable |
| `recomp/make-pack.py`, `recomp/make-icon.py` | packaging helpers; Unity has its own packaging, but `make-icon.py` is useful for the window icon |
| `recomp/patch-wide.py` | Tubular-specific (16:9/widescreen guest patches); not applicable |
| `../reference/tubular-recomp/src/recomp/vga.c` | **port to C#/Unity** â€” register-level VGA: modes 12h/13h/mode X, write modes 0â€“3 and latches, CRTC start/line-compare, palette, retrace latch |
| `../reference/tubular-recomp/src/recomp/opl.c` | **ported in part** â€” `tools/recomp32/opl.c` has the chip's machine side (latch, register file, status, timers); the synthesiser (9 channels, envelopes, waveforms, feedback) is not ported yet |
| `../reference/tubular-recomp/src/recomp/machine.c` | **port/adapt** â€” memory map, PIT/PIC, port I/O, virtual clock, input queue, interrupt delivery |
| `../reference/tubular-recomp/src/recomp/dos.c`, `bios.c` | **port/adapt** â€” INT 21h/10h/16h service table; add INT 31h (DPMI) and Watcom runtime behaviour |
| `../reference/tubular-recomp/src/recomp/state.c` | **port/adapt** â€” machine-state fixture format and byte diff |
| `../reference/tubular-recomp/src/oracle/cpu86.c` | **read** as the structure to follow for the 386 oracle (fixtures, state diff, `host_poll` placement); the interpreter itself is this port's `i386.c` |
| `../reference/tubular-recomp/src/recomp/{overlay,shield,lives,cheat,wide,settings,music}.c`, `frontend_win.c` | Tubular-specific enhancements/front end; read for patterns only |
| `../reference/tubular-recomp/docs/status.md`, `oracle.md` | **read first** â€” the debugging methodology and the pitfalls that cost days |

## First steps for the new pipeline

1. **`ghidra/le-image.ps1`** â€” scan for `LE\0\0`, parse the header/object table/page map,
   apply the fixups and write a flat image plus a layout file (object bases, entry, stack,
   code/data page ranges).  Done; the page area is found by testing the fixup records
   against the file and confirmed with `verify-image.ps1` against a memory dump.
2. **`ghidra/scripts/LePrep.java`** â€” one memory block per object at its base,
   `x86:LE:32:default`, flat code/data model, the entry function at `0x63978`, the stack
   at `0x7A6A0`.  Import with `BinaryLoader` (Ghidra 12.2 has **no LE loader**).  Done.
3. Run the generic scripts (`DecompileAll`, `DumpListing`, `ExportModel`, `ProgramStats`,
   `Survey32`, `PcodeSurvey32`) and inspect for x87 instructions and jump tables before
   touching `EmitC`.  Done - see "The 32-bit code emitter" above for the numbers.
4. **Port `EmitC` to 32-bit** (or write an `EmitCSharp`): flat addresses, no
   `segment` operator, Watcom argument registers, 32-bit `CALL`/`RET` stack
   adjustment, `INT 31h`, and x87.  Keep the old emitter next to it as the reference.
   Done: `ghidra/scripts/EmitC32.java` emits the whole program, `tools/recomp32` builds it
   and it runs until it reaches a service or a body that is not covered yet.
5. **Cover the code that is outside every function** (108 KB in 652 runs, reached through
   pointer tables and code addresses loaded as immediates): run
   `scripts/ExtraEntries32.java`, then analyse again.  Done - 27.9 KB in 754 fragments
   remain (pads and data between functions); the startup no longer stops at `bad_call`.
6. **Model the services**: `dos_int` for `INT 21h` (DOS), `INT 31h` (DPMI - the startup
   already asks 0500h for its transfer buffer and 0501h twice for heap blocks),
   `INT 16h` (keyboard), `INT 10h` (BIOS video), `INT 33h` (mouse), `INT 2Fh`/`INT 4Bh`,
   `INT 67h` and `call_far` (the real-mode callbacks).  In progress: DOS file I/O on
   selector-resolved pointers, the descriptor table, DPMI blocks and the console handles
   are in; the run now stops at the first `CALLF` into a loaded driver.
7. **Port the machine to Unity C#**: VGA/VESA, OPL2, PIT/PIC, DOS/BIOS/DPMI services,
   and the fixture/state-diff harness.  Keep a headless path (a console or EditMode
   tests) so state parity can be checked without the editor.
8. Keep the old discipline: state parity first (`--mem-hash`, `--dump-mem`,
   watchpoints), screenshots only for orientation.  The harness is in and documented
   above ("The state-parity harness").
9. **The port's differential oracle**: promote `tools\recomp32\i386.c` to run the whole
   program on the shared machine, complete its instruction set, and add per-function
   state record/replay (`function-diff.ps1`'s flow).  This is what turns "the state looks
   wrong" into "function X's first differing byte is Y" without a DOSBox in the loop - see
   "The differential oracle for *this* port".  Planned; steps 1-4 and their acceptance
   tests are in that section.

**Status**: steps 1-5 are done.  `le-image.ps1` builds the image (page area
located through the fixup records, fixups applied, run-time object bases),
`verify-image.ps1` shows it is byte-identical to a running program apart from relocated
slots and the program's own writes, `LePrep.java`/`LeClean.java` set the program up and
drop scanner output outside the code blocks, and `run-ghidra-32bit.ps1` runs all three
Ghidra passes in one command.  On `SLIPSTRM.EXE` the analysis reaches **92.6 % code
coverage (354 KB), 1,639 functions, 1,574 decompiled, 216 strings, 2,054 data symbols**;
the entry is a thunk to the Watcom startup at `0x639F0`, which decompiles to recognisable
`_cstart` code (INT 21h/31h, command-line parsing, calls into the runtime).

Step 4 (`EmitC` 32-bit) and step 5 (the pointer-table code) are done: `EmitC32.java`
translates 2,527 functions into 14 C files (692 093 p-code ops, no unsupported ops),
`tools\recomp32\build32.ps1` compiles and links them with MSVC x86 in under 30 s without
warnings, and `build32\slipstrm32.exe` boots the flat image and runs the Watcom startup
through its DOS/DPMI initialisation, reads `CONFIG.INI`, loads the SOS sound drivers out of
`HMIDRV.386`/`HMIMDRV.386` into DPMI blocks, initialises them against a modelled Sound
Blaster 16, derives its resource path from the DOS environment block and opens
`SLIPSTRM.RES`.  Step 6 (the services and the machine) is what stands between that and a
picture.

## Pitfalls carried over from the 16-bit project

These are the ones that cost the most time there; they apply unchanged to a 32-bit
emitter:

* **A cast binds tighter than a binary operator.**  Parenthesise an expression that has
  to be computed before truncating (`SUBPIECE`, `INT_SRIGHT`, `INT_CARRY`).
* **AF is not implemented by Ghidra's `ia.sinc`.**  Compute it from `a ^ b ^ result`
  (bit 4) ahead of the arithmetic if the game uses `AAA`/`AAS`/`DAA`/`DAS`.
* **The guest stack must stay balanced.**  Ghidra's `CALL` p-code pushes the return
  address; emit the matching `RET` stack adjustment before the C `return`.
* **Function bodies can be cut short or overlap.**  A body that ends without a
  control-flow instruction, an entry in the middle of another body, or a pad byte in
  front of a function means the analysis is wrong; use the `force` entries.
* **Loop heads must poll.**  A branch that jumps back *or to itself* is where the guest
  expects time to pass; call `host_poll()` there or timers never fire.
* **Unique varnodes are storage**: one C variable per offset at the widest size,
  narrower reads cast it.
* **Bodies that run off their end continue in the next function** â€” call the successor
  instead of returning.
* **A call target that is not a function entry goes through `call_near()`**, never a
  direct call.
* When the runtime prints `entry X is not an instruction of fn_Y` or `bad call to X`,
  the analysis is missing an entry point â€” extend the entry list.

### A second executable on the same machine (`PLAYGDV.EXE`, the `.GDV` player)

`SLIP.BAT` runs three programs, and the cutscenes come from a second LE module: `PLAYGDV.EXE`
(335 936 bytes, 4 objects, 23 pages, entry `0x1405C`, stack top `0x55A00`).  Nothing in
`SLIPSTRM.EXE` reads a `.GDV`.  The same pipeline builds it and the same harness runs it:

```powershell
# the flat image + the layout (the same le-image.ps1 that builds slipstrm.img)
powershell -ExecutionPolicy Bypass -File tools\ghidra\le-image.ps1 -Exe res\game\PLAYGDV.EXE -OutDir re\import
# Ghidra (decompiled C in re\decomp_all\playgdv, listing in re\disasm\playgdv.asm)
powershell -ExecutionPolicy Bypass -File tools\ghidra\run-ghidra-32bit.ps1 -Target playgdv

cd build32
$env:SLIP_RES='..\res\game'
$env:SLIP_ENTRY='0x1405C'                 # from playgdv.layout.txt
$env:SLIP_ESP='0x55A00'
$env:SLIP_EXE_PATH='C:\SLIP5000\PLAYGDV.EXE'
$env:SLIP_CMDLINE=' INTRO.GDV'
.\slipstrm32.exe ..\re\import\playgdv.img --oracle --polls 5000000
```

`SLIP_ENTRY` naming an address other than the translated program's entry switches the interpreter to
**foreign-image mode** (`i386_run_foreign`): no body table, no entry tracking, and guest time advancing
at every *backward branch* instead of at the emitter's poll sites (an image with no poll sites would
otherwise never tick, and a program that reads the DOS clock in a loop would spin forever).  SLIPSTRM
is untouched: its runs still poll only where `g_poll_sites` says, which is why the oracle/translation
hashes are identical with and without this change (measured: `--polls 12000000 --mem-hash 4000000`,
`ram=d87f79cf101496f7 all=3ea330706509fde6` on both).

Three machine-model gaps surfaced while running it, all fixed in the models rather than worked around:

* **`0F 01` / `0F 06` / `0F 20` / `0F 22` and `9B`** - the Watcom x87 start-up reads the MSW
  (`SMSW`), asks for the IDT (`SIDT`) and rewrites CR0; the interpreter now has a carried CR0
  (`ET|PE`, MP/EM clear because the x87 helpers do the arithmetic), `SGDT`/`SIDT` answering base 0 /
  limit 0 (this machine has no descriptor tables - interrupts are services), `LGDT`/`LIDT` as no-ops,
  `LMSW`, `CLTS`, `MOV r32,CRn` / `MOV CRn,r32` and `FWAIT`.
* **The DOS clock** - `INT 21h AH=2Ch` was frozen at 00:00:00.00, so the player's frame pacing
  (`0x1A16A`: poll `AH=2Ch` until the hundredths change) spun forever.  It now reports the harness's
  virtual clock (1 us per poll, the same base `vga_tick`/`pit_tick` use).
* **The DPMI answers** - the host probe at `0x15452` asks `INT 2Fh AX=1686h` and, if that says "no
  host", takes its no-DPMI path.  `1686h` now answers `AX=0` (a host is here) and `INT 31h AX=0400h`
  returns DPMI 0.90 (`AX=0x005A`, `CL`=3 = 80386), because the machine *does* answer `INT 31h`.
* **A VESA BIOS** - `FUN_00010810` asks `INT 10h AX=4F03h` "which mode is set?" and refuses the
  cutscene unless the answer is the mode it wants, so the machine needs a VBE it can ask.  `vga.c`
  now answers `4F00h..4F09h` as VBE 1.2 with **one** mode - 13h, 320x200x8, window A at `0xA0000`,
  64 KB granularity - because mode 13h is the video hardware this model has; a BIOS that claimed a
  mode whose framebuffer does not exist would send the guest into memory that is not there.  The
  controller/mode information blocks are filled at `ES:DI`; the OEM string and the mode list are
  materialised in the video ROM window (`0xC000:0x1000`) on the first `4F00h`, so a program that
  never asks a VESA question (SLIPSTRM) sees the bytes it always saw.
* **The x87 transcendentals** - the player's timer set-up takes a logarithm, so `FUN_00012438`'s
  `FLDLG2`/`FLD1`/`FLDLN2` + `FYL2X` needs `FYL2X`; it also needed `DD /7` (FNSTSW m16, the encoding
  Watcom emits as `9B DD 7D F0`) for its `FSTSW + SAHF` comparison.  `F2XM1`, `FPATAN`, `FSIN`,
  `FCOS`, `FPTAN`, `FSINCOS`, `FPREM`/`FPREM1` and `FYL2XP1` are in the same switch, all through
  the shared `fpu_*` helpers in `runtime32.c` so the interpreter and any translated copy compute the
  same bits.

`SLIP_VGA_MODE=0x13` starts a run in a display other than the BIOS default.  It exists because
`PLAYGDV` is the *second* program of `SLIP.BAT` and does not set a mode itself: it checks that the
mode it needs is up and refuses otherwise, since on the original machine `logo.exe` has just left
mode 13h behind.

What the player does today, and where it stops, is recorded in
[docs/formats/gdv.md](../docs/formats/gdv.md): it opens and reads `INTRO.GDV`, reads `CONFIG.INI`,
loads the HMI sound driver, reaches its frame loop and reads every frame's audio and compressed
video into its ring buffer - but the decode itself runs in the sound driver's block callback, and
the SB16 model does not complete DMA transfers yet, so no frame is decoded.  That, and the codec
that was recovered from the now-reachable second code object, is the state of the work.


### Step 3: the race scene and its captures (2026-12-08)

The Unity side's first race (docs/unity-plan.md, Step 3) needs a race to look at before the vehicle
update is transcribed, so the captures are made from the translation and the scene replays them.  Two
scripts, both in `build32\` (git-ignored, they read the user's copy):

```powershell
build32\capture-practice.ps1            # Practice on Arizona, no input: the spawn state
build32\capture-practice-drive.ps1      # ... flown by the harness's closed-loop driver
```

They run the documented menu script - the credits/menu `Enter`s, One Player, **Practice at (60,38)**,
the blue vehicle, Accept, **Arizona** (Choose Track row 1, which returns track 6, the data's `CAN`),
Start Race - with `SLIP_POKE=3200000:50254:2:1,3200000:5440e:2:1` (the in-game autopilot flag and the
lap count) and write `practice-arizona*.simrec` + `.tape` at the `0x10000`-poll cadence.

The driven run also sets `SLIP_AUTO_SLOTS` to the `.TRD` walk from the spawn slot
(`1eb2,087a,0858,...`, produced by `tools\formats\track-read.ps1 -Track CAN -Route`), `SLIP_AUTO_AT` to
just after the race load and `SLIP_AUTO_LOG=1`.  Measured (100 663 296 polls): 1 535 records, the craft
leaves the spawn `0x1EB2`, passes slots `0x0AA0`, `0x1234`, `0x19C8`, the lap counter reaches **1**, and
the driver record carries engine 2.0 / control 1.0 damage from contacts.  Every record is the state the
translation held; the tape is the input it was given.

`dotnet run --project tools\simtests` pins what the scene and the simulation rely on: the CAN finish
pair (`0x087A`/`0x1EB2`), the containment bounds, the spawn record (`slot 0x1EB2`, handle `0xAE`,
vehicle 7, cash 750, index 1), the lap transition and the backwards flag, the countdown's 72-frame
second, the damage clamp, the state round trip through the contract, and the trace's own first driven
record.
