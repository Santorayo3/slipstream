# Start here

- `README.md` — what the project is and the repository layout.
- `PLAN.md` — the agreed plan for what must be true before the Unity reimplementation
  starts (seven steps with exit criteria); read it before any reimplementation work.
- `tools/README.md` — verified facts about the executables, what was copied from the
  Tubular Worlds recompilation, and the adaptation plan for the 32-bit/Unity port.
- `reference/tubular-recomp/docs/status.md` — the debugging methodology and the bugs
  that took the longest to find; this port keeps the same discipline.
- `reference/tubular-recomp/docs/oracle.md` — the differential oracle (state, never
  pictures) and its invariants.
- `Slipstream 5000/` — the Unity project (Unity 6000.3.23f1).

# How to debug (non-negotiable)

A bug is **always** a difference between the original program and our implementation, so
find that difference and close it.  Do not look for the symptom, look for the divergence.

* **Ground truth is the oracle** (the original bytes running on the same machine model)
  and **machine state**: guest memory, the video registers/framebuffer, the CPU
  registers.  A difference is a byte at an address.
* **Screenshots are only a quick orientation** ("this looks like the logo screen, not
  the menu").  They are never validation: the picture folds the palette, the mode, the
  framebuffer/banking and the retrace latch into one image, so "it looks right" proves
  nothing and "it looks wrong" does not say where.  Never tune a model or a translation
  until a rendered frame matches, and never conclude anything from an image alone.
* The method that works, in order:
  1. hash the machine state once per frame on both builds over the same run and diff
     the logs: the first differing line is the first frame whose state differs, and
     nothing before it can be wrong;
  2. dump guest memory at that frame on both sides and diff: the differing bytes name
     the variable;
  3. watch reads/writes on that range: they name the function, the instruction and the
     values it consumed or produced (the write usually shows up under the previous
     frame, because the frame counter ticks after the polling interrupt);
  4. compare the generated code of that function with the original bytes and the
     decompiled C.  The gap is usually one expression: a cast that binds tighter than
     the operator, a missing flag, a sign, a width, an untranslated x87 op, a truncated
     function body.  Fix the emitter (or the entry list), regenerate, re-run the diff.
* Play the game or watch the window **after** the state parity is clean, and only to
  check something the state cannot show (presentation, input feel).  If a glitch shows
  up while playing, go back to step 1 — do not start editing models from the picture.

`res/game` is the read-only input.  The 32-bit pipeline is still being built; the
starting point and the verified layout facts (DOS/4GW LE, object bases, entry points,
x87, DPMI, VESA) are in `tools/README.md`.  Do not invent a `re/` or `build/` layout
before `tools/README.md` describes it.

# Toolchain (verified paths — don't re-probe)

- **Ghidra 12.2** `H:\Meine Programme\Ghidra\ghidraRun.bat` (headless: `support\analyzeHeadless.bat`); needs JDK 25+.
- **JDK 27** `H:\Meine Programme\JDK27` — `JAVA_HOME` set machine-wide; Ghidra import verified.
- **JRE 8** `C:\Program Files\Java\jre1.8.0_513` — legacy, too old for Ghidra.
- **DOSBox-X** `H:\Spiele\DosBox\DosBox-X\dosbox-x.exe`
- **ripgrep** `H:\Meine Programme\ripgrep\rg.exe`
- **git** `H:\Meine Programme\GIT\cmd\git.exe`
- **Unity CLI** `C:\Users\TIM\AppData\Local\Unity\bin\unity.exe` (`unity` on PATH, v1.1.0; 1.3.0 is available — run `unity self-update` when the user approves).
- **Unity 6000.3.23f1** — the project in `Slipstream 5000/` (`com.unity.pipeline` 1.0.1 is already in `Packages/manifest.json`).

Gotchas: if Java suddenly breaks, the Oracle Java 8 updater deleted the JDK.  Ghidra 12.2 has **no LE loader** — the LE images need the `le-image.ps1` + `LePrep.java` pair described in `tools/README.md`.

# Unity Editor (CLI + Pipeline)

The `unity` CLI drives a running Editor through the project's **Unity Pipeline package**
(`com.unity.pipeline`, already in `Packages/manifest.json`).  Use it instead of
hand-editing scene or asset files.  In another project, `unity auth login` then
`unity pipeline install` adds it; `unity pipeline editors` shows "Pipeline: Installed".

```powershell
$proj = "E:\Meine Programme\Unity\Projects\slipstream\Slipstream 5000"
unity open $proj --until-ready                       # open the Editor and wait for it
unity status --until-ready --project-path $proj      # or check a running Editor ("ready")
unity command --project-path $proj                   # list what the Editor exposes
unity command script eval 'new UnityEngine.GameObject("Joe");' --project-path $proj
unity command console status --project-path $proj    # save the cursor before Editor work
unity recompile --project-path $proj                 # compile check, no build
unity test $proj --mode EditMode                     # EditMode/PlayMode tests
unity build $proj --target StandaloneWindows64
```

* Name the project every time — `--project-path` on Editor-driving commands
  (`status`, `command`, `recompile`), or the positional path on `open`, `run`, `test` and
  `build` — or run from the project folder; never drive an Editor open on a sibling
  checkout.  `unity status` first — it exits `12` when no Editor answers, `6` when
  `--until-ready` times out, `11` when the project/Editor is missing.
* Search commands with `unity commands --grep <term>` or `unity command --query <term>`;
  never grep `unity --help`.  Use `--format json` for anything parsed.
* **Safe Mode**: C# compile errors boot the Editor into Safe Mode, where the Pipeline
  package does not load and `unity command` / `unity recompile` cannot connect.  `unity
  status` reports it (`safeMode.compileErrors`); fix the compile errors first.
* Guardrails: never run `console clear`; ask before installing/uninstalling Editors,
  activating a license or signing in; have a clean `git status` (a restore point) before
  changing project files.
* State parity is still the validation (see above): use Play Mode, `script eval` and
  screenshots only to check presentation and input feel, never as proof.
* Docs: <https://docs.unity.com/en-us/unity-cli/unity-cli> and
  <https://docs.unity.com/en-us/unity-cli/unity-pipeline/unity-pipeline-package>.
