# Slipstream 5000 — Unity recompilation

A from-scratch recompilation of the MS-DOS game *Slipstream 5000* (The Software
Refinery / Gremlin Interactive, 1995) into Unity.

## Layout

| path | contents |
|------|----------|
| `Slipstream 5000/` | the Unity project (6000.3.23f1) |
| `res/game/` | the GOG release (git-ignored): `SLIPSTRM.EXE`, `PLAYGDV.EXE`, `LOGO.EXE`, `*.RES`, `*.GDV`, … |
| `tools/` | the Ghidra pipeline and harness scripts, copied from the Tubular Worlds recompilation and being adapted — see [tools/README.md](tools/README.md) |
| `reference/tubular-recomp/` | frozen copy of the 16-bit Tubular Worlds project (MIT) the toolchain came from: its C runtime, oracle and docs — see [reference/README.md](reference/README.md) |

## Status

The toolchain and the machine models are not yet ported to the 32-bit protected-mode
target.  [tools/README.md](tools/README.md) has the verified facts about the
executables (DOS/4GW LE, Watcom C/C++32, x87, DPMI, VESA), the reuse matrix for every
copied piece, and the concrete adaptation plan.

## Legal

*Slipstream 5000* is © The Software Refinery Ltd / Gremlin Interactive.  The game data in
`res/game/` is not part of this repository.  The copied tooling and reference code are
MIT-licensed; see [reference/tubular-recomp/LICENSE](reference/tubular-recomp/LICENSE).
