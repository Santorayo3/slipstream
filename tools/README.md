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
| `ghidra/run-ghidra-16bit.ps1` | the old 16-bit runner — the template for the new one |
| `ghidra/entries/example-part2.txt` | example of the extra-entry-point list format |
| `oracle/*.ps1` | differential-oracle harness (per-function replay, poll sites, build) |
| `recomp/*.ps1`, `recomp/*.py` | code-emission/build/package helpers |

## Reuse matrix

| piece | verdict |
|-------|---------|
| `DecompileAll`, `DumpListing`, `ExportModel`, `ProgramStats`, `PcodeStats`, `Evidence`, `SanitizeSymbols`, `DumpPcode`, `DumpRegs`, `DumpOptions`, `DisassembleRest`, `FixOrphans`, `ApplyNames` | **reuse as-is**; they only use Ghidra's API |
| `ExtraEntries` | **reuse**; the 32-bit game has plenty of pointer tables/vtables |
| `NameInterrupts` | adapt: add DPMI `INT 31h` and the Watcom runtime services |
| `MzPrep` | 16-bit only (DGROUP, entry 0x10, `DS`/`SS` context).  Reuse for LOADPATS/INSTALL after parameterizing the layout; replace with a `LePrep` for the LE exes |
| `NarrowRet` | 16-bit (functions return in `AX`, not `DX:AX`); irrelevant for 32-bit returns |
| `EmitC` | the **mapping table is the valuable part** (p-code → C, stack balance, loop-head `host_poll()`, flags, `AF`, unique varnodes).  Needs a 32-bit variant: flat addressing, Watcom argument registers, x87, `INT 31h` |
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
3. Run the generic scripts (`DecompileAll`, `DumpListing`, `ExportModel`, `ProgramStats`)
   and inspect for x87 instructions and jump tables before touching `EmitC`.
4. **Port `EmitC` to 32-bit** (or write an `EmitCSharp`): flat addresses, no
   `segment` operator, Watcom argument registers, 32-bit `CALL`/`RET` stack
   adjustment, `INT 31h`, and x87.  Keep the old emitter next to it as the reference.
5. **Port the machine to Unity C#**: VGA/VESA, OPL2, PIT/PIC, DOS/BIOS/DPMI services,
   and the fixture/state-diff harness.  Keep a headless path (a console or EditMode
   tests) so state parity can be checked without the editor.
6. Keep the old discipline: state parity first (`--mem-hash`, `--dump-mem`,
   watchpoints), screenshots only for orientation.

**Status**: steps 1–3 are done and verified.  `le-image.ps1` builds the image (page area
located through the fixup records, fixups applied, run-time object bases),
`verify-image.ps1` shows it is byte-identical to a running program apart from relocated
slots and the program's own writes, `LePrep.java`/`LeClean.java` set the program up and
drop scanner output outside the code blocks, and `run-ghidra-32bit.ps1` runs all three
Ghidra passes in one command.  On `SLIPSTRM.EXE` the analysis reaches **92.6 % code
coverage (354 KB), 1,639 functions, 1,574 decompiled, 216 strings, 2,054 data symbols**;
the entry is a thunk to the Watcom startup at `0x639F0`, which decompiles to recognisable
`_cstart` code (INT 21h/31h, command-line parsing, calls into the runtime).

Step 4 (`EmitC` 32-bit) is next.  `EmitC.java` is still the 16-bit emitter.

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
