# Slipstream 5000 Unity recompilation

A from-scratch recompilation of the MS-DOS game *Slipstream 5000* (The Software
Refinery / Gremlin Interactive, 1995) into Unity.

## Layout

| path | contents |
|------|----------|
| [PLAN.md](PLAN.md) | **what must be true before the Unity reimplementation starts** — the agreed seven-step plan, the fidelity contract (gameplay exact, presentation free) and the exit criteria |
| [docs/unity-plan.md](docs/unity-plan.md) | **the Unity reimplementation plan** — the four assemblies, the content layer (original files in the Editor, never in the build), the 70 Hz simulation / 60 fps render split, and the eight implementation steps with exit criteria; section 0d is the 2026-12-20 inventory of remaining gaps |
| [docs/content-pipeline.md](docs/content-pipeline.md) | **the content pipeline's design of record**: the `.RES`/`.TRD`/`.TRC`/record readers, the source picker, the cache and its manifest, the id registry, the hydration skeleton and the build audit |
| [docs/asset-pipeline.md](docs/asset-pipeline.md) | **how a scene holds real assets without shipping them**: baked into `Assets/Generated/` from the user's copy, stripped inside each packed scene, rehydrated by content id at runtime, and the deterministic GUIDs that keep committed references valid |
| [docs/video.md](docs/video.md) | **the cutscenes**: a clip is an id, resolved at load time from a local replacement (`.mp4`, any resolution), a shipped `StreamingAssets` clip, or the original `.GDV` decoded at runtime - and which of those may be committed |
| [docs/assemblies.md](docs/assemblies.md) | **a whole ship from its .ART**: the eleven model trees assembled into node transforms, placed meshes and mount anchors - baked as prefabs, stripped, rebuilt from the user's archive |
| [docs/formats/trc-geometry.md](docs/formats/trc-geometry.md) | **the track's geometry, and the mesh it becomes**: a box's vertex pool and its panel list, both panel layouts (indices + texture coordinates), the panel's material, and `TrackMeshBuilder` |
| [docs/formats/doors.md](docs/formats/doors.md) | **the moving track doors**: the flag-0x20 panels `FUN_0003C324` collects from group slot runs, their geometry/record fields, the `FUN_0003BF86` two-stop motion, and the `RaceDoors` presenter |
| [docs/track-verifier.md](docs/track-verifier.md) | **the track verifier**: every panel's material, texture (the original's detail-3 LOD slot) and fill path compared with the runtime build, and the report it writes |
| [docs/formats/trk.md](docs/formats/trk.md) | **the scenery tree**: the binary tree the renderer culls with - a lattice box per node, a draw entry per leaf, and the starting grid in the header |
| [docs/formats/cam.md](docs/formats/cam.md) | **the camera stations**: 60 sixteen-sixteenths positions per track, picked by proximity - the race's finished-position camera |
| [docs/formats/ann.md](docs/formats/ann.md) | **the caption scripts**: eight bytes name a screen, then waits and string tags that resolve in that screen's own .ST table |
| [docs/formats/mainmenu.md](docs/formats/mainmenu.md) | **the front-end menus**: the list widget and its tag prefixes, the row rectangles out of each `MAINBT_<n>.SPR` header, the label stamped into the button bitmap with `MENUFONT`, the hover bitmap swap, and the 70-frame dissolve that changes screens |
| [docs/formats/vehicle-select.md](docs/formats/vehicle-select.md) | **the vehicle selection screen**: the showroom picture and its ten craft sprites, the `.ZON` hover map, the 100 ms frame cycle, the palette fade to a grey ramp, the zoom out of the craft's centre, and the panel with the portrait and Accept / Cancel / View |
| [docs/race-sounds.md](docs/race-sounds.md) | **every sound a race can make**: the 24-name bank, the 16 voice ids with the site and trigger of each, the engine loop, the four samples that bypass the voice table, the three that are never played, and what has been heard in the port |
| `Slipstream 5000/` | the Unity project (6000.3.23f1) |
| `res/game/` | the GOG release (git-ignored): `SLIPSTRM.EXE`, `PLAYGDV.EXE`, `LOGO.EXE`, `*.RES`, `*.GDV`, â€¦ |
| `tools/` | the Ghidra pipeline, the 32-bit code emitter and the headless runtime harness â€” see [tools/README.md](tools/README.md) |
| `reference/tubular-recomp/` | frozen copy of the 16-bit Tubular Worlds project (MIT) the toolchain came from: its C runtime, oracle and docs â€” see [reference/README.md](reference/README.md) |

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
address (`dos32_mouse_handler`).  The game polls the driver a few hundred times a run, draws its own
cursor, and `SLIP_MOUSE`-scripted clicks reach its handler: clicking "Two Players" on the main
menu opens the "Split Screen / Serial / Modem / Network" submenu, clicking "One Player" the
race-type one, i.e. the program's hit test runs on the position the model reports.

Driving the menus with the mouse walked into two more divergences, both named by machine state.
The handler at `0x1FED6` ends in `RETF`, and a 32-bit far return pops **eight** bytes - but
`machine_mouse()` called it with no frame, so every button event ate eight bytes of the
interrupted code's stack.  Two clicks on a panel pushed the row blit's saved `ESI`/`EDI`/`ECX`
into each other's slots and the allocator then walked a pointer it had computed from the wrong
table entry (the fault the previous run ended on; its "dash line executed as code" reading was a
red herring - the dash line was the panel's own text).  `GUEST_WATCH` had missed the write that
put that data in place because it compared only a store's start address, and a 64 KiB resource
read beginning 0x9B18 bytes earlier had covered the node.  The mouse delivery now pushes the
frame the driver pushes and reports the same two invariants the interrupt delivery has: the
handler must return with the stack pointer it was entered with, and it must not leave a general
register changed.

The second was the emitter's cost model for `REP` string instructions.  Ghidra lifts
`MOVSB.REP` as a loop inside one instruction, the poll rule put a `host_poll()` at its internal
backward branch, and the vehicle screen's 64 KiB background blit therefore cost 64 000 polls -
64 ms of guest time, seven retraces at the 70 Hz clock the guest derives from its own retrace
counter.  The game measured its own frame at 100 ms and hung in a fade loop whose 100 ms
granularity makes `delta == 100` a fixed point.  A `rep movsb` has no backward branch at all on
the real CPU (~3 cycles/byte); the emitter now charges its hardware time once, at 8 bytes per
poll, for the elements the loop actually consumed - `repne scasb` with a count of 0xFFFFFFFF is
the runtime's `strlen`.  The same 18.9 M-poll run's guest retrace polling went from 690 762 to
7 077 722 accesses of port 0x3DA and its frame delta from 100 ms to 29 ms: it is vsync-bound
again, as the original was.

With both, the click path walks the program's own flow - One Player, Enter, **SELECT YOUR
VEHICLE**, Enter, **PLAYER ONE**, the blue vehicle, the driver profile ("Cobra") and Accept.
Getting there needed two more recovered entries in `tools/ghidra/extra32.txt` (`0x125F4`, and
`0x12618` with its branch target `0x12701`), because the analysis had decoded that routine one
instruction early.

The next divergence was a stack problem wearing a pointer's clothes: the accept path's
resource-dictionary walker `0x273C8` was called with a *code* address as its node (`esi=0x27463`,
the return address of its own `CALL 0x273C8`), and read the instruction bytes as a node.  A
`SLIP_TRACE_STACK` measurement on the callback and the walker named it in one line - `call 0125f4
from 027474 returned with esp=07bd50 (entered 07bd58, -12)` - and the twelve bytes were the two
pushes the callback had made plus the walker's return address, never popped because the analysis
had no instruction at `0x12639` (`PUSH dword [0x25C44]`) and a misaligned one at `0x1263B`, so the
emitted body *fell off the end* there instead of running on to its pops.  A missing boundary is
not a local defect: the caller's next `POP ESI` then read its own return address.

Recovering boundaries became the work of the next two screens, and it changed the entry-list
mechanism itself.  The list is now authoritative (an entry the program ran re-decodes even where
the analysis has an instruction, because the hole filler's boundary is not the program's), a
window is decoded until nothing in it is undefined (one `DisassembleCommand` stops at the first
control transfer, and the code behind it - `0x136B8`'s `PUSHAD` prologue and the `CALL 0x26F35`
that fills EBX - was being silently deleted), and a byte that refuses to decode from a sweep gets
its own line (`0x26DE8`, `0x136A7`, `0x1FE04`, `0x1FE21`, `0x249A6`).  With those, the cancel path
out of SELECT YOUR VEHICLE runs the program's **shutdown** to completion - PIC masked, vector 08h
handed back to the BIOS tick, `INT 33h 000Ch`, `INT 21h 4Ch` - the first run that starts in the
game's menus and ends back in DOS.

The restore of that vector was itself a divergence.  The driver's uninstall puts the previous
handler back with `INT 21h 25h` and passes it the selector:offset pair `0204h` handed it -
`DS = 0x457` (the alias of real-mode `F000`, base `0xF0000`) `EDX = 0xFEA5`, i.e. the machine's
tick at `0xFFEA5`.  The model stored the bare `EDX` (the extender's *flat* convention, which the
same program also uses for its own handler at `0x289D7` with `DS` base 0), so vector 08h became
`0xFEA5` and the next tick was delivered to the middle of nothing:
`call to 0x0000fea5, which is not inside any translated function`.  DOS resolves a segment, so
`25h` now adds `dos32_seg_base(DS())` - both callers then land where they mean to, and a new
`SLIP_TRACE_VEC` prints every vector write with the base the model believed the selector had.

**A body can also be cut short at a byte the analysis left undefined.**  `SLIP_TRACE_STACK`
reported the next one from 128 bytes away - `call 05ad44 from 055a6f returned with esp=07be20
(entered 07be9c, -128)` - and the innermost offender was `FUN_000249A0`: six `PUSH`es, and the
instruction behind them (`0x249A6 MOVZX ESI,SI`) had no unit of its own while `0x249A7` had been
decoded one byte late (`MOV BH,0xF6`), so the emitted body was six pushes and nothing else.  Every
call to it returned with 24 bytes of its own frame still on the stack (-28 per call, compounding
to -128 in the caller), the caller's pops read return addresses, and the front end's resource free
then wrote a heap flag word over its own race/track global at `0x543FC` - which the next screen
read as a track index of 2546 and used to index a table of 30 palette names.  With `0x249A6` in
`extra32.txt` that whole chain is gone.

The accept click then failed at 23 573 058 polls, `memory access out of range: 0x464c5372 + 2`
inside the allocator, with `esi=008bfc00` and the block header there holding framebuffer data
instead of a header, and **that** divergence is closed too: it was not a value in the front end
but a function whose first instruction the analysis had left as data.  Following the values
backwards named it exactly - `0x594B3` (the globe loader) was called with a track index of 2546
from `[0x543FC]`, which the front-end event loop had stored from the return value of `0x5AD44`,
whose *init* had taken the resource-error path (`0x4A86C`); `SLIP_TRACE_STACK` then named the
innermost leaks: `call 0458c8 ... -6660`, `call 05ad44 ... -72` and `call 047150 ... -36`.  The
`-36` is one `PUSHAD` plus a return: `FUN_00047150`'s body began at `0x47152` because its entry
byte (`0x47150 PUSHAD`) and the byte behind it (`0x47151 CMP [0x543F4],1`) were not instructions,
so entering it pushed nothing and the *POPAD* was in another body; and `FUN_00023538`'s
`PUSH ESI` was missing for the same reason - which is what put `0x5B4BE`, its caller's `EDI`,
into the resource-handle lookup in the first place.  15 function entries had this shape (the last decode from `0x5135E` only after the window fix); the
emitter now decodes each head the way the entry list does (`fillBodyHeads`) and prepends it to
the body.  With the guest stack whole, the Accept click reaches the front end's **Choose Track**
screen - `GLOBE.MAT` and `CHICAGO.PAL`, the globe and the ten tracks (Arizona, Chicago, Amazon,
London, Norway, Egypt, France, Hawaii, Tokyo, New York) - and stays there drawing: 41 943 040
polls, 2 481 490 function entries, framebuffer `e7952a23cff9ebdb`, **no stack drift and no fault**,
byte-identical across runs.  Clicking a track is the next divergence and it is named too: the
selection faults at 27 328 707 polls in the timer/music chain that interrupts the mouse handler
(the last entry is `0x3194B`), reading a dword inside the code block and then dereferencing it.

That fault is closed, and it was not in the front end: the **mouse delivery** loaded the
driver's callback arguments (AX = event, BX = buttons, CX/DX = the cursor) and never put the
*interrupted* register file back, so a button-up that landed inside the timer handler's prologue
handed the dirty-rectangle blit `bx=0`/`dx=0000009b` and its `ADD EDI,EDX` aimed the copy at the
top of guest RAM.  The driver now saves and restores the whole file and the flags, as its ISR and
IRET do.  Driving the same script again then made the *state parity* disagree with the builds'
own agreement, and that found two more translation defects - the interpreter and the generated C
had been comparing equal only at the single exit hash: **AF was never computed for the string
compares** (Ghidra reports `CMPSW.REPE`, never `CMP`, so 29 compares left `R8(0x204)` stale; the
first differing byte was one word of guest stack, `0x7A5AC: 06 != 16`) and **`INT_MULT` widened
its operands unsignedly** (a sign-extended -1 became 4 294 967 295, corrupting the high half of
every signed product).  A fourth was in the *interpreter*, not the emitter: `XCHG eAX,r32`
ignored the operand-size prefix, so `66 93` (`XCHG AX,BX`) swapped the whole 32-bit registers -
and the program reads the stale upper halves, which the transform helpers pass around in
EBP/EBX.  With them the scripted run is byte-identical in RAM and in the register file at all 242
hash points over 31 457 280 polls.

The race then **loads and runs**.  The extra click the View panel needs reaches
**Choose Track** (framebuffer `e7952a23cff9ebdb`), and clicking Arizona runs the track loader
(`TrackDraw` -> `TrackInitDoors` -> `TrackSlotAdd`) and then the track itself.  Getting from the
loader to the race closed six analysis boundaries and two interpreter flag defects, each named by
machine state and not by a picture:

* **ADC/SBB folded the carry into the operand.**  The interpreter computed `b2 = b + cf` and then
  the flags of `a Â± b2`.  That is not the same operation: `b + cf` can carry out of bit 3 or into
  the sign bit, so AF/OF/CF then disagree with the CPU.  Measured against this machine's own
  `SBB`/`ADC` over every 16-bit operand pair and both carries (33 554 432 cases): the folded form
  is wrong 1 048 576 times, the two-step chain (`add1 ^ add2`, which is what the emitted C
  computes) zero times.  The per-function harness named the first three offenders
  (`fn_00022ca6`, `fn_00022f48`, `fn_00023538`), all of them on the `ADC`/`SBB` pair that finishes
  a 32-bit product's high half.
* **SHLD/SHRD left OF unset for counts other than 1.**  The ISA defines OF for a count of 1 only
  (and the p-code's expression for that case is the *inverse* of the CPU's, a SLEIGH defect);
  for every other count real CPUs leave something of their own.  What the two builds may not do
  is disagree, so the interpreter now computes exactly the expression the emitted C does.
* **Six addresses the analysis had left inside another instruction**, all of them the same shape -
  a dword pointer table decoded as code, with the code it points at starting 1..4 bytes later, or
  an operand-size prefix the analysis dropped: `0x3BA74` (`66 8B 5F 0E`, the `MOV BX,[EDI+0xe]`
  that ends the body at `0x3BA70` - its loss made the emitted body *return* where the machine
  calls the transform at `0x22407`), `0x42BD5` (the accessor thunk behind `0x42BCB`), and
  `0x3B478`, `0x4A098`, `0x4B848`, `0x4BAEE` (four `PUSHAD`/`CMP` bodies behind table dwords,
  each a direct call target in the listing: `call to 0x0003b478, which is not inside any
  translated function`).  With them the state is identical in both builds at **290 of 290 hash
  points** to 37 748 736 polls on the race script and **257 of 257** to 67 108 864 polls (same
  ports 10 109 621/247 876, same `pc`), and the run reaches the race: the cockpit view with the
  timer running, the rear-view mirror, the weapon bar and the track map, framebuffer hash
  `41009667293bc33d`.

The **coverage** that needs went from 792 to **1 127 of 3 833 bodies (29.4 %)** at 67.1 M polls
(20.7 % before), i.e. the race path is the largest single jump in the coverage table in
[tools/README.md](tools/README.md#the-differential-oracle-for-this-port-i386c-as-the-ground-truth).  What the race
asks of the machine is still *not* a device: over 67 M polls of the race loop the 8237 is written
(18 994 accesses of channel 1's address register, 9 498 of the flip-flop) but no transfer starts,
IRQ5 never rises, the SB16 only ever sees its reset port (`0x22C`, 14), and the video mode stays
13h.  The OPL2 stream grows to 1 144 601/276 283 (`0x388`/`0x389`) - the AdLib *music* driver is
playing the race music - and the retrace wait is the largest port consumer (8 690 258), so the
frame loop is vsync-bound and the race clock advances (0'01"05 at 37.7 M polls, 0'30"45 at 67.1 M).

**The car drives.**  Holding **space** (the manual's *accelerate*; the cursor keys are the ship's
pitch/steer, so the previous run's up-arrow press moved the stick and nothing else) from just after
the track loads turns the parked cockpit into a moving car: 353 km/h at 40.4 M polls, **602 km/h
at 46.1 M**, the race clock running (`0x54454`/`0x54458`, milliseconds: 4 257 -> 9 500),
`LAP 1`, the rear-view mirror and track map following the car, and 3 741 708 function entries
against 716 846 for 44.0 M polls parked.  Both builds are identical while it moves: **157 of
157** hash points over 40 894 464 polls (`--mem-hash 0x40000`) have the same `ram=` **and**
`all=`, the same port counts (7 388 216/154 629) and the same `pc` at exit; only
`entries=` drifts (2 441 483 against 2 437 528, +0.16 %, the documented transfer accounting).
Coverage rises with it: **1 204 of 3 832 bodies (31.4 %)** at 40.9 M polls, against 1 127 at
67.1 M parked.  Holding space *and* using the weapons (Ctrl selects, Alt fires - the manual's
mapping) adds the weapon path: the HUD switches `BLASTER` -> `TURBO`, the 8237 is programmed more
often, and coverage reaches **1 219 of 3 832 (31.8 %)** at 46.1 M polls with **177 of 177** hash
points identical.

Getting there closed four analysis boundaries, one flag byte and two tooling defects, every one
named by machine state, and the run now needs no device: the 8237 is still only written, IRQ5 never
rises and the video stays 13h while the car drives and fires.

**The shot is in the state.**  Alt *alone* (no Ctrl, so the HUD keeps `BLASTER`) fires, and firing
does more than run code: `0x5C407` loads the handler (`MOV EDI,0x5C481` â€¦ `CALL 0x26CC5`), the
allocator appends **two** entities to the race's entity list - one per barrel - whose handler field
`+0x38` is `fn_0005c481`, and `fn_0003d4e9` updates them every frame.  The entry trace of one shot
names them in order: `fn_00026cc5` twice (create), `fn_0005c481` four times (the `0x101` message and
one dispatch per frame), `fn_0003d4e9` twice.  The list reads as the game's world - base `0x8C32F0`
(`[0x26628]`), stride `0xAE`, `+4`/`+8` next/previous - with the car at slot 1 (handler `0x5047C`),
the **fourteen AI opponents** at slots 2-15 (handler `0x42BD5`) and one more entity at slot 16
(handler `0x4A3B2`);
with the trigger held slots 17 and 18 carry handler `0x5C481` and a position, where a no-fire run at
the same poll (38 928 384) has slot 16's `+4` = 0 and the renderer's scratch span table in their
place.  131 072 polls (1.9 frames) later both positions have moved by exactly the same delta
(`z +0x1092E`, `x -0x1CEC`, 16.16 fixed point): the shot travels.  That cost two entries in
`tools/ghidra/extra32.txt` - `0x5C481` (named by the run as `call to 0x0005c481, which is not
inside any translated function`) and `0x3D4E9` (named by `host_fell_off`, "falls off the end at
0x3D4E9") - and the fire script is **149 of 149** hash points identical to 38.9 M polls and
**1 257 of 3 833 bodies (32.8 %)** at 46.1 M, 38 bodies more than the Ctrl+Alt run at the same
length.  `0x5C741` (`MOV EDI,0x5C741` at `0x5C6C7`) is the same shape and stays out of the list:
no run reaches it yet, and an entry nothing executes is a guess.

* **The accelerating path was four bodies short**, all the same shape: a unit decoded one or two
  bytes into the real instruction, so a store or a `CALL` had no instruction of its own and the
  body returned early - `0x42B99` (`PUSHAD`, the callback `0x42AB1` registers with `MOV EDX,0x42B99`
  and the race then calls through `0x37E6C`), `0x42BB6` (`CMP dword [0x53FE8],0` behind `0x42B99`'s
  `POP ESI`), `0x3BDAB` (`CALL 0x2329D` between `MOV AX,DX` and `MOV [0x3BE9A],AX`) and `0x3BDE9`
  (`MOV [0x3BE9C],AX`, with `0x9C` decoded as `PUSHFD`).  The first two were reported by the run
  (`call to 0x00042b99, which is not inside any translated function`), the last two by the new
  `host_fell_off()` line, and the first differing byte of the accelerating run was exactly the
  store the third one skipped (`0x3BE9A`: `3FFB` in the interpreter, `0` in the translation).
  A fifth address, `0x42BD5`, was already in the list from an earlier run but had no body at all -
  see the next point.
* **`extra32.txt` had to be processed in address order.**  An entry clears and re-decodes its own
  31-byte window, so an entry 6 bytes above another one wiped the instruction the earlier entry had
  just decoded: `0x42BD5` printed "decoded" and still had no body, which is why the run then stopped
  on `call to 0x00042bd5, which is not inside any translated function`.  The list is now sorted, so
  the order of the file cannot matter.
* **A body that falls off its end now says so.**  `EmitC32` emits `host_fell_off(0xâ€¦)` where it
  used to only write a comment; the runtime prints one line per address the program actually walks
  into (`guest: body fell off the end at 0x0003bdab (polls=40382488 â€¦)`).  That turned four
  build-and-run cycles into two: one run lists every hole the new path reaches.
* **The flag byte Ghidra keeps beyond OF was not saved with the rest.**  Ghidra models `EFLAGS` as
  one dword, so the emitter decomposes a whole-EFLAGS write into `R8(0x200â€¦0x20b)` *and*
  `R8(0x20D)` (NT) plus `R8(0x211â€¦0x214)`; the machine's own save/restore (`guest_flags()` /
  `set_guest_flags()` in `runtime32.c`) stopped at OF, so those five bytes were never restored by a
  delivery or a key hook.  The first shot fired made it visible: at poll 38 798 336 the register
  files differed in **exactly one byte** (`0x20D`: 1 against 0) while both shadows said
  `EFLAGS=0x203`, and the two words that byte fed (`0x29960`, `0x29AD4`) then differed by
  `0x4000` until they were rewritten - which is why the run's hashes diverged at 41.2 M polls and
  met again at exit.  Both functions now carry the five bytes, as the CPU's PUSHFD/IRETD do.

**The drive now runs nearly three times as far, and its two moving counters are the damage gauges.**
The same script run to **134 217 728 polls** keeps the builds byte-identical: **512 of 512** hash
points (`--mem-hash 0x40000`) have the same `ram=` **and** `all=`, the exit hashes are
`ram=888c5c98fedcdbec all=c35c478b8195bc6d` on both sides at the same `pc` (`0x2e3d0`), the port
counts match (20 537 672 in / 511 126 out) and the run enters **1 260 of 3 835** bodies (32.9 %),
nearly three times the 46.1 M of the fire run and past two new analysis boundaries (`0x40074`,
`0x4A399` - the race's `CALL dword [obj+0x3c]` method, both named by the run and added to
`tools/ghidra/extra32.txt`).  Inside that run exactly two 16.16 fields of the player's race record
(`0x54446`, reached as the car entity's `+0x20` at `0x8C339E`) move: `+0x2A` (`0x54470`) and `+0x2E`
(`0x54474`), both written at the same polls.  They are the **engine** and **control damage** bars, and
the program says so itself: `FUN_00052035` (the message handler the player car's two entry addresses
share, `0x5047C`/`0x51293`) adds the contact's arguments into those two record fields (`+2.0` and
`+1.0`) and clamps both at `0x640000` (100.0), the accessor `FUN_0005219D` returns the pair and
saturates the second at 100.0 when the car's own flags (`+0x26`/`+0x2C`) say it is out, and
`FUN_00044557` shifts each down by 16 (the integer part) and hands it to `FUN_000572F2`, which fills
a bar between `x=0x18..0x43` and `x=0xFC..0x127` on the two rows `y=0xB8/0xBA` - the two gauges along
the bottom of the cockpit.  The first two writes are at 40 389 924 and 47 527 770 polls, and a
right-steer variant moves the *first* to 40 263 666 while leaving the second near 48.4 M: the events
follow where the craft is, not the clock, i.e. they are wall contacts.

**The lap counter is found, and it moves.**  The race keeps one record per human driver at
`[0x592D0]` = `0x54444` (count at +0, stride 0x4E): lap time `+0x0E`, total `+0x12`, best `+0x16`,
racer handle `+0x1A`, progress `+0x1C`, **lap counter `+0x20`**, the backwards-over-the-line flag
`+0x22`, rank `+0x24`, **current slot `+0x28`**, and the two damage gauges at `+0x2A`/`+0x2E`.
`FUN_0005A4EC` runs once per frame: it asks the track for the car's slot (`FUN_00034BE0`, which
subtracts `[0x33D40]` from the pointer the car carries at +0xD0) and only when the slot changes does
it compare the old and the new slot with the graph's first and last slot (`FUN_00034C32`/
`FUN_00034C3F`, the header words at `[0x33D40]+4` and `+6`).  first->last sets the flag and is
otherwise ignored; last->first is the finish line and does the bookkeeping.  Measured in machine
state, on the translation build: the record is initialised at poll 32 114 912 with the car in slot
`0x1EB2` (the last slot) and the counter at 0, and at poll **39 614 179** the slot word becomes
`0x087A` (the first slot) and `0x54466` is written **0 -> 1** - the car is at z = 64.006, the line,
at that instant.  Every further last->first transition increments it at the `INC` at 0x5A62F; the
mode check at 0x5A662 only gates the race-over tail.

**The course is the track's slot graph, and it is now decoded.**  `[0x33D40]` is the slot array,
`[0x33D44]` the box table.  A slot names its box at +2, up to three neighbours at +4/+8/+0xC and its
own 16.16 origin at `+0x12`/`+0x16`/`+0x1A`; a box holds a validity word at +4 and six signed
1/1024-unit bounds at `+8..+0x12`, which `FUN_00038524` compares against position minus origin - that
is the game's own "which slot am I in", and the harness re-measures it to track progress.  Walking the
neighbours from `0x087A` gives the lap as a closed chain of **59 slots** whose first and last box meet
exactly at the line.  The harness driver in `tools/recomp32/runtime32.c` follows that chain, steering
at the origin of the next slot and advancing on the box test, and it takes a craft round **95 % of the
circuit**: from the grid at (68, 62) round the north (z = 93), the west (x = 19), the south-east loop
(z = 4) and back up to (69, 40) at 200 M polls, with the slot word stepping through the whole chain in
order.  What stops it is one junction, not the model: the doorway between slots `0x1068` and `0x1234`
(boxes x 18.0..28.0 / z 48.0..54.6 and x 19.1..21.6 / z 43.6..48.0) is passable only inside a narrow
lane, and a craft that turns with a large radius and cannot be braked either clips the pillar between
the two doorways or loses its line and has to be flown back.  Nothing was patched to get there: the
counter reached 1 by driving.

**The opponents are frozen because the session is Practice, and the state says so.**  The race type is
`[0x543F0]`.  The menu texts in `res/game/SLIPCD.RES` name the three one-player modes
(`OP11..Practice`, `OP12..Single Race`, `OP13..Championship`; German `Training`/`Einzelrennen`/
`Meisterschaft`), and the menu code at `0x4CEAC` maps item 0 -> 0x11, 1 -> 0x12, 2 -> 0x13.  The
scripted walk selects **Practice**: `0x543F0 = 0x11`, written at poll 15 049 277.  That is why the
race-over tail at 0x5A662 is skipped, why the race phase `[0x54408]` is never set to 5, and why the
14 opponent entities take the spawn positions of the table at `[[0x592D6]*4+0x5502C] = 0x55058`
(count **14**) and *never move* - their per-frame drive is only reached in Single Race or
Championship.  Steering the menu to Single Race (`0x543F0 = 0x12`) reaches new code and named a new
boundary: `0x35467`, the tail of `FUN_0003544F` that the analyser cut at its `CALL 0x36E57`, where the
harness fell off the end (`body fell off the end at 0x35477`) and then called `0x31bd3a47`.  With
`0x35467` in the entry list the Single Race path runs further and stopped at `0x35F0B`, where the
bytes are `MOV EBP,[EDI+0xD0]` (`8B AF D0 00 00 00`) and the analysis had a function entry four bytes
inside it (`FUN_00035F0F`, at `0x35F0F`).

**The entry list now outranks a function entry that sits inside it, and Single Race reaches the
race.**  `EmitC32.fillBodyHeads()` gave every entry that has no instruction at it the same treatment
(clear the containing unit, decode from the entry); at `0x35F0F` that invented an `ADD [EAX],AL` out
of the tail of the real instruction *and* destroyed the boundary `extra32.txt` decodes at `0x35F0B`,
so the body that falls through into it had nothing to continue in.  An entry the list proves is
inside such a unit now re-bases the body onto the list's address instead (`body head: 0x35f0f
re-based on the entry 0x35f0b inside it`), and `fn_00035ED0` tail-transfers into `fn_00035f0b`.
Measured in machine state: the menu script that moves the highlight one step down writes
`[0x543F0] = 0x12` (Single Race) at poll 38 643 376, the race phase `[0x54408]` reaches **5** at poll
44 935 756 and then counts **4, 3, 2, 1, 0** down to the green light at poll 50 348 081, and one run
covers **5 033 164 800 polls with no `body fell off the end`, no bad call and no fault** (199 M
entries).

**And the opponents move in Single Race, in parity with the oracle.**  `SLIP_AI_LOG=1` samples the
entity records (`[0x26628]`, stride `0xAE`); entities 2..10 each take 11 distinct positions - entity 2
runs `37.839 2.929 76.466` -> `21.318 1.565 94.275` -> `47.536 0.860 121.384` ->
`74.230 1.398 109.325` -> ... -> `36.773 1.610 96.820` at poll 134.2 M, where *both* builds hold it -
where in Practice the same 14 records keep one constant position for 230 s.  All 182 positions at the
13 sample polls the `--oracle` build reaches are identical on both builds.  That trace is the
autopilot's missing racing line.

**And the race window is at parity with the oracle**: `--polls 0x9000000 --mem-hash 0x800000
--hash-range 0x1000:0x520000` gives 19 hash points with **0 real differences** (18 differ only in
`entries=`) and the same exit `ram=407ea3d1a06ef36a all=b7ca135ab6ada3c5` at `pc=0x6382b` - the mode
write, the countdown, the opponents' whole run and the point where they stop.

**That blocker was the image, and the reference dump settled it.**  The run used to stop at
80 408 927 polls on `call to 0x01034ced`, an address the loader never produced: the `CALL` at
`0x44FFB` read `E8 ED FC FE 00` from the image where `SLIPSTRM.EXE` holds `E8 ED FC FE FF` (a near
call to `0x34CED`).  Ten LE fixup records give the source offset as a *negative* 16-bit page
displacement (`0xFFFD` = the field starts three bytes before the page), and `le-image.ps1` treated
them as plain page offsets, so the second copy of a straddling field landed `0x10000` past it and its
carry rewrote the two bytes behind it - 12 bytes in 10 windows.  DOS/4GW's **own relocated memory**
(`H:\TEMP\le\MEMDUMP.BIN`, load base `0x1DC000`) holds the file's bytes at every one of them, so the
fix is measured rather than argued: the offset is signed and the duplicate is skipped.  With the
corrected image the call is a near call to `0x34CED`, which is a real function entry
(`fn_00034ced`, `0x34CED..0x34D8E`).

**The flown course is at parity.**  The same script run to 134 217 728 polls on both builds gives 511
hash points with **0 real differences** (479 differ only in `entries=`, the documented accounting,
and 32 are identical in every field), the same exit `ram=bd3321e7e6a40ce2 all=d131be6d81816846` at
`pc=0x32c2d`, the same ports 19 878 134 in / 511 126 out, and 1 256 of 3 835 bodies (32.8 %) entered
from the oracle build.  The lap-counter write at 39 614 179 lies inside that window, so the one
counter step this port has produced is identical on both builds.  The next step is the second step of
that counter - a completed lap - and it is a control problem, not a model problem: the course is
decoded, the craft flies 95 % of it, and what is left is the doorway between slots `0x1068` and
`0x1234`, where the craft's turning radius and the corridor's width do not agree yet.


The work then went into the tooling rather than into the next screen, because the divergences
that were left are of a kind that only a state diff against the original can settle cheaply: the
port has its own **differential oracle** - `tools/recomp32/i386.c` promoted from "runs the sound
modules and one region" to "runs the whole program on the same machine", with per-function state
record/replay and a port of `function-diff.ps1`, so a diff is a translation bug by construction
and never a DOSBox model difference.  **It reaches parity**: after 2 097 152 polls the
interpreter (`--oracle`) and the generated C are byte-identical in all 64 MiB of guest RAM, in
the whole register file and in the x87 stack, with the same 21 755 function entries and the same
658 152/35 659 port accesses, and the per-function harness replays every recorded fixture in both
builds.  It has already found and closed twelve defects - nine in the emitter (the REP charge
capture, the upper half of `PUSH <segment>` and of a far call's `CS` slot, `MOV r32, Sreg`,
`IDIV r/m16`'s AX/DX, the BIOS-tick stand-in's stack, the interrupt frame's pushed IP,
`POPFD`/`IRETD` not reaching the condition-code bytes, the string compares' missing AF and
`INT_MULT`'s unsigned widening) and three in the interpreter (`XCHG eAX,r32` ignoring the 16-bit
operand-size prefix, `ADC`/`SBB` folding the carry into the operand instead of chaining it, and
`SHLD`/`SHRD` leaving OF unset for a count other than 1) - each one named by a byte of guest
memory, not by a picture.  The same harness is what found the six analysis boundaries the race
needed (see below).
The steps, the measured evidence and the handful of documented model deviations are in
[tools/README.md](tools/README.md#the-differential-oracle-for-this-port-i386c-as-the-ground-truth).

[tools/README.md](tools/README.md) has the verified facts about the executables
(DOS/4GW LE, Watcom C/C++32, x87, DPMI, VESA), the reuse matrix for every copied piece,
the emitter's design and the survey it is based on.

## Legal

*Slipstream 5000* is Â© The Software Refinery Ltd / Gremlin Interactive.  The game data in
`res/game/` is not part of this repository.  The copied tooling and reference code are
MIT-licensed; see [reference/tubular-recomp/LICENSE](reference/tubular-recomp/LICENSE).

The soundtrack is played from the user's own `.HMP` entries, never from a copy of it.  The two
pieces that render it are MIT-licensed and carry their notices in the repository: MeltySynth
([`Assets/Scripts/Game/Music/MeltySynth/LICENSE.txt`](Slipstream%205000/Assets/Scripts/Game/Music/MeltySynth/LICENSE.txt))
and the MuseScore_General SoundFont
([`Assets/StreamingAssets/Music/MuseScore_General_License.md`](Slipstream%205000/Assets/StreamingAssets/Music/MuseScore_General_License.md),
FluidR3 by Frank Wen / FluidR3Mono by Michael Cowgill / MuseScore_General by S. Christian
Collins); the SoundFont's `.sf2` itself is fetched by `tools/fetch-soundfont.ps1`.
