// The proof for docs/asset-pipeline.md: the Editor's baked ship is the real thing, the runtime path
// rebuilds exactly the same mesh, and the strip removes the baked references while keeping the content
// ids the player needs.
//
// The parity test is the load-bearing one.  It compares *state* - vertex count, submesh count, bounds,
// per-group palette index - between the mesh read back from Assets/Generated/ and the mesh
// ShipMeshHydrator builds from the archive, because both go through ShpMeshBuilder.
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
                        Assert.That(renderer.sharedMaterials[i].GetFloat("_PaletteIndex"),
                                    Is.EqualTo(bakedRenderer.sharedMaterials[i].GetFloat("_PaletteIndex")),
                                    "slot " + i + " resolves to a different palette entry");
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

            // a second generated asset, the shape of a baked .FNT atlas, plus a metrics-only TMP font asset
            // under the baked root - the font must survive the strip while the atlas does not
            string probeFontAtlasPath = ProbeFolder + "/probe.fontatlas.asset";
            var probeFontAtlasAsset = new Texture2D(4, 4, TextureFormat.Alpha8, false) { name = "strip font atlas" };
            AssetDatabase.CreateAsset(probeFontAtlasAsset, probeFontAtlasPath);
            AssetDatabase.ImportAsset(probeFontAtlasPath);
            var probeFontAtlas = AssetDatabase.LoadAssetAtPath<Texture2D>(probeFontAtlasPath);

            string probeMetricsFontPath = ProbeFolder + "/probe.font.asset";
            var probeMetricsFont = ScriptableObject.CreateInstance<TMPro.TMP_FontAsset>();
            probeMetricsFont.name = "strip metrics font";
            AssetDatabase.CreateAsset(probeMetricsFont, probeMetricsFontPath);
            AssetDatabase.ImportAsset(probeMetricsFontPath);
            probeMetricsFont = AssetDatabase.LoadAssetAtPath<TMPro.TMP_FontAsset>(probeMetricsFontPath);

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
                var fontHydrator = label.AddComponent<TmpFontHydrator>();
                fontHydrator.Configure("menufont.fnt", "One Player");
                fontHydrator.BakedFontAsset = probeMetricsFont;
                fontHydrator.BakedAtlas = probeFontAtlas;

                Assert.That(GeneratedAssets.CountContentIds(scene), Is.EqualTo(2),
                            "two hydrators; the text uses TMP, whose font asset is not a ContentHydrator");

                int stripped = GeneratedAssets.StripScene(scene);

                Assert.That(stripped, Is.EqualTo(3),
                            "the generated material, the generated sprite texture and the font atlas are removed");
                Assert.That(renderer.sharedMaterials[0], Is.Null, "the baked material is gone from the build copy");
                Assert.That(renderer.sharedMaterials[1], Is.SameAs(notGenerated), "a runtime material is not touched");
                Assert.That(rawImage.texture, Is.Null, "an Image/RawImage loses its baked sprite the same way");
                Assert.That(fontHydrator.BakedAtlas, Is.Null, "the text loses its baked font atlas the same way");
                Assert.That(fontHydrator.BakedFontAsset, Is.SameAs(probeMetricsFont),
                            "the metrics-only font asset stays: it is what the rebuilt atlas is assigned to");
                Assert.That(hydrator.AssetId, Is.EqualTo("racer0.shp"),
                            "the id is what the player rehydrates from, so the strip must keep it");
                Assert.That(spriteHydrator.AssetId, Is.EqualTo("gremlogo.spr"));
                Assert.That(fontHydrator.FontId, Is.EqualTo("menufont.fnt"));
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
                AssetDatabase.DeleteAsset(probePath);
                AssetDatabase.DeleteAsset(probeTexturePath);
                AssetDatabase.DeleteAsset(probeFontAtlasPath);
                AssetDatabase.DeleteAsset(probeMetricsFontPath);
                Object.DestroyImmediate(notGenerated);
            }
        }

        [Test]
        public void TheBakedSpriteEqualsTheDecodedPixels()
        {
            const string bakedSpritePath = "Assets/Generated/Sprites/gremlogo.spr.asset";
            var baked = AssetDatabase.LoadAssetAtPath<Texture2D>(bakedSpritePath);
            if (baked == null)
                Assert.Ignore("no baked sprites - run Slipstream > Bake original content first");
            if (!OpenContent())
                Assert.Ignore("no content source (res/game or the settings asset)");

            Assert.That(AssetDatabase.AssetPathToGUID(bakedSpritePath),
                        Is.EqualTo(ContentId.GuidFor("gremlogo.spr#sprite").ToString("N")),
                        "the baked sprite's GUID comes from its id and role");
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
        public void TheBakedFontShipsMetricsAndRebuildsItsAtlas()
        {
            const string bakedFontPath = "Assets/Generated/Fonts/menufont.fnt.asset";
            const string bakedAtlasPath = "Assets/Generated/Fonts/menufont.fnt.atlas.asset";
            var baked = AssetDatabase.LoadAssetAtPath<TMPro.TMP_FontAsset>(bakedFontPath);
            if (baked == null)
                Assert.Ignore("no baked fonts - run Slipstream > Bake original content first");
            if (!OpenContent())
                Assert.Ignore("no content source (res/game or the settings asset)");

            // the font asset is the one baked asset that ships, and only because it has no pixels
            Assert.That(AssetDatabase.AssetPathToGUID(bakedFontPath),
                        Is.EqualTo(ContentId.GuidFor("menufont.fnt#font").ToString("N")));
            Assert.That(AssetDatabase.AssetPathToGUID(bakedAtlasPath),
                        Is.EqualTo(ContentId.GuidFor("menufont.fnt#fontatlas").ToString("N")));
            Assert.That(baked.atlasTextures, Is.Not.Null);
            foreach (var texture in baked.atlasTextures)
                Assert.That(texture, Is.Null, "the shipped font asset must carry no atlas texture");
            Assert.That(baked.material.mainTexture, Is.Null, "its material must not reference an atlas either");

            Assert.That(GeneratedAssets.IsGenerated(baked), Is.False, "a metrics-only font asset is kept");
            Assert.That(BuildAudit.IsAllowedBakedAsset(bakedFontPath), Is.True);
            var atlasAsset = AssetDatabase.LoadAssetAtPath<Texture2D>(bakedAtlasPath);
            Assert.That(GeneratedAssets.IsGenerated(atlasAsset), Is.True, "the atlas itself is stripped");
            Assert.That(BuildAudit.IsAllowedBakedAsset(bakedAtlasPath), Is.False);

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

            // rebuilding the atlas from the entry must reproduce the baked one, pixel for pixel
            Assert.That(atlasAsset.width, Is.EqualTo(TmpFontBuilder.AtlasWidth(font.Value)));
            Assert.That(atlasAsset.height, Is.EqualTo(TmpFontBuilder.AtlasHeight(font.Value)));
            Assert.That(atlasAsset.filterMode, Is.EqualTo(FilterMode.Point));

            var rebuilt = TmpFontBuilder.BuildAtlas(font.Value, "rebuilt");
            Assert.That(rebuilt.width, Is.EqualTo(atlasAsset.width));
            Assert.That(rebuilt.height, Is.EqualTo(atlasAsset.height));

            var expectedPixels = rebuilt.GetPixels32();
            var actualPixels = atlasAsset.GetPixels32();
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
