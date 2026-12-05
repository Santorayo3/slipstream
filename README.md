# Slipstream 5000 — Unity recompilation

A from-scratch recompilation of the MS-DOS game *Slipstream 5000* (The Software
Refinery / Gremlin Interactive, 1995) into Unity.

## Layout

| path | contents |
|------|----------|
| `Slipstream 5000/` | the Unity project (6000.3.23f1) |
| `res/game/` | the GOG release (git-ignored): `SLIPSTRM.EXE`, `PLAYGDV.EXE`, `LOGO.EXE`, `*.RES`, `*.GDV`, … |
| `tools/` | the Ghidra pipeline, the 32-bit code emitter and the headless runtime harness — see [tools/README.md](tools/README.md) |
| `reference/tubular-recomp/` | frozen copy of the 16-bit Tubular Worlds project (MIT) the toolchain came from: its C runtime, oracle and docs — see [reference/README.md](reference/README.md) |

## Status

The analysis, the code emitter and the code-recovery pass are done.
`tools/ghidra/le-image.ps1` builds the flat LE image (verified byte-for-byte against a
memory dump of the running game), `tools/ghidra/run-ghidra-32bit.ps1` decompiles it and
`tools/ghidra/scripts/ExtraEntries32.java` recovers the 1,002 functions that are only
reachable through pointer tables (2,527 functions, 43.5 KB of instructions left outside
any function), and `tools/ghidra/scripts/EmitC32.java` translates the whole program from
p-code to C.  That C compiles and links with the MSVC x86 toolchain
(`tools/recomp32/build32.ps1`, under 30 s, no warnings) and `build32\slipstrm32.exe` boots
the flat image and runs the Watcom startup through its DOS/DPMI initialisation, reads
`CONFIG.INI`, loads the SOS sound drivers out of `HMIDRV.386`/`HMIMDRV.386` into DPMI blocks
- and runs them, in a 386 interpreter with real segment bases, against a modelled Sound
Blaster 16 (`tools/recomp32/i386.c`, `sb16.c`) and the YM3812 at 0x388/0x389 (`opl.c`).  It
then derives its resource path from the DOS environment block, opens `SLIPSTRM.RES` and
`SLIPCD.RES` - the 0x10BA4-byte entry directory now reads completely, which is what the
short-read test at `0x1EF4C` was exiting 1 over - parses their entry directories, loads the
AdLib patch banks, and then enters its **frame loop**: it waits for the VGA's vertical retrace
at port 0x3DA (`tools/recomp32/vga.c` answers that status register on a raster driven by the
poll clock), sets **mode 13h**, programs the DAC, delays against the 8253 counter
(`tools/recomp32/pit.c`, 65 536 reads a run) and draws into the framebuffer - 40 M polls and
29 855 function entries with the state changing every hash, where the same build used to fault
in the Watcom heap allocator.  The bytes it leaves at 0xA0000..0xA7CFF decode through the DAC
it wrote into the publisher's logo (orientation only; the state is the evidence).

Getting there closed five divergences, all named by machine state and two of them found by
running the same bytes twice - the translation in one run, the 386 interpreter in another
(`SLIP_RUN_AT`) and aligning the two instruction traces address by address: the DOS transfer
count, the p-code-internal branch targets of `BSR`, bodies shorter than their own address sets
(`fillCodeHoles`), jump chains that nested one C frame per transfer (a tail transfer now), and
bodies emitted in address order rather than from their entry (`splitRanges`).  Both
configurations are reproducible byte for byte.

What is left is the machine: the DMA/PIC interrupt path the drivers use, then
VGA/VESA, PIT/PIC and `INT 16h`/`33h` input, and the Unity front end.  The state-parity
harness (`--mem-hash`, `--dump-mem`, `GUEST_WATCH`) is in `tools/recomp32/runtime32.c`.

[tools/README.md](tools/README.md) has the verified facts about the executables
(DOS/4GW LE, Watcom C/C++32, x87, DPMI, VESA), the reuse matrix for every copied piece,
the emitter's design and the survey it is based on.

## Legal

*Slipstream 5000* is © The Software Refinery Ltd / Gremlin Interactive.  The game data in
`res/game/` is not part of this repository.  The copied tooling and reference code are
MIT-licensed; see [reference/tubular-recomp/LICENSE](reference/tubular-recomp/LICENSE).
