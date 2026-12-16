// The TMP half of the font pipeline: the font asset built from a decoded .FNT carries exactly the
// decode's metrics; the atlas it rebuilds is the atlas the bake wrote (AssetPipelineTests); and the
// hydrator adds the .ST string - plus, in a player, the whole font, because the strip removed it.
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

        static PaletteFile MenuPalette()
        {
            string archive = Path.Combine(BuildAudit.RepositoryRoot(), "res", "game", "SLIPCD.RES");
            if (!File.Exists(archive)) Assert.Ignore("res/game is not present; skipping the real-font part");

            using (var res = ResArchive.Open(archive).Value)
            {
                var bytes = res.Read(ContentId.Parse("mainmenu.spr"));
                Assert.That(bytes.Ok, bytes.Problem?.ToString());
                var parsed = SpriteFile.Parse(bytes.Value, "MAINMENU.SPR");
                Assert.That(parsed.Ok, parsed.Problem?.ToString());
                Assert.That(parsed.Value.Palette, Is.Not.Null, "MAINMENU.SPR carries the menu's palette");
                return parsed.Value.Palette;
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

                // metrics only: Build leaves the pixels to the caller (BuildComplete is the bake's entry)
                Assert.That(asset.atlasTexture, Is.Null);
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
            var atlas = TmpFontBuilder.BuildAtlas(font, MenuPalette(), "menufont atlas");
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
        public void TheMenuAtlasCarriesTheOriginalsShading()
        {
            var font = MenuFont();
            var palette = MenuPalette();
            var atlas = TmpFontBuilder.BuildAtlas(font, palette, "menufont atlas");
            try
            {
                var pixels = atlas.GetPixels32();
                var rgb = palette.ToEightBitImage();
                int width = atlas.width;
                var glyph = font.Glyph('O');
                var rect = TmpFontBuilder.AtlasRect(font, 'O');
                int checkedPixels = 0;
                for (int y = 0; y < font.Height; y++)
                    for (int x = 0; x < font.Width; x++)
                    {
                        byte ink = glyph[y * font.Width + x];
                        Color32 got = pixels[(rect.y + font.Height - 1 - y) * width + rect.x + x];
                        if (ink == 0)
                        {
                            Assert.That(got.a, Is.EqualTo(0), "background stays transparent at " + x + "," + y);
                            continue;
                        }
                        Assert.That(got.a, Is.EqualTo(255), "ink is opaque at " + x + "," + y);
                        Assert.That(got.r, Is.EqualTo(rgb[ink * 3]), "'O' pixel " + x + "," + y + " red for index 0x" + ink.ToString("x2"));
                        Assert.That(got.g, Is.EqualTo(rgb[ink * 3 + 1]), "'O' pixel " + x + "," + y + " green");
                        Assert.That(got.b, Is.EqualTo(rgb[ink * 3 + 2]), "'O' pixel " + x + "," + y + " blue");
                        checkedPixels++;
                    }
                Assert.That(checkedPixels, Is.GreaterThan(40), "the 'O' cell has real ink");

                // the three shades the original menu shows: white face, slate shadow, light-blue highlight
                // (the mode 13h page measured 252/100/164 for the same indices - the 6-bit DAC truncates)
                Assert.That(rgb[0xa5 * 3], Is.GreaterThan(200), "0xa5 is the white face");
                Assert.That(rgb[0x88 * 3 + 2], Is.GreaterThan(rgb[0x88 * 3]), "0x88 is the blue-ish shadow");
                Assert.That(rgb[0x47 * 3 + 2], Is.GreaterThan(200), "0x47 is the light-blue highlight");
            }
            finally
            {
                Object.DestroyImmediate(atlas);
            }
        }

        [Test]
        public void AssigningTheAtlasGivesTmpItsTexture()
        {
            var font = MenuFont();
            var asset = TmpFontBuilder.Build(font, "menufont");
            var atlas = TmpFontBuilder.BuildAtlas(font, MenuPalette(), "menufont atlas");
            try
            {
                Assert.That(asset.atlasTexture, Is.Null, "TmpFontBuilder.Build leaves the pixels to its caller");

                TmpFontBuilder.AssignAtlas(asset, atlas);

                Assert.That(asset.atlasTextures[0], Is.SameAs(atlas));
                Assert.That(asset.material.mainTexture, Is.SameAs(atlas), "the material samples the atlas");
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
        public void BuildCompleteIsTheAssetASceneCanUseLikeAnyFont()
        {
            var font = MenuFont();
            Texture2D atlas;
            var asset = TmpFontBuilder.BuildComplete(font, MenuPalette(), "menufont", out atlas);
            try
            {
                Assert.That(asset, Is.Not.Null);
                Assert.That(atlas, Is.Not.Null);
                Assert.That(asset.atlasTexture, Is.SameAs(atlas), "the asset carries its atlas, so TMP can draw with it");
                Assert.That(asset.material.mainTexture, Is.SameAs(atlas));
                Assert.That(asset.atlasPopulationMode, Is.EqualTo(AtlasPopulationMode.Static));
                Assert.That(asset.atlasTexture.width, Is.EqualTo(TmpFontBuilder.AtlasWidth(font)));
                Assert.That(asset.atlasTexture.height, Is.EqualTo(TmpFontBuilder.AtlasHeight(font)));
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
        public void TheHydratorOnlyFillsTheStringWhenTheSceneHasAFont()
        {
            if (!OpenContent()) Assert.Ignore("no content source (res/game)");

            // the Editor's situation: the scene holds the complete baked font, so the hydrator must not
            // touch it - assigning it like a normal font is the whole point
            var font = MenuFont();
            var baked = TmpFontBuilder.BuildComplete(font, MenuPalette(), "menufont", out var bakedAtlas);
            var host = new GameObject("text", typeof(RectTransform), typeof(TextMeshProUGUI));
            host.SetActive(false);                       // no OnEnable: the test drives the load itself
            var tmp = host.GetComponent<TextMeshProUGUI>();
            tmp.font = baked;
            var hydrator = host.AddComponent<TmpFontHydrator>();
            hydrator.Configure("menufont.fnt", null);
            hydrator.ConfigureStringTable("mainmenu.st0", "OPT1");
            try
            {
                hydrator.LoadAsync().GetAwaiter().GetResult();

                Assert.That(tmp.text, Is.EqualTo("One Player"), "the .ST tag's English string");
                Assert.That(tmp.font, Is.SameAs(baked), "the baked font is left exactly as the scene has it");
                Assert.That(tmp.font.atlasTexture, Is.SameAs(bakedAtlas));
            }
            finally
            {
                Object.DestroyImmediate(host);
                if (baked != null)
                {
                    Object.DestroyImmediate(baked.material);
                    Object.DestroyImmediate(baked);
                }
                Object.DestroyImmediate(bakedAtlas);
            }
        }

        [Test]
        public void AnInkOnlyFontUsesTheShaderThatShipsInTheBuild()
        {
            // solidInk fonts (the vehicle screen's Accept / Cancel / View labels) are a white mask the
            // label's tint colours.  The material still has to name a shader a player contains: TMP's
            // own bitmap shader is referenced by no packed asset, so the build strips it, the font
            // could not be built at all and every such label fell back to TMP's default font.
            Assert.That(Shader.Find(TmpFontBuilder.BitmapShader), Is.Not.Null,
                        TmpFontBuilder.BitmapShader + " must live in a Resources folder");

            var font = MenuFont();
            var asset = TmpFontBuilder.BuildComplete(font, null, "small", out var atlas);
            try
            {
                Assert.That(asset, Is.Not.Null, "an ink-only font is built without a palette");
                Assert.That(asset.material.shader.name, Is.EqualTo(TmpFontBuilder.BitmapShader));
                Assert.That(atlas, Is.Not.Null);

                // the mask is white wherever the glyph has ink: the tint does the colouring
                var pixels = atlas.GetPixels32();
                int inked = 0;
                foreach (var pixel in pixels)
                {
                    if (pixel.a < 128) continue;
                    inked++;
                    Assert.That(pixel.r, Is.EqualTo(255));
                    Assert.That(pixel.g, Is.EqualTo(255));
                    Assert.That(pixel.b, Is.EqualTo(255));
                }
                Assert.That(inked, Is.GreaterThan(0), "the mask carries the glyphs");
            }
            finally
            {
                if (asset != null)
                {
                    if (asset.material != null) Object.DestroyImmediate(asset.material);
                    Object.DestroyImmediate(asset);
                }
                if (atlas != null) Object.DestroyImmediate(atlas);
            }
        }

        [Test]
        public void TheHydratorBuildsTheFontWhenTheStripTookIt()
        {
            if (!OpenContent()) Assert.Ignore("no content source (res/game)");

            // the player's situation: the strip removed the font asset with the folder rule, so TMP_Text
            // arrives with no font and the hydrator rebuilds table *and* atlas from the user's .FNT
            var font = MenuFont();
            var host = new GameObject("text", typeof(RectTransform), typeof(TextMeshProUGUI));
            host.SetActive(false);
            var tmp = host.GetComponent<TextMeshProUGUI>();
            var hydrator = host.AddComponent<TmpFontHydrator>();
            hydrator.Configure("menufont.fnt", null);
            hydrator.ConfigureStringTable("mainmenu.st0", "OPT1");
            try
            {
                // with no font in the scene TMP substitutes its own default, which is the signal the
                // hydrator looks for - the stripped player's state
                Assert.That(tmp.font == null || tmp.font == TMP_Settings.defaultFontAsset, Is.True,
                            "nothing is baked in this scene, like a stripped player");

                hydrator.LoadAsync().GetAwaiter().GetResult();

                Assert.That(tmp.text, Is.EqualTo("One Player"), "the .ST tag's string survives the strip");
                Assert.That(tmp.font, Is.Not.Null, "the hydrator built the font from the entry");
                Assert.That(tmp.font, Is.Not.SameAs(TMP_Settings.defaultFontAsset), "and not TMP's default");
                Assert.That(tmp.font.atlasTexture, Is.Not.Null);
                Assert.That(tmp.font.atlasTexture.width, Is.EqualTo(TmpFontBuilder.AtlasWidth(font)));
                Assert.That(tmp.font.atlasTexture.height, Is.EqualTo(TmpFontBuilder.AtlasHeight(font)));
                Assert.That(tmp.font.atlasTexture.filterMode, Is.EqualTo(FilterMode.Point));
                Assert.That(tmp.font.material.mainTexture, Is.SameAs(tmp.font.atlasTexture));

                TMP_Character o;
                Assert.That(tmp.font.characterLookupTable.TryGetValue('O', out o), Is.True);
                Assert.That(o.glyph.glyphRect, Is.EqualTo(TmpFontBuilder.AtlasRect(font, 'O')));
                Assert.That(o.glyph.metrics.horizontalAdvance, Is.EqualTo(font.Advance('O')));

                // ForceRuntimePath is the same path in the Editor, on a text that does have a font
                hydrator.ForceRuntimePath = true;
                hydrator.LoadAsync().GetAwaiter().GetResult();
                Assert.That(tmp.font, Is.Not.Null);
                Assert.That(tmp.font.atlasTexture, Is.Not.Null);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }
    }
}
