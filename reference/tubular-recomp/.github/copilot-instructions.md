# Start here

- `README.md` – what the project is, repository layout, quick start.
- `docs/status.md` – phase plan, verified state, known blockers, next steps.
- `tools/README.md` – the Ghidra pipeline and the recompilation runtime in detail.
- `docs/annotations.csv` – function names recovered from evidence.
- `docs/enhancements.md` – everything the port adds beyond the original game.

# How to debug (non-negotiable)

A bug is **always** a difference between the original program and our implementation, so
find that difference and close it.  Do not look for the symptom, look for the divergence.

* **Ground truth is the oracle** (`build\partN-oracle.exe`, the original bytes on the same
  runtime) and **machine state**: guest RAM, the VGA planes and the video registers.  A
  difference is a byte at an address.
* **Screenshots are only a quick orientation** ("this looks like the level intro, not the
  menu").  They are never validation: the picture depends on the palette, the CRTC start
  address, the line compare split and the retrace latch, so "it looks right" proves
  nothing and "it looks wrong" does not say where.  Never tune a model or a translation
  until a rendered frame matches, and never conclude anything from an image alone.
* The method that works, in order:
  1. `--mem-hash` on both builds over the same run, diff the logs: the first differing
     line is the first frame whose state differs, and nothing before it can be wrong.
  2. `--dump-mem 0:0x120000:FILE` at that frame on both sides and diff: the differing
     bytes name the variable.
  3. `GUEST_WATCH=` / `GUEST_WATCH_READ=` on that range (the write is usually attributed
     to the frame *before* the one whose hash differs): they name the function, the
     instruction and the values it consumed or wrote.
  4. Compare the generated C for that function (`build/recompiled/<target>/recomp.c`)
     with the original bytes (`re/disasm/<target>.asm`) and/or the decompiled C
     (`re/decomp_all/<target>`).  The gap is usually one expression: a cast that binds
     tighter than the operator, a missing flag, a sign, a width, a truncated function
     body.  Fix the emitter (or the entry list), regenerate, re-run the diff.
* Play the game or watch the window **after** the state parity is clean, and only to
  check something the state cannot show (presentation, input feel).  If a glitch shows up
  while playing, go back to step 1 - do not start editing models from the picture.

Work only from `assets/install`; `re/disasm`, `re/import`, `re/ghidra` and `build`
are generated (rebuild with `tools\ghidra\run-ghidra.ps1 -Target all`).

Build/run the game with `tools\recomp\build.ps1` (writes `build\part1.exe`,
`build\part2.exe` and the windowed `build\tubular.exe`); no manual clang command lines
are needed.

# Toolchain (verified paths — don't re-probe)

- **Ghidra 12.2** `H:\Meine Programme\Ghidra\ghidraRun.bat` (headless: `support\analyzeHeadless.bat`); needs JDK 25+.
- **JDK 27** `H:\Meine Programme\JDK27` — `JAVA_HOME` set machine-wide; Ghidra import verified.
- **JRE 8** `C:\Program Files\Java\jre1.8.0_513` — legacy, too old for Ghidra.
- **DOSBox-X** `H:\Spiele\DosBox\DosBox-X\dosbox-x.exe`
- **MSYS2 clang64** `H:\Meine Pgoramme\MSYS2\clang64\bin` — clang/lld/ninja/cmake/gdb/python 3.14. The spelling "Pgoramme" is correct.
- **ripgrep** `H:\Meine Programme\ripgrep\rg.exe`
- **git** `H:\Meine Programme\GIT\cmd\git.exe`

Gotchas: `python` on PATH is a dead Store stub (use the MSYS2 one); no nasm/yasm/make/gcc (use clang or `llvm-mc` + ninja); if Java suddenly breaks, the Oracle Java 8 updater deleted the JDK.
