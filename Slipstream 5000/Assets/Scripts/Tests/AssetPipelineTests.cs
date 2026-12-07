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

            // a second generated asset, the shape of a baked .FNT (a BakedFont under Generated/)
            string probeFontPath = ProbeFolder + "/probe.font.asset";
            var probeFontAsset = ScriptableObject.CreateInstance<BakedFont>();
            probeFontAsset.name = "strip font";
            probeFontAsset.cellWidth = 7;
            probeFontAsset.cellHeight = 8;
            probeFontAsset.rows = 1;
            probeFontAsset.firstChar = 32;
            probeFontAsset.glyphCount = 1;
            probeFontAsset.advances = new ushort[] { 7 };
            AssetDatabase.CreateAsset(probeFontAsset, probeFontPath);
            AssetDatabase.ImportAsset(probeFontPath);
            var probeFont = AssetDatabase.LoadAssetAtPath<BakedFont>(probeFontPath);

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

                var label = new GameObject("label", typeof(RectTransform), typeof(BitmapText));
                label.SetActive(false);
                label.transform.SetParent(host.transform, false);
                var graphic = label.GetComponent<BitmapText>();
                graphic.Configure("menufont.fnt", "One Player");
                graphic.BakedFontAsset = probeFont;

                Assert.That(GeneratedAssets.CountContentIds(scene), Is.EqualTo(2),
                            "two hydrators; the text graphic is a Graphic and carries its own id string");

                int stripped = GeneratedAssets.StripScene(scene);

                Assert.That(stripped, Is.EqualTo(3),
                            "the generated material, the generated sprite texture and the font atlas are removed");
                Assert.That(renderer.sharedMaterials[0], Is.Null, "the baked material is gone from the build copy");
                Assert.That(renderer.sharedMaterials[1], Is.SameAs(notGenerated), "a runtime material is not touched");
                Assert.That(rawImage.texture, Is.Null, "an Image/RawImage loses its baked sprite the same way");
                Assert.That(graphic.BakedFontAsset, Is.Null, "the text graphic loses its baked font the same way");
                Assert.That(hydrator.AssetId, Is.EqualTo("racer0.shp"),
                            "the id is what the player rehydrates from, so the strip must keep it");
                Assert.That(spriteHydrator.AssetId, Is.EqualTo("gremlogo.spr"));
                Assert.That(graphic.FontId, Is.EqualTo("menufont.fnt"));
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
                AssetDatabase.DeleteAsset(probePath);
                AssetDatabase.DeleteAsset(probeTexturePath);
                AssetDatabase.DeleteAsset(probeFontPath);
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
        public void TheBakedFontEqualsTheRuntimeBuild()
        {
            const string bakedFontPath = "Assets/Generated/Fonts/menufont.fnt.asset";
            var baked = AssetDatabase.LoadAssetAtPath<BakedFont>(bakedFontPath);
            if (baked == null)
                Assert.Ignore("no baked fonts - run Slipstream > Bake original content first");
            if (!OpenContent())
                Assert.Ignore("no content source (res/game or the settings asset)");

            Assert.That(AssetDatabase.AssetPathToGUID(bakedFontPath),
                        Is.EqualTo(ContentId.GuidFor("menufont.fnt#font").ToString("N")),
                        "the baked font's GUID comes from its id and role - one reference strips metrics and atlas");
            Assert.That(AssetDatabase.LoadAllAssetsAtPath(bakedFontPath).Length, Is.EqualTo(2),
                        "the font and its atlas are one asset with the texture as a sub-asset");

            var read = ContentRuntime.Store.Read(ContentId.Parse("menufont.fnt"));
            Assert.That(read.Ok);
            var font = FontFile.Parse(read.Value, "MENUFONT.FNT");
            Assert.That(font.Ok, font.Problem?.ToString());

            var runtime = BakedFont.FromFont(font.Value, "runtime");
            Assert.That(baked.cellWidth, Is.EqualTo(runtime.cellWidth));
            Assert.That(baked.cellHeight, Is.EqualTo(runtime.cellHeight));
            Assert.That(baked.firstChar, Is.EqualTo(runtime.firstChar));
            Assert.That(baked.glyphCount, Is.EqualTo(runtime.glyphCount));
            Assert.That(baked.advances, Is.EqualTo(runtime.advances), "every advance must match the .FNT table");
            Assert.That(baked.atlas.width, Is.EqualTo(runtime.atlas.width));
            Assert.That(baked.atlas.height, Is.EqualTo(runtime.atlas.height));

            var expected = runtime.atlas.GetPixels32();
            var actual = baked.atlas.GetPixels32();
            int differing = 0;
            for (int i = 0; i < expected.Length; i++)
                if (expected[i].a != actual[i].a) differing++;
            Assert.That(differing, Is.EqualTo(0), "the baked atlas and the runtime atlas must be identical");

            Object.DestroyImmediate(runtime.atlas);
            Object.DestroyImmediate(runtime);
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
