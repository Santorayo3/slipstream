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

### LE layout (SLIPSTRM.EXE)

`e_lfanew` (offset 0x3C of the MZ header) is **not usable**: `e_lfarlc` is 0x1E and the
relocation table overlaps the field.  The LE header has to be found by scanning for the
`LE\0\0` signature; it is at file offset **0x290A4** (PLAYGDV/LOGO: **0x37D4C**).

```
page size 0x1000, 105 pages (last page 0x4AB), 3 objects, entry 0x10000:0x53978
obj1  vsize 0x5D4C4  base 0x10000  flags 0x2045 (code)        94 pages
obj2  vsize 0x486    base 0x70000  flags 0x0045               1 page
obj3  vsize 0xA6A0   base 0x80000  flags 0x2043 (data/stack)  10 pages
ESP 0x80000:0xA6A0 -> linear 0x8A6A0
```

The object table's page-map index is 1-based, and page-map entry *i* (0-based) stores
page offset *i*+1.  For SLIPSTRM the pages are stored sequentially at
**`LE + 0x2000 + k*0x1000`** for 0-based page *k* (the header occupies page 0, the
tables/fixups page 1).  This was verified against two code anchors: object page 81
(file 0x7C0A4, a function body at 0x7CA1C) and object 1 page 0 (file 0x890A4, the Watcom
register-convention prologue `push eax/ebx/edx … pop edx/ebx/eax; ret` at 0x890A5).

EIP is object-relative: `0x53978` in object 1 = linear **0x63978**.  At its file offset
(0x7EA1C) the bytes are `E3 FF` = `jecxz` to itself, followed by `FF` starting the next
instruction; the Watcom startup sequence (`mov ebp,3; mov esi,…; call …`) follows at +3.
The head of the entry may be covered by an LE fixup — apply the fixups before trusting
those bytes as code.

PLAYGDV: 4 objects at bases 0x10000/0x30000/0x40000/0x50000, entry 0x10000:0x405C,
stack top 0x55A00, 23 pages.
LOGO: 4 objects at bases 0x10000/0x20000/0x30000/0x40000, entry 0x10000:0x38EC,
stack top 0x46920, 16 pages.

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

1. **`ghidra/le-image.ps1`** — scan for `LE\0\0`, parse the header/object table/page map
   (start from `le-info.ps1`), apply the fixups and write a flat image plus a layout file
   (object bases, entry, stack, code/data page ranges).  Follow the `mz-image.ps1` output
   contract so the existing scripts can read it.  The verified constants above are the
   test case.
2. **`ghidra/scripts/LePrep.java`** — create one memory block per object at its base,
   set `x86:LE:32:Default`, a flat code/data model (DS/ES/SS base 0, size 4 GB), the
   entry function at `0x63978`, the stack block at `0x8A6A0`, and mark the code/data
   pages.  Import with `BinaryLoader` (Ghidra 12.2 has **no LE loader**).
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
