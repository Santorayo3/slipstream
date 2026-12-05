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
(`tools/recomp32/pit.c`, 65 536 reads a run) and draws into the framebuffer - 60 M polls and
119 485 function entries **with the timer live**, the state changing every hash, where the same
build used to fault in the Watcom heap allocator and, later, walk past the top of RAM.  The
bytes it leaves at 0xA0000..0xA7CFF decode through the DAC it wrote into the publisher's logo
(orientation only; the state is the evidence).

Getting there closed five divergences, all named by machine state and two of them found by
running the same bytes twice - the translation in one run, the 386 interpreter in another
(`SLIP_RUN_AT`) and aligning the two instruction traces address by address: the DOS transfer
count, the p-code-internal branch targets of `BSR`, bodies shorter than their own address sets
(`fillCodeHoles`), jump chains that nested one C frame per transfer (a tail transfer now), and
bodies emitted in address order rather than from their entry (`splitRanges`).  Both
configurations are reproducible byte for byte.

The timer path closed two more, and they were the ones that ended every run with the tick live.
A `JMPF` whose 48-bit operand the program **patches at run time** (the SOS timer handler writes
the vector it saved into its own `JMPF 0000:00000000` and chains to it) was translated as the
constant the image holds, so the chain became a jump to zero and the handler returned without
the `IRETD` that gives the interrupt frame back - twelve bytes of guest stack per tick.  The
interrupted code's own `PUSH`/`POP` then read the leftovers, a table builder's loop counter was
clobbered and its pointer walked past the top of RAM.  The emitter now reads a far jump's
pointer from the instruction's bytes and adds the selector's base, and the machine owns the
vector-08h handler the chain ends in: the BIOS tick (`F000:FEA5`), which counts 18.2 Hz into
`0x0040:006C`, runs INT 1Ch, sends the EOI the client delegated and IRETs.  The harness checks
the invariant that named it - a delivered handler must return with the guest stack pointer it
was entered with - and 60 M polls with the tick live report **no leaks**, 1 091 chained ticks
(18.2 a second) and the guest in its frame loop, drawing.

What is left is the machine: the 8237 DMA and IRQ5 for the SB16, `INT 10h` output functions,
CRTC/planar modes and VESA, and then the Unity front end.  The state-parity harness
(`--mem-hash`, `--dump-mem`, `GUEST_WATCH`) is in `tools/recomp32/runtime32.c`.

Input is now modelled, and it is the first thing that makes the *program* move.  The program
does not read port 0x60: it copies a real-mode handler into a DOS block
(`INT 31h 0100h`) and installs it as the real-mode `INT 15h` keyboard intercept, which
consumes scan codes delivered with `AH=4F` into its own key table; the machine therefore
delivers a key the way IRQ1 does - through that hook - and puts what the hook declines into
the BIOS buffer `INT 16h` reads.  Getting there closed the interpreter's
`OR AL,AL`-executed-as-`OR DL,AL` (the ALU destination register was taken from the opcode
instead of the modrm field, so every make code took the hook's *break* path and the key
table stayed empty), a timer callback the analysis had 0x43 bytes too short (its pop
sequence never ran, so every tick left the interrupted page blit's registers clobbered), and
a direct call into a message string the analysis had decoded as instructions.

With the key path working the intro plays: one Enter shows the *Software Refinery* credits
screen (49 381 -> 563 381 function entries), and Enter, Space, Enter reaches the **main menu**
("One Player / Two Players / Saved Game / Configuration / Best Drivers"), all reproducible
byte for byte.  That last step needed one more machine correction, named by the program's own
arithmetic: it registers driver callbacks as `(CS, <linear offset>)` pairs, so the client's
code selector is flat (DOS/4GW's flat model) - our boot CS was an alias with the code object's
base of 0x10000, adding 0x10000 to every such pointer - and a far call through one of our base-0
selectors is translated as a call into the program.

The menus are then mouse-driven, so `INT 33h` is modelled with a driver that answers: the
program registers its handler as `ES:DX` = `CS:0xFED6` for a handler at linear 0x1FED6, which
is DOS/4GW's real-mode window over the code object, and the model builds that same linear
address (`dos32_mouse_handler`).  The game polls the driver 443 times a run, draws its own
cursor, and `SLIP_MOUSE`-scripted clicks reach its handler: clicking "Two Players" opens the
"Split Screen / Serial / Modem / Network" submenu, clicking "One Player" the race-type one,
i.e. the program's hit test runs on the position the model reports.  Selecting a *vehicle* is
where the next divergence is: the click is handled, and the program then executes a dash line
as code (`ADD reg,0x2D2D2D2D`, the pattern `SLIP_WATCH_VALUE` catches being drawn into the
framebuffer) before faulting in the allocator - a transfer into data on that path.

[tools/README.md](tools/README.md) has the verified facts about the executables
(DOS/4GW LE, Watcom C/C++32, x87, DPMI, VESA), the reuse matrix for every copied piece,
the emitter's design and the survey it is based on.

## Legal

*Slipstream 5000* is © The Software Refinery Ltd / Gremlin Interactive.  The game data in
`res/game/` is not part of this repository.  The copied tooling and reference code are
MIT-licensed; see [reference/tubular-recomp/LICENSE](reference/tubular-recomp/LICENSE).
