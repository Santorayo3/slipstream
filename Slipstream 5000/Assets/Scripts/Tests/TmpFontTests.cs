// The TMP half of the font pipeline: the font asset built from a decoded .FNT carries exactly the
// decode's metrics; the atlas rebuilt from the entry is the atlas the bake wrote (AssetPipelineTests);
// and the hydrator hands a rebuilt atlas to a shipped font asset and the .ST string to the text.
using System.IO;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Editor;
using Slipstream.Game;
using TMPro;
using UnityEngine;

namespace Slipstream.Tests
{
    public sealed class TmpFontTests
    {
        static FontFile MenuFont()
        {
            string archive = Path.Combine(BuildAudit.RepositoryRoot(), "res", "game", "SLIPCD.RES");
            if (!File.Exists(archive)) Assert.Ignore("res/game is not present; skipping the real-font part");

            using (var res = ResArchive.Open(archive).Value)
            {
                var bytes = res.Read(ContentId.Parse("menufont.fnt"));
                Assert.That(bytes.Ok, bytes.Problem?.ToString());
                var parsed = FontFile.Parse(bytes.Value, "MENUFONT.FNT");
                Assert.That(parsed.Ok, parsed.Problem?.ToString());
                return parsed.Value;
            }
        }

        static bool OpenContent()
        {
            if (ContentRuntime.Ready) return true;

            var settings = ScriptableObject.CreateInstance<ContentSettings>();
            settings.hideFlags = HideFlags.DontSave;
            string local = Path.Combine(BuildAudit.RepositoryRoot(), "res", "game");
            if (!Directory.Exists(local)) return false;
            settings.SetPaths(local, null);
            return ContentPreview.EnsureStarted(settings);
        }

        [Test]
        public void TheFontAssetCarriesTheDecodesMetrics()
        {
            var font = MenuFont();
            var asset = TmpFontBuilder.Build(font, "menufont");
            try
            {
                Assert.That(asset, Is.Not.Null, "TmpFontBuilder.Build returned null (is the TMP bitmap shader installed?)");
                Assert.That(asset.faceInfo.pointSize, Is.EqualTo(font.Height));
                Assert.That(asset.characterTable.Count, Is.EqualTo(font.Count));
                Assert.That(asset.characterLookupTable.Count, Is.GreaterThanOrEqualTo(font.Count),
                            "ReadFontAssetDefinition built the lookup tables (TMP adds its own special characters)");

                // the metrics are the .FNT table's, in character-code order
                for (char c = 'A'; c <= 'Z'; c++)
                {
                    TMP_Character character;
                    Assert.That(asset.characterLookupTable.TryGetValue(c, out character), Is.True, "no '" + c + "'");
                    Assert.That(character.glyph.metrics.horizontalAdvance, Is.EqualTo(font.Advance(c)), "advance of '" + c + "'");
                    Assert.That(character.glyph.glyphRect, Is.EqualTo(TmpFontBuilder.AtlasRect(font, c)),
                                "rect of '" + c + "'");
                    Assert.That(character.glyph.metrics.width, Is.EqualTo(font.Width));
                    Assert.That(character.glyph.metrics.height, Is.EqualTo(font.Height));
                }

                // metrics only: the atlas is assigned later, by whoever has the pixels
                Assert.That(asset.atlasTextures, Is.Not.Null);
                foreach (var texture in asset.atlasTextures) Assert.That(texture, Is.Null);
                Assert.That(GeneratedAssets.IsMetricsOnlyFont(asset), Is.True);
            }
            finally
            {
                if (asset != null)
                {
                    Object.DestroyImmediate(asset.material);
                    Object.DestroyImmediate(asset);
                }
            }
        }

        [Test]
        public void TheAtlasCarriesThePaddingTmpSamples()
        {
            var font = MenuFont();
            var atlas = TmpFontBuilder.BuildAtlas(font, "menufont atlas");
            var asset = TmpFontBuilder.Build(font, "menufont");
            try
            {
                // the bitmap shader declares no _Padding, so TMP samples every rect one pixel wider on
                // each side; the atlas has to leave that pixel empty
                Assert.That(TmpFontBuilder.AtlasPadding, Is.EqualTo(1));
                Assert.That(asset.atlasPadding, Is.EqualTo(TmpFontBuilder.AtlasPadding));
                Assert.That(atlas.width, Is.EqualTo(TmpFontBuilder.GlyphAtlasColumns * TmpFontBuilder.CellWidth(font)));
                Assert.That(atlas.height, Is.EqualTo(TmpFontBuilder.Rows(font) * TmpFontBuilder.CellHeight(font)));

                var pixels = atlas.GetPixels32();
                foreach (char c in "!Os%")
                {
                    var rect = TmpFontBuilder.AtlasRect(font, c);

                    for (int x = rect.x - 1; x <= rect.x + rect.width; x++)
                    {
                        Assert.That(pixels[(rect.y - 1) * atlas.width + x].a, Is.EqualTo(0), "border above '" + c + "'");
                        Assert.That(pixels[(rect.y + rect.height) * atlas.width + x].a, Is.EqualTo(0),
                                    "border below '" + c + "'");
                    }
                    for (int y = rect.y - 1; y <= rect.y + rect.height; y++)
                    {
                        Assert.That(pixels[y * atlas.width + rect.x - 1].a, Is.EqualTo(0), "border left of '" + c + "'");
                        Assert.That(pixels[y * atlas.width + rect.x + rect.width].a, Is.EqualTo(0),
                                    "border right of '" + c + "'");
                    }

                    var glyph = font.Glyph(c);
                    for (int y = 0; y < font.Height; y++)
                        for (int x = 0; x < font.Width; x++)
                        {
                            byte alpha = pixels[(rect.y + font.Height - 1 - y) * atlas.width + rect.x + x].a;
                            byte expected = glyph[y * font.Width + x] != 0 ? (byte)255 : (byte)0;
                            Assert.That(alpha, Is.EqualTo(expected), "pixel " + x + "," + y + " of '" + c + "'");
                        }
                }
            }
            finally
            {
                Object.DestroyImmediate(atlas);
                if (asset != null)
                {
                    Object.DestroyImmediate(asset.material);
                    Object.DestroyImmediate(asset);
                }
            }
        }

        [Test]
        public void AssigningTheAtlasGivesTmpItsTexture()
        {
            var font = MenuFont();
            var asset = TmpFontBuilder.Build(font, "menufont");
            var atlas = TmpFontBuilder.BuildAtlas(font, "menufont atlas");
            try
            {
                Assert.That(GeneratedAssets.IsMetricsOnlyFont(asset), Is.True);

                TmpFontBuilder.AssignAtlas(asset, atlas);

                Assert.That(asset.atlasTextures[0], Is.SameAs(atlas));
                Assert.That(asset.material.mainTexture, Is.SameAs(atlas), "the material samples the rebuilt atlas");
                Assert.That(GeneratedAssets.IsMetricsOnlyFont(asset), Is.False,
                            "once a texture is in it, the asset is no longer metrics-only");
            }
            finally
            {
                if (asset != null)
                {
                    Object.DestroyImmediate(asset.material);
                    Object.DestroyImmediate(asset);
                }
                Object.DestroyImmediate(atlas);
            }
        }

        [Test]
        public void TheHydratorAssignsTheAtlasAndTheStringTableText()
        {
            if (!OpenContent()) Assert.Ignore("no content source (res/game)");

            var host = new GameObject("text", typeof(RectTransform), typeof(TextMeshProUGUI));
            host.SetActive(false);                       // no OnEnable: the test drives the load itself
            var tmp = host.GetComponent<TextMeshProUGUI>();
            var hydrator = host.AddComponent<TmpFontHydrator>();
            hydrator.Configure("menufont.fnt", null);
            hydrator.ConfigureStringTable("mainmenu.st0", "OPT1");
            try
            {
                hydrator.LoadAsync().GetAwaiter().GetResult();

                Assert.That(tmp.text, Is.EqualTo("One Player"), "the .ST tag's English string");
                Assert.That(tmp.font, Is.Not.Null, "the hydrator built the font asset (nothing was baked here)");
                Assert.That(tmp.font.atlasTexture, Is.Not.Null, "the atlas was rebuilt and assigned");
                Assert.That(tmp.font.atlasTexture.width, Is.EqualTo(TmpFontBuilder.AtlasWidth(MenuFont())));
                Assert.That(tmp.font.atlasTexture.height, Is.EqualTo(TmpFontBuilder.AtlasHeight(MenuFont())));
                Assert.That(tmp.font.atlasTexture.filterMode, Is.EqualTo(FilterMode.Point));
                Assert.That(tmp.font.material.mainTexture, Is.SameAs(tmp.font.atlasTexture));

                TMP_Character o;
                Assert.That(tmp.font.characterLookupTable.TryGetValue('O', out o), Is.True);
                Assert.That(o.glyph.metrics.horizontalAdvance, Is.EqualTo(11), "the table's advance for 'O'");
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void TheShippedMetricsFontKeepsItsTableAndGetsTheRebuiltAtlas()
        {
            if (!OpenContent()) Assert.Ignore("no content source (res/game)");

            // the player's situation after the strip: the metrics-only font asset survives, its atlas
            // does not, so the hydrator must rebuild the pixels and leave the shipped metrics alone
            var font = MenuFont();
            var shipped = TmpFontBuilder.Build(font, "menufont");
            var host = new GameObject("text", typeof(RectTransform), typeof(TextMeshProUGUI));
            host.SetActive(false);
            var tmp = host.GetComponent<TextMeshProUGUI>();
            var hydrator = host.AddComponent<TmpFontHydrator>();
            hydrator.Configure("menufont.fnt", "One Player");
            hydrator.BakedFontAsset = shipped;
            hydrator.BakedAtlas = null;
            try
            {
                hydrator.LoadAsync().GetAwaiter().GetResult();

                Assert.That(tmp.font, Is.Not.Null);
                Assert.That(tmp.font, Is.Not.SameAs(shipped), "the text draws with a runtime copy");
                Assert.That(tmp.font.material, Is.Not.SameAs(shipped.material), "and its own material");
                Assert.That(tmp.font.atlasTexture, Is.Not.Null, "the atlas was rebuilt from the entry");
                Assert.That(tmp.font.atlasTexture.width, Is.EqualTo(TmpFontBuilder.AtlasWidth(font)));
                Assert.That(tmp.font.atlasTexture.height, Is.EqualTo(TmpFontBuilder.AtlasHeight(font)));

                TMP_Character o;
                Assert.That(tmp.font.characterLookupTable.TryGetValue('O', out o), Is.True);
                Assert.That(o.glyph.glyphRect, Is.EqualTo(TmpFontBuilder.AtlasRect(font, 'O')),
                            "the shipped rect still names the rebuilt cell");
                Assert.That(o.glyph.metrics.horizontalAdvance, Is.EqualTo(font.Advance('O')));

                Assert.That(GeneratedAssets.IsMetricsOnlyFont(shipped), Is.True,
                            "the baked asset must stay metrics-only; an Editor save would bake the pixels into it");
                foreach (var texture in shipped.atlasTextures) Assert.That(texture, Is.Null);
            }
            finally
            {
                Object.DestroyImmediate(host);
                if (shipped != null)
                {
                    Object.DestroyImmediate(shipped.material);
                    Object.DestroyImmediate(shipped);
                }
            }
        }
    }
}

