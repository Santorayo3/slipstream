// The bake step of docs/asset-pipeline.md section 4: turn the extracted cache into real Mesh, Texture2D,
// Material and prefab assets under Assets/Generated/, so a scene references them like any Unity asset.
//
// Two rules hold the design together:
//   * every asset gets the *deterministic* GUID derived from its content id, so a scene committed with
//     the reference reconnects on every machine and after every re-bake;
//   * the geometry comes from ShpMeshBuilder - the same call the runtime hydrator makes - so the Editor
//     mesh and the player mesh cannot drift.  AssetPipelineTests compares the two.
//
//   Slipstream > Bake > Everything                  (menu)
//   Slipstream.Editor.ContentBaker.BakeAll()        (script / CLI, returns a BakeReport)
//   Slipstream.Editor.ContentBaker.Bake(part, ...)  (only what changed: BakeTracks(new[]{"can"}))
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Slipstream.Content;
using Slipstream.Game;
using UnityEditor;
using UnityEngine;

namespace Slipstream.Editor
{
    public sealed class BakeReport
    {
        public readonly List<string> Problems = new List<string>();
        public readonly List<BakeEntry> Entries = new List<BakeEntry>();

        public int Meshes;
        public int Palettes;
        public int Materials;
        public int Prefabs;
        public int Assemblies;
        public int Sprites;
        public int Fonts;
        public int Sounds;
        public int Music;
        public int Tracks;

        public bool Ok => Problems.Count == 0;

        public string Summary
        {
            get
            {
                var text = new StringBuilder();
                text.Append("bake: ").Append(Ok ? "ok" : "failed")
                    .Append(" (").Append(Meshes).Append(" meshes, ").Append(Palettes).Append(" palettes, ")
                    .Append(Materials).Append(" materials, ").Append(Prefabs).Append(" prefabs, ")
                    .Append(Assemblies).Append(" assemblies, ").Append(Tracks).Append(" tracks, ")
                    .Append(Sprites).Append(" sprites, ")
                    .Append(Fonts).Append(" fonts, ")
                    .Append(Sounds).Append(" sounds, ").Append(Music).Append(" music)");
                foreach (string problem in Problems) text.Append("\n  ").Append(problem);
                return text.ToString();
            }
        }
    }

    /// <summary>One written asset: the content id it belongs to, what it is, where it went, and its GUID key.</summary>
    public readonly struct BakeEntry
    {
        public BakeEntry(string id, string kind, string path, string key)
        {
            Id = id;
            Kind = kind;
            Path = path;
            Key = key;
        }

        public string Id { get; }
        public string Kind { get; }
        public string Path { get; }
        public string Key { get; }
    }

    /// <summary>
    /// What a bake run covers.  The parts depend on each other (a track material samples the track's
    /// palette and its `.SPR` pictures), so <see cref="ContentBaker.Bake"/> always bakes the palettes and,
    /// when it bakes tracks, the pictures those tracks' materials name - the parts only say what the run is
    /// *about*, not what it is allowed to touch.
    /// </summary>
    [Flags]
    public enum BakePart
    {
        None = 0,
        Sprites = 1,
        Ships = 2,        // .SHP meshes, the race ships' prefabs and the .ART assemblies
        Fonts = 4,
        Tracks = 8,
        Sounds = 16,
        Music = 32,
        All = Sprites | Ships | Fonts | Tracks | Sounds | Music
    }

    public static class ContentBaker
    {
        /// <summary>The .MAT library a ship's material names resolve against.</summary>
        public const string ShipMaterialLibrary = "cars.mat";

        /// <summary>The palette a baked ship is shaded with (the LUT is per track, so this is a choice).</summary>
        public const string ShipPalette = "norway.pal";

        /// <summary>
        /// The palette generic effects use when neither the sprite nor its group names one.  The runtime
        /// path can still be given the track/menu palette per scene through
        /// <see cref="Slipstream.Game.SpriteHydrator"/>; this is the Editor preview.
        /// </summary>
        public const string SpriteDefaultPalette = SpritePaletteTable.DefaultPalette;

        [MenuItem("Slipstream/Bake/Everything")]
        public static void BakeFromMenu()
        {
            var report = BakeAll();
            if (report.Ok) Debug.Log(report.Summary);
            else Debug.LogError(report.Summary);
        }

        [MenuItem("Slipstream/Bake/Only the CAN track (the race scene)")]
        public static void BakeRaceTrackFromMenu()
        {
            var report = BakeTracks(new[] { "can" });
            if (report.Ok) Debug.Log(report.Summary);
            else Debug.LogError(report.Summary);
        }

        [MenuItem("Slipstream/Bake/Only the sprites")]
        public static void BakeSpritesFromMenu()
        {
            var report = Bake(BakePart.Sprites);
            if (report.Ok) Debug.Log(report.Summary);
            else Debug.LogError(report.Summary);
        }

        [MenuItem("Slipstream/Export music as MIDI")]
        public static void ExportMusicFromMenu()
        {
            var report = ExportMusic();
            if (report.Ok) Debug.Log(report.Summary);
            else Debug.LogError(report.Summary);
        }

        /// <summary>
        /// Bakes everything: every .SHP mesh, every .PAL LUT, the race ships' prefabs and the .ART
        /// assemblies, every .SPR, .FNT, every track, every .SMP and the .HMP music.  Needs the extracted
        /// cache (Slipstream > Extract original contentâ€¦) and never reads res/game.
        /// <paramref name="sourcePath"/> is for tools and tests: it overrides the settings for this call
        /// only and is not saved, so a machine path never lands in the committed settings asset.
        /// </summary>
        public static BakeReport BakeAll(string materialId = ShipMaterialLibrary, string paletteId = ShipPalette,
                                         string sourcePath = null) =>
            Bake(BakePart.All, materialId, paletteId, sourcePath);

        /// <summary>
        /// Bakes the tracks named in <paramref name="tracks"/> ("can", "norway"), each with the palette it
        /// samples and the `.SPR` pictures its .MAT records name - nothing else.  This is the run a mesh or
        /// material change needs, and it is a fraction of <see cref="BakeAll"/>.
        /// </summary>
        public static BakeReport BakeTracks(string[] tracks, string sourcePath = null) =>
            Bake(BakePart.Tracks, ShipMaterialLibrary, ShipPalette, sourcePath, tracks);

        /// <summary>
        /// Bakes the parts named by <paramref name="parts"/>.  The palettes are always baked (every other
        /// part samples them and there are a dozen), and when the run includes tracks, the pictures those
        /// tracks' materials name are baked too - a track material is a baked `.SPR` texture asset, so a
        /// track baked without them falls back to its flat palette colour.
        ///
        /// <paramref name="names"/> narrows the run to content whose file name matches ("can" bakes CAN's
        /// track and CAN's sprites, not NORWAY's); null or empty means every entry of those parts.  Only a
        /// full run (<see cref="BakePart.All"/>, no names) rewrites the bake manifest, because that record
        /// describes the whole generated tree.
        /// </summary>
        public static BakeReport Bake(BakePart parts, string materialId = ShipMaterialLibrary,
                                      string paletteId = ShipPalette, string sourcePath = null,
                                      string[] names = null)
        {
            var report = new BakeReport();

            var opened = OpenStore(sourcePath);
            if (!opened.Ok)
            {
                report.Problems.Add("no content source: " + opened.Problem);
                return report;
            }

            var store = opened.Value;
            var paletteIds = new List<ContentId>();
            var meshIds = new List<ContentId>();
            foreach (ContentId id in store.Registry.Ids)
            {
                if (HasExtension(id, ".pal")) paletteIds.Add(id);
                else if (HasExtension(id, ".shp")) meshIds.Add(id);
            }
            paletteIds.Sort();
            meshIds.Sort();

            foreach (string folder in new[] { "", "Meshes", "Palettes", "Materials", "Prefabs", "Assemblies", "Tracks", "Sprites", "Fonts", "Sounds", "Music" })
                EnsureFolder(ContentPaths.BakedPath(folder));

            var palettes = new Dictionary<ContentId, PaletteFile>();
            var luts = new Dictionary<ContentId, Texture2D>();
            foreach (ContentId id in paletteIds)
            {
                var palette = ReadPalette(store, id, report);
                if (palette == null) continue;

                palettes[id] = palette;
                var texture = ShpMeshBuilder.PaletteTexture(palette, id.FileName + " palette");
                string path = ContentPaths.BakedPath("Palettes", id.Value + ".asset");
                if (WriteAsset(texture, path, id.Value, id.Value + "#palette", "palettes", report)) report.Palettes++;
                var lut = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                if (lut != null) luts[id] = lut;
            }

            ContentId materialContentId, paletteContentId;
            ContentId.TryParse(materialId, out materialContentId);
            ContentId.TryParse(paletteId, out paletteContentId);

            if ((parts & BakePart.Ships) != 0)
                BakeShipMeshes(store, meshIds, paletteId, materialId, paletteContentId, materialContentId,
                               luts, parts, report);

            if ((parts & BakePart.Fonts) != 0)
                foreach (ContentId id in store.Registry.Ids)
                    if (HasExtension(id, ".fnt") && MatchesName(id, names)) BakeFont(store, id, report);

            // The sprites come before the tracks: a track material is a baked `.SPR` texture asset.  A run
            // that is only about tracks bakes exactly the pictures those tracks' .MAT records name; a run
            // that includes the sprites bakes all of them.
            var tracks = (parts & BakePart.Tracks) != 0 ? SelectTracks(store, names) : null;
            if ((parts & BakePart.Sprites) != 0 || tracks != null)
                BakeSprites(store, (parts & BakePart.Sprites) != 0 ? null : TrackTextureIds(store, tracks, report),
                            report);

            if (tracks != null) BakeTracks(store, palettes, luts, tracks, report);

            if ((parts & BakePart.Sounds) != 0) BakeSounds(store, report);

            if ((parts & BakePart.Music) != 0) BakeMusic(store, report);

            bool full = parts == BakePart.All && (names == null || names.Length == 0);
            if (full && report.Ok) WriteBakeManifest(store, report);
            return report;
        }

        /// <summary>
        /// Every .SHP mesh and the race ships: their prefabs, their materials and the .ART assemblies built
        /// on those meshes.
        /// </summary>
        static void BakeShipMeshes(ContentStore store, List<ContentId> meshIds, string paletteId, string materialId,
                                   ContentId paletteContentId, ContentId materialContentId,
                                   Dictionary<ContentId, Texture2D> luts, BakePart parts, BakeReport report)
        {
            MaterialFile materials = store.Registry.Contains(materialContentId)
                ? ReadMaterials(store, materialContentId, report)
                : null;
            Texture2D shipLut;
            luts.TryGetValue(paletteContentId, out shipLut);

            var materialSlots = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);
            var builtMeshes = new Dictionary<string, ShpMeshResult>(StringComparer.OrdinalIgnoreCase);
            var meshAssets = new Dictionary<string, Mesh>(StringComparer.OrdinalIgnoreCase);

            foreach (ContentId id in meshIds)
            {
                byte[] bytes;
                ContentProblem problem;
                if (!store.TryRead(id, out bytes, out problem))
                {
                    report.Problems.Add(id.Value + ": " + problem);
                    continue;
                }

                var shape = ShpFile.Parse(bytes, id.FileName);
                if (!shape.Ok)
                {
                    report.Problems.Add(id.Value + ": " + shape.Problem);
                    continue;
                }

                var built = ShpMeshBuilder.Build(shape.Value, materials, id.FileName);
                var mesh = built.Mesh;
                mesh.name = id.FileName;
                string meshPath = ContentPaths.BakedPath("Meshes", id.Value + ".asset");
                if (WriteAsset(mesh, meshPath, id.Value, id.Value, "meshes", report)) report.Meshes++;

                builtMeshes[id.Name] = built;
                meshAssets[id.Name] = mesh;

                if (!IsRaceShip(id)) continue;

                var meshAsset = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
                var slots = new Material[built.Groups.Count];
                for (int i = 0; i < built.Groups.Count; i++)
                {
                    var group = built.Groups[i];
                    string key = paletteId + "#" + materialId + "#" + group.Name;
                    Material material;
                    if (!materialSlots.TryGetValue(key, out material))
                    {
                        material = BakeMaterial(paletteContentId, materialContentId, group.Name, group.PaletteIndex,
                                                shipLut, report);
                        // a .SHP solid's colour is its record's shade ramp walked by the face normal
                        // (ShipShading), not one fixed index; the shape drawer culls back faces
                        ShipShading.Configure(material, group);
                        material.SetFloat(ShpMaterialBuilder.CullProperty, ShpMaterialBuilder.BackFaceCull);
                        materialSlots[key] = material;
                    }
                    slots[i] = material;
                }

                BakePrefab(id, meshAsset, slots, materialId, paletteId, report);
            }

            BakeAssemblies(store, paletteId, materialId, paletteContentId, materialContentId, shipLut,
                           builtMeshes, meshAssets, materialSlots, report);
        }

        /// <summary>
        /// Bakes the .SPR entries, either all of them (<paramref name="only"/> null) or just those ids.  The
        /// walk is over the whole archive even when a handful is baked, because a picture's palette is the
        /// palette of the screen it belongs to: the nearest preceding sprite that carries one.  Filtering
        /// before that walk would give the same picture a different palette than the full bake.
        /// </summary>
        static void BakeSprites(ContentStore store, HashSet<ContentId> only, BakeReport report)
        {
            PaletteFile defaultSpritePalette = ResolvePaletteSource(store, SpriteDefaultPalette);
            if (defaultSpritePalette == null)
                report.Problems.Add("the default sprite palette " + SpriteDefaultPalette + " is missing");

            // The archive is in load order: a screen's small sprites follow that screen's embedded
            // palette, so the nearest preceding palette is the right fallback for groups the table
            // does not name (BESTF* follow BESTBACK, DRIVER0A follows DRIVER0, ...).
            PaletteFile nearestScreenPalette = null;
            foreach (ContentId id in store.Registry.Ids)
            {
                if (!HasExtension(id, ".spr")) continue;

                byte[] bytes;
                ContentProblem problem;
                if (!store.TryRead(id, out bytes, out problem))
                {
                    report.Problems.Add(id.Value + ": " + problem);
                    continue;
                }

                var parsed = SpriteFile.Parse(bytes, id.FileName);
                if (!parsed.Ok)
                {
                    report.Problems.Add(id.Value + ": " + parsed.Problem);
                    continue;
                }

                var sprite = parsed.Value;
                if (sprite.Palette != null)
                {
                    nearestScreenPalette = sprite.Palette;
                    if (only == null || only.Contains(id)) BakeSprite(id, sprite, null, report);
                    continue;
                }

                if (only != null && !only.Contains(id)) continue;
                PaletteFile palette = ResolvePaletteSource(store, SpritePaletteTable.SourceFor(id));
                if (palette == null) palette = nearestScreenPalette;
                if (palette == null) palette = defaultSpritePalette;
                BakeSprite(id, sprite, palette, report);
            }
        }

        /// <summary>
        /// The tracks a run is about: the ten the game races (<see cref="ContentRequirements.TrackNames"/>),
        /// narrowed to those whose name matches.  The archive holds the tracks by entry name, but the table
        /// of "which ten exist" is the game's, so it stays the source of the list.
        /// </summary>
        static List<ContentId> SelectTracks(ContentStore store, string[] names)
        {
            var tracks = new List<ContentId>();
            foreach (string trackName in ContentRequirements.TrackNames)
            {
                var id = ContentId.FromEntry(trackName, ".TRD");
                if (!store.Registry.Contains(id) || !MatchesName(id, names)) continue;
                tracks.Add(id);
            }
            return tracks;
        }

        /// <summary>
        /// The .SPR entries a track's materials name, resolved to the member the mesh picks - the pictures
        /// that must exist as baked textures before the track's materials can use them.
        /// </summary>
        static HashSet<ContentId> TrackTextureIds(ContentStore store, List<ContentId> tracks, BakeReport report)
        {
            var wanted = new HashSet<ContentId>();
            foreach (ContentId track in tracks)
            {
                var materials = ReadMaterials(store, ContentId.FromEntry(track.Name, ".MAT"), report);
                if (materials == null) continue;
                foreach (var record in materials.Materials)
                {
                    if (string.IsNullOrEmpty(record.TextureName)) continue;
                    var member = TextureFamily.Resolve(store.Registry, record.TextureName);
                    if (member.HasValue) wanted.Add(member.Value);
                }
            }
            return wanted;
        }

        static bool MatchesName(ContentId id, string[] names)
        {
            if (names == null || names.Length == 0) return true;
            foreach (string name in names)
                if (string.Equals(id.Name, name, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(id.FileName, name, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        /// <summary>
        /// Exports the .HMP music entries as General MIDI files under Assets/Generated/Music, without
        /// touching the rest of the bake.  The player build never uses them - they are for listening
        /// to, and arranging, the original soundtrack (docs/formats/hmp.md).
        /// </summary>
        public static BakeReport ExportMusic(string sourcePath = null)
        {
            var report = new BakeReport();

            var opened = OpenStore(sourcePath);
            if (!opened.Ok)
            {
                report.Problems.Add("no content source: " + opened.Problem);
                return report;
            }

            EnsureFolder(ContentPaths.BakedPath("Music"));
            BakeMusic(opened.Value, report);
            return report;
        }

        static ContentResult<ContentStore> OpenStore(string sourcePath)
        {
            var settings = ContentSetup.GetOrCreateSettings();
            string previousSource = settings.SourcePath;
            string previousCache = settings.CacheRootOverride;
            if (!string.IsNullOrEmpty(sourcePath)) settings.SetPaths(sourcePath, previousCache);
            try
            {
                return ContentRuntime.Initialize(settings);
            }
            finally
            {
                settings.SetPaths(previousSource, previousCache);
            }
        }

        /// <summary>
        /// Bakes every .ART as an assembly prefab under Assemblies/: the node tree the game walks, each
        /// placed mesh as a MeshFilter/MeshRenderer child and each mount point as an empty transform, all
        /// built by ShipAssemblyBuilder - the same call ShipAssemblyHydrator makes in the player.
        /// </summary>
        static void BakeAssemblies(ContentStore store, string paletteId, string materialId,
                                   ContentId paletteContentId, ContentId materialContentId, Texture2D lut,
                                   Dictionary<string, ShpMeshResult> builtMeshes, Dictionary<string, Mesh> meshAssets,
                                   Dictionary<string, Material> materialSlots, BakeReport report)
        {
            foreach (ContentId id in store.Registry.Ids)
            {
                if (!HasExtension(id, ".art")) continue;

                byte[] bytes;
                ContentProblem problem;
                if (!store.TryRead(id, out bytes, out problem))
                {
                    report.Problems.Add(id.Value + ": " + problem);
                    continue;
                }

                var parsed = ArtFile.Parse(bytes, id.FileName);
                if (!parsed.Ok)
                {
                    report.Problems.Add(id.Value + ": " + parsed.Problem);
                    continue;
                }

                var assembly = ArtAssembly.Create(parsed.Value);
                var problems = new List<string>();

                Mesh MeshFor(string meshName)
                {
                    if (meshAssets.TryGetValue(meshName, out var known)) return known;
                    return null;
                }

                Material[] MaterialsFor(string meshName)
                {
                    if (!builtMeshes.TryGetValue(meshName, out var built)) return null;
                    var slots = new Material[built.Groups.Count];
                    for (int i = 0; i < built.Groups.Count; i++)
                    {
                        var group = built.Groups[i];
                        string key = paletteId + "#" + materialId + "#" + group.Name;
                        if (!materialSlots.TryGetValue(key, out var material))
                        {
                            material = BakeMaterial(paletteContentId, materialContentId, group.Name,
                                                    group.PaletteIndex, lut, report);
                            var builtGroup = builtMeshes[meshName].Groups[i];
                            ShipShading.Configure(material, builtGroup);
                            material.SetFloat(ShpMaterialBuilder.CullProperty, ShpMaterialBuilder.BackFaceCull);
                            materialSlots[key] = material;
                        }
                        slots[i] = material;
                    }
                    return slots;
                }

                var host = ShipAssemblyBuilder.Build(assembly, id.Value, MeshFor, MaterialsFor, problems);
                foreach (string partProblem in problems) report.Problems.Add(id.Value + ": " + partProblem);

                var hydrator = host.AddComponent<ShipAssemblyHydrator>();
                hydrator.Configure(id.Value, materialId, paletteId);

                string path = ContentPaths.BakedPath("Assemblies", id.Value + ".prefab");
                AssetDatabase.DeleteAsset(path);
                PrefabUtility.SaveAsPrefabAsset(host, path);
                UnityEngine.Object.DestroyImmediate(host);

                string keyName = id.Value + "#assembly";
                if (!WriteMetaGuid(path, ContentId.GuidFor(keyName), report)) continue;
                report.Assemblies++;
                report.Entries.Add(new BakeEntry(id.Value, "assemblies", path, keyName));
            }
        }

        /// <summary>
        /// Bakes each selected track as one Mesh, its .MAT materials and a prefab under Tracks/: the slot
        /// graph of the .TRD, the geometry of the .TRC and the library of the .MAT, all through
        /// TrackMeshBuilder - the same call TrackMeshHydrator makes in the player, so the Editor mesh and
        /// the player mesh cannot drift (docs/formats/trc-geometry.md, "the mesh").
        /// </summary>
        static void BakeTracks(ContentStore store, Dictionary<ContentId, PaletteFile> palettes,
                               Dictionary<ContentId, Texture2D> luts, List<ContentId> tracks, BakeReport report)
        {
            foreach (ContentId trackFile in tracks)
            {
                string trackName = trackFile.Name;
                var trackId = ContentId.FromEntry(trackName, ".TRD");
                var geometryId = ContentId.FromEntry(trackName, ".TRC");
                var materialId = ContentId.FromEntry(trackName, ".MAT");
                var paletteId = ContentId.FromEntry(trackName, ".PAL");

                byte[] trdBytes, trcBytes, matBytes;
                ContentProblem problem;
                PaletteFile palette;
                Texture2D lut;
                if (!store.TryRead(trackId, out trdBytes, out problem) ||
                    !store.TryRead(geometryId, out trcBytes, out problem) ||
                    !store.TryRead(materialId, out matBytes, out problem))
                {
                    report.Problems.Add(trackId.Value + ": " + problem);
                    continue;
                }
                if (!palettes.TryGetValue(paletteId, out palette) || !luts.TryGetValue(paletteId, out lut))
                {
                    report.Problems.Add(trackId.Value + ": the palette " + paletteId.Value + " was not baked");
                    continue;
                }

                var graph = TrackSlotGraph.Parse(trdBytes, trackId.FileName);
                if (!graph.Ok) { report.Problems.Add(trackId.Value + ": " + graph.Problem); continue; }

                var scenery = TrackScenery.Parse(trdBytes, trackId.FileName);
                if (!scenery.Ok) { report.Problems.Add(trackId.Value + ": " + scenery.Problem); continue; }

                var materials = MaterialFile.Parse(matBytes, materialId.FileName);
                if (!materials.Ok) { report.Problems.Add(trackId.Value + ": " + materials.Problem); continue; }

                var geometry = TrackGeometry.Parse(trcBytes, TrackMeshBuilder.BoxOffsets(graph.Value, scenery.Value),
                                                   geometryId.FileName, materials.Value);
                if (!geometry.Ok) { report.Problems.Add(trackId.Value + ": " + geometry.Problem); continue; }

                var built = TrackMeshBuilder.Build(graph.Value, geometry.Value, materials.Value, palette,
                                                   trackId.FileName,
                                                   (family, preferTransparent) =>
                                                   {
                                                       // The cut-out member is preferred for *every* panel, not only
                                                       // for the ones a layer is laid on: the shore pictures carry the
                                                       // river as a band of colour (`canfl12`'s blue) and the family's
                                                       // cut-out member is the same shore with that band transparent
                                                       // (`canfl13`), so it is the water that must show through - which
                                                       // does not depend on which of the two panels the file paints first.
                                                       var resolved = TextureFamily.Resolve(
                                                           store.Registry, family,
                                                           id => IsTransparentMember(store, id));
                                                       return resolved.HasValue ? resolved.Value.Value : null;
                                                   }, scenery.Value);
                var mesh = built.Mesh;
                mesh.name = trackId.FileName;
                string meshPath = ContentPaths.BakedPath("Meshes", trackId.Value + ".asset");
                if (!WriteAsset(mesh, meshPath, trackId.Value, trackId.Value, "meshes", report)) continue;
                report.Meshes++;

                var meshAsset = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
                var slots = new Material[built.Groups.Count];
                var byName = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < built.Groups.Count; i++)
                {
                    var group = built.Groups[i];
                    // the overlay variant of a record is a material of its own: same picture, offset depth;
                    // the covered and uncovered variants differ in the picture the family resolved to; and a
                    // strip fill's spans are the same record one ramp entry up or down (PaletteOffset)
                    string label = group.MaterialName + (group.IsDecal ? " (overlay " + group.OverlayOrder + ")" : "") +
                                   (group.PaletteOffset == 0 ? "" : " (" + group.PaletteOffset.ToString("+0;-0") + ")") +
                                   (group.IsShadedFill ? " (shaded)" : "") +
                                   (group.UsesFlatFillShade && !group.IsShadedFill ? " (flat shade)" : "") +
                                   (group.IsCeilingLight ? (group.IsLightPulse ? " (pulse)" : " (pattern)") : "");
                    string key = label + (string.IsNullOrEmpty(group.TextureId) ? "" : " [" + group.TextureId + "]");
                    Material material;
                    if (!byName.TryGetValue(key, out material))
                    {
                        material = BakeMaterial(paletteId, materialId, label, group.PaletteIndex, lut,
                                                report, group.TextureId, TrackMeshBuilder.LayerDepthBias,
                                                group.PaletteTop, group.PaletteOffset,
                                                group.UsesFlatFillShade, group.PaletteBelow,
                                                group.IsCeilingLight, group.IsLightPulse,
                                                group.NoiseMask, group.ViewDepthBias);
                        byName[key] = material;
                    }
                    slots[i] = material;
                }

                var host = new GameObject(trackId.FileName);
                try
                {
                    host.AddComponent<MeshFilter>().sharedMesh = meshAsset;
                    host.AddComponent<MeshRenderer>().sharedMaterials = slots;
                    BakeTrackScenery(host, store, scenery.Value, materials.Value, palette, paletteId, materialId,
                                     trackId, lut, report);
                    host.AddComponent<TrackMeshHydrator>().Configure(trackId.Value, materialId.Value, paletteId.Value);

                    string path = ContentPaths.BakedPath("Tracks", trackId.Value + ".prefab");
                    AssetDatabase.DeleteAsset(path);
                    PrefabUtility.SaveAsPrefabAsset(host, path);
                    string key = trackId.Value + "#track";
                    if (!WriteMetaGuid(path, ContentId.GuidFor(key), report)) continue;
                    report.Entries.Add(new BakeEntry(trackId.Value, "tracks", path, key));
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(host);
                }

                report.Tracks++;
            }
        }

        /// <summary>
        /// Bakes every .SMP as an AudioClip asset: the clip the game's mixer consumes, at the rate the
        /// game's own driver programs (SoundSample.GameSampleRate, proved in docs/formats/smp.md).  The clip
        /// goes through SoundClip.Build - the same call SoundHydrator makes in the player - and gets the
        /// deterministic GUID of its role, so a scene references it and the build strip nulls it like any
        /// other generated asset.
        /// </summary>
        static void BakeSounds(ContentStore store, BakeReport report)
        {
            foreach (ContentId id in store.Registry.Ids)
            {
                if (!HasExtension(id, ".smp")) continue;

                byte[] bytes;
                ContentProblem problem;
                if (!store.TryRead(id, out bytes, out problem))
                {
                    report.Problems.Add(id.Value + ": " + problem);
                    continue;
                }

                var parsed = SoundSample.Parse(bytes, id.FileName);
                if (!parsed.Ok)
                {
                    report.Problems.Add(id.Value + ": " + parsed.Problem);
                    continue;
                }

                string path = ContentPaths.BakedPath("Sounds", id.Value + ".wav");
                if (!WriteBakedFile(SoundClip.ToWave(parsed.Value), path, id.Value, id.Value + "#sound", "sounds", report))
                    continue;

                ConfigureSoundImport(path, report);
                report.Sounds++;
            }
        }

        /// <summary>
        /// Pins the importer of a baked .SMP WAV: uncompressed PCM, decompressed on load, no mono
        /// down-mix and no resampling - the samples the clip returns must be the entry's bytes, which
        /// is what the bake/strip parity test reads back.
        /// </summary>
        static void ConfigureSoundImport(string path, BakeReport report)
        {
            var importer = AssetImporter.GetAtPath(path) as AudioImporter;
            if (importer == null)
            {
                report.Problems.Add(path + ": no AudioImporter was created for the WAV");
                return;
            }

            var settings = importer.defaultSampleSettings;
            bool changed = importer.forceToMono || !settings.preloadAudioData ||
                           settings.loadType != AudioClipLoadType.DecompressOnLoad ||
                           settings.compressionFormat != AudioCompressionFormat.PCM;
            importer.forceToMono = false;
            settings.loadType = AudioClipLoadType.DecompressOnLoad;
            settings.compressionFormat = AudioCompressionFormat.PCM;
            settings.preloadAudioData = true;
            importer.defaultSampleSettings = settings;

            if (changed) importer.SaveAndReimport();
        }

        static void BakeMusic(ContentStore store, BakeReport report)
        {            foreach (ContentId id in store.Registry.Ids)
            {
                if (!HasExtension(id, ".hmp")) continue;

                byte[] bytes;
                ContentProblem problem;
                if (!store.TryRead(id, out bytes, out problem))
                {
                    report.Problems.Add(id.Value + ": " + problem);
                    continue;
                }

                var parsed = HmpFile.Parse(bytes, id.FileName);
                if (!parsed.Ok)
                {
                    report.Problems.Add(id.Value + ": " + parsed.Problem);
                    continue;
                }
                if (!parsed.Value.HasGeneralMidiArrangement)
                {
                    report.Problems.Add(id.Value + ": the sequence lists no General MIDI tracks");
                    continue;
                }

                string path = ContentPaths.BakedPath("Music", id.Value + ".mid");
                if (WriteBakedFile(parsed.Value.ToStandardMidi(), path, id.Value, id.Value + "#music", "music", report))
                    report.Music++;
            }
        }

        static bool IsRaceShip(ContentId id) =>
            id.Name.StartsWith("RACER", StringComparison.OrdinalIgnoreCase);

        static bool HasExtension(ContentId id, string extension) =>
            string.Equals(id.Extension, extension, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Bakes one .SPR as an RGBA texture (alpha from the +0x08 transparent index) and a real Sprite
        /// that references it.  Both assets get the deterministic GUID of their role, so a scene can put
        /// the Sprite on a uGUI Image or a SpriteRenderer and is stripped exactly like a mesh.
        /// </summary>
        public static bool BakeSprite(ContentStore store, ContentId id, PaletteFile fallback, BakeReport report)
        {
            byte[] bytes;
            ContentProblem problem;
            if (!store.TryRead(id, out bytes, out problem))
            {
                report.Problems.Add(id.Value + ": " + problem);
                return false;
            }

            var parsed = SpriteFile.Parse(bytes, id.FileName);
            if (!parsed.Ok)
            {
                report.Problems.Add(id.Value + ": " + parsed.Problem);
                return false;
            }

            var sprite = parsed.Value;
            if (fallback == null)
            {
                fallback = ResolvePaletteSource(store, SpritePaletteTable.SourceFor(id));
                if (fallback == null) fallback = ResolvePaletteSource(store, SpriteDefaultPalette);
            }
            return BakeSprite(id, sprite, fallback, report);
        }

        /// <summary>
        /// True for the family member whose picture carries a transparent palette index - the variant a
        /// surface uses when another layer is laid on top of it (docs/formats/trc-geometry.md, "a surface laid
        /// on another").  The runtime path asks the same question in TrackMeshHydrator.TransparentMember.
        /// </summary>
        static bool IsTransparentMember(ContentStore store, ContentId id)
        {
            byte[] bytes;
            ContentProblem problem;
            if (!store.TryRead(id, out bytes, out problem)) return false;
            var parsed = SpriteFile.Parse(bytes, id.FileName);
            return parsed.Ok && parsed.Value.TransparentIndex >= 0;
        }

        static bool BakeSprite(ContentId id, SpriteFile sprite, PaletteFile fallback, BakeReport report)
        {
            var texture = SpriteTexture.Build(sprite, fallback, id.FileName);
            string texturePath = ContentPaths.BakedPath("Sprites", id.Value + ".texture.asset");
            if (!WriteAsset(texture, texturePath, id.Value, id.Value + "#texture", "sprite textures", report))
                return false;

            var textureAsset = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
            var spriteAsset = SpriteTexture.ToSprite(textureAsset, id.FileName);
            string spritePath = ContentPaths.BakedPath("Sprites", id.Value + ".asset");
            if (!WriteAsset(spriteAsset, spritePath, id.Value, id.Value + "#sprite", "sprites", report))
                return false;

            report.Sprites++;
            return true;
        }

        /// <summary>
        /// A palette source from <see cref="SpritePaletteTable"/>: a .SPR with an embedded palette, or a
        /// .PAL.  A missing or unusable source is quiet - the caller falls back to the nearest screen.
        /// </summary>
        static PaletteFile ResolvePaletteSource(ContentStore store, string source)
        {
            if (string.IsNullOrEmpty(source)) return null;

            ContentId id;
            if (!ContentId.TryParse(source, out id) || !store.Registry.Contains(id)) return null;

            byte[] bytes;
            ContentProblem problem;
            if (!store.TryRead(id, out bytes, out problem)) return null;

            if (HasExtension(id, ".spr"))
            {
                var parsed = SpriteFile.Parse(bytes, id.FileName);
                return parsed.Ok ? parsed.Value.Palette : null;
            }

            var palette = PaletteFile.ParseTrackPalette(bytes, id.FileName);
            if (!palette.Ok) palette = PaletteFile.Parse(bytes, id.FileName);
            return palette.Ok ? palette.Value : null;
        }

        /// <summary>
        /// Bakes one .FNT as a complete TextMeshPro bitmap font asset: the glyph metrics *and* the atlas,
        /// so it can be put on any TMP text in the Editor like a normal font and shows real text there.
        /// The atlas is a sub-asset, so the single GUID derived from "&lt;id&gt;#font" covers both halves.
        /// The build strip then removes the whole asset - the same rule as for a mesh or a sprite - and
        /// the player rebuilds both halves from the user's entry (docs/asset-pipeline.md section 6).
        /// </summary>
        public static bool BakeFont(ContentStore store, ContentId id, BakeReport report)
        {
            byte[] bytes;
            ContentProblem problem;
            if (!store.TryRead(id, out bytes, out problem))
            {
                report.Problems.Add(id.Value + ": " + problem);
                return false;
            }

            var parsed = FontFile.Parse(bytes, id.FileName);
            if (!parsed.Ok)
            {
                report.Problems.Add(id.Value + ": " + parsed.Problem);
                return false;
            }

            UnityEngine.Texture2D atlas;
            var asset = TmpFontBuilder.BuildComplete(parsed.Value, ReadFontPalette(store, id, report), id.FileName, out atlas);
            string path = ContentPaths.BakedPath("Fonts", id.Value + ".asset");
            if (!WriteFontAsset(asset, atlas, path, id.Value, id.Value + "#font", report))
            {
                report.Fonts++;
                return false;
            }

            report.Fonts++;
            return true;
        }

        /// <summary>
        /// The palette this font's glyph indices resolve through: <see cref="FontPaletteTable"/>'s source,
        /// which is a .SPR carrying an embedded palette or a .PAL (the race HUD's SMALLEST text resolves
        /// through the track palette).  Null - ink only - when no source is named or it has no palette.
        /// </summary>
        static PaletteFile ReadFontPalette(ContentStore store, ContentId fontId, BakeReport report)
        {
            string screen = FontPaletteTable.ScreenFor(fontId.Value);
            if (string.IsNullOrEmpty(screen)) return null;

            ContentId screenId;
            if (!ContentId.TryParse(screen, out screenId))
            {
                report.Problems.Add(fontId.Value + ": '" + screen + "' is not a content id");
                return null;
            }

            byte[] bytes;
            ContentProblem problem;
            if (!store.TryRead(screenId, out bytes, out problem))
            {
                report.Problems.Add(fontId.Value + ": no palette screen " + screen + " (" + problem + ")");
                return null;
            }

            if (HasExtension(screenId, ".SPR"))
            {
                var sprite = SpriteFile.Parse(bytes, screenId.FileName);
                if (!sprite.Ok)
                {
                    report.Problems.Add(fontId.Value + ": " + sprite.Problem);
                    return null;
                }
                if (sprite.Value.Palette == null)
                {
                    report.Problems.Add(fontId.Value + ": " + screen + " carries no palette");
                    return null;
                }
                return sprite.Value.Palette;
            }

            var palette = PaletteFile.ParseTrackPalette(bytes, screenId.FileName);
            if (!palette.Ok) palette = PaletteFile.Parse(bytes, screenId.FileName);
            if (palette.Ok) return palette.Value;
            report.Problems.Add(fontId.Value + ": " + palette.Problem);
            return null;
        }

        /// <summary>
        /// Writes a TMP font asset with its atlas and its material as sub-assets.  The atlas joins the
        /// asset only after it exists: Unity nulls a runtime texture reference when the ScriptableObject
        /// is first written, so the reference is set once the sub-asset is there.
        /// </summary>
        static bool WriteFontAsset(TMPro.TMP_FontAsset font, UnityEngine.Texture2D atlas, string path,
                                   string id, string key, BakeReport report)
        {
            if (font == null)
            {
                report.Problems.Add(path + ": nothing to write");
                return false;
            }

            var material = font.material;
            font.atlasTextures = new UnityEngine.Texture2D[1];
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(font, path);
            if (atlas != null)
            {
                atlas.name = font.name + " Atlas";
                AssetDatabase.AddObjectToAsset(atlas, path);
            }
            if (material != null)
            {
                material.name = font.name + " Material";
                AssetDatabase.AddObjectToAsset(material, path);
                font.material = material;
            }
            TmpFontBuilder.AssignAtlas(font, atlas);
            EditorUtility.SetDirty(font);
            if (material != null) EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssets();
            if (!WriteMetaGuid(path, ContentId.GuidFor(key), report)) return false;

            report.Entries.Add(new BakeEntry(id, "fonts", path, key));
            return true;
        }

        static MaterialFile ReadMaterials(ContentStore store, ContentId id, BakeReport report)
        {
            byte[] bytes;
            ContentProblem problem;
            if (!store.TryRead(id, out bytes, out problem))
            {
                report.Problems.Add(id.Value + ": " + problem);
                return null;
            }

            var parsed = MaterialFile.Parse(bytes, id.FileName);
            if (!parsed.Ok)
            {
                report.Problems.Add(id.Value + ": " + parsed.Problem);
                return null;
            }
            return parsed.Value;
        }

        static PaletteFile ReadPalette(ContentStore store, ContentId id, BakeReport report)
        {
            byte[] bytes;
            ContentProblem problem;
            if (!store.TryRead(id, out bytes, out problem))
            {
                report.Problems.Add(id.Value + ": " + problem);
                return null;
            }

            var parsed = PaletteFile.ParseTrackPalette(bytes, id.FileName);
            if (!parsed.Ok) parsed = PaletteFile.Parse(bytes, id.FileName);
            if (!parsed.Ok)
            {
                report.Problems.Add(id.Value + ": " + parsed.Problem);
                return null;
            }
            return parsed.Value;
        }

        static Material BakeMaterial(ContentId paletteId, ContentId materialId, string name, int paletteIndex,
                                     Texture2D lut, BakeReport report, string textureId = null,
                                     float layerDepthBias = 0f, int paletteTop = -1, int paletteOffset = 0,
                                     bool usesFlatFillShade = false, int paletteBelow = 0,
                                     bool lightPattern = false, bool lightPulse = false, int noiseMask = 0,
                                     float viewDepthBias = 0f)
        {
            // A .MAT record that names a texture family gets the baked picture; the rest stay flat
            // palette surfaces (docs/formats/trc-geometry.md, "the texture pass").
            if (!string.IsNullOrEmpty(textureId))
            {
                var textureShader = Shader.Find("Slipstream/PaletteTexturedLit");
                var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(
                    ContentPaths.BakedPath("Sprites", textureId + ".texture.asset"));
                if (textureShader != null && texture != null)
                {
                    var textured = new Material(textureShader) { name = name };
                    textured.SetTexture("_MainTex", texture);
                    // the coincident-surface order is the paint index the mesh carries per panel; the
                    // material supplies the size of one step (no vertex moves)
                    textured.SetFloat("_LayerDepthBias", layerDepthBias);
                    string texturedPath = ContentPaths.BakedPath("Materials", paletteId.Value, materialId.Value,
                                                                 SanitizeFileName(name + " " + textureId) + ".mat");
                    string texturedKey = paletteId.Value + "#" + materialId.Value + "#" + name + "#" + textureId;
                    EnsureFolder(ContentPaths.BakedPath("Materials", paletteId.Value, materialId.Value));
                    if (WriteAsset(textured, texturedPath, texturedKey, texturedKey, "materials", report))
                        report.Materials++;
                    return AssetDatabase.LoadAssetAtPath<Material>(texturedPath);
                }
            }

            var shader = Shader.Find("Slipstream/PaletteLit");
            if (shader == null)
            {
                report.Problems.Add("the Slipstream/PaletteLit shader is missing");
                return null;
            }

            var material = new Material(shader) { name = name };
            if (lut != null) material.SetTexture("_MainTex", lut);
            material.SetFloat("_PaletteIndex", paletteIndex);
            // a track record's bytes are a shade ramp, not a colour: the panel is painted with an index
            // inside [base, top] chosen by the baked slot-light shade (TrackShading.ShadeIndex).  A .SHP
            // solid has no ramp - paletteTop is -1 - and keeps the scene-light shading.
            if (paletteTop >= paletteIndex)
            {
                material.SetFloat("_PaletteTop", paletteTop);
                material.SetFloat("_PaletteOffset", paletteOffset);
                material.SetFloat("_PaletteBelow", paletteBelow);
                material.SetFloat("_UseShadeRamp", 1f);
                material.SetFloat("_UseBakedShade", 1f);
                material.SetFloat("_FlatShadeSource", usesFlatFillShade ? 1f : 0f);
                material.SetFloat("_NoiseMask", noiseMask);
            }
            if (lightPattern)
            {
                // a light pattern (ceiling lights mode 0x01, road cells mode 0x8F): the base index is the
                // named record's +0x10 (already set), the lit one its runtime +0x14 (paletteTop).  Mode
                // 0x1E's refuel quads pulse through the same ramp instead of blinking.
                if (lightPulse)
                {
                    material.SetFloat("_UseLightPulse", 1f);
                }
                else
                {
                    material.SetFloat("_UseLightBlink", 1f);
                    material.SetFloat("_LightLit", paletteTop);
                }
                if (viewDepthBias <= 0f) viewDepthBias = TrackMeshBuilder.LightQuadsLean;
            }
            // a span, a light quad or a later strip pass leans towards the camera by a world distance
            if (viewDepthBias != 0f) material.SetFloat("_ViewDepthBias", viewDepthBias);
            material.SetFloat("_LayerDepthBias", layerDepthBias);

            string folder = ContentPaths.BakedPath("Materials", paletteId.Value, materialId.Value);
            EnsureFolder(folder);
            string path = ContentPaths.BakedPath("Materials", paletteId.Value, materialId.Value,
                                                 SanitizeFileName(name) + ".mat");
            string key = paletteId.Value + "#" + materialId.Value + "#" + name;
            if (WriteAsset(material, path, key, key, "materials", report)) report.Materials++;
            return AssetDatabase.LoadAssetAtPath<Material>(path);
        }

        /// <summary>
        /// Bakes the track's scenery objects (the .TRD's groups naming .SHP shapes: NEWYORK's boats and
        /// Statue of Liberty, CHICAGO's skyscrapers and bridge, ...) as child objects of the track prefab,
        /// placed exactly as TrackMeshHydrator places them at runtime.  Each shape's mesh is the same
        /// ShpMeshBuilder result with the track .MAT's pictures projected into its UVs, and each material
        /// is the same ShpMaterialBuilder choice made persistent for the prefab.
        /// </summary>
        static void BakeTrackScenery(GameObject host, ContentStore store, TrackScenery scenery,
                                     MaterialFile trackMaterials, PaletteFile palette, ContentId paletteId,
                                     ContentId materialId, ContentId trackId, Texture2D lut, BakeReport report)
        {
            if (host == null || scenery == null || scenery.Objects.Count == 0) return;

            var container = new GameObject(TrackSceneryObjectBuilder.ContainerName);
            container.transform.SetParent(host.transform, false);

            var shapes = new Dictionary<string, TrackSceneryShape>(StringComparer.OrdinalIgnoreCase);
            TrackSceneryShape ShapeFor(string shapeName)
            {
                TrackSceneryShape cached;
                if (shapes.TryGetValue(shapeName, out cached)) return cached;
                var made = default(TrackSceneryShape);
                ContentId shapeId;
                byte[] bytes;
                ContentProblem problem = null;
                if (ContentId.TryParse(shapeName, out shapeId) && store.TryRead(shapeId, out bytes, out problem))
                {
                    var shape = ShpFile.Parse(bytes, shapeId.FileName);
                    if (!shape.Ok)
                    {
                        report.Problems.Add(shapeName + ": " + shape.Problem);
                    }
                    else
                    {
                        var builtShape = ShpMeshBuilder.Build(shape.Value, trackMaterials, shapeId.FileName);
                        var slots = new Material[builtShape.Groups.Count];
                        for (int i = 0; i < builtShape.Groups.Count; i++)
                            slots[i] = BakeSceneryMaterial(store, palette, paletteId, materialId, lut,
                                                           trackMaterials, shapeId, builtShape, i, report);
                        var mesh = builtShape.Mesh;
                        mesh.name = shapeId.FileName;
                        string meshPath = ContentPaths.BakedPath("Meshes",
                                                                 shapeId.Value + "." + trackId.Value + ".asset");
                        string meshKey = shapeId.Value + "#scenery#" + trackId.Value;
                        if (WriteAsset(mesh, meshPath, shapeId.Value, meshKey, "meshes", report))
                        {
                            report.Meshes++;
                            var meshAsset = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
                            made = new TrackSceneryShape(meshAsset, slots, shape.Value.ScaleExponent);
                        }
                    }
                }
                else
                {
                    report.Problems.Add(shapeName + ": " + problem);
                }
                shapes[shapeName] = made;
                return made;
            }

            var problems = new List<string>();
            TrackSceneryObjectBuilder.Fill(container.transform, scenery, ShapeFor, problems);
            report.Problems.AddRange(problems);
        }

        static Material BakeSceneryMaterial(ContentStore store, PaletteFile palette, ContentId paletteId,
                                            ContentId materialId, Texture2D lut, MaterialFile trackMaterials,
                                            ContentId shapeId, ShpMeshResult built, int groupIndex,
                                            BakeReport report)
        {
            var group = built.Groups[groupIndex];
            string name = shapeId.FileName + " " + group.Name;
            var record = trackMaterials != null ? trackMaterials.Find(group.Name) : null;
            Texture2D texture = null;
            ContentId? member = null;
            if (record.HasValue && !string.IsNullOrEmpty(record.Value.TextureName))
            {
                member = TextureFamily.Resolve(store.Registry, record.Value.TextureName);
                if (member.HasValue)
                    texture = AssetDatabase.LoadAssetAtPath<Texture2D>(
                        ContentPaths.BakedPath("Sprites", member.Value.Value + ".texture.asset"));
            }

            string folder = ContentPaths.BakedPath("Materials", paletteId.Value, materialId.Value);
            EnsureFolder(folder);

            if (texture != null)
            {
                ShipMeshHydrator.ProjectPicture(built, groupIndex, texture);
                var texturedShader = Shader.Find("Slipstream/PaletteTexturedLit");
                if (texturedShader != null)
                {
                    var textured = new Material(texturedShader) { name = name };
                    textured.SetTexture("_MainTex", texture);
                    textured.SetFloat("_Ambient", 1f);
                    textured.SetFloat("_RecessInMeshUnits", 1f);
                    textured.SetFloat(ShpMaterialBuilder.CullProperty, ShpMaterialBuilder.BackFaceCull);
                    string label = name + " [" + member.Value.Value + "]";
                    string path = ContentPaths.BakedPath("Materials", paletteId.Value, materialId.Value,
                                                         SanitizeFileName(label) + ".mat");
                    string key = paletteId.Value + "#" + materialId.Value + "#scenery#" + label;
                    if (WriteAsset(textured, path, key, key, "materials", report)) report.Materials++;
                    return AssetDatabase.LoadAssetAtPath<Material>(path);
                }
            }

            var shader = Shader.Find("Slipstream/PaletteLit");
            if (shader == null)
            {
                report.Problems.Add("the Slipstream/PaletteLit shader is missing");
                return null;
            }
            var flat = new Material(shader) { name = name };
            if (lut != null) flat.SetTexture("_MainTex", lut);
            ShipShading.Configure(flat, group);
            flat.SetFloat(ShpMaterialBuilder.CullProperty, ShpMaterialBuilder.BackFaceCull);
            string flatPath = ContentPaths.BakedPath("Materials", paletteId.Value, materialId.Value,
                                                     SanitizeFileName(name) + ".mat");
            string flatKey = paletteId.Value + "#" + materialId.Value + "#scenery#" + name;
            if (WriteAsset(flat, flatPath, flatKey, flatKey, "materials", report)) report.Materials++;
            return AssetDatabase.LoadAssetAtPath<Material>(flatPath);
        }

        static void BakePrefab(ContentId id, Mesh mesh, Material[] slots, string materialId, string paletteId,
                               BakeReport report)
        {
            var host = new GameObject(id.FileName);
            try
            {
                var filter = host.AddComponent<MeshFilter>();
                filter.sharedMesh = mesh;

                var renderer = host.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = slots;

                var hydrator = host.AddComponent<ShipMeshHydrator>();
                hydrator.Configure(id.Value, materialId, paletteId);

                string path = ContentPaths.BakedPath("Prefabs", id.Value + ".prefab");
                AssetDatabase.DeleteAsset(path);
                PrefabUtility.SaveAsPrefabAsset(host, path);
                string key = id.Value + "#prefab";
                if (WriteMetaGuid(path, ContentId.GuidFor(key), report))
                {
                    report.Prefabs++;
                    report.Entries.Add(new BakeEntry(id.Value, "prefabs", path, key));
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        /// <summary>
        /// Writes a plain file (a .mid) into the baked tree and gives its .meta the GUID derived from
        /// <paramref name="key"/>.  Unity imports an unknown file as a DefaultAsset, which is enough for
        /// the deterministic reference to exist; nothing ships it.
        /// </summary>
        static bool WriteBakedFile(byte[] bytes, string path, string id, string key, string kind, BakeReport report)
        {
            if (bytes == null || bytes.Length == 0)
            {
                report.Problems.Add(path + ": nothing to write");
                return false;
            }

            try
            {
                File.WriteAllBytes(path, bytes);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                report.Problems.Add(path + ": " + e.Message);
                return false;
            }

            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            if (!WriteMetaGuid(path, ContentId.GuidFor(key), report)) return false;

            report.Entries.Add(new BakeEntry(id, kind, path, key));
            return true;
        }

        /// <summary>Writes (or replaces) one asset and gives it the GUID derived from <paramref name="key"/>.</summary>
        static bool WriteAsset(UnityEngine.Object asset, string path, string id, string key, string kind,
                               BakeReport report)
        {
            if (asset == null)
            {
                report.Problems.Add(path + ": nothing to write");
                return false;
            }

            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(asset, path);
            if (!WriteMetaGuid(path, ContentId.GuidFor(key), report)) return false;

            report.Entries.Add(new BakeEntry(id, kind, path, key));
            return true;
        }

        /// <summary>
        /// Rewrites the <c>guid:</c> line of the asset's .meta, then reimports.  Unity's freshly invented
        /// GUID is replaced, so a reference committed from another machine resolves on this one.
        /// </summary>
        static bool WriteMetaGuid(string assetPath, Guid guid, BakeReport report)
        {
            string meta = AssetDatabase.GetTextMetaFilePathFromAssetPath(assetPath);
            if (string.IsNullOrEmpty(meta) || !File.Exists(meta))
            {
                report.Problems.Add(assetPath + ": no .meta file was written");
                return false;
            }

            string[] lines = File.ReadAllLines(meta);
            bool replaced = false;
            for (int i = 0; i < lines.Length; i++)
            {
                if (!lines[i].StartsWith("guid:", StringComparison.Ordinal)) continue;
                lines[i] = "guid: " + guid.ToString("N");
                replaced = true;
                break;
            }
            if (!replaced)
            {
                report.Problems.Add(assetPath + ": the .meta has no guid line");
                return false;
            }

            // .meta files are LF; writing CRLF would churn the whole file on every bake
            File.WriteAllText(meta, string.Join("\n", lines) + "\n");
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            return true;
        }

        static void EnsureFolder(string path)
        {
            if (string.IsNullOrEmpty(path) || AssetDatabase.IsValidFolder(path)) return;
            int slash = path.LastIndexOf('/');
            string parent = slash > 0 ? path.Substring(0, slash) : "Assets";
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, path.Substring(slash + 1));
        }

        static string SanitizeFileName(string name)
        {
            var text = new StringBuilder(name.Length);
            foreach (char c in name)
                text.Append(Array.IndexOf(Path.GetInvalidFileNameChars(), c) >= 0 ? '_' : c);
            string trimmed = text.ToString().Trim();
            return trimmed.Length == 0 ? "material" : trimmed;
        }

        /// <summary>
        /// The manifest the bake leaves next to the assets: which id produced which asset with which GUID
        /// key, plus the archive hash it was baked from - what drift detection and the report compare.
        /// </summary>
        static void WriteBakeManifest(ContentStore store, BakeReport report)
        {
            string hash = store.Manifest != null ? store.Manifest.ArchiveSha256 : "";
            var text = new StringBuilder();
            text.Append("{\n  \"format\": 1,\n  \"archiveSha256\": \"").Append(Escape(hash)).Append("\",\n");
            text.Append("  \"entries\": [");
            for (int i = 0; i < report.Entries.Count; i++)
            {
                var entry = report.Entries[i];
                text.Append(i == 0 ? "\n" : ",\n");
                text.Append("    {\"id\": \"").Append(Escape(entry.Id))
                    .Append("\", \"kind\": \"").Append(Escape(entry.Kind))
                    .Append("\", \"path\": \"").Append(Escape(entry.Path))
                    .Append("\", \"key\": \"").Append(Escape(entry.Key)).Append("\"}");
            }
            text.Append("\n  ]\n}\n");
            File.WriteAllText(ContentPaths.BakedPath("bake.json"), text.ToString());
        }

        static string Escape(string value) =>
            string.IsNullOrEmpty(value) ? "" : value.Replace("\\", "\\\\").Replace("\"", "\\\"");
    }
}




