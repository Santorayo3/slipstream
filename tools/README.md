# Slipstream 5000 — recompilation toolchain (starting point)

This tree is the toolchain of the **Tubular Worlds** recompilation
([`../reference/tubular-recomp/`](../reference/tubular-recomp/), MIT) copied into the
Slipstream 5000 project as a starting point.  That project recompiled a **16-bit
real-mode** MS-DOS game to native C; Slipstream 5000 is a **32-bit protected-mode**
Watcom/DOS/4GW game and the target front end is Unity, so the pipeline has to be
adapted.  This file records what was copied, what applies as-is, what does not, and
what the first new pieces are.

The copied code is MIT-licensed — see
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

### LE layout (SLIPSTRM.EXE) — measured, not assumed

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
| 0x80 | data pages | 0x27200 — **wrong for this file**, see below |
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
candidate offsets against the fixup records — every record names the 32-bit value it
expects at the location it patches, and only 0x247B0 makes all 17,665 of them agree.  Two
independent corroborations: the pages then end exactly at the last byte of the file, and
the first object page decodes as Watcom code (`CC EB FD 90…` then a `push ebx/ecx/ebp`
prologue).

**Fixups.** The fixup page table is 106 dwords at `LE+0x2BD` (its last entry is the record
table size, 0x241E7); the records start at `LE+0x465`, 7 or 9 bytes each.  All 17,665 are
source type 7 (OFFSET32) with an internal target: 5,521 with a 16-bit target offset,
12,144 with a 32-bit one.  The value stored in the file at a fixup location is the plain
*target offset*; the loader adds the target object's base and the module load address.
`le-image.ps1` adds the object base, i.e. it produces the program "loaded at address 0".

**Object bases at run time.** DOS/4GW does not place the objects where `e32_vbase` says.
Measured in a running program: obj1 at 0x10000 (as stored), obj2 at **0x6F000**, obj3 at
**0x70000**.  Evidence: obj2's interrupt handler (`push ax; push bx; push cx; push dx;
sti; mov al,20h; out 20h,al; …`, bytes at obj2+0x21E) is at load+0x6F21E, obj3's data
(`"Slipstream will not …"`) starts at load+0x70000, and ESP = 0x70000 + 0xA6A0 is exactly
the top of obj3 — the automatic data object sits at the next 64 KB boundary after the
code object and the small object just below it.  Pass them explicitly:
`-ObjectBase '0x10000,0x6F000,0x70000'` (the default is the header's values, which are
wrong for this file but right for PLAYGDV/LOGO as far as is known).

**Entry.** `eip` 0x53978 in obj1 → image **0x63978**, which is `EB 76` followed by
"WATCOM C/C++32 Run-Time library. Copyright…" — the Watcom startup stub that jumps over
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
3. `SELINFO cs` — CS is a *flat* selector (base `00000000`, limit `FFFFFFFF`), so linear
   addresses are what the code uses;
4. `MEMDUMPBIN cs:0 600000` writes `MEMDUMP.BIN` into the process working directory
   (`MEMDUMPBIN seg:off len` — there is no filename argument).

An earlier version of this file read the same dump as proof that the fixup tables were
"loaded as object data" at the start of the code object, i.e. that page data starts one
page after the LE header.  That came from the wrong page offset: with the pages at
0x247B0 the fixup tables are outside the image, the code object starts as Watcom code and
the comparison above is clean.  The lesson is the one this project runs on — the dump is
ground truth, an interpretation of it is not.

### What the game needs from the machine

* **x87 FPU** — the EXE contains `Maths coprocessor required.` and `floating-point
  support not loaded`; the 3D engine is floating point.  The recompiled code and the
  oracle both need x87 semantics (Ghidra emits `FLOAT_*` p-code for these instructions).
* **DPMI** — `DOS4GW Int031h function 0500h/0502h` calls (DOS memory allocation through
  INT 31h) besides the usual `INT 21h`.
* **VESA/VGA** — `VesaInstall`; assume banked/linear framebuffer modes in addition to
  mode 13h/mode X.
* **Watcom calling convention** — `__watcall` (register arguments EAX/EDX/EBX/ECX,
  return EAX/EDX, caller-saved); set this in Ghidra so the decompiler and `EmitC`
  see the right argument locations.
* Sound: AdLib/OPL2, Sound Blaster (IRQ/DMA strings), Roland — the old `opl.c` model is
  a useful starting point.

## What is here

| path | contents |
|------|----------|
| `ghidra/scripts/` | the 18 Ghidra Java scripts, copied verbatim |
| `ghidra/mz-image.ps1` | MZ load-image splitter (16-bit; works for LOADPATS/INSTALL) |
| `ghidra/le-info.ps1` | reports the LE header, object table and page map of the DOS/4GW exes (verified on all three) |
| `ghidra/le-image.ps1` | builds the flat image (objects at their run-time base, page area located and verified through the fixup records, fixups applied) plus the layout file the pre-script reads |
| `ghidra/verify-image.ps1` | compares a built image with a memory dump of the running game (relocated slots vs. run-time changes) |
| `ghidra/run-ghidra-32bit.ps1` | the whole pipeline for one LE executable in one command (image -> LePrep -> analysis -> LeClean -> DecompileAll/DumpListing/ExportModel) |
| `ghidra/scripts/LePrep.java` | pre-script for the LE image: CODE/DATA blocks, entry function, analyzer options |
| `ghidra/scripts/LeClean.java` | post-script: drops the code the aggressive scanner invents inside GAP/DATA |
| `ghidra/scripts/EmitC32.java` | the 32-bit code emitter: p-code -> C for the whole program (see below) |
| `ghidra/scripts/ExtraEntries32.java` | recovers functions that are only reachable through pointer tables or code addresses loaded as immediates |
| `ghidra/scripts/Survey32.java` | inventory of what an emitter has to handle (x87, INT, indirect, code outside functions) |
| `ghidra/scripts/PcodeSurvey32.java` | the p-code shapes: opcodes, spaces, register map, CALLOTHER and FLOAT forms |
| `ghidra/scripts/DumpInsn32.java` | complete p-code of an address range with register names (x87/INT debugging) |
| `recomp32/recomp32.h` | the machine contract the generated C is written against |
| `recomp32/runtime32.c` | headless runtime: flat ram, registers, ports, DOS/DPMI entry points, x87 helpers |
| `recomp32/build32.ps1` | compiles `re\recomp32` + `runtime32.c` into `build32\slipstrm32.exe` (MSVC x86) |
| `ghidra/run-ghidra-16bit.ps1` | the old 16-bit runner — the template for the new one |
| `ghidra/entries/example-part2.txt` | example of the extra-entry-point list format |
| `oracle/*.ps1` | differential-oracle harness (per-function replay, poll sites, build) |
| `recomp/*.ps1`, `recomp/*.py` | code-emission/build/package helpers |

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
whole program (1 639 functions, 71 323 instructions in function bodies, 355 993 p-code
ops) into C.  C rather than C# on purpose: the runtime that has to answer for these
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
| x87 | - | `ST0..ST7` are storage `g_st[]` (Ghidra expands the stack rotation into COPYs); the arithmetic goes through `fpu_*` helpers |
| AF | computed from `a ^ b ^ result` | same rule (`R8(0x204)`), 10 735 sites |
| output | one `recomp.c` | 14 parts of 192 functions plus a dispatch unit, so a 43 MB translation compiles and stays readable |

### What the analysis says the emitter must handle

`Survey32.java` and `PcodeSurvey32.java` (outputs in `re\survey`, `re\pcode32`):

* **x87 - 30 instructions in the whole listing**, 19 of them inside four function bodies
  (`FUN_00021255` 3, `FUN_000233bd` 4, `FUN_00023452` 11, `FUN_0004dffd` 1), the other 11
  in code that is not in any function.  The p-code is 3 `INT2FLOAT`, 3 `FLOAT_SQRT`,
  6 `ROUND`, 3 `TRUNC`, 2 `FLOAT2FLOAT`, one `FLOAT_ADD`, one `fscale` and one `ffree` -
  i.e. a 64-bit integer square root (`FILD qword / FSQRT / FRNDINT / FISTP`), one
  `FNINIT/FSTCW/FLDCW` probe and two compares.  **There is no floating-point 3D maths**:
  the engine is fixed point.  `"Maths coprocessor required."` is the Watcom runtime's own
  message.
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
    -scriptPath tools\ghidra\scripts -process slipstrm.img -noanalysis `
    -postScript EmitC32.java re\recomp32 slipstrm 0x63978 192

# compile + link with the MSVC x86 toolchain (the only 32-bit C compiler on this box)
powershell -ExecutionPolicy Bypass -File tools\recomp32\build32.ps1
build32\slipstrm32.exe --polls 300000
```

The translation compiles and links without warnings and runs: the machine loads the flat
image, the entry thunk jumps to the Watcom startup at `0x639F0`, and the guest then runs
**622 function entries** through its own code - DPMI heap setup, interrupt vectors,
`CONFIG.INI` and `HMIDRV.386` opened successfully - until it reaches the game's General
MIDI probe at `0x69B9F` (`MOV EAX,0x71783` = "hmidrv.386", load it with size 0x200, call
`0x6BD54`).  With no sound hardware in the model the probe fails, the loader reports error
0xF, and the game terminates itself with `exit(1)`; the harness stops exactly there
(`guest: the program terminated (INT 21h 4Ch)`, exit code 0).  Getting past that probe is
the machine's job (OPL2/MPU-401), not the translation's.

Two harness rules learned here: `INT 21h 4Ch` must end the run (a real DOS process never
returns from it, and continuing executed the bytes after the INT until the guest stack was
destroyed), and a fault reporter that reads the guest stack must not fault itself.

### What is deliberately not modelled yet

* **Sound hardware.**  The guest reaches its General MIDI probe and aborts there
  (`0x69B9F`): `port_in` answers 0xFF for everything, so every probe "sees" a device and,
  in this case, the driver load fails.  OPL2/MPU-401 models are the next machine step.
* `dos_int` reports the vector and its registers and returns: `INT 21h` (0x3000, 0x4400,
  file I/O, ...), `INT 31h` (DPMI 0500h/0501h/0502h, 0300h - the startup already depends
  on the allocator) and `INT 16h/33h/4Bh/67h` need real service models before the guest
  gets any further.
* `call_far` reports and stops (the 45 real-mode callbacks).
* x87: `fpu_t` is `long double` where the compiler has one and `double` under MSVC
  (`_MSC_VER`); `FRNDINT` uses round-to-nearest and does not consult `FLDCW` yet.  With
  one integer-square-root helper in the whole program this is noted, not worked around.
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
| `oracle/cpu86.c` | an 8086/186 **16-bit** interpreter.  Extend to 386 protected mode (or use a 386 core such as Unicorn with the same memory/port hooks) and add DPMI; the structure (memory accessors, flags, state fixtures, `host_poll`) is the model to follow |
| `oracle/function-diff.ps1` | the harness flow is reusable; the CLI and fixture format follow the new machine |
| `oracle/build-oracle.ps1`, `recomp/build.ps1`, `recomp/gen-c.ps1` | build wiring is reusable |
| `recomp/make-pack.py`, `recomp/make-icon.py` | packaging helpers; Unity has its own packaging, but `make-icon.py` is useful for the window icon |
| `recomp/patch-wide.py` | Tubular-specific (16:9/widescreen guest patches); not applicable |
| `../reference/tubular-recomp/src/recomp/vga.c` | **port to C#/Unity** — register-level VGA: modes 12h/13h/mode X, write modes 0–3 and latches, CRTC start/line-compare, palette, retrace latch |
| `../reference/tubular-recomp/src/recomp/opl.c` | **port** — OPL2 register model (9 channels, envelopes, waveforms, feedback) |
| `../reference/tubular-recomp/src/recomp/machine.c` | **port/adapt** — memory map, PIT/PIC, port I/O, virtual clock, input queue, interrupt delivery |
| `../reference/tubular-recomp/src/recomp/dos.c`, `bios.c` | **port/adapt** — INT 21h/10h/16h service table; add INT 31h (DPMI) and Watcom runtime behaviour |
| `../reference/tubular-recomp/src/recomp/state.c` | **port/adapt** — machine-state fixture format and byte diff |
| `../reference/tubular-recomp/src/oracle/cpu86.c` | **extend** to 386 protected mode (see above) |
| `../reference/tubular-recomp/src/recomp/{overlay,shield,lives,cheat,wide,settings,music}.c`, `frontend_win.c` | Tubular-specific enhancements/front end; read for patterns only |
| `../reference/tubular-recomp/docs/status.md`, `oracle.md` | **read first** — the debugging methodology and the pitfalls that cost days |

## First steps for the new pipeline

1. **`ghidra/le-image.ps1`** — scan for `LE\0\0`, parse the header/object table/page map,
   apply the fixups and write a flat image plus a layout file (object bases, entry, stack,
   code/data page ranges).  Done; the page area is found by testing the fixup records
   against the file and confirmed with `verify-image.ps1` against a memory dump.
2. **`ghidra/scripts/LePrep.java`** — one memory block per object at its base,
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
   `INT 67h` and `call_far` (the real-mode callbacks).  This is where the run stops now.
7. **Port the machine to Unity C#**: VGA/VESA, OPL2, PIT/PIC, DOS/BIOS/DPMI services,
   and the fixture/state-diff harness.  Keep a headless path (a console or EditMode
   tests) so state parity can be checked without the editor.
8. Keep the old discipline: state parity first (`--mem-hash`, `--dump-mem`,
   watchpoints), screenshots only for orientation.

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
through its DOS/DPMI initialisation until the unmodelled `INT 31h 0501h` leaves the guest
without a heap block.  Step 6 (the services and the machine) is what stands between that
and a picture.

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
* **Bodies that run off their end continue in the next function** — call the successor
  instead of returning.
* **A call target that is not a function entry goes through `call_near()`**, never a
  direct call.
* When the runtime prints `entry X is not an instruction of fn_Y` or `bad call to X`,
  the analysis is missing an entry point — extend the entry list.
