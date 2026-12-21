# The asset pipeline: baked in the Editor, stripped from the build, rehydrated at runtime

The project must *feel* like a normal Unity project: a `Mesh` you can select on a `MeshFilter` and
move, a `Material` you can tune in the Inspector, a `Sprite` on an `Image` inside a real `Canvas`, a
prefab you drop into a scene.  At the same time the player may not contain a single byte of the
original data ([unity-plan.md](./unity-plan.md) §3.4) and the build audit is a test, not a promise
(§3.5).  This document is how both hold at once.

Status: **ships and all 886 sprites verified 2026-12-07/08** - baked, stripped (0 from
`Assets/Generated/` over the build scenes), and rehydrated in a player build: the ship logs
`RACER0.SHP -> 866 vertices, 9 material slots` and the Canvas logs `GREMLOGO.SPR -> 320x200 Image
sprite`, with the same palette indices the Editor shows.  Every `.SPR` now bakes as a real `Sprite`
plus its RGBA texture, with the `+0x08` transparent index as alpha; the runtime hydrator selects the
track/menu palette through `paletteId` (a `.PAL` or a `.SPR`'s embedded palette).  Every `.SMP` bakes
as a PCM `AudioClip` (a WAV imported lossless) at the game's own 11 025 Hz, and
`AssetPipelineTests.TheBakedSoundEqualsTheDecodedEntry` compares the baked clip, the decode and the
runtime hydrator sample by sample.  The `.ST0`/`.ST1`/`.ST2`/`.ART` screens and the fonts arrive with
their decoders ([tier-b-plan.md](./formats/tier-b-plan.md)).

## 1. The rule that shapes everything

No original, and no *converted* copy of an original, is committed or shipped.  A baked `Mesh` is
converted original data exactly like a copied `.RES`, so it can never be added to the repository or
pulled into a build.  What it *can* be is a local, regenerable derivative — the same arrangement a
normal project uses for lightmaps, navmeshes or imported `.fbx`: produced on the machine that has the
source, ignored by version control.

* baked assets live in **`Assets/Generated/`**, which is git-ignored;
* the baker is one command and reproducible;
* every reference is stable without the binaries (section 3).

## 2. Three states of the same object

| state | lives in | produced by | what the serialised data holds |
|---|---|---|---|
| **authored** | `Assets/Generated/…` (this machine) | `ContentBaker` from the extracted cache | a real object reference (`Mesh`, `Material`, `Sprite`, …) **and** the content id |
| **stripped** | the player's data | `ContentBuildStripper` per built scene, in memory | the content id only; the reference is `null` |
| **rehydrated** | the running game | the hydrator, from the archive the user supplied | the content id only, resolved at load |

The invariant that makes this trustworthy: **the Editor and the player run the same builder.** A
baked mesh is `ShpMeshBuilder.Build(ShpFile, MaterialFile, PaletteFile)` — the identical call the
runtime hydrator makes.  A difference between the two is a bug, never a tuning question, and it is
checked as state (vertex count, submesh count, bounds, per-group palette index), not as a picture.

## 3. Deterministic GUIDs — why committed scenes keep working

Every Unity reference is a GUID.  If a baked asset got the GUID Unity invents at import, a scene
committed with that reference would dangle on every other machine and on every re-bake.  So the baker
writes the GUID itself:

```
ContentId.Guid  =  first 16 bytes of SHA-256("slipstream:" + id), set to the v5 version/variant bits
GUID for asset =  the same derivation over a per-asset key, e.g. "norway.pal#RedMetal"
```

Recipe per asset: `AssetDatabase.CreateAsset` → rewrite the `guid:` line of its `.meta` →
`AssetDatabase.ImportAsset(path, ForceUpdate)`.  The GUID depends on the id and the asset's role
only — never on the machine, the archive path, or the bake order — so a bake on a second machine
reconnects every committed reference without a repair step.  Material and prefab keys add a role
suffix (`<paletteId>#<material name>`) because one `.MAT` record yields one material per palette.

Missing content is therefore a named, repairable state: a reference that does not resolve is reported
as `missing baked asset for racer0.shp - run Slipstream > Bake original content`, never as a pink
prefab.

## 4. What the baker writes

`Assets/Generated/` mirrors the ids, **one asset per file** (a sub-asset would need a deterministic
local file id as well; one asset per file keeps a reference equal to a single GUID):

| path | asset | built from |
|---|---|---|
| `Meshes/<id>.asset` | `Mesh`, one submesh per `.SHP` material name | `ShpMeshBuilder.Build` |
| `Palettes/<id>.asset` | 256×1 point-sampled palette texture | `PaletteFile.ToEightBitImage()` |
| `Materials/<paletteId>/<materialId>/<Name>.mat` | `PaletteLit` material with the LUT, the record's shade ramp (`_PaletteIndex`/`_PaletteTop`) and, for a ship's material, `_ShipLit`/`_ShipShade`/`_ShipGain` | `MaterialFile` record → `ShipShading` ([formats/mat.md](./formats/mat.md), "The `.SHP` shade") |
| `Sprites/<id>.asset` | a real `Sprite` with a top-left pivot, referencing `Sprites/<id>.texture.asset` | `SpriteFile` + `SpriteTexture.Build`/`ToSprite` through the sprite's own palette, its screen/track source (`SpritePaletteTable`), or the `norway.pal` default |
| `Sprites/<id>.texture.asset` | RGBA32 `Texture2D`, point-sampled, rows flipped, alpha 0 for the `+0x08` transparent index | `SpriteFile` + `SpriteTexture.Build` |
| `Fonts/<id>.asset` | a complete TextMeshPro **bitmap** font asset: one glyph per character (rect, metrics, the `.FNT` table's advance), the material, and the glyph atlas as a sub-asset | `TmpFontBuilder.BuildComplete` over `FontFile` |
| `Music/<id>.mid` | a General MIDI file (format 1) - a plain file, not a Unity type; `DefaultAsset` import plus the deterministic `.meta` GUID | `HmpFile.ToStandardMidi` over `HmpFile` |
| `Sounds/<id>.wav` | a RIFF/WAVE copy of the entry (PCM, 8-bit, mono, 11 025 Hz) imported as a **PCM / DecompressOnLoad `AudioClip`**, with the deterministic `.meta` GUID | `SoundSample` + `SoundClip.ToWave` |
| `Prefabs/<id>.prefab` | `MeshFilter` + `MeshRenderer` + `ShipMeshHydrator` (ids set) | the two above |
| `Assemblies/<id>.prefab` | a whole ship from its `.ART`: node transforms, one `MeshFilter`/`MeshRenderer` per placed mesh, an empty transform per mount tag, and `ShipAssemblyHydrator` on the root | `ArtAssembly` + `ShipAssemblyBuilder` over `ArtFile` ([assemblies.md](./assemblies.md)) |
| `Tracks/<id>.prefab` | a whole track for Editor inspection: `MeshFilter` + `MeshRenderer` + `TrackMeshHydrator` (ids set), one material slot per group, and a `Scenery Objects` child container (the `.SHP` shapes the `.TRD`'s groups name, with their textured/flat materials) | `TrackMeshBuilder` over `TrackSlotGraph`/`TrackGeometry`/`MaterialFile` ([formats/trc-geometry.md](./formats/trc-geometry.md)) + `TrackScenery`/`ShpMeshBuilder`/`TrackSceneryObjectBuilder` ([formats/track.md](./formats/track.md)) |
| `bake.json` | the manifest: every id, its asset GUIDs, the source archive hash, the counts | the run |

One bake of the current data writes **323 meshes (the `.SHP` shapes, the ten tracks and the scenery
mesh variants the track prefabs place), 10 palettes, 846 materials, 143 ship prefabs, 11 assemblies,
10 tracks, 886 sprites (a `Sprite` and its texture each), 18 fonts, 980 sounds and 7 music files**.  The 58 sprites that
carry a palette bake directly; the 828 that draw over a screen resolve through `SpritePaletteTable`
(`BESTF*` -> `BESTBACK`, `DRIVER0A` -> `DRIVER0`, track prefixes -> the track `.PAL`) and the nearest
preceding embedded screen palette, with `norway.pal` as the generic-effect default.  The runtime
`SpriteHydrator.paletteId` selects the track/menu palette per scene.  A mesh that
no prefab uses is still a `Mesh` asset you can drop on a `MeshFilter`; only the prefabs come with the
material slots already wired.  The `.mid` files are for listening to and arranging the original music
([formats/hmp.md](./formats/hmp.md)): Unity has no MIDI importer, so they import as `DefaultAsset`, and
the strip never needs to touch them because no scene references them.  The narrow command
`Slipstream > Export music as MIDI` writes just that family.

A baked font is **one asset, usable as a font**: glyph table, atlas and material together under
`GuidFor("<id>#font")`, so it goes on a `TMP_Text` in the Editor exactly like a `.ttf` import - it
previews in the scene view, lays the text out and follows every TMP setting (size, alignment, wrapping,
colour).  That is the whole point: the screens are authored, not regenerated.  The strip then removes
it like any other baked asset, so the player ships the id and `TmpFontHydrator` rebuilds table and
atlas from the user's `.FNT` (section 6).  Nothing about the split is visible while authoring.

A material is palette-specific (the `_PaletteIndex` is resolved against one `.PAL`), which is why the
palette is part of its path and of its GUID key.  `bake.json` is what drift detection compares
against and what `BakeReport` reports on.

```
Slipstream > Bake original content…
unity command script eval --code 'Slipstream.Editor.ContentBaker.BakeAll();'
```

Baking needs the extracted cache from [unity-plan.md](./unity-plan.md) §3.4 (`Slipstream > Extract
original content…`); it never reads `res/game` directly and never writes outside `Assets/Generated/`.

## 5. The strip

`ContentBuildStripper` implements `IProcessSceneWithReport`.  For every scene the build packs it walks
each component's `SerializedObject` and nulls any object reference whose asset path starts with
`Assets/Generated/`.  It runs **in memory, during the build**, on the scene that is being serialised —
so the authored scene on disk keeps its references and a failed build can never leave the project
stripped.

One caveat that hook carries: `OnProcessScene` also fires when a scene is processed **outside** a build,
and entering Play Mode does exactly that.  Unguarded, pressing Play emptied the Editor's preview - the
screen went white, the ships lost their mesh - because the hydrators had already seen the baked
reference when they woke up and so skipped their rebuild.  The callback therefore returns immediately
unless `BuildPipeline.isBuildingPlayer`, and only a build strips.

Why this hook and not the alternatives:

* a second, stripped scene set breaks the "edit one scene" workflow and drifts;
* rewriting `EditorBuildSettings` from `IPreprocessBuildWithReport` is too late — the scene list is
  already in `BuildPlayerOptions`;
* rewriting the authored scenes on disk and restoring them in `IPostprocessBuildWithReport` risks the
  authoring data when the Editor dies mid-build.

The rule is a folder prefix rather than a per-type hook, so it covers meshes, materials, sprites,
fonts and audio without touching the stripper — **no exception**: a baked font asset goes like a baked
mesh, and `BuildAudit` therefore needs no special case either.  What the strip leaves behind is the
content id on every hydrator, which is what the player rebuilds from.

Building is therefore not a special command: `File > Build Profiles` (or `Ctrl+B`) builds the same
stripped player, because the strip is a build callback rather than a step of a wrapper script.  What
the wrapper adds is the destination and the check after it — `Slipstream > Build Windows player`
([PlayerBuild.cs](../../Slipstream%205000/Assets/Scripts/Editor/PlayerBuild.cs)) is
`BuildPipeline.BuildPlayer` over the enabled scenes into `<repo>/build/Slipstream.exe` (the folder
`unity command build run` was given and `BuildAudit` scans), then `BuildAudit.Run` with its summary
in the console.  Nothing removes or rewrites `Assets/Generated/` in either case: a build leaves the
baked assets exactly where the Editor's scenes expect them, and `build-report` in the audit is what
proves none of them was packed.

## 6. Rehydration at runtime

`ContentHydrator` already stores only the id (`racer0.shp`); `ShipMeshHydrator` rebuilds the mesh,
the LUT and the materials when `sharedMesh` is missing.  In the Editor the baked asset is present, so
the same component has nothing to do and the scene shows the real ship — which is the point of the
whole arrangement.

* **Play Mode** uses the baked assets by default (fast, no extraction).  A `RuntimePath` toggle on the
  hydrator (serialised `runtimePath`, settable from code) forces the shipping path so it can be
  exercised without building.
* **In the player** the reference is null and the hydrator fills it from `ContentRuntime`.
* **A track object carries no transform of its own.**  `TrackMeshBuilder`'s corners are the game's own
  coordinates — a slot origin is where the simulation puts the craft standing on it — so
  `TrackMeshHydrator` clears the object's local position, rotation and scale whenever it shows a track,
  baked or rebuilt.  A scene copy of a baked prefab can carry an offset from the track it was authored
  with, and the course would then be drawn away from the crafts `RaceSession` places from the machine's
  own entity records: measured on a Track Id switch, an offset equal to the new track's mesh centre
  doubled every coordinate, which reads as the race running on a different track.  The baked prefabs
  and both track scenes already sit at the origin, so the write only happens when something is off.
* A missing source, a bad id or a decode failure is reported with its name on the component and in the
  console; the baked asset is *not* a fallback in the player, because in the player there is none.

Two consequences that the first stripped player build made concrete:

* **The palette shader must be in the build on its own.** Materials are created at runtime with
  `Shader.Find("Slipstream/PaletteLit")`, and the baked materials that used to reference the shader are
  stripped — so Unity would drop it.  It therefore lives in
  `Assets/Scripts/Game/Rendering/Resources/PaletteLit.shader`: a `Resources` asset is always included,
  which is cheaper than touching `Project Settings > Graphics > Always Included Shaders` (that save
  rewrites `GraphicsSettings.asset`'s `serializedVersion`).  The first strip-then-run reported
  `ShipMeshHydrator: the Slipstream/PaletteLit shader is missing`; after the move the same build logs
  the full `RACER0.SHP -> 866 vertices, 9 material slots`.  **The same rule took two more shaders**
  (2026-12-16): `MenuDissolve.shader` and `MenuGrey.shader` sat in `Assets/Shaders/`, not in a
  `Resources` folder, so the player had neither and logged `MenuRow: the dissolve shader is missing -
  falling back to a fade` and `VehicleScreen: the grey shader is missing`; both now live in
  `Assets/Scripts/Game/Rendering/Resources/` beside the palette shaders.  Anything a `Shader.Find`
  reaches at run time has to be in a `Resources` folder - no packed scene references it, so nothing
  else brings it into the build.  **Built-in shaders are stripped the same way** (2026-12-16): the
  vehicle shadows asked for `Unlit/Color` first, which a player does not carry, so the material fell
  back to the palette shader and the shadows came out white in the build only;
  `Game/Rendering/Resources/Shadow.shader` (`Slipstream/Shadow`) is theirs now.
* **A hydrator added from code has already run `OnEnable`.**  `AddComponent` calls `OnEnable` at
  once, before the caller's `Configure` sets an id - and `ContentHydrator` treats an empty id as
  "not configured yet".  The caller therefore has to ask for the load itself
  (`LoadContentAsync()`, as `VehicleModelView`, `TrackGlobeView` and `TrackMeshHydrator.ShowTrack`
  do).  `RaceSession.AttachCraft` did not, which no Editor run could show - the Editor instantiates
  the baked assembly prefab instead - so in a player the race's craft objects were assembled from
  nothing and the ships were invisible while the race itself ran (found 2026-12-16; `AttachCraft`
  now loads and logs `RaceSession: the craft model ... did not hydrate` when it still fails).
  `ContentHydrator.Start` warns `has no asset id - nothing is hydrated` for any hydrator that is
  still empty after its first frame, so the silent version cannot come back unnoticed.
* **A player without a settings asset still needs a source.** Nothing ships a `ContentSettings`
  (`Resources.Load` finds none) until the first-run setup exists, so `ContentPreview` falls back to an
  in-memory settings object when `SLIP_CONTENT_SOURCE` is set.  That is how the player probe (section
  7) opens the user's folder.
* **UI is the same machinery.**  `31_UiPreview.unity` is a plain
  `Canvas` (Screen Space Overlay, 320×200 reference) with an `Image` whose sprite is the baked
  `Sprites/gremlogo.spr.asset`, plus a `SpriteHydrator` carrying the id.  In the Editor that is an
  ordinary Canvas you can move and resize; the strip nulls the sprite and the hydrator rebuilds it.
  `33_SpritePreview.unity` does the same with a world `SpriteRenderer` and a transparent sprite; the
  hydrator accepts `Image`, `RawImage` and `SpriteRenderer`.
* **Text is TextMeshPro, on a bitmap font asset.**  `TmpFontBuilder` turns a decoded `.FNT` into a
  TMP font asset on TMP's *bitmap* path — `AtlasPopulationMode.Static` with `GlyphRenderMode.RASTER`
  — because that is exactly what the original data is: pixels, no outlines.  One glyph per character
  code, the cell as the glyph rect, the `.FNT` table's own advance, and an **RGBA** atlas whose colour
  is the palette colour of each glyph byte.  That last point is the difference between a mask and the
  original: the blitter copies the byte into the framebuffer, so a glyph carries a white face, a grey
  anti-aliasing ramp and a coloured drop shadow (`0xA5`, `0x69`…`0x62`, `0x88`/`0x47` in `MENUFONT`).
  The palette is per screen ([`FontPaletteTable`](../../Slipstream%205000/Assets/Scripts/Game/Content/FontPaletteTable.cs)
  names it; `menufont.fnt` -> `mainmenu.spr`), and both the bake and the player resolve through it.
  TMP's own bitmap shader keeps only the atlas alpha, so the material uses
  `Slipstream/TMP Bitmap Palette` - the same shader with the texture colour multiplied in - which lives
  in `Game/Rendering/Resources/` because the material that references it is stripped with the font.
  **Both kinds of atlas use it**: an ink-only font (`solidInk` - the vehicle screen's Accept / Cancel /
  View labels, whose mask the label's tint colours) is a white RGBA atlas through the same shader.
  TMP's stock `TextMeshPro/Mobile/Bitmap` is not used at all: no packed asset references it either, so
  a player build strips it, `TmpFontBuilder` could not build those fonts and the labels came up in
  TMP's default font in the player only (found 2026-12-16; `AnInkOnlyFontUsesTheShaderThatShipsInTheBuild`
  pins the shader choice).
  The atlas is a deterministic 16-cells-per-row grid — every cell the glyph's
  18×13 box inside a transparent one-texel border — which is what lets a shipped rect survive a
  rebuild.  The border is not cosmetic: TMP's bitmap shader declares no `_Padding` property, so
  `ShaderUtilities.GetPadding` returns 1 and TMP draws (and samples) each rect one pixel wider on
  every side; without the border that pixel is the next cell's first column and neighbouring glyphs
  bleed into each other.  `TmpFontBuilder.BuildComplete` is the bake's entry point: it returns that
  asset *with* its atlas, so a scene assigns it to a `TextMeshProUGUI` like any other font.
  `TmpFontHydrator` then does two small things: it reads the string from a `.ST` tag when one is set
  (`mainmenu.st0` / `OPT1` is "One Player"), and — because the strip removed the font — it rebuilds the
  whole asset from the user's `.FNT` with the same `BuildComplete` call, so bake and runtime cannot
  drift.  Its "no font here" test is not `font == null`: TMP substitutes `TMP_Settings.defaultFontAsset`
  for a text with no font, so a stripped player sees *that* asset and the hydrator compares against it.
  `ForceRuntimePath` runs the shipping path in the Editor; the probe recorded
  `TmpFontHydrator: MENUFONT.FNT -> 320x120 atlas on MENUFONT.FNT TMP`.

### Authoring a screen

The pipeline is meant to disappear while you work:

* open `Assets/Scenes/31_UiPreview.unity` — the menu labels are ordinary `TextMeshProUGUI` components
  with the baked font in **Font Asset**, real text in the box, and they look right in the scene view,
  in the game view and in the Inspector's preview, with no play mode and no content source;
* put the baked font (`Assets/Generated/Fonts/menufont.fnt.asset`, or any of the 18) on **any** TMP
  text you like and type: the glyphs are the game's, sized by `faceInfo.pointSize` = the `.FNT` cell
  height, and every TMP feature (colour, alignment, wrapping, spacing) behaves normally;
* `Slipstream > Bake original content` re-runs the decoders if the source data changes; nothing else
  needs regenerating.

The string is the only part that comes from the archive.  The scene carries the English caption
into the component as **preview text** (read from the extracted cache at scene-build time) so the scene
is never blank, and the `.ST` lookup at load replaces it — that is how the localised build ends up with
the user's language while the Editor still shows a correct layout.

### Seeing each level yourself

| level | how | what it proves |
|---|---|---|
| **Editor** | open `Assets/Scenes/31_UiPreview.unity` | the normal authoring state: baked font on the text, text in the box, real glyphs |
| **ruling out the baked asset** | tick **Runtime Path** on a label's `TmpFontHydrator` and enter Play Mode (or call `Reload()`); the console logs the atlas size | the shipping path in the Editor: the font is rebuilt from your `.FNT` and looks identical |
| **a stripped player** | `unity command build run --target StandaloneWindows64 --output-path <…>\build\Slipstream.exe --confirm true`, or `Slipstream > Build Windows player` in the Editor (the same `BuildPipeline.BuildPlayer`, same output, plus `BuildAudit.Run`), then copy the original game into `<…>\build\game` (or run it with `SLIP_CONTENT_SOURCE=<repo>\res\game`) | the strip: the scene ships the id and the text, the boot extracts the cache from the dropped `game` folder, and the font is rebuilt on first run |

Two traps worth knowing, both hit while building this:

* **TMP falls back silently.**  With no font asset, a `TMP_Text` shows `TMP_Settings.defaultFontAsset`
  (LiberationSans SDF) rather than nothing — so "no font" looks like "wrong font", not like an empty
  label.  That is also why the hydrator tests for the default rather than for null.
* **the atlas must be padded.**  TMP's bitmap shader has no `_Padding` property and
  `ShaderUtilities.GetPadding` returns 1, so TMP samples every rect one pixel wider on each side; the
  cells are laid out with a one-texel transparent border for that reason (a tight atlas makes
  neighbouring glyphs bleed, which showed up as a stray mark after the last letter).
* **the tint is not the colour.**  With the glyph colours in the atlas, a coloured `TMP_Text` multiplies
  them - the menu labels are white so the baked shades stay as the original drew them, and a tint is
  only for a fade.  The shader also has to be the project's: TMP's bitmap shader throws the atlas RGB
  away and keeps the alpha, which is what made the first version flat white.

## 7. Audit and tests

| check | kind | what it pins |
|---|---|---|
| build report | audit | no packed asset comes from `Assets/Generated/` — including the fonts (the last full build packed **693 assets, 0 of them generated**; the packed UI scene holds only the hydrator's ids and its preview text) |
| `tracked-generated` | audit | nothing under `Assets/Generated/` is tracked by git |
| bake → strip → rehydrate parity, mesh | EditMode test | the rehydrated mesh equals the baked one: vertex count, submesh count, bounds, per-group palette index (RACER0: 866 / 9) |
| bake → strip → rehydrate parity, sprite | EditMode test | the baked texture and `SpriteTexture.Build` over the same entry are pixel-for-pixel equal, and its GUID is `GuidFor("<id>#sprite")` |
| the sprite palettes | EditMode test | `SpritePaletteTable` names the screen group sources (`BESTF*` → `BESTBACK`, `DRIVER0A` → `DRIVER0`) and the track `.PAL` prefixes, and the baked `BESTF1` equals `SpriteTexture.Build` through `BESTBACK.SPR`'s palette pixel for pixel - the fallback that produced the neon faces is what this pins shut |
| bake → strip → rehydrate parity, font | EditMode test | the baked `TMP_FontAsset` carries the decode's **every glyph rect and advance**, has its atlas as a sub-asset under `GuidFor("<id>#font")`, its material samples it, its padding is TMP's 1, the atlas equals `TmpFontBuilder.BuildAtlas` **pixel for pixel**, and `GeneratedAssets.IsGenerated` says the asset is stripped |
| the shipping path | EditMode test | with no font in the scene (the stripped player's state, where TMP substitutes its default), the hydrator rebuilds table *and* atlas from the entry, `'O'` lands on `AtlasRect` with advance 11, and the string still comes from the `.ST` tag |
| the authoring path | EditMode test | with the complete baked font on the text, the hydrator leaves that asset in place — same object, same atlas — and only fills the string |
| text on the Canvas | EditMode test | the hydrator reads `mainmenu.st0`/`OPT1` into "One Player", assigns a 320×120 point-filtered atlas, and the font's advance for `O` is the table's 11 |
| atlas padding | EditMode test | every cell is the `.FNT` box (pixel for pixel) inside a transparent one-texel border - the border is the 1 px TMP samples past each rect, so a neighbour can never bleed in |
| the glyph colours | EditMode test | every ink pixel of `'O'` equals the palette colour of its `.FNT` index through `MAINMENU.SPR` (white face, blue shadow, light-blue highlight) and every background pixel stays transparent - the shading of the original is in the atlas, not synthesised |
| strip leaves the ids | EditMode test | a stripped scene still names every content id, loses the baked material, the baked `Sprite`, the **baked font and its
 material** and the **baked `AudioClip`**, and keeps a runtime-created material |
| player rehydration | manual probe, recorded | a build of the stripped ship scene logs `RACER0.SHP -> 866 vertices, 9 material slots (…REDMETAL x119 @119…)`; a build of the stripped UI scene logs `GREMLOGO.SPR -> 320x200 Image sprite (own palette)`; the font path logs `TmpFontHydrator: MENUFONT.FNT -> 320x120 atlas on MENUFONT.FNT TMP`, and the packed UI scene holds `menufont.fnt`, `One Player` and `mainmenu.st0` and no font asset |
| fresh clone | EditMode test | the suites pass with no baked assets; the bake-dependent tests skip with their reason, like the `MATHS.BIN` oracle tests |

The parity tests are the load-bearing ones: they are the state equivalent of "it still looks the
same", and they are the only thing that may be called evidence here.

## 8. What a fresh clone looks like

`git clone` → open the Editor → the preview scenes show empty `MeshFilter`s and one warning per
missing baked asset → `Slipstream > Extract original content…` then `Slipstream > Bake original
content…` → the scenes show the ships.  Committed scenes, prefabs and canvases never need repair,
because every reference is derived from an id (section 3).

## 9. Order of work

1. **ships** — mesh, materials, palette LUT, prefab (done);
2. **sprites and UI** — done: `SpriteFile` + `SpriteTexture` + `SpriteHydrator`, a real `Canvas` with
   an `Image` in `31_UiPreview.unity` and a world `SpriteRenderer` in `33_SpritePreview.unity`, and
   all 886 entries baked as `Sprite` + texture (`SpritePaletteTable` supplies the palette a
   palette-less entry draws through);
3. **fonts** — `.FNT` → a TMP bitmap font asset with the glyphs' palette colours baked in (per-screen
   palette, `Slipstream/TMP Bitmap Palette`), a `TextMeshProUGUI` + `TmpFontHydrator` reading the
   `.ST` tag at runtime (done); the SDF path is never used, since the original has no outlines;
4. **cutscenes** — done: `.GDV` decoded at runtime into a `RenderTexture`, with the replacement order
   of [video.md](./video.md) so a licensed upscale or an own clip drops in without a code change; the
   sound is accepted by playback.  The `.HMP` music is exported as General MIDI for listening and
   arranging - Unity has no MIDI importer, so it is not a baked asset;
5. **audio samples** — done: `.SMP` decodes as raw 8-bit unsigned PCM at the game's 11 025 Hz
   ([formats/smp.md](./formats/smp.md)), bakes as a lossless PCM `AudioClip` under `Sounds/`, and
   `SoundHydrator` rebuilds it in the player through the same `SoundClip.Build` the bake uses;
6. **ships assembled** — done: `ArtAssembly` + `ShipAssemblyBuilder` + `ShipAssemblyHydrator`, eleven
   `Assemblies/<id>.prefab` and `34_AssemblyPreview.unity` ([assemblies.md](./assemblies.md));
   **tracks** — done: `TrackMeshBuilder` + `TrackMeshHydrator`, ten `Tracks/<id>.prefab` and
   `35_TrackPreview.unity` ([formats/trc-geometry.md](./formats/trc-geometry.md)).  `.TRK` / `.CAM` /
   `.ANN` stay open: they are the renderer's culling tree and scripts, not assets to bake.

## 10. Limits, stated up front

* baked assets are machine-local and regenerable; **never hand-edit them**, the baker overwrites them;
* a generated asset may never live outside `Assets/Generated/`, or the strip will not see it;
* one material asset per (palette, library, name) — hundreds of small files, not one per object;
* the editor mesh and the runtime mesh are the same code path today, but nothing stops a future
  optimiser from splitting them — if it does, the parity test is what fails.
