# The asset pipeline: baked in the Editor, stripped from the build, rehydrated at runtime

The project must *feel* like a normal Unity project: a `Mesh` you can select on a `MeshFilter` and
move, a `Material` you can tune in the Inspector, a `Sprite` on an `Image` inside a real `Canvas`, a
prefab you drop into a scene.  At the same time the player may not contain a single byte of the
original data ([unity-plan.md](./unity-plan.md) §3.4) and the build audit is a test, not a promise
(§3.5).  This document is how both hold at once.

Status: **ships and sprites verified end to end 2026-12-07** - baked, stripped (692 packed assets,
0 from `Assets/Generated/` over the six build scenes), and rehydrated in a player build: the ship logs `RACER0.SHP -> 866
vertices, 9 material slots` and the Canvas logs `GREMLOGO.SPR -> 320x200 RawImage texture`, with the
same palette indices the Editor shows.  The `.ST0`/`.ST1`/`.ST2`/`.ART` screens and the fonts arrive
with their decoders ([tier-b-plan.md](./formats/tier-b-plan.md)).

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
| `Materials/<paletteId>/<materialId>/<Name>.mat` | `PaletteLit` material with the LUT and `_PaletteIndex` | `MaterialFile` record → `ShpMeshBuilder.NearestPaletteIndex` |
| `Sprites/<id>.asset` | RGBA32 `Texture2D`, point-sampled, rows flipped to Unity's origin | `SpriteFile.ToRgb` through the sprite's own palette or a fallback `.PAL` |
| `Fonts/<id>.asset` | static bitmap `TMP_FontAsset`: one glyph per character (rect, metrics, the `.FNT` table's advance), material, **no atlas** | `TmpFontBuilder.Build` over `FontFile` |
| `Fonts/<id>.atlas.asset` | `Alpha8` glyph atlas, a fixed 16-cell-per-row grid, each cell inside a transparent one-texel border, point-sampled | `TmpFontBuilder.BuildAtlas` over `FontFile` |
| `Prefabs/<id>.prefab` | `MeshFilter` + `MeshRenderer` + `ShipMeshHydrator` (ids set) | the two above |
| `bake.json` | the manifest: every id, its asset GUIDs, the source archive hash, the counts | the run |

One bake of the current data writes **280 meshes, 10 palettes, 40 materials, 143 ship prefabs, 5
screens and 18 fonts** (the 320×200 images that carry their own palette: `BESTBACK`, `CONNECT`,
`GREMLOGO`, `MAINMENU`, `TITLE`; any other `.SPR` bakes through `ContentBaker.BakeSprite`).  A mesh
that no prefab uses is still a `Mesh` asset you can drop on a `MeshFilter`; only the prefabs come with
the material slots already wired.  Each font is two files, keyed `<id>#font` (metrics) and
`<id>#fontatlas` (pixels), so `bake.json` names both GUIDs and a missing half is reported by name.

The font is the one asset that is deliberately split in two, and the split *is* the design: the font
asset carries the metrics (rects, advances, line height) and never a texture, so it is allowed to
ship, while the atlas is a separate texture file that only a scene field references, so the strip
takes it out of the player.  On first run `TmpFontHydrator` rebuilds the atlas from the user's `.FNT`
and hands it to a **runtime copy** of the shipped metrics — the shipped rects name cells of the fixed
atlas grid, so they still land on the rebuilt pixels (section 6).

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

The rule is a folder prefix rather than a per-type hook, so it covers meshes and materials today and
sprites, fonts and audio the day their bakes exist, without touching the stripper.  There is exactly
**one named exception**, in `GeneratedAssets.IsGenerated`: a `TMP_FontAsset` that holds no pixels —
no atlas texture, and a material with no main texture — is not stripped.  That is the shipped
metrics-only font of section 4; anything else under the baked root, the font atlas included, is still
nulled.  `BuildAudit.IsAllowedBakedAsset` applies the same predicate to the build report, so the audit
and the stripper cannot disagree about what a "font" is.

## 6. Rehydration at runtime

`ContentHydrator` already stores only the id (`racer0.shp`); `ShipMeshHydrator` rebuilds the mesh,
the LUT and the materials when `sharedMesh` is missing.  In the Editor the baked asset is present, so
the same component has nothing to do and the scene shows the real ship — which is the point of the
whole arrangement.

* **Play Mode** uses the baked assets by default (fast, no extraction).  A `RuntimePath` toggle on the
  hydrator (serialised `runtimePath`, settable from code) forces the shipping path so it can be
  exercised without building.
* **In the player** the reference is null and the hydrator fills it from `ContentRuntime`.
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
  the full `RACER0.SHP -> 866 vertices, 9 material slots`.
* **A player without a settings asset still needs a source.** Nothing ships a `ContentSettings`
  (`Resources.Load` finds none) until the first-run setup exists, so `ContentPreview` falls back to an
  in-memory settings object when `SLIP_CONTENT_SOURCE` is set.  That is how the player probe (section
  7) opens the user's folder.
* **UI is the same machinery.**  `SceneBuilder.BuildUiPreview` writes `31_UiPreview.unity`: a plain
  `Canvas` (Screen Space Overlay, 320×200 reference) with a `RawImage` whose texture is the baked
  `Sprites/gremlogo.spr.asset`, plus a `SpriteHydrator` carrying the id.  In the Editor that is an
  ordinary Canvas you can move and resize; the strip nulls the texture and the hydrator rebuilds it
  (`SpriteRenderer` works the same way - the component checks for either).
* **Text is TextMeshPro, on a bitmap font asset.**  `TmpFontBuilder` turns a decoded `.FNT` into a
  TMP font asset on TMP's *bitmap* path — `AtlasPopulationMode.Static` with `GlyphRenderMode.RASTER`
  and the `TextMeshPro/Mobile/Bitmap` shader — because that is exactly what the original data is:
  pixels, no outlines.  One glyph per character code, the cell as the glyph rect, the `.FNT` table's
  own advance, one `Alpha8` texel per glyph pixel (255 for ink) so the text colour tints it like the
  game's flat blitter.  The atlas is a deterministic 16-cells-per-row grid — every cell the glyph's
  18×13 box inside a transparent one-texel border — which is what lets a shipped rect survive a
  rebuild.  The border is not cosmetic: TMP's bitmap shader declares no `_Padding` property, so
  `ShaderUtilities.GetPadding` returns 1 and TMP draws (and samples) each rect one pixel wider on
  every side; without the border that pixel is the next cell's first column and neighbouring glyphs
  bleed into each other.  `TmpFontHydrator` sits next to the `TextMeshProUGUI`, holds the id
  (`menufont.fnt`), the baked metrics asset, the baked atlas, and — optionally — a `.ST` entry plus tag,
  so the string comes from the localised table instead of being copied into the scene (`mainmenu.st0` /
  `OPT1` is "One Player").  The load never mutates a baked asset: it clones the metrics, gives the clone
  its own material, rebuilds the atlas from the user's entry when the baked one is gone, and assigns
  that.  In the Editor the baked atlas is present, so the same component shows real text with no content
  source open; `ForceRuntimePath` runs the shipping path in the Editor, and the probe recorded
  `TmpFontHydrator: MENUFONT.FNT -> 320x120 atlas on menufont.fnt (runtime)`.  The load ends with a
  forced mesh and canvas rebuild, because outside play mode nothing else repaints the label after it.

### Seeing each of the three levels yourself

The pipeline has three states and each one is one action away.  All of them need a content source
(`Slipstream > Extract original content…` sets `ContentSettings.sourcePath`; the `.ST` string and the
`.FNT` bytes come from the user's copy, never from the scene):

| level | how | what it proves |
|---|---|---|
| **Editor, baked atlas** | open `Assets/Scenes/31_UiPreview.unity`; the labels fill in on their own | the bake is complete and the scene is authorable - move the label, change its colour, resize the canvas |
| **Play Mode, rebuilt atlas** | tick **Runtime Path** on a label's `TmpFontHydrator`, then enter Play Mode (or call `Reload()` from code); the console logs the atlas size | the player's path: pixels come from the `.FNT`, the metrics from the scene, and neither the baked atlas nor the baked texture is touched |
| **a stripped player** | `unity command build run --target StandaloneWindows64 --output-path <…>\build\Slipstream.exe --confirm true`, then run it with `SLIP_CONTENT_SOURCE=<repo>\res\game` | the strip: the scene ships ids, the atlas is rebuilt on first run, `BuildAudit` stays clean |

Two traps worth knowing, both hit while building this:

* **never assign the baked font asset to `TMP_Text.font` by hand.**  It is metrics-only by design, so
  TMP has no atlas to sample and draws solid blocks; the hydrator is what turns it into a drawable font
  (a runtime copy with an atlas).  An assigned-by-hand reference would also be nulled by the strip, so
  the label would be blank in the player even after the Editor looked fine.
* **the two font files are not one asset.**  `Assets/Generated/Fonts/menufont.fnt.asset` is the metrics
  (what the scene references and what ships), `menufont.fnt.atlas.asset` is the pixels (what the strip
  removes).  Selecting the atlas shows the glyph grid; selecting the font asset shows a glyph table and
  no texture, which is the intended state, not a broken bake.

## 7. Audit and tests

| check | kind | what it pins |
|---|---|---|
| build report | audit | no packed asset under `Assets/Generated/` but a **metrics-only** TMP font asset (measured: **693 packed assets, 0 generated** across six scenes before the font pipeline; the packed UI scene now holds the font table in 20 KB and no atlas texture) |
| `tracked-generated` | audit | nothing under `Assets/Generated/` is tracked by git |
| bake → strip → rehydrate parity, mesh | EditMode test | the rehydrated mesh equals the baked one: vertex count, submesh count, bounds, per-group palette index (RACER0: 866 / 9) |
| bake → strip → rehydrate parity, sprite | EditMode test | the baked texture and `SpriteTexture.Build` over the same entry are pixel-for-pixel equal, and its GUID is `GuidFor("<id>#sprite")` |
| bake → strip → rehydrate parity, font | EditMode test | the baked `TMP_FontAsset` and `TmpFontBuilder.Build` over the same entry agree on **every glyph rect and advance**, the asset holds no atlas texture and its material no texture, the separate atlas matches `TmpFontBuilder.BuildAtlas` **pixel for pixel**, and the two GUIDs are `GuidFor("<id>#font")` / `GuidFor("<id>#fontatlas")` |
| the shipped metrics | EditMode test | with only the metrics asset present (the player's state), the hydrator rebuilds the atlas, the text draws from a runtime copy with its own material, and `'O'` still has rect `AtlasRect` and advance 11 — the baked asset stays metrics-only |
| text on the Canvas | EditMode test | the hydrator reads `mainmenu.st0`/`OPT1` into "One Player", assigns a 320×120 point-filtered atlas, and the font's advance for `O` is the table's 11 |
| atlas padding | EditMode test | every cell is the `.FNT` box (pixel for pixel) inside a transparent one-texel border - the border is the 1 px TMP samples past each rect, so a neighbour can never bleed in |
| strip leaves the ids | EditMode test | a stripped scene still names every content id, loses the baked material, the baked `RawImage` texture and the **font atlas**, keeps the **metrics-only font asset**, and keeps a runtime-created material |
| player rehydration | manual probe, recorded | a build of the stripped ship scene logs `RACER0.SHP -> 866 vertices, 9 material slots (…REDMETAL x119 @119…)`; a build of the stripped UI scene logs `GREMLOGO.SPR -> 320x200 RawImage texture (own palette)`; the font path logs `TmpFontHydrator: MENUFONT.FNT -> 320x120 atlas on menufont.fnt (runtime)` |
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
2. **sprites and UI** — `SpriteFile` + `SpriteTexture` + `SpriteHydrator`, a real `Canvas` with a
   `RawImage` in `31_UiPreview.unity` (done for `.SPR`); the `.ST0`/`.ST1`/`.ST2`/`.ART` screens need
   their decoders first;
3. **fonts** — `.FNT` → a TMP bitmap font asset (metrics, ships) plus its atlas (pixels, stripped and
   rebuilt at first run), a `TextMeshProUGUI` + `TmpFontHydrator` reading the `.ST` tag at runtime
   (done); the SDF path is not used and never will be, since the original has no outlines;
4. **cutscenes** — `.GDV` decoded at runtime into a `RenderTexture`, with the replacement order of
   [video.md](./video.md) so a licensed upscale or an own clip drops in without a code change;
5. **scenery** — `.TRK` / `.CAM` / `.ANN`, the riskiest and least necessary.

## 10. Limits, stated up front

* baked assets are machine-local and regenerable; **never hand-edit them**, the baker overwrites them;
* a generated asset may never live outside `Assets/Generated/`, or the strip will not see it;
* one material asset per (palette, library, name) — hundreds of small files, not one per object;
* the editor mesh and the runtime mesh are the same code path today, but nothing stops a future
  optimiser from splitting them — if it does, the parity test is what fails.
