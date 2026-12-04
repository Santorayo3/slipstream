# Reference: the Tubular Worlds recompilation

This directory is a **frozen copy** of the parts of the Tubular Worlds recompilation
(MIT, see [LICENSE](tubular-recomp/LICENSE)) that are useful as a reference for the
Slipstream 5000 port.  It is not built here; it is the old, working 16-bit real-mode
pipeline.

* `tubular-recomp/README.md` — what the old project is.
* `tubular-recomp/docs/status.md` — phase plan and, more importantly, the debugging
  methodology and the bugs that took the longest to find.
* `tubular-recomp/docs/oracle.md` — how the differential oracle works (state, never
  pictures) and its invariants.
* `tubular-recomp/docs/enhancements.md` — examples of enhancements beyond the original
  game (options, widescreen, input, music).
* `tubular-recomp/tools/README.md` — the Ghidra pipeline and the runtime in detail,
  including the emitter pitfalls.
* `tubular-recomp/src/recomp/` — the 16-bit runtime: `machine.c`, `vga.c`, `opl.c`,
  `dos.c`, `bios.c`, `state.c`, … (port these to C#/Unity).
* `tubular-recomp/src/oracle/cpu86.c` — the 8086/186 interpreter used as ground truth.
* `tubular-recomp/.github/copilot-instructions.md` — the old project's working
  discipline.

The adapted, runnable starting point lives in [`../tools/`](../tools/); read
[`../tools/README.md`](../tools/README.md) for the target analysis and the adaptation
plan.
