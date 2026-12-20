// The proof for docs/asset-pipeline.md: the Editor's baked ship is the real thing, the runtime path
// rebuilds exactly the same mesh, and the strip removes the baked references while keeping the content
// ids the player needs.
//
// The parity test is the load-bearing one.  It compares *state* - vertex count, submesh count, bounds,
// per-group palette index - between the mesh read back from Assets/Generated/ and the mesh
// ShipMeshHydrator builds from the archive, because both go through ShpMeshBuilder.
using System.IO;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Editor;
using Slipstream.Game;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Slipstream.Tests
{
    public sealed class AssetPipelineTests
    {
        const string BakedMeshPath = "Assets/Generated/Meshes/racer0.shp.asset";
        const string BakedPrefabPath = "Assets/Generated/Prefabs/racer0.shp.prefab";
        const string ProbeFolder = "Assets/Generated/__strip_probe";

        /// <summary>
        /// Opens the content source for the runtime-path comparisons: the project's settings when they
        /// name a source, otherwise <c>res/game</c> (git-ignored, like the host tests use).
        /// </summary>
        static bool OpenContent()
        {
            if (ContentRuntime.Ready) return true;

            var settings = AssetDatabase.LoadAssetAtPath<ContentSettings>(ContentSetup.SettingsPath);
            if (settings != null && !string.IsNullOrEmpty(settings.ResolveSourcePath()))
                return ContentPreview.EnsureStarted(settings);

            string local = System.IO.Path.Combine(BuildAudit.RepositoryRoot(), "res", "game");
            if (!System.IO.Directory.Exists(local)) return false;

            var probe = ScriptableObject.CreateInstance<ContentSettings>();
            probe.hideFlags = HideFlags.DontSave;
            probe.SetPaths(local, null);
            return ContentPreview.EnsureStarted(probe);
        }

        [Test]
        public void TheBakedShipCarriesTheGuidOfItsId()
        {
            if (AssetDatabase.LoadAssetAtPath<Mesh>(BakedMeshPath) == null)
                Assert.Ignore("no baked assets - run Slipstream > Bake original content first");

            string guid = AssetDatabase.AssetPathToGUID(BakedMeshPath);
            Assert.That(guid, Is.EqualTo(ContentId.Parse("racer0.shp").Guid.ToString("N")),
                        "a committed reference resolves on any machine only if the GUID comes from the id");
            Assert.That(AssetDatabase.LoadAssetAtPath<GameObject>(BakedPrefabPath), Is.Not.Null,
                        "the ship is also a prefab, so it can be dropped into a scene and moved");
        }

        [Test]
        public void TheBakedShipEqualsTheRuntimeBuild()
        {
            var baked = AssetDatabase.LoadAssetAtPath<Mesh>(BakedMeshPath);
            if (baked == null)
                Assert.Ignore("no baked assets - run Slipstream > Bake original content first");
            if (!OpenContent())
                Assert.Ignore("no content source (res/game or the settings asset)");

            var host = new GameObject("parity probe");
            host.SetActive(false);          // no OnEnable: the test drives the runtime path itself
            try
            {
                host.AddComponent<MeshFilter>();
                var hydrator = host.AddComponent<ShipMeshHydrator>();
                hydrator.ForceRuntimePath = true;
                hydrator.Configure("racer0.shp", "cars.mat", "norway.pal");
                hydrator.LoadContentAsync().GetAwaiter().GetResult();

                var runtime = hydrator.BuiltMesh;
                Assert.That(runtime, Is.Not.Null, "the runtime path built no mesh: " + hydrator.LastProblem);
                Assert.That(runtime.vertexCount, Is.EqualTo(baked.vertexCount));
                Assert.That(runtime.subMeshCount, Is.EqualTo(baked.subMeshCount));

                Assert.That(runtime.bounds.min.x, Is.EqualTo(baked.bounds.min.x).Within(1e-3f));
                Assert.That(runtime.bounds.min.y, Is.EqualTo(baked.bounds.min.y).Within(1e-3f));
                Assert.That(runtime.bounds.min.z, Is.EqualTo(baked.bounds.min.z).Within(1e-3f));
                Assert.That(runtime.bounds.max.x, Is.EqualTo(baked.bounds.max.x).Within(1e-3f));
                Assert.That(runtime.bounds.max.y, Is.EqualTo(baked.bounds.max.y).Within(1e-3f));
                Assert.That(runtime.bounds.max.z, Is.EqualTo(baked.bounds.max.z).Within(1e-3f));

                var renderer = host.GetComponent<MeshRenderer>();
                Assert.That(renderer, Is.Not.Null);
                var rendererBaked = AssetDatabase.LoadAssetAtPath<GameObject>(BakedPrefabPath);
                if (rendererBaked != null)
                {
                    var bakedRenderer = rendererBaked.GetComponent<MeshRenderer>();
                    Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(bakedRenderer.sharedMaterials.Length),
                                "one submesh and one material slot per .SHP material name");
                    for (int i = 0; i < renderer.sharedMaterials.Length; i++)
                    {
                        Assert.That(renderer.sharedMaterials[i].GetFloat("_PaletteIndex"),
                                    Is.EqualTo(bakedRenderer.sharedMaterials[i].GetFloat("_PaletteIndex")),
                                    "slot " + i + " resolves to a different shade ramp");
                        Assert.That(renderer.sharedMaterials[i].GetFloat("_PaletteTop"),
                                    Is.EqualTo(bakedRenderer.sharedMaterials[i].GetFloat("_PaletteTop")),
                                    "slot " + i + " resolves to a different shade ramp");
                        Assert.That(renderer.sharedMaterials[i].GetFloat("_ShipLit"),
                                    Is.EqualTo(bakedRenderer.sharedMaterials[i].GetFloat("_ShipLit")),
                                    "slot " + i + " is not shaded like a .SHP solid");
                    }
                }
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void TheStripRemovesBakedReferencesAndKeepsTheContentIds()
        {
            if (!AssetDatabase.IsValidFolder(ContentPaths.BakedRoot))
                Assert.Ignore("no " + ContentPaths.BakedRoot + " folder - run Slipstream > Bake original content first");
            if (!AssetDatabase.IsValidFolder(ProbeFolder))
            {
                AssetDatabase.CreateFolder(ContentPaths.BakedRoot, "__strip_probe");
            }

            string probePath = ProbeFolder + "/probe.mat";
            var probe = new Material(Shader.Find("Unlit/Color")) { name = "strip probe" };
            AssetDatabase.CreateAsset(probe, probePath);
            AssetDatabase.ImportAsset(probePath);
            probe = AssetDatabase.LoadAssetAtPath<Material>(probePath);

            // a generated texture, the same shape as a baked .SPR or palette LUT
            string probeTexturePath = ProbeFolder + "/probe.tex.asset";
            var probeTextureAsset = new Texture2D(2, 2, TextureFormat.RGBA32, false) { name = "strip texture" };
            AssetDatabase.CreateAsset(probeTextureAsset, probeTexturePath);
            AssetDatabase.ImportAsset(probeTexturePath);
            var probeTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(probeTexturePath);

            var notGenerated = new Material(Shader.Find("Unlit/Color")) { name = "not generated" };

            // the baked font is an ordinary baked asset now, so the strip takes it like the rest; a second
            // generated texture stands in for the sprite case
            string probeFontAtlasPath = ProbeFolder + "/probe.fontatlas.asset";
            var probeFontAtlasAsset = new Texture2D(4, 4, TextureFormat.Alpha8, false) { name = "strip font atlas" };
            AssetDatabase.CreateAsset(probeFontAtlasAsset, probeFontAtlasPath);
            AssetDatabase.ImportAsset(probeFontAtlasPath);
            var probeFontAtlas = AssetDatabase.LoadAssetAtPath<Texture2D>(probeFontAtlasPath);

            var probeFont = AssetDatabase.LoadAssetAtPath<TMPro.TMP_FontAsset>(
                ContentPaths.BakedPath("Fonts", "menufont.fnt.asset"));
            if (probeFont == null)
                Assert.Ignore("no baked fonts - run Slipstream > Bake original content first");

            var probeClip = AssetDatabase.LoadAssetAtPath<AudioClip>(
                ContentPaths.BakedPath("Sounds", "blaster.smp.wav"));
            if (probeClip == null)
                Assert.Ignore("no baked sounds - run Slipstream > Bake original content first");

            // a preview scene: the strip is exercised without touching the scene the user has open
            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                var host = new GameObject("strip probe");
                host.SetActive(false);
                SceneManager.MoveGameObjectToScene(host, scene);

                var renderer = host.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = new[] { probe, notGenerated };

                var rawImage = host.AddComponent<UnityEngine.UI.RawImage>();
                rawImage.texture = probeTexture;

                var hydrator = host.AddComponent<ShipMeshHydrator>();
                hydrator.SetAssetId("racer0.shp");

                var spriteHydrator = host.AddComponent<SpriteHydrator>();
                spriteHydrator.Configure("gremlogo.spr");

                var label = new GameObject("label", typeof(RectTransform), typeof(TMPro.TextMeshProUGUI));
                label.SetActive(false);
                label.transform.SetParent(host.transform, false);
                var tmp = label.GetComponent<TMPro.TextMeshProUGUI>();
                tmp.font = probeFont;
                var fontHydrator = label.AddComponent<TmpFontHydrator>();
                fontHydrator.Configure("menufont.fnt", "One Player");

                var speaker = new GameObject("sound probe", typeof(AudioSource));
                speaker.SetActive(false);
                speaker.transform.SetParent(host.transform, false);
                var audioSource = speaker.GetComponent<AudioSource>();
                audioSource.clip = probeClip;
                var soundHydrator = speaker.AddComponent<SoundHydrator>();
                soundHydrator.Configure("blaster.smp");

                // an assembly: the baked part mesh sits a level down, as the prefab's parts do
                var assemblyRoot = new GameObject("assembly probe");
                assemblyRoot.SetActive(false);
                assemblyRoot.transform.SetParent(host.transform, false);
                var part = new GameObject("bank1[0] RACER0");
                part.transform.SetParent(assemblyRoot.transform, false);
                part.AddComponent<MeshFilter>().sharedMesh = AssetDatabase.LoadAssetAtPath<Mesh>(BakedMeshPath);
                var assemblyHydrator = assemblyRoot.AddComponent<ShipAssemblyHydrator>();
                assemblyHydrator.Configure("racer0.art");

                Assert.That(GeneratedAssets.CountContentIds(scene), Is.EqualTo(4),
                            "four hydrators; the text uses TMP, whose font asset is not a ContentHydrator");

                int stripped = GeneratedAssets.StripScene(scene);

                Assert.That(stripped, Is.EqualTo(6),
                            "the generated material, the sprite texture, the baked font and its material, " +
                            "the AudioClip and the assembly's part mesh are removed");
                Assert.That(renderer.sharedMaterials[0], Is.Null, "the baked material is gone from the build copy");
                Assert.That(renderer.sharedMaterials[1], Is.SameAs(notGenerated), "a runtime material is not touched");
                Assert.That(rawImage.texture, Is.Null, "an Image/RawImage loses its baked sprite the same way");
                Assert.That(audioSource.clip, Is.Null, "an AudioSource loses its baked clip the same way");
                Assert.That(tmp.font, Is.Not.SameAs(probeFont),
                            "the text no longer uses the baked font; TMP falls back to its project default");                Assert.That(hydrator.AssetId, Is.EqualTo("racer0.shp"),
                            "the id is what the player rehydrates from, so the strip must keep it");
                Assert.That(spriteHydrator.AssetId, Is.EqualTo("gremlogo.spr"));
                Assert.That(fontHydrator.FontId, Is.EqualTo("menufont.fnt"),
                            "and the font's id, which is what the player rebuilds it from");
                Assert.That(soundHydrator.AssetId, Is.EqualTo("blaster.smp"),
                            "and the sound's id, which is what the player rebuilds it from");
                Assert.That(part.GetComponent<MeshFilter>().sharedMesh, Is.Null,
                            "a part mesh inside the hierarchy is stripped like the root's");
                Assert.That(assemblyHydrator.AssetId, Is.EqualTo("racer0.art"),
                            "and the model's id, which is what the player assembles from");
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
                AssetDatabase.DeleteAsset(probePath);
                AssetDatabase.DeleteAsset(probeTexturePath);
                AssetDatabase.DeleteAsset(probeFontAtlasPath);
                Object.DestroyImmediate(notGenerated);
            }
        }

        [Test]
        public void TheBakedSpriteEqualsTheDecodedPixels()
        {
            const string bakedSpritePath = "Assets/Generated/Sprites/gremlogo.spr.asset";
            const string bakedTexturePath = "Assets/Generated/Sprites/gremlogo.spr.texture.asset";
            var bakedSprite = AssetDatabase.LoadAssetAtPath<Sprite>(bakedSpritePath);
            var baked = AssetDatabase.LoadAssetAtPath<Texture2D>(bakedTexturePath);
            if (bakedSprite == null || baked == null)
                Assert.Ignore("no baked sprites - run Slipstream > Bake original content first");
            if (!OpenContent())
                Assert.Ignore("no content source (res/game or the settings asset)");

            Assert.That(AssetDatabase.AssetPathToGUID(bakedSpritePath),
                        Is.EqualTo(ContentId.GuidFor("gremlogo.spr#sprite").ToString("N")),
                        "the baked Sprite's GUID comes from its id and role");
            Assert.That(AssetDatabase.AssetPathToGUID(bakedTexturePath),
                        Is.EqualTo(ContentId.GuidFor("gremlogo.spr#texture").ToString("N")),
                        "the baked texture's GUID comes from its id and role");
            Assert.That(bakedSprite.texture, Is.SameAs(baked), "the Sprite references the baked texture");
            Assert.That(bakedSprite.rect.width, Is.EqualTo(320));
            Assert.That(bakedSprite.rect.height, Is.EqualTo(200));
            Assert.That(bakedSprite.pivot.x, Is.EqualTo(0f));
            Assert.That(bakedSprite.pivot.y, Is.EqualTo(bakedSprite.rect.height),
                        "the original blitter places the top-left corner");
            Assert.That(baked.width, Is.EqualTo(320));
            Assert.That(baked.height, Is.EqualTo(200));
            Assert.That(baked.filterMode, Is.EqualTo(FilterMode.Point));

            // the runtime path: parse the entry and build the same texture in memory
            var read = ContentRuntime.Store.Read(ContentId.Parse("gremlogo.spr"));
            Assert.That(read.Ok);
            var sprite = SpriteFile.Parse(read.Value, "GREMLOGO.SPR");
            Assert.That(sprite.Ok, sprite.Problem?.ToString());

            var runtime = SpriteTexture.Build(sprite.Value, null, "runtime");
            Assert.That(runtime.width, Is.EqualTo(baked.width));
            Assert.That(runtime.height, Is.EqualTo(baked.height));

            var expected = runtime.GetPixels32();
            var actual = baked.GetPixels32();
            int differing = 0;
            for (int i = 0; i < expected.Length; i++)
                if (expected[i].r != actual[i].r || expected[i].g != actual[i].g ||
                    expected[i].b != actual[i].b || expected[i].a != actual[i].a) differing++;
            Assert.That(differing, Is.EqualTo(0), "the baked texture and the runtime texture must be identical");

            Object.DestroyImmediate(runtime);
        }

        [Test]
        public void TheBakeExportsEverySprite()
        {
            string manifestPath = ContentPaths.BakedPath("bake.json");
            if (!File.Exists(manifestPath))
                Assert.Ignore("no bake manifest - run Slipstream > Bake original content first");

            string manifest = File.ReadAllText(manifestPath);
            Assert.That(CountKind(manifest, "sprites"), Is.EqualTo(886), "one Sprite asset per .SPR");
            Assert.That(CountKind(manifest, "sprite textures"), Is.EqualTo(886),
                        "each Sprite has its texture as a separate deterministic asset");
        }

        /// <summary>
        /// The .SMP bake: the baked AudioClip is the decoded entry at the game's own rate, and the runtime
        /// hydrator - the path the player takes after the strip - rebuilds the same samples.
        /// </summary>
        [Test]
        public void TheBakedSoundEqualsTheDecodedEntry()
        {
            const string bakedSoundPath = "Assets/Generated/Sounds/blaster.smp.wav";
            var baked = AssetDatabase.LoadAssetAtPath<AudioClip>(bakedSoundPath);
            if (baked == null)
                Assert.Ignore("no baked sounds - run Slipstream > Bake original content first");
            if (!OpenContent())
                Assert.Ignore("no content source (res/game or the settings asset)");

            Assert.That(AssetDatabase.AssetPathToGUID(bakedSoundPath),
                        Is.EqualTo(ContentId.GuidFor("blaster.smp#sound").ToString("N")),
                        "the baked WAV's GUID comes from its id and role");
            Assert.That(baked.frequency, Is.EqualTo(SoundSample.GameSampleRate),
                        "the clip runs at the rate the game's driver programs");
            Assert.That(baked.channels, Is.EqualTo(1));
            Assert.That(baked.samples, Is.EqualTo(9445), "the entry's length is the sample count");

            var read = ContentRuntime.Store.Read(ContentId.Parse("blaster.smp"));
            Assert.That(read.Ok, read.Problem?.ToString());
            var sample = SoundSample.Parse(read.Value, "BLASTER.SMP");
            Assert.That(sample.Ok, sample.Problem?.ToString());
            Assert.That(sample.Value.Length, Is.EqualTo(9445));

            var bakedData = new float[baked.samples];
            baked.GetData(bakedData, 0);
            var decoded = sample.Value.ToFloatSamples();
            int differing = 0;
            for (int i = 0; i < decoded.Length; i++)
                if (decoded[i] != bakedData[i]) differing++;
            Assert.That(differing, Is.EqualTo(0), "the baked clip's samples must be the decoded bytes");

            // the shipping path: the strip nulled the AudioSource's clip, the hydrator rebuilds it
            var host = new GameObject("sound parity probe", typeof(AudioSource));
            host.SetActive(false);
            try
            {
                var hydrator = host.AddComponent<SoundHydrator>();
                hydrator.ForceRuntimePath = true;
                hydrator.Configure("blaster.smp");
                hydrator.LoadContentAsync().GetAwaiter().GetResult();

                var runtime = hydrator.BuiltClip;
                Assert.That(runtime, Is.Not.Null, "the runtime path built no clip: " + hydrator.LastProblem);
                Assert.That(runtime.frequency, Is.EqualTo(baked.frequency));
                Assert.That(runtime.channels, Is.EqualTo(baked.channels));
                Assert.That(runtime.samples, Is.EqualTo(baked.samples));

                var runtimeData = new float[runtime.samples];
                runtime.GetData(runtimeData, 0);
                int runtimeDiffering = 0;
                for (int i = 0; i < decoded.Length; i++)
                    if (decoded[i] != runtimeData[i]) runtimeDiffering++;
                Assert.That(runtimeDiffering, Is.EqualTo(0), "the player rebuilds the same samples");
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void TheBakeExportsEverySound()
        {
            string manifestPath = ContentPaths.BakedPath("bake.json");
            if (!File.Exists(manifestPath))
                Assert.Ignore("no bake manifest - run Slipstream > Bake original content first");

            string manifest = File.ReadAllText(manifestPath);
            Assert.That(CountKind(manifest, "sounds"), Is.EqualTo(980), "one AudioClip (WAV) per .SMP");
        }

        /// <summary>
        /// The .ART bake: the prefab is the assembly the reader describes - every node, the mesh it draws
        /// (bank 1, slot 0) and every mount anchor, at the position the file gives - and the runtime
        /// hydrator, the path the player takes after the strip, builds the same hierarchy.
        /// </summary>
        [Test]
        public void TheBakedAssemblyEqualsTheRuntimeBuild()
        {
            const string bakedAssemblyPath = "Assets/Generated/Assemblies/racer0.art.prefab";
            var baked = AssetDatabase.LoadAssetAtPath<GameObject>(bakedAssemblyPath);
            if (baked == null)
                Assert.Ignore("no baked assemblies - run Slipstream > Bake original content first");
            if (!OpenContent())
                Assert.Ignore("no content source (res/game or the settings asset)");

            Assert.That(AssetDatabase.AssetPathToGUID(bakedAssemblyPath),
                        Is.EqualTo(ContentId.GuidFor("racer0.art#assembly").ToString("N")),
                        "the prefab's GUID comes from its id and role");

            // the baked hierarchy, in the order the builder writes it: one mesh per node, the most
            // detailed bank-1 slot (art.md, "The banks are levels of detail")
            var bakedParts = Collect(baked.transform, new System.Collections.Generic.List<string>());
            Assert.That(bakedParts.Count, Is.EqualTo(4),
                        "one drawn mesh per node: main, fan1, shld, drv1 (bank 1, slot 0)");
            Assert.That(bakedParts, Does.Contain("main/bank1[0] RACER0"));
            Assert.That(bakedParts, Does.Contain("main/fan1/bank1[0] RACER0F0"));
            Assert.That(bakedParts, Does.Contain("main/shld/bank1[0] RACER0SH"));
            Assert.That(bakedParts, Does.Contain("main/shld/drv1/bank1[0] RACER0H"));
            Assert.That(baked.GetComponentsInChildren<MeshFilter>(true).Length, Is.EqualTo(4),
                        "no bank 2 LOD chain and no crash fragments in the hull");
            var bakedNames = new System.Collections.Generic.List<string>();
            foreach (var child in Flatten(baked.transform, new System.Collections.Generic.List<Transform>()))
                bakedNames.Add(child.name);
            Assert.That(bakedNames, Does.Contain("mount[1] lasr"), "the mount tail is authored as anchors");
            Assert.That(bakedNames, Does.Contain("mount[5] (empty)"),
                        "the sixth slot keeps its place even though its tag is empty");
            Assert.That(bakedNames.Exists(n => n.StartsWith("bank2[")), Is.False,
                        "bank 2 is the other draw entry's chain, not part of this hull");
            Assert.That(bakedNames.Exists(n => n.StartsWith("bank3[") || n.StartsWith("bank4[")), Is.False,
                        "banks 3 and 4 are the crash fragments");

            // the shipping path: the same model assembled in memory, with the same names and positions
            var host = new GameObject("assembly parity probe");
            host.SetActive(false);
            try
            {
                var hydrator = host.AddComponent<ShipAssemblyHydrator>();
                hydrator.ForceRuntimePath = true;
                hydrator.Configure("racer0.art");
                hydrator.LoadContentAsync().GetAwaiter().GetResult();

                Assert.That(hydrator.Assembly, Is.Not.Null, "the runtime path assembled nothing: " + hydrator.LastProblem);
                Assert.That(hydrator.Problems, Is.Empty, string.Join("; ", hydrator.Problems));
                Assert.That(hydrator.Assembly.Placements.Count, Is.EqualTo(21),
                            "the decode still reports every placement in all four banks");

                var runtimeParts = Collect(host.transform, new System.Collections.Generic.List<string>());
                Assert.That(runtimeParts.Count, Is.EqualTo(bakedParts.Count));

                for (int i = 0; i < runtimeParts.Count; i++)
                    Assert.That(runtimeParts[i], Is.EqualTo(bakedParts[i]),
                                "placement " + i + " differs between the bake and the runtime build");

                // positions: same transform, within float noise
                var bakedTransforms = Flatten(baked.transform, new System.Collections.Generic.List<Transform>());
                var runtimeTransforms = Flatten(host.transform, new System.Collections.Generic.List<Transform>());
                Assert.That(runtimeTransforms.Count, Is.EqualTo(bakedTransforms.Count));
                for (int i = 0; i < bakedTransforms.Count; i++)
                {
                    Assert.That(runtimeTransforms[i].localPosition.x, Is.EqualTo(bakedTransforms[i].localPosition.x).Within(1e-4f));
                    Assert.That(runtimeTransforms[i].localPosition.y, Is.EqualTo(bakedTransforms[i].localPosition.y).Within(1e-4f));
                    Assert.That(runtimeTransforms[i].localPosition.z, Is.EqualTo(bakedTransforms[i].localPosition.z).Within(1e-4f));
                }

                // the anchors the mounts give: a laser sits at the file's own mirrored pair
                var lasl = runtimeTransforms.Find(t => t.name == "mount[0] lasl");
                var lasr = runtimeTransforms.Find(t => t.name == "mount[1] lasr");
                Assert.That(lasl, Is.Not.Null);
                Assert.That(lasr, Is.Not.Null);
                Assert.That(lasl.localPosition.x, Is.EqualTo(-lasr.localPosition.x).Within(1e-4f));
                Assert.That(lasl.localPosition.y, Is.EqualTo(lasr.localPosition.y).Within(1e-4f));

                // the model's own frame (docs/formats/shp.md, "The Unity side"): its +Z is the nose -
                // the axis the entity matrix's third column maps the direction onto - and its +X is the
                // pilot's right, so the cockpit is in front of the origin, the exhaust behind it and
                // the left laser at -X.  A mirrored model (z negated) fails all three.
                var head = runtimeTransforms.Find(t => t.name == "mount[3] head");
                var smoke = runtimeTransforms.Find(t => t.name == "mount[4] smok");
                Assert.That(head, Is.Not.Null);
                Assert.That(smoke, Is.Not.Null);
                Assert.That(head.localPosition.z, Is.GreaterThan(0f), "the cockpit is in front of the origin");
                Assert.That(smoke.localPosition.z, Is.LessThan(0f), "the exhaust is behind it");
                Assert.That(lasl.localPosition.x, Is.LessThan(0f), "lasl is on the pilot's left");
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        /// <summary>
        /// The baked track (docs/formats/trc-geometry.md "the mesh", docs/asset-pipeline.md): the Editor's
        /// mesh is the one TrackMeshBuilder makes, the runtime hydrator rebuilds exactly it from the
        /// archive, and the whole track is one prefab per .TRD with one material slot per .MAT record.
        /// </summary>
        [Test]
        public void TheBakedTrackEqualsTheRuntimeBuild()
        {
            const string bakedMeshPath = "Assets/Generated/Meshes/norway.trd.asset";
            const string bakedPrefabPath = "Assets/Generated/Tracks/norway.trd.prefab";

            var baked = AssetDatabase.LoadAssetAtPath<Mesh>(bakedMeshPath);
            if (baked == null)
                Assert.Ignore("no baked track - run Slipstream > Bake original content first");

            Assert.That(AssetDatabase.AssetPathToGUID(bakedMeshPath),
                        Is.EqualTo(ContentId.Parse("norway.trd").Guid.ToString("N")),
                        "the track mesh carries the GUID of its id");
            if (!OpenContent())
                Assert.Ignore("no content source (res/game or the settings asset)");

            var host = new GameObject("track parity probe");
            host.SetActive(false);
            try
            {
                host.AddComponent<MeshFilter>();
                var hydrator = host.AddComponent<TrackMeshHydrator>();
                hydrator.ForceRuntimePath = true;
                hydrator.Configure("norway.trd", "norway.mat", "norway.pal");
                hydrator.LoadContentAsync().GetAwaiter().GetResult();

                var runtime = hydrator.BuiltMesh;
                Assert.That(runtime, Is.Not.Null, "the runtime path built no mesh: " + hydrator.LastProblem);
                Assert.That(runtime.vertexCount, Is.EqualTo(baked.vertexCount));
                Assert.That(runtime.subMeshCount, Is.EqualTo(baked.subMeshCount));
                for (int submesh = 0; submesh < baked.subMeshCount; submesh++)
                {
                    var bakedTriangles = baked.GetTriangles(submesh);
                    var runtimeTriangles = runtime.GetTriangles(submesh);
                    Assert.That(runtimeTriangles.Length, Is.EqualTo(bakedTriangles.Length),
                                "submesh " + submesh + " has a different triangle count");
                    for (int i = 0; i < bakedTriangles.Length; i++)
                        Assert.That(runtimeTriangles[i], Is.EqualTo(bakedTriangles[i]),
                                    "submesh " + submesh + " index " + i);
                }
                Assert.That(runtime.bounds.min.x, Is.EqualTo(baked.bounds.min.x).Within(1e-3f));
                Assert.That(runtime.bounds.min.y, Is.EqualTo(baked.bounds.min.y).Within(1e-3f));
                Assert.That(runtime.bounds.min.z, Is.EqualTo(baked.bounds.min.z).Within(1e-3f));
                Assert.That(runtime.bounds.max.x, Is.EqualTo(baked.bounds.max.x).Within(1e-3f));
                Assert.That(runtime.bounds.max.y, Is.EqualTo(baked.bounds.max.y).Within(1e-3f));
                Assert.That(runtime.bounds.max.z, Is.EqualTo(baked.bounds.max.z).Within(1e-3f));

                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(bakedPrefabPath);
                Assert.That(prefab, Is.Not.Null, "the track is also a prefab, so it can be dropped into a scene");
                var renderer = prefab.GetComponent<MeshRenderer>();
                Assert.That(renderer, Is.Not.Null);
                Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(baked.subMeshCount),
                            "one material slot per submesh");
                var prefabHydrator = prefab.GetComponent<TrackMeshHydrator>();
                Assert.That(prefabHydrator, Is.Not.Null, "the prefab keeps the content ids the strip leaves");
                Assert.That(prefabHydrator.AssetId, Is.EqualTo("norway.trd"));
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        /// <summary>
        /// A race is one scene with the track as content (docs/formats/garage.md section 7.6): the
        /// authored track object is re-pointed at the track the front end picked and rebuilds itself
        /// from that track's own .TRD/.TRC/.MAT/.PAL - a different mesh, not the one that was baked.
        /// </summary>
        [Test]
        public void TheTrackObjectFollowsTheChosenTrack()
        {
            if (!OpenContent())
                Assert.Ignore("no content source (res/game or the settings asset)");

            var host = new GameObject("track switch probe");
            try
            {
                host.AddComponent<MeshFilter>();
                var hydrator = host.AddComponent<TrackMeshHydrator>();

                // EditMode does not run OnEnable, so each pick is loaded the way the shipping path
                // does it once (the race scene's show happens before the hydrator wakes)
                hydrator.ShowTrack("can.trd");
                hydrator.LoadContentAsync().GetAwaiter().GetResult();
                var first = hydrator.BuiltMesh;
                Assert.That(first, Is.Not.Null, "the authored track did not build: " + hydrator.LastProblem);
                Assert.That(hydrator.AssetId, Is.EqualTo("can.trd"));
                Assert.That(hydrator.ForceRuntimePath, "the race's track is built from the archive");

                hydrator.ShowTrack("amazon.trd");
                Assert.That(hydrator.AssetId, Is.EqualTo("amazon.trd"),
                            "every later read names the chosen track");
                hydrator.LoadContentAsync().GetAwaiter().GetResult();
                Assert.That(hydrator.BuiltMesh, Is.Not.Null,
                            "the chosen track did not build: " + hydrator.LastProblem);
                Assert.That(hydrator.BuiltMesh, Is.Not.SameAs(first), "the mesh is the chosen track's");

                var renderer = host.GetComponent<MeshRenderer>();
                Assert.That(renderer, Is.Not.Null);
                Assert.That(renderer.sharedMaterials.Length,
                            Is.EqualTo(hydrator.BuiltMesh.subMeshCount), "one material slot per submesh");
                Assert.That(host.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(hydrator.BuiltMesh));
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        /// <summary>
        /// The course is the game's own coordinates, so the object that carries it must not transform
        /// it: a scene copy of a baked track prefab can hold an offset of its own (the authored track's
        /// centre, say), and a rehydration that left it there would draw the course away from the crafts
        /// the machine placed - which reads as the race running on another track.  Measured on the
        /// flawed build: the object sat at the new track's own mesh centre, so the course was drawn
        /// twice as far from the origin as its coordinates say.
        /// </summary>
        [Test]
        public void TheTrackObjectDoesNotDisplaceTheCourse()
        {
            if (!OpenContent())
                Assert.Ignore("no content source (res/game or the settings asset)");

            var host = new GameObject("track placement probe");
            try
            {
                host.AddComponent<MeshFilter>();
                var hydrator = host.AddComponent<TrackMeshHydrator>();
                hydrator.ShowTrack("can.trd");
                hydrator.LoadContentAsync().GetAwaiter().GetResult();
                Assert.That(hydrator.BuiltMesh, Is.Not.Null, "the authored track did not build: " + hydrator.LastProblem);

                // the stray offset a scene copy can carry
                var centre = hydrator.BuiltMesh.bounds.center;
                host.transform.localPosition = centre;

                hydrator.ShowTrack("newyork.trd");
                hydrator.LoadContentAsync().GetAwaiter().GetResult();
                var built = hydrator.BuiltMesh;
                Assert.That(built, Is.Not.Null, "the chosen track did not build: " + hydrator.LastProblem);
                Assert.That(host.transform.localPosition, Is.EqualTo(Vector3.zero),
                            "the course would be drawn " + centre + " away from its coordinates");
                Assert.That(host.transform.localRotation, Is.EqualTo(Quaternion.identity));
                Assert.That(host.transform.localScale, Is.EqualTo(Vector3.one));

                // where the mesh's own coordinates put it, which is where the machine's crafts are
                var drawn = host.GetComponent<MeshRenderer>().bounds.center;
                Assert.That(drawn.x, Is.EqualTo(built.bounds.center.x).Within(1e-3f), "the course is drawn where its coordinates are");
                Assert.That(drawn.y, Is.EqualTo(built.bounds.center.y).Within(1e-3f), "the course is drawn where its coordinates are");
                Assert.That(drawn.z, Is.EqualTo(built.bounds.center.z).Within(1e-3f), "the course is drawn where its coordinates are");
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        /// <summary>
        /// The race scene shows content, not a baked track: a prefab left in a scene names one track but
        /// the race can choose another, and even the same track's prefab would be missing whatever the
        /// runtime path builds now.  ShowTrack therefore always takes the runtime path, even when the
        /// object's ids already name the chosen track and a baked mesh is sitting on its MeshFilter.
        /// </summary>
        [Test]
        public void ShowTrackAlwaysTakesTheRuntimePath()
        {
            if (!OpenContent())
                Assert.Ignore("no content source (res/game or the settings asset)");

            var host = new GameObject("same-track probe");
            var baked = new Mesh { name = "stale baked mesh" };
            try
            {
                host.AddComponent<MeshFilter>().sharedMesh = baked;
                var hydrator = host.AddComponent<TrackMeshHydrator>();
                hydrator.Configure("norway.trd", "norway.mat", "norway.pal");
                Assert.That(hydrator.ForceRuntimePath, Is.False, "the prefab starts on its baked mesh");

                hydrator.ShowTrack("norway.trd");
                Assert.That(hydrator.ForceRuntimePath, Is.True,
                            "the race must never trust a baked mesh, not even for the same track");
                hydrator.LoadContentAsync().GetAwaiter().GetResult();
                Assert.That(hydrator.BuiltMesh, Is.Not.Null, "the runtime build failed: " + hydrator.LastProblem);
                Assert.That(hydrator.BuiltMesh, Is.Not.SameAs(baked));
            }
            finally
            {
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(baked);
            }
        }

        /// <summary>
        /// The baked track prefab is the Editor's inspection copy of the runtime track: CHICAGO's 46
        /// skyscrapers and bridge are children of the prefab exactly as TrackMeshHydrator places them,
        /// and every one carries the track's textured material - not just the root panel mesh.
        /// </summary>
        [Test]
        public void ChicagosBakedTrackPrefabCarriesItsSceneryObjects()
        {
            const string prefabPath = "Assets/Generated/Tracks/chicago.trd.prefab";
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null)
                Assert.Ignore("no baked Chicago track - run Slipstream > Bake original content first");

            var hydrator = prefab.GetComponent<TrackMeshHydrator>();
            Assert.That(hydrator, Is.Not.Null);
            Assert.That(hydrator.AssetId, Is.EqualTo("chicago.trd"));

            var container = prefab.transform.Find(TrackSceneryObjectBuilder.ContainerName);
            Assert.That(container, Is.Not.Null,
                        "a baked track prefab carries the scenery objects TrackMeshHydrator builds at runtime");
            Assert.That(container.childCount, Is.EqualTo(46), "CHICAGO's 44 tower objects and 2 bridge objects");

            int texturedObjects = 0;
            for (int i = 0; i < container.childCount; i++)
            {
                var child = container.GetChild(i);
                var filter = child.GetComponent<MeshFilter>();
                Assert.That(filter, Is.Not.Null, child.name + " has no mesh");
                Assert.That(filter.sharedMesh, Is.Not.Null, child.name + " has no baked mesh");
                var renderer = child.GetComponent<MeshRenderer>();
                Assert.That(renderer, Is.Not.Null, child.name + " has no renderer");
                bool textured = false;
                foreach (var material in renderer.sharedMaterials)
                {
                    Assert.That(material, Is.Not.Null, child.name + " has a missing material");
                    if (material.shader.name == "Slipstream/PaletteTexturedLit") textured = true;
                }
                if (textured) texturedObjects++;
            }
            Assert.That(texturedObjects, Is.EqualTo(46), "every CHICAGO object carries a textured group");
        }

        /// <summary>The bake writes one track per .TRD, each with a mesh and a prefab under Tracks/.</summary>
        [Test]
        public void TheBakeExportsEveryTrack()
        {
            string manifestPath = ContentPaths.BakedPath("bake.json");
            if (!File.Exists(manifestPath))
                Assert.Ignore("no bake manifest - run Slipstream > Bake original content first");

            string manifest = File.ReadAllText(manifestPath);
            Assert.That(CountKind(manifest, "tracks"), Is.EqualTo(10), "one prefab per .TRD entry");
        }

        [Test]
        public void TheBakeExportsEveryAssembly()
        {
            string manifestPath = ContentPaths.BakedPath("bake.json");
            if (!File.Exists(manifestPath))
                Assert.Ignore("no bake manifest - run Slipstream > Bake original content first");

            string manifest = File.ReadAllText(manifestPath);
            Assert.That(CountKind(manifest, "assemblies"), Is.EqualTo(11), "one prefab per .ART entry");
        }

        /// <summary>"main/bank1[0] RACER0" for every object with a mesh, in depth-first order.</summary>
        static System.Collections.Generic.List<string> Collect(Transform root, System.Collections.Generic.List<string> into)
        {
            return CollectFrom(root, root, into);
        }

        static System.Collections.Generic.List<string> CollectFrom(Transform root, Transform node,
                                                                   System.Collections.Generic.List<string> into)
        {
            for (int i = 0; i < node.childCount; i++)
            {
                var child = node.GetChild(i);
                if (child.GetComponent<MeshFilter>() != null) into.Add(PathOf(child, root));
                CollectFrom(root, child, into);
            }
            return into;
        }

        static System.Collections.Generic.List<Transform> Flatten(Transform root, System.Collections.Generic.List<Transform> into)
        {
            return FlattenFrom(root, into);
        }

        static System.Collections.Generic.List<Transform> FlattenFrom(Transform node,
                                                                      System.Collections.Generic.List<Transform> into)
        {
            for (int i = 0; i < node.childCount; i++)
            {
                var child = node.GetChild(i);
                into.Add(child);
                FlattenFrom(child, into);
            }
            return into;
        }

        static string PathOf(Transform value, Transform root)
        {
            var names = new System.Collections.Generic.List<string>();
            for (var at = value; at != null && at != root; at = at.parent) names.Insert(0, at.name);
            return string.Join("/", names);
        }

        static int CountKind(string manifest, string kind)
        {
            string needle = "\"kind\": \"" + kind + "\"";
            int count = 0, at = 0;
            while ((at = manifest.IndexOf(needle, at, System.StringComparison.Ordinal)) >= 0)
            {
                count++;
                at += needle.Length;
            }
            return count;
        }

        [Test]
        public void ThePaletteTableNamesTheScreenAndTrackSources()
        {
            Assert.That(SpritePaletteTable.SourceFor(ContentId.Parse("bestf1.spr")),
                        Is.EqualTo("bestback.spr"), "BESTF* belong to the BESTBACK screen");
            Assert.That(SpritePaletteTable.SourceFor(ContentId.Parse("mainbt_1.spr")),
                        Is.EqualTo("mainmenu.spr"));
            Assert.That(SpritePaletteTable.SourceFor(ContentId.Parse("driver3b.spr")),
                        Is.EqualTo("driver3.spr"), "the driver label follows its DRIVERn picture");
            Assert.That(SpritePaletteTable.SourceFor(ContentId.Parse("nycl01.spr")),
                        Is.EqualTo("newyork.pal"), "track scenery uses the track palette");
            Assert.That(SpritePaletteTable.SourceFor(ContentId.Parse("hawcld1a.spr")),
                        Is.EqualTo("hawaii.pal"), "HAWAII's cloud pictures use its track palette");
            Assert.That(SpritePaletteTable.SourceFor(ContentId.Parse("smkblk1.spr")),
                        Is.Null, "generic effects take the scene's track palette");
        }

        [Test]
        public void TheBakedFacesUseTheirScreenPalette()
        {
            const string bakedTexturePath = "Assets/Generated/Sprites/bestf1.spr.texture.asset";
            var baked = AssetDatabase.LoadAssetAtPath<Texture2D>(bakedTexturePath);
            if (baked == null)
                Assert.Ignore("no baked sprites - run Slipstream > Bake original content first");
            if (!OpenContent())
                Assert.Ignore("no content source (res/game or the settings asset)");

            var spriteRead = ContentRuntime.Store.Read(ContentId.Parse("bestf1.spr"));
            var backdropRead = ContentRuntime.Store.Read(ContentId.Parse("bestback.spr"));
            Assert.That(spriteRead.Ok && backdropRead.Ok, "both entries are in the user's archive");
            var face = SpriteFile.Parse(spriteRead.Value, "BESTF1.SPR").Value;
            var backdrop = SpriteFile.Parse(backdropRead.Value, "BESTBACK.SPR").Value;
            Assert.That(backdrop.Palette, Is.Not.Null);

            var runtime = SpriteTexture.Build(face, backdrop.Palette, "runtime");
            var expected = runtime.GetPixels32();
            var actual = baked.GetPixels32();
            int differing = 0;
            for (int i = 0; i < expected.Length; i++)
                if (expected[i].r != actual[i].r || expected[i].g != actual[i].g ||
                    expected[i].b != actual[i].b || expected[i].a != actual[i].a) differing++;
            Assert.That(differing, Is.EqualTo(0), "BESTF1 must bake through BESTBACK's palette");

            Object.DestroyImmediate(runtime);
        }

        [Test]
        public void TheBakedSpriteCarriesTheTransparentIndexAsAlpha()
        {
            const string bakedTexturePath = "Assets/Generated/Sprites/amacld1a.spr.texture.asset";
            var baked = AssetDatabase.LoadAssetAtPath<Texture2D>(bakedTexturePath);
            if (baked == null)
                Assert.Ignore("no baked sprites - run Slipstream > Bake original content first");
            if (!OpenContent())
                Assert.Ignore("no content source (res/game or the settings asset)");

            var read = ContentRuntime.Store.Read(ContentId.Parse("amacld1a.spr"));
            Assert.That(read.Ok);
            var parsed = SpriteFile.Parse(read.Value, "AMACLD1A.SPR");
            Assert.That(parsed.Ok, parsed.Problem?.ToString());
            Assert.That(parsed.Value.TransparentIndex, Is.EqualTo(0));

            var runtime = SpriteTexture.Build(parsed.Value, null, "runtime");
            int transparent = 0;
            foreach (var pixel in runtime.GetPixels32())
                if (pixel.a == 0) transparent++;
            Assert.That(transparent, Is.EqualTo(2126), "the measured transparent pixel count");
            Assert.That(baked.GetPixels32().Length, Is.EqualTo(runtime.GetPixels32().Length));

            int bakedTransparent = 0;
            foreach (var pixel in baked.GetPixels32())
                if (pixel.a == 0) bakedTransparent++;
            Assert.That(bakedTransparent, Is.EqualTo(transparent));

            Object.DestroyImmediate(runtime);
        }

        [Test]
        public void ASpriteAssetExportsItsTextureAsPng()
        {
            const string assetPath = "Assets/Generated/Sprites/amacld1a.spr.asset";
            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(assetPath);
            if (sprite == null)
                Assert.Ignore("no baked sprites - run Slipstream > Bake original content first");

            Assert.That(SpritePngExport.IsSpriteAsset(assetPath), Is.True);
            Assert.That(SpritePngExport.IsSpriteAsset("Assets/Generated/Prefabs/racer0.shp.prefab"), Is.False);

            string pngPath = Path.Combine(Path.GetTempPath(),
                                          "slipstream-sprite-export-" + System.Guid.NewGuid().ToString("N") + ".png");
            try
            {
                string error;
                Assert.That(SpritePngExport.ExportSprite(assetPath, pngPath, out error), Is.True, error);

                byte[] bytes = File.ReadAllBytes(pngPath);
                var image = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                try
                {
                    Assert.That(image.LoadImage(bytes, false), Is.True, "the export is a readable PNG");
                    Assert.That(image.width, Is.EqualTo(sprite.texture.width));
                    Assert.That(image.height, Is.EqualTo(sprite.texture.height));
                    int transparent = 0;
                    foreach (Color32 pixel in image.GetPixels32())
                        if (pixel.a == 0) transparent++;
                    Assert.That(transparent, Is.GreaterThan(0), "the transparent index survives the export");
                }
                finally
                {
                    Object.DestroyImmediate(image);
                }
            }
            finally
            {
                if (File.Exists(pngPath)) File.Delete(pngPath);
            }
        }

        [Test]
        public void TheBakedFontIsACompleteFontAssetAndTheStripRemovesIt()
        {
            const string bakedFontPath = "Assets/Generated/Fonts/menufont.fnt.asset";
            var baked = AssetDatabase.LoadAssetAtPath<TMPro.TMP_FontAsset>(bakedFontPath);
            if (baked == null)
                Assert.Ignore("no baked fonts - run Slipstream > Bake original content first");
            if (!OpenContent())
                Assert.Ignore("no content source (res/game or the settings asset)");

            // one asset, one GUID: table, atlas and material together, so a scene can use it like any font
            Assert.That(AssetDatabase.AssetPathToGUID(bakedFontPath),
                        Is.EqualTo(ContentId.GuidFor("menufont.fnt#font").ToString("N")));
            Assert.That(baked.atlasTextures, Is.Not.Null);
            Assert.That(baked.atlasTextures.Length, Is.EqualTo(1));
            var atlas = baked.atlasTextures[0];
            Assert.That(atlas, Is.Not.Null, "the baked font carries its atlas: that is what makes it usable in the Editor");
            Assert.That(atlas.name, Is.EqualTo(baked.name + " Atlas"));
            Assert.That(baked.material.mainTexture, Is.SameAs(atlas), "and its material samples it");
            Assert.That(ShaderUtilities.GetPadding(baked.material, false, false), Is.EqualTo(TmpFontBuilder.AtlasPadding));

            // the whole asset is generated, so the ordinary folder rule takes it out of a build
            Assert.That(GeneratedAssets.IsGenerated(baked), Is.True);
            Assert.That(GeneratedAssets.IsGenerated(atlas), Is.True);

            // the metrics are the decode's: one character per glyph, the table's advance, the grid rect
            var read = ContentRuntime.Store.Read(ContentId.Parse("menufont.fnt"));
            Assert.That(read.Ok);
            var font = FontFile.Parse(read.Value, "MENUFONT.FNT");
            Assert.That(font.Ok, font.Problem?.ToString());

            Assert.That(baked.characterTable.Count, Is.EqualTo(font.Value.Count));
            Assert.That(baked.faceInfo.pointSize, Is.EqualTo(font.Value.Height));
            for (char c = 'A'; c <= 'Z'; c++)
            {
                TMP_Character character;
                Assert.That(baked.characterLookupTable.TryGetValue(c, out character), Is.True, "no '" + c + "'");
                Assert.That(character.glyph.metrics.horizontalAdvance, Is.EqualTo(font.Value.Advance(c)), "advance of '" + c + "'");

                var expected = TmpFontBuilder.AtlasRect(font.Value, c);
                Assert.That(character.glyph.glyphRect, Is.EqualTo(expected), "rect of '" + c + "'");
            }

            // and the atlas in the asset is the one the decode rebuilds, pixel for pixel
            Assert.That(atlas.width, Is.EqualTo(TmpFontBuilder.AtlasWidth(font.Value)));
            Assert.That(atlas.height, Is.EqualTo(TmpFontBuilder.AtlasHeight(font.Value)));
            Assert.That(atlas.filterMode, Is.EqualTo(FilterMode.Point));

            var rebuilt = TmpFontBuilder.BuildAtlas(font.Value, null, "rebuilt");
            var expectedPixels = rebuilt.GetPixels32();
            var actualPixels = atlas.GetPixels32();
            Assert.That(actualPixels.Length, Is.EqualTo(expectedPixels.Length));
            int differing = 0;
            for (int i = 0; i < expectedPixels.Length; i++)
                if (expectedPixels[i].a != actualPixels[i].a) differing++;
            Assert.That(differing, Is.EqualTo(0), "the rebuilt atlas and the baked atlas must be identical");

            Object.DestroyImmediate(rebuilt);
        }

        [Test]
        public void TheAuditRecognisesARepositoryPathUnderTheBakedRoot()
        {
            Assert.That(BuildAudit.IsBakedAssetFile("Slipstream 5000/Assets/Generated/Meshes/racer0.shp.asset"),
                        Is.True);
            Assert.That(BuildAudit.IsBakedAssetFile(@"Slipstream 5000\Assets\Generated\Prefabs\racer0.shp.prefab"),
                        Is.True);
            Assert.That(BuildAudit.IsBakedAssetFile("Slipstream 5000/Assets/Scripts/Content/ShpFile.cs"), Is.False);
            Assert.That(BuildAudit.IsBakedAssetFile("Slipstream 5000/Assets/Scripts/Content/Generated.cs"), Is.False);
        }
    }
}
