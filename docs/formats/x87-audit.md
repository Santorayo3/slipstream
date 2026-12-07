# x87 audit — is the simulation integer-only?

**Answer: yes.**  The only x87 arithmetic on the gameplay path is the control-word setup and
the two integer square-root helpers, and both are reproduced with integer code in C#.  No 80-bit
floating point has to be emulated by the rewrite.  This document is the evidence: every x87
opcode in the program, where it lives, and whether it can execute.

It replaces an earlier count of "27 x87 mnemonics in 10 bodies" taken from a partial
disassembly export.  That export predates two analysis fixes, and it also predates the
emitter's hole filler, so it both *missed* sites (data regions that are now decoded) and
*invented* one (`0x4e007`, which is the middle of a `CALL` in the current image).  The list
below is taken from the translation itself and cross-checked against the current Ghidra model.

## How the list was produced

1. the emitted C is the authoritative instruction set: every x87 instruction becomes a
   `fpu_*` helper call (or, for the control-word instructions, a write to the x87 control word
   in the register file), and every instruction has a `L_%08x` label:

   ```
   rg -o "fpu_[a-z0-9_]+" re\recomp32\slipstrm_p0*.c      # 43 sites
   rg "0x212a0" re\recomp32\slipstrm_p0*.c                 # FNINIT/FSTCW/FLDCW: 3 sites
   ```

2. each site's address is decoded in the current Ghidra project with
   [ProbeAddr.java](../../tools/ghidra/scripts/ProbeAddr.java) (`-postScript ProbeAddr.java 0x23433 ...`);
   the answer is "instruction or not" — 11 of the 28 non-math sites are **not instructions**
   in the model at all, they exist only because the emitter's `fillCodeHoles()` linear-swept an
   undefined data range;
3. each site's bytes are read from the flat image (`re/import/slipstrm.img`) and decoded, so
   even the hole-filled ones are reported by their x87 opcode;
4. every body is looked up in the ten coverage runs (`build32\es_*.txt`, plan step 5) to say
   whether anything ever entered it.

**Total: 46 x87 opcode sites — 18 in real math code, 28 in data/decode artifacts.  No artifact
body is entered in any of the ten runs.**

## The real code: 18 sites in 3 bodies

All three bodies are entered by the boot/menu runs.

### `FUN_00021255` — the control-word setup (3)

| address | bytes | instruction | note |
|---|---|---|---|
| `0x2126b` | `db e3` | `FNINIT` | loads the default control word `0x37F` |
| `0x2126d` | `9b d9 3d a0 12 02 00` | `FSTCW word [0x212a0]` | stores it |
| `0x2128d` | `d9 2d a0 12 02 00` | `FLDCW word [0x212a0]` | reloads the modified word |

The word between the two is ORed with `0x0C00`, ANDed with `0xFCFF`, ORed with `0x0300` and
stored back, so the loaded control word is **`0xF7F`**:

* rounding control `11` = **round toward zero** (truncate),
* precision control `10` = 64-bit significand,
* all six exception masks set.

`0x21255` is called from the startup (`FUN_000211CE`), from `FUN_000557B6` and from
`FUN_00059AE3`; the second call only repeats the setup, the third copies the capability flag
into the multiplayer packet (out of v1 scope).

### `FUN_000233BD` — floor(sqrt(u32)) (4)

| address | instruction |
|---|---|
| `0x23433` | `FILD qword [0x2344a]` |
| `0x23439` | `FSQRT` |
| `0x2343b` | `FRNDINT` |
| `0x2343d` | `FISTP qword [0x2344a]` (`FWAIT`, then `MOV EAX,[0x2344a]`, `RET`) |

The value is stored as a dword at `0x2344a` (MOV [0x2344a],EAX at `0x2342e`) and loaded as a
qword; the high dword of that scratch cell is zero on the first call and is overwritten with the
result by `FISTP` (a small non-negative integer), so it stays zero.  With `RC = truncate` the
result is `floor(sqrt(x))` — the same value as the function's integer fallback.

### `FUN_00023452` — floor(sqrt(u64)) (11)

| address | instruction |
|---|---|
| `0x234e2` | `FILD qword [0x234fc]` |
| `0x234e8` | `FSQRT` |
| `0x234ea` | `FRNDINT` |
| `0x234ec` | `FISTP dword [0x234fc]` |
| `0x23504` | `FLD dword [0x23534]` — the constant `1.0f` feeding `FSCALE` |
| `0x23519` | `FILD qword [0x234fc]` |
| `0x2351f` | `FSCALE` — multiplies the halved value by 2 |
| `0x23521` | `FSQRT` |
| `0x23523` | `FRNDINT` |
| `0x23525` | `FISTP dword [0x234fc]` |
| `0x2352c` | `FFREE ST0` |

The first four are the fast path for a value whose high dword has bit 31 clear.  The
`0x23504` part is the branch for a *signed-negative* high dword: it halves the 64-bit value,
loads it (so `FILD` sees a non-negative number), `FSCALE`s it back by 2 and takes the root.
That part is **not entered in any measured run** (`fn_00023504` is absent from all ten coverage
lists), i.e. the game has never called `FUN_00023452` with such an argument in the corpus.

Both helpers are selected by `[0x21190]`: `FUN_000233BD` starts with
`CMP dword [0x21190],0 / JNZ 0x2342e`, and the integer fallback follows.

## The 28 artifact sites

None of these is executed by any run; 11 are not instructions in the current model (marked
★), the other 17 are decoded only because a body's address set spans a data region.

| address | bytes | decode | body | entered? |
|---|---|---|---|---|
| `0x3d7c0` | `d8 03` | `FADD dword [EBX]` ★ | `fn_0003d7bc` | no |
| `0x41abe` | `dc 19` | `FCOMP qword [ECX]` | `fn_000419b1` | no |
| `0x4370d` | `d8 00` | `FADD dword [EAX]` | `fn_00043708` | no |
| `0x469ca` | `da 00` | `FIADD dword [EAX]` ★ | `fn_000469be` | no |
| `0x475be` | `de 00` | `FIADD word [EAX]` ★ | `fn_000475b9` | no |
| `0x49664` | `d8 d6` | `FCOM ST6` ★ | `fn_000495f4` | no |
| `0x4c414` | `dc 00` | `FADD qword [EAX]` | `fn_0004c3fd` | no |
| `0x4e3cc` | `d9 00` | `FLD dword [EAX]` | `fn_0004e3b2` | no |
| `0x4e3e4` | `db 00` | `FILD dword [EAX]` | `fn_0004e3b2` | no |
| `0x4ff14` | `dc 37` | `FDIV qword [EDI]` | `fn_0004ff0d` | no |
| `0x50064` | `dc 37` | `FDIV qword [EDI]` | `fn_0005005e` | no |
| `0x503fd` | `da 01` | `FIADD dword [ECX]` | `fn_000503cd` | no |
| `0x54016` | `dc 00` | `FADD qword [EAX]` | `fn_00054012` | no |
| `0x54028` | `dc 00` | `FADD qword [EAX]` | `fn_00054012` | no |
| `0x54f84` | `dc 17` | `FCOM qword [EDI]` | `fn_00054f75` | no |
| `0x54fa1` | `dd c3` | `FFREE ST3` | `fn_00054f75` | no |
| `0x54fa5` | `d8 08` | `FMUL dword [EAX]` | `fn_00054f75` | no |
| `0x54faf` | `df f6` | `FCOMIP ST0,ST6` ★ | `fn_00054fae` | no |
| `0x54fd5` | `d8 08` | `FMUL dword [EAX]` | `fn_00054fd4` | no |
| `0x54fdf` | `df 08` | `FIMUL word [EAX]` ★ | `fn_00054fde` | no |
| `0x55075` | `df 15 00 03 02 00` | `FIST word [0x300]` ★ | `fn_00055066` | no |
| `0x550e4` | `de 5d 3b` | `FISTP word [EBP+0x3b]` ★ | `fn_000550cb` | no |
| `0x55261` | `da 5f 00` | `FISTP dword [EDI]` ★ | `fn_00055257` | no |
| `0x552b0` | `da 83 41 00 …` | `FIADD dword [EBX+disp32]` ★ | `fn_000552a7` | no |
| `0x55331` | `d8 13` | `FCOM dword [EBX]` ★ | `fn_0005532b` | no |
| `0x592c7` | `db 00` | `FILD dword [EAX]` | `fn_000592a2` | no |
| `0x5bdec` | `da 07` | `FIADD dword [EDI]` | `fn_0005bd42` | no |
| `0x6f23b` | `d8 2e` | `FSUBR dword [ESI]` | `fn_0006f000` | no |

The pattern is the same everywhere: a data block (a run of 16-bit words, a table of offsets, a
string, a jump-table body) happens to contain bytes that decode as x87 when a linear sweep
walks them.  `0x4e3cc`, for instance, is inside the 16-bit table at `0x4e3a8` that
`FUN_0004dffd` reads with `MOVZX ECX,[ESI-2]`; `0x592c7` sits in the string/`HED` data after
`FUN_000586f2`'s `RET`.

## Why the port does not need an 80-bit emulation

* The trig is **table-based**; the tables and their integer wrappers are
  [constants.md](constants.md) §1–2 and are ported as integers.
* The two square roots are the only real arithmetic.  The x87 path uses **truncate**
  (`0xF7F`), the integer fallback floors, and for the non-negative arguments the game uses they
  are the same value; the port implements floor (`IntegerMath.Sqrt32/Sqrt64`).
* The machine model takes the **integer fallback**.  `FUN_00020a87` reads the BIOS equipment
  word (`INT 11h`, `AND AX,2`, `SHR AX,1`, `MOV [0x20a84],AX` at `0x20b1b`, DOS 5.00 so the
  detection path is taken), and this machine reports **no maths coprocessor**: measured
  `[0x20a84] = 0` at exit.  `FUN_00020bf3` (`CMP word [0x20a84],0`) therefore leaves the flags
  that make `FUN_00021255` return before its `FNINIT` block, so `[0x21190] = 0` and **not one
  of the 18 real x87 instructions executes** in the corpus — measured: `SLIP_COUNT` sees
  `0x21255`/`0x20bf3`/`0x20a87` once each, `[0x21190] = 0` at exit, and nothing ever writes the
  control-word scratch `[0x212a0]`.
  On 1995 hardware the same test would succeed and the x87 path would run; the two paths agree
  for every value the game passes to them, so the *state* does not depend on which is taken.
* If that model choice is ever changed (bit 1 of the equipment word set), the x87 branch becomes
  live and needs a fresh parity run.  Both implementations already carry the instructions (the
  emitted `fpu_*` helpers and `i386.c`), and the `all=` hash includes the x87 register stack, so
  the run would say immediately whether they agree - but that branch has **never been executed**
  in any run so far, and this audit does not claim otherwise.

## Result

* the program's *real* x87 content is 18 instructions in three bodies: a control-word probe and
  two truncating integer square roots;
* no floating-point 3D maths, no 80-bit constants in the simulation;
* the simulation is declared **integer-only**, and the C# port carries no `float`/`double` code
  on the gameplay path (the trig tables are `ushort`, the wrappers are `int`, the sqrt is
  integer).
