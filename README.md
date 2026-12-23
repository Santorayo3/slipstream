# Slipstream 5000 Unity recompilation

<a href="https://recomplauncher.com"><picture><source media="(prefers-color-scheme: dark)" srcset="https://recomplauncher.com/assets/press/launcher/badge-light.svg"><img alt="Get it on RecompLauncher" src="https://recomplauncher.com/assets/press/launcher/badge-dark.svg" height="48"></picture></a>

A from-scratch recompilation of the MS-DOS game *Slipstream 5000* (The Software
Refinery / Gremlin Interactive, 1995) into Unity.

## Play

RecompLauncher sets the game up from your own copy: pick the folder that holds the
original game's files - `SLIPCD.RES`, `SLIPSTRM.EXE`, `HMIDRV.386` and `HMIMDRV.386`
(a GOG install folder works as it is). `INTRO.GDV` in the same folder plays the original intro.

Without a launcher, copy those files into the `game` folder next to `Slipstream.exe`
and start it. No original game files are in this repository.

## Layout

| path | contents |
|------|----------|
| [PLAN.md](PLAN.md) | **what must be true before the Unity reimplementation starts** — the agreed seven-step plan, the fidelity contract (gameplay exact, presentation free) and the exit criteria |
| [docs/unity-plan.md](docs/unity-plan.md) | **the Unity reimplementation plan** — the four assemblies, the content layer (original files in the Editor, never in the build), the 70 Hz simulation / 60 fps render split, and the eight implementation steps with exit criteria; section 0d is the inventory of accepted gaps |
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
| `res/game/` | the GOG release (git-ignored): `SLIPSTRM.EXE`, `PLAYGDV.EXE`, `LOGO.EXE`, `*.RES`, `*.GDV`, … |
| `tools/` | the Ghidra pipeline, the 32-bit code emitter and the headless runtime harness — see [tools/README.md](tools/README.md) |

## Status

**Complete: the machine is done for this port's purposes, and the Unity game is reimplemented.
Nothing is planned right now.**

The 32-bit translation of the original program (`re/recomp32`) and the 386 interpreter that is its
differential oracle (`tools/recomp32/i386.c`) run the whole game - boot, front end, menus, vehicle
select, track select, track loading, a race with AI opponents, weapons, laps, results and the
attract race - on the same machine model, with identical state (all of guest RAM, the register
file, the x87 stack, the port counts) on both builds.  The verified facts about the executables
(DOS/4GW LE, Watcom C/C++32, x87, DPMI, VESA), the emitter, the state-parity and per-function
harnesses and the documented model deviations are in [tools/README.md](tools/README.md).

The game runs that same translation: `tools/recomp32/plugin32.c` builds into
`Slipstream 5000/Assets/Plugins/x86_64/slipstream_native.dll`, which runs the machine in-process,
parked at the original's retrace edge so the caller advances the original one frame at a time.
The flat image is built at run time from the user's own `SLIPSTRM.EXE`; no original byte ships.

**The Unity game** (`Slipstream 5000/`, Unity 6000.3.23f1) implements the front end (menus,
configuration, vehicle select, garage, track select, track intro/preview), the races (Practice,
Single Race, Championship, two-player split screen, all ten tracks, the attract race), the
presentation (ships, track meshes, doors, water, refuel tunnel, HUD, cameras, projectiles, effects,
fonts), sound and MIDI music, results, standings and replay, Best Drivers, saved game, and
configuration/records persistence.  Gameplay is the original's own code on the machine above,
with the C# simulation in `Slipstream.Sim` as the contract and fallback.

Not implemented: the serial / modem / network two-player link modes (out of scope), and demo-build
leftovers (the `.bat`'s `LOGO.EXE` cutscene, the unreachable "Enter Code" screen).  The per-item
decisions, the measured sites and the accepted deviations are in
[docs/unity-plan.md](docs/unity-plan.md), [docs/race-screen.md](docs/race-screen.md) and the
format docs under [docs/](docs/).

## Legal

*Slipstream 5000* is © The Software Refinery Ltd / Gremlin Interactive.  The game data in
`res/game/` is not part of this repository.  The tooling in `tools/` is MIT-licensed; see
[tools/LICENSE](tools/LICENSE).

The soundtrack is played from the user's own `.HMP` entries, never from a copy of it.  The two
pieces that render it are MIT-licensed and carry their notices in the repository: MeltySynth
([`Assets/Scripts/Game/Music/MeltySynth/LICENSE.txt`](Slipstream%205000/Assets/Scripts/Game/Music/MeltySynth/LICENSE.txt))
and the MuseScore_General SoundFont
([`Assets/StreamingAssets/Music/MuseScore_General_License.md`](Slipstream%205000/Assets/StreamingAssets/Music/MuseScore_General_License.md),
FluidR3 by Frank Wen / FluidR3Mono by Michael Cowgill / MuseScore_General by S. Christian
Collins); the SoundFont's `.sf2` itself is fetched by `tools/fetch-soundfont.ps1`.
