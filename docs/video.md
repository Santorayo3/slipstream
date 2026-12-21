# Video: the original `.GDV` decode, and user-supplied replacements

Two requirements pull in opposite directions and this document is how they coexist:

* the game must play the original cutscenes from the copy the player supplies, without ever shipping a
  byte of them ([asset-pipeline.md](./asset-pipeline.md));
* a **replacement** must be possible later — the user's own cutscenes at a higher resolution, or the
  originals AI-upscaled (only with a licence to the originals) — without touching the scenes.

Status: **contract agreed 2026-12-07**; the `.GDV` **container, frame codec and sound are decoded**
(2026-12-08, [formats/gdv.md](./formats/gdv.md)) and both shipped clips play in the Editor through
`GdvVideoPlayer` - picture on a `RawImage`, sound through a normal `AudioSource`.  The cutscene sound is
accepted as verified by playback (the clip's own level is measured through the source and the listener);
the deeper SB16/DMA state comparison is documented as an optional check in
[formats/gdv.md](./formats/gdv.md), not remaining work.

**Port status (2026-12-20):** `GdvVideoPlayer` is also in the game's launch flow: after
`ContentBoot` opens the archive in `00_Boot`, `StartupSequence` plays `INTRO.GDV` (the
`PLAYGDV.EXE intro.gdv` stage), then the executable's static `GREMLOGO.SPR` screen
(`FUN_000565FE`) and the Software Refinery credits/globe screen (`FUN_00056766`) before loading
`11_Menus` ([formats/mainmenu.md](./formats/mainmenu.md)).  The `.bat`'s `LOGO.EXE`/`LOGO_S.GDV`
Gremlin cutscene is deliberately skipped; the static sprite is the Gremlin logo stage.  The
Editor preview scene (`32_CutscenePreview.unity`, `Slipstream/Play cutscene`) still plays either
clip for inspection.  In the launch flow the cutscene lives in the same centred 4:3 320x200 frame
as the logos and menus: `INTRO.GDV`'s 320x180 picture occupies rows 10..189 of that frame, so a
16:9 window shows black bars on both sides instead of zooming the clip to fill the window.

**`INTRO.GDV` is optional (2026-12-21).**  The files a player has to supply are `SLIPCD.RES`,
`SLIPSTRM.EXE` and the machine's two sound drivers `HMIDRV.386`/`HMIMDRV.386`
(docs/content-pipeline.md section 6); the cutscene is not one of them.  `StartupSequence.EnterIntro` asks
`GdvVideoPlayer.ClipExists(GdvClip.Intro)` before it builds the intro stage: when the folder has no
`INTRO.GDV` the flow logs one line and goes straight to the static Gremlin logo (`FUN_000565FE`,
`EnterGremlin`), so 385 frames of cutscene are simply skipped and the rest of the launch is
unchanged.  A file that is present but fails to decode takes the same path with a warning (already
the case before).  `StartupSequencePlayModeTests` holds both the played and the skipped flow (the
latter through `StartupSequence.IntroDirectory` pointed at an empty folder), and
`ContentBoot.MissingSourceText` names those files.

## 1. A cutscene is an id, not a file

The scene names a clip the same way every other content object names its source:

```csharp
[SerializeField] string clipId = "intro";      // "intro", "logo"
```

`VideoHydrator` (a `ContentHydrator`, so it already has the id plumbing) resolves that id at load time
and picks the first source that exists:

| order | source | shipped? | who owns it | typical resolution |
|---|---|---|---|---|
| 1 | `<contentRoot>/videos/<id>.mp4` (or `.webm`, `.mov`, `.mkv`) | **no** — local only | the player, on their machine | anything, including an upscale |
| 2 | `StreamingAssets/Video/<id>.mp4` | yes | whoever built the player | the replacement they committed |
| 3 | the archive's `<ID>.GDV`, decoded | no — it never leaves the user's copy | the original game | 320×200 indexed |

Order 1 before 2 is deliberate: a local file should be able to override a shipped one without a
rebuild.  Order 2 exists so that *new* cutscenes — the ones the project owner writes and owns — can
ship normally, in `StreamingAssets`, without any of the original bytes.

The clip **resolution is per source**, never fixed at 320×200: the `RenderTexture` (or the frame
texture for the `.GDV` path) is sized from the clip that won, so an upscaled or newly authored cutscene
plays at its own resolution and aspect.

## 2. What may be committed, and what may not

The build audit's rule is about *original-derived bytes*, not about video in general:

| artefact | in the repository? | in the player? |
|---|---|---|
| `INTRO.GDV`, `LOGO_S.GDV` | **never** — `.GDV` is in `BuildAudit.OriginalExtensions` and a copy fails the build | **never** |
| an AI upscale of `INTRO.GDV` (licensed) | **never** — it is still a derivative of the original | **never** |
| a cutscene the project owner authored | yes, if they want it tracked | yes, through `StreamingAssets` |
| any replacement clip | only in the local `videos/` folder above | only by being committed and shipped |

So an upscaled original is a *local override* (row 1): generated or bought on the owner's machine,
git-ignored, and re-resolved at runtime.  Nothing about this needs a code change when it appears —
dropping `videos/intro.mp4` next to the cache is the whole integration.

## 3. Playing a file at runtime

Unity's `VideoPlayer` takes a URL, so a local replacement needs no asset and no Addressables entry:

```csharp
player.url = new Uri(path).AbsoluteUri;       // file:///…/videos/intro.mp4
player.renderMode = VideoRenderMode.RenderTexture;
player.targetTexture = renderTexture;         // sized from player.width/height once prepared
```

The `Assets/Generated/` bake is only for *authoring*: `ContentBaker` may put a preview clip there (from
the local export, see section 5) and `VideoHydrator` may reference it in the scene, exactly like the
baked mesh and sprite.  The build strip nulls that reference (it is under the baked root), the id
string stays, and the four sources above take over in the player.  A `.mp4` in `Assets/Generated/` is
never shipped, so the audit stays quiet by construction.

## 4. The `.GDV` path

The original container is Gremlin's own, and it is **decoded**: the 24-byte header, the palette, the
per-frame `audio + record + payload` framing, the frame codec and the sound are all in
[formats/gdv.md](./formats/gdv.md).  In short:

| file | size | head |
|---|---|---|
| `LOGO_S.GDV` | 741 736 | `"GDV Format (C) Gremlin Interactive 1994/95"`, then the header at `+0x34`; a **second record layout** (two extra bytes per record) and 320×200 pictures; 82 records, 64 pictures + 18 repeats, tiling to the last byte |
| `INTRO.GDV` | 4 632 040 | the header starts with the magic `94 19 11 29`; 385 records, 341 pictures + 44 repeats, tiling to the last byte |

The header carries a **video mode index** (320×180 for `INTRO`, from the player's own width/height
tables), the **frame count** and **fps** (385 @ 12), a version and the 22 050 Hz audio word.  The frame
size is measured from the payloads - every picture of a file has to stop at the same byte - and the codec
is an LZ77-style **delta against the previous frame** (literal / back-reference / unchanged run / end, two
bits per operation), so a frame can only be decoded in order.  Each frame also carries its sound in front
of its picture: 8-bit unsigned mono PCM, one block per frame (1 837 bytes for `INTRO`, 2 450 for
`LOGO_S`), played at the rate the blocks fill - 22 044 Hz for the intro, 22 050 for the logo.

`GdvFile` (the content layer, no Unity dependency) parses the container, decodes frames and concatenates
the audio blocks; `GdvVideoBuffer` owns the buffer that survives between frames; `GdvVideoPlayer` (a
component) turns it into a `Texture2D` at the clip's own fps and a `AudioClip` on the object's
`AudioSource`, with the palette coming from the clip itself (`.GDV` carries its own) rather than from a
track `.PAL`.  In the Editor it reads the user's `res/game`; `LastProblem` and `LastError` name the reason
when a clip cannot be played.

```
Assets/Scenes/32_CutscenePreview.unity    open it and press Play: the intro, with sound
Slipstream/Play cutscene                  the menu item: the same player, added to the open scene
Slipstream.Editor.CutscenePreview.Frame(clip, frame, png)    one frame straight to a PNG, no Play Mode
```

The inspector lists the clips as a `GdvClip` enum (`Intro`, `Logo`, `Other` with a file name for anything
else), so a scene stores *which* cutscene it wants and never a byte of it; `32_CutscenePreview.unity` is
committed with the other scenes.

The scene also carries an **`AudioListener`** on its camera, and that is not incidental: a Camera created
from code does not come with one, and with no listener in the scene an `AudioSource` still reports
`isPlaying` while emitting exactly `0.0000` (measured with `GetOutputData`; the first Editor run was silent
for precisely this reason).  `CutscenePreview.EnsureListener` adds one wherever the scene is built, and
`GdvVideoPlayer` logs a warning when it finds a scene without a listener.  With it, the same measurement
reads an RMS of `0.0915` through both the source and the listener, which is the clip's own level.

The decode and the sound are verified by the structural checks and by playback: both containers tile
exactly, every payload accounts for exactly its whole picture with all back-references inside the
frame, every audio block is copied out at its own offset (`tools/contenttests`), and the frames
themselves decode into the intro's own pictures - the ship, the canyon and the "slipstream 5000" title
card - and the Gremlin logo, right way up.  A decoded frame also scores a mean difference of **10.9 per
channel** against a video capture of the original running in DOSBox (24.9 before the buffer's
`0x1000`-byte prefix ramp was decoded - see [formats/gdv.md](./formats/gdv.md); that missing ramp was
the black speckle).  The sound is accepted by playback: the interleaved blocks are the clip's own 8-bit
PCM, the source and the listener both read an RMS of 0.0915, and the block × fps arithmetic keeps sound
and pictures on one clock.  The deeper SB16/DMA state comparison is an optional check, not a gate.

## 5. The optional mp4 exporter

An offline tool (not part of the game) can write a `.mp4` from a `.GDV` for viewing or re-encoding —
`slipstream-video export intro.gdv intro.mp4`, ffmpeg H.264, output under a git-ignored folder.  It is
convenience only: the player never needs it, and its output obeys section 2.  It is also the natural
place to hand a licensed upscale to the AI pipeline and to get the result back into `videos/`.

## 6. What this does not decide

* whether the intro is skippable, and what the game does when a clip is missing (that is front-end
  behaviour, Step 5);
* how the *game* mixes the cutscene sound (a mixer group, a duck for the music) - the preview plays it on a
  plain `AudioSource` at full volume, which is all the format proof needs;
* whether `VideoPlayer` or a custom `Texture2D` blit is used for *local* files
  (`VideoPlayer` needs a platform decoder; the custom path needs a frame decoder per container).  The
  resolver hands the frame source to the presentation layer, so this stays open.
