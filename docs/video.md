# Video: the original `.GDV` decode, and user-supplied replacements

Two requirements pull in opposite directions and this document is how they coexist:

* the game must play the original cutscenes from the copy the player supplies, without ever shipping a
  byte of them ([asset-pipeline.md](./asset-pipeline.md));
* a **replacement** must be possible later — the user's own cutscenes at a higher resolution, or the
  originals AI-upscaled (only with a licence to the originals) — without touching the scenes.

Status: **contract agreed 2026-12-07**; the `.GDV` **container and frame codec are decoded** (2026-12-08,
[formats/gdv.md](./formats/gdv.md)) and `INTRO.GDV` plays in the Editor through `GdvVideoPlayer`.  The
machine-state proof of the decode is the remaining slice: the player's decode step is driven by its
sound driver's block callback, and the harness's SB16 does not complete DMA transfers yet.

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
per-frame `audio + record + payload` framing and the frame codec itself are all in
[formats/gdv.md](./formats/gdv.md).  In short:

| file | size | head |
|---|---|---|
| `LOGO_S.GDV` | 741 736 | `"GDV Format (C) Gremlin Interactive 1994/95"`, then the header at `+0x34` - a **different variant**, not decoded |
| `INTRO.GDV` | 4 632 040 | the header starts with the magic `94 19 11 29`; 385 records, 341 pictures + 44 repeats, tiling to the last byte |

The header carries a **video mode index** (320×180 for `INTRO`, from the player's own width/height
tables), the **frame count** and **fps** (385 @ 12), a version and the 22 050 Hz audio word.  The frame
size is `(width << shift) * height` and the codec is an LZ77-style **delta against the previous frame**
(literal / back-reference / unchanged run / end, two bits per operation), so a frame can only be
decoded in order.

`GdvFile` (the content layer, no Unity dependency) parses the container and decodes frames;
`GdvVideoBuffer` owns the buffer that survives between them; `GdvVideoPlayer` (a component) turns it
into a `Texture2D` at the clip's own fps, with the palette coming from the clip itself (`.GDV` carries
its own) rather than from a track `.PAL`.  In the Editor it reads the user's `res/game`; `LastProblem`
and `LastError` name the reason when a clip cannot be played.

```
Slipstream/Play cutscene      the menu item: a scene object with GdvVideoPlayer in front of the camera
Slipstream.Editor.CutscenePreview.Frame(clip, frame, png)    one frame straight to a PNG, no Play Mode
```

The decode is verified three ways short of the machine-state proof: the container tiles exactly, every
payload accounts for exactly 320×180 bytes with all back-references inside the frame (both in
`tools/contenttests`), and the frames themselves decode into the intro's own pictures - the ship, the
canyon and the "slipstream 5000" title card.  The state proof - a decoded frame against the player's
frame buffer - is waiting on the SB16 DMA interrupt, which is what drives the player's decode step.

## 5. The optional mp4 exporter

An offline tool (not part of the game) can write a `.mp4` from a `.GDV` for viewing or re-encoding —
`slipstream-video export intro.gdv intro.mp4`, ffmpeg H.264, output under a git-ignored folder.  It is
convenience only: the player never needs it, and its output obeys section 2.  It is also the natural
place to hand a licensed upscale to the AI pipeline and to get the result back into `videos/`.

## 6. What this does not decide

* whether the intro is skippable, and what the game does when a clip is missing (that is front-end
  behaviour, Step 5);
* audio for the cutscenes — the container interleaves 1 837 bytes of 8-bit PCM per frame (22 050 Hz at
  12 fps) and those blocks are *not* decoded into sound yet;
* whether `VideoPlayer` or a custom `Texture2D` blit is used for *local* files
  (`VideoPlayer` needs a platform decoder; the custom path needs a frame decoder per container).  The
  resolver hands the frame source to the presentation layer, so this stays open.
