// The Configuration screen's decoded tables and settings (docs/formats/configuration.md).
using System;
using System.IO;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Editor;
using Slipstream.Game;
using TMPro;
using UnityEngine;

namespace Slipstream.Tests
{
    public class ConfigurationTests
    {
        static string Archive()
        {
            string path = Path.Combine(BuildAudit.RepositoryRoot(), "res", "game", "SLIPCD.RES");
            return File.Exists(path) ? path : null;
        }

        static ContentSettings OpenContent()
        {
            var settings = ScriptableObject.CreateInstance<ContentSettings>();
            settings.SetPaths(Archive(), Path.Combine(Path.GetTempPath(), "slipstream-config-tests-" +
                                                              Guid.NewGuid().ToString("N").Substring(0, 8)));
            var opened = ContentRuntime.Initialize(settings);
            Assert.IsTrue(opened.Ok, opened.Problem?.ToString());
            return settings;
        }

        static byte[] Read(string id)
        {
            Assert.IsTrue(MenuArt.TryRead(id, out byte[] bytes, out var problem), problem?.ToString());
            return bytes;
        }

        [Test]
        public void TheRootHitTableIsTheMeasuredTableAt0x4754c()
        {
            // count 7, eight-byte entries (x1, y1, x2, y2 inclusive) from 0x4754e
            Assert.AreEqual(7, ConfigurationScreen.RootRects.Length);
            CollectionAssert.AreEqual(new[] { 100, 10, 220, 28 }, ConfigurationScreen.RootRects[0]);
            CollectionAssert.AreEqual(new[] { 25, 43, 157, 61 }, ConfigurationScreen.RootRects[1]);
            CollectionAssert.AreEqual(new[] { 163, 43, 281, 61 }, ConfigurationScreen.RootRects[2]);
            CollectionAssert.AreEqual(new[] { 25, 65, 157, 83 }, ConfigurationScreen.RootRects[3]);
            CollectionAssert.AreEqual(new[] { 113, 171, 207, 189 }, ConfigurationScreen.RootRects[4]);
            CollectionAssert.AreEqual(new[] { 163, 65, 281, 83 }, ConfigurationScreen.RootRects[5]);
            CollectionAssert.AreEqual(new[] { 25, 87, 157, 105 }, ConfigurationScreen.RootRects[6]);

            // the boundaries are inclusive and the order is the table's
            Assert.AreEqual(1, ConfigurationScreen.RootRowAt(100f, 10f));
            Assert.AreEqual(1, ConfigurationScreen.RootRowAt(220f, 28f));
            Assert.AreEqual(2, ConfigurationScreen.RootRowAt(25f, 43f), "General top-left");
            Assert.AreEqual(2, ConfigurationScreen.RootRowAt(157f, 61f), "General bottom-right");
            Assert.AreEqual(0, ConfigurationScreen.RootRowAt(158f, 61f), "one pixel past General");
            Assert.AreEqual(3, ConfigurationScreen.RootRowAt(163f, 43f), "Controls");
            Assert.AreEqual(4, ConfigurationScreen.RootRowAt(25f, 65f), "Detail");
            Assert.AreEqual(5, ConfigurationScreen.RootRowAt(160f, 180f), "Continue");
            Assert.AreEqual(6, ConfigurationScreen.RootRowAt(200f, 74f), "Difficulty");
            Assert.AreEqual(7, ConfigurationScreen.RootRowAt(91f, 96f), "Sound");
            Assert.AreEqual(0, ConfigurationScreen.RootRowAt(160f, 70f), "the gap between the two columns");
        }

        [Test]
        public void TheGeneralHitTableIsTheMeasuredTableAt0x47c44()
        {
            Assert.AreEqual(7, ConfigurationScreen.GeneralRects.Length);
            CollectionAssert.AreEqual(new[] { 25, 43, 281, 59 }, ConfigurationScreen.GeneralRects[0]);
            CollectionAssert.AreEqual(new[] { 25, 63, 281, 79 }, ConfigurationScreen.GeneralRects[1]);
            CollectionAssert.AreEqual(new[] { 25, 83, 281, 99 }, ConfigurationScreen.GeneralRects[2]);
            CollectionAssert.AreEqual(new[] { 25, 103, 281, 119 }, ConfigurationScreen.GeneralRects[3]);
            CollectionAssert.AreEqual(new[] { 25, 123, 281, 139 }, ConfigurationScreen.GeneralRects[4]);
            CollectionAssert.AreEqual(new[] { 100, 169, 195, 187 }, ConfigurationScreen.GeneralRects[5]);
            CollectionAssert.AreEqual(new[] { 100, 10, 220, 28 }, ConfigurationScreen.GeneralRects[6]);

            Assert.AreEqual(1, ConfigurationScreen.GeneralRowAt(25f, 43f));
            Assert.AreEqual(1, ConfigurationScreen.GeneralRowAt(281f, 59f));
            Assert.AreEqual(2, ConfigurationScreen.GeneralRowAt(100f, 70f));
            Assert.AreEqual(3, ConfigurationScreen.GeneralRowAt(100f, 90f));
            Assert.AreEqual(4, ConfigurationScreen.GeneralRowAt(100f, 110f));
            Assert.AreEqual(5, ConfigurationScreen.GeneralRowAt(100f, 130f));
            Assert.AreEqual(6, ConfigurationScreen.GeneralRowAt(147f, 178f), "Ok");
            Assert.AreEqual(7, ConfigurationScreen.GeneralRowAt(160f, 20f), "title");
            Assert.AreEqual(0, ConfigurationScreen.GeneralRowAt(100f, 150f), "the gap above Ok");

            // the text rows FUN_00047a67 draws: values at 47/67/87/107/127, labels at 46/66/86/106/126
            Assert.AreEqual(3, ConfigurationScreen.GeneralLabelOffset);
            Assert.AreEqual(4, ConfigurationScreen.GeneralValueOffset);
            Assert.AreEqual(20, ConfigurationScreen.GeneralRowStep);
            Assert.AreEqual(31, ConfigurationScreen.GeneralLabelX);
            Assert.AreEqual(204, ConfigurationScreen.GeneralValueLeft);
            Assert.AreEqual(281, ConfigurationScreen.GeneralValueRight);
            Assert.AreEqual(163, ConfigurationScreen.BlockX);
            Assert.AreEqual(65, ConfigurationScreen.BlockY);
        }

        [Test]
        public void TheOptionListsAreTheOriginalsTables()
        {
            CollectionAssert.AreEqual(new[] { -1, -1, 0, 5, 1, 2 }, ConfigurationScreen.RootUp);
            CollectionAssert.AreEqual(new[] { 2, 4, 5, -1, 3, 3 }, ConfigurationScreen.RootDown);
            CollectionAssert.AreEqual(new[] { -1, 0, -1, -1, 2, -1 }, ConfigurationScreen.RootLeft);
            CollectionAssert.AreEqual(new[] { 1, -1, 4, -1, -1, -1 }, ConfigurationScreen.RootRight);
            CollectionAssert.AreEqual(new[] { -1, 0, 1, 2, 3, 4 }, ConfigurationScreen.GeneralUp);
            CollectionAssert.AreEqual(new[] { 1, 2, 3, 4, 5, -1 }, ConfigurationScreen.GeneralDown);

            // the root's items 0..5 are hit rows 2..7 (General .. Sound); General's are rows 1..6
            Assert.AreEqual(0, ConfigurationScreen.ItemForRow(ConfigurationScreen.Panel.Root, 2), "General");
            Assert.AreEqual(4, ConfigurationScreen.ItemForRow(ConfigurationScreen.Panel.Root, 6), "Difficulty");
            Assert.AreEqual(-1, ConfigurationScreen.ItemForRow(ConfigurationScreen.Panel.Root, 1), "the title is not an item");
            Assert.AreEqual(0, ConfigurationScreen.ItemForRow(ConfigurationScreen.Panel.General, 1), "Rear Monitor");
            Assert.AreEqual(5, ConfigurationScreen.ItemForRow(ConfigurationScreen.Panel.General, 6), "Ok");
            Assert.AreEqual(4, ConfigurationScreen.RowForItem(ConfigurationScreen.Panel.Root, 2), "Detail");
            Assert.AreEqual(6, ConfigurationScreen.RowForItem(ConfigurationScreen.Panel.General, 5), "Ok");

            Assert.AreEqual(0, ConfigurationScreen.NextItem(ConfigurationScreen.Panel.Root, 2, 0, -1), "Detail up = General");
            Assert.AreEqual(5, ConfigurationScreen.NextItem(ConfigurationScreen.Panel.Root, 3, 0, -1), "Continue up = Sound");
            Assert.AreEqual(-1, ConfigurationScreen.NextItem(ConfigurationScreen.Panel.Root, 3, 0, 1), "Continue has nothing below");
            Assert.AreEqual(-1, ConfigurationScreen.NextItem(ConfigurationScreen.Panel.General, 5, 0, 1), "Ok is last");
            Assert.AreEqual(-1, ConfigurationScreen.NextItem(ConfigurationScreen.Panel.General, 0, -1, 0), "no left/right");

            CollectionAssert.AreEqual(new[] { -1, 0 }, ConfigurationScreen.DetailUp);
            CollectionAssert.AreEqual(new[] { 1, -1 }, ConfigurationScreen.DetailDown);
            Assert.AreEqual(0, ConfigurationScreen.ItemForRow(ConfigurationScreen.Panel.Detail, 1), "Resolution");
            Assert.AreEqual(1, ConfigurationScreen.ItemForRow(ConfigurationScreen.Panel.Detail, 2), "Ok");
            Assert.AreEqual(-1, ConfigurationScreen.ItemForRow(ConfigurationScreen.Panel.Detail, 3), "the title is not an item");
            Assert.AreEqual(1, ConfigurationScreen.RowForItem(ConfigurationScreen.Panel.Detail, 0));
            Assert.AreEqual(2, ConfigurationScreen.RowForItem(ConfigurationScreen.Panel.Detail, 1));
            Assert.AreEqual(1, ConfigurationScreen.NextItem(ConfigurationScreen.Panel.Detail, 0, 0, 1), "Resolution down = Ok");
            Assert.AreEqual(-1, ConfigurationScreen.NextItem(ConfigurationScreen.Panel.Detail, 1, 0, 1), "Ok is last");
            Assert.AreEqual(-1, ConfigurationScreen.NextItem(ConfigurationScreen.Panel.Detail, 0, -1, 0), "no left/right");
        }

        [Test]
        public void TheDetailPanelHasTheSingleResolutionRow()
        {
            Assert.AreEqual(3, ConfigurationScreen.DetailRects.Length);
            CollectionAssert.AreEqual(new[] { 25, 43, 281, 59 }, ConfigurationScreen.DetailRects[0]);
            CollectionAssert.AreEqual(new[] { 100, 169, 195, 187 }, ConfigurationScreen.DetailRects[1]);
            CollectionAssert.AreEqual(new[] { 100, 10, 220, 28 }, ConfigurationScreen.DetailRects[2]);

            Assert.AreEqual(1, ConfigurationScreen.DetailRowAt(25f, 43f));
            Assert.AreEqual(1, ConfigurationScreen.DetailRowAt(281f, 59f));
            Assert.AreEqual(2, ConfigurationScreen.DetailRowAt(147f, 178f), "Ok");
            Assert.AreEqual(3, ConfigurationScreen.DetailRowAt(160f, 20f), "title");
            Assert.AreEqual(0, ConfigurationScreen.DetailRowAt(100f, 70f), "there is only one option row");

            Assert.AreEqual("Resolution:", ConfigurationArt.ResolutionLabel);
            Assert.AreEqual("High", ConfigurationArt.ResolutionName(0));
            Assert.AreEqual("Medium", ConfigurationArt.ResolutionName(1));
            Assert.AreEqual("Low", ConfigurationArt.ResolutionName(2));
            Assert.AreEqual("Low", ConfigurationArt.ResolutionName(9), "out-of-range clamps to Low");

            Assert.AreEqual(1, ConfigurationSettings.NextResolution(0), "High -> Medium");
            Assert.AreEqual(2, ConfigurationSettings.NextResolution(1), "Medium -> Low");
            Assert.AreEqual(0, ConfigurationSettings.NextResolution(2), "Low -> High");
        }

        [Test]
        public void TheShippedDefaultsAreTheImagesFiveGlobals()
        {
            var settings = ConfigurationSettings.Defaults();
            Assert.IsFalse(settings.rearMonitor, "[0x492da] = 0 (Off)");
            Assert.IsTrue(settings.weaponsMonitor, "[0x492dc] = 1 (On)");
            Assert.AreEqual(0, settings.language, "[0x492e8] = 0 (English)");
            Assert.IsTrue(settings.trackMap, "[0x492fe] = 1 (On)");
            Assert.AreEqual(1, settings.speedDisplay, "[0x492de] = 1 (km/h)");
            Assert.AreEqual(0, settings.resolution, "the port's Resolution defaults to High");
            Assert.IsTrue(settings.Kilometres);

            Assert.AreEqual(1, ConfigurationSettings.NextLanguage(0));
            Assert.AreEqual(2, ConfigurationSettings.NextLanguage(1));
            Assert.AreEqual(0, ConfigurationSettings.NextLanguage(2));
        }

        [Test]
        public void TheSettingsAreSavedToThePortableJsonFile()
        {
            string path = Path.Combine(Path.GetTempPath(), "slipstream-config-" +
                                                           Guid.NewGuid().ToString("N").Substring(0, 8) + ".json");
            try
            {
                // a missing file is the shipped defaults
                var missing = ConfigurationSettings.Load(path);
                Assert.IsFalse(missing.rearMonitor);
                Assert.IsTrue(missing.weaponsMonitor);
                Assert.AreEqual(0, missing.language);
                Assert.IsTrue(missing.trackMap);
                Assert.AreEqual(1, missing.speedDisplay);
                Assert.AreEqual(0, missing.resolution);

                var changed = new ConfigurationSettings
                {
                    rearMonitor = true,
                    weaponsMonitor = false,
                    language = 2,
                    trackMap = false,
                    speedDisplay = 0,
                    resolution = 2,
                };
                Assert.IsTrue(changed.Save(path));
                Assert.IsTrue(File.Exists(path));
                StringAssert.Contains("\"language\": 2", File.ReadAllText(path));
                StringAssert.Contains("\"resolution\": 2", File.ReadAllText(path));

                var loaded = ConfigurationSettings.Load(path);
                Assert.IsTrue(loaded.rearMonitor);
                Assert.IsFalse(loaded.weaponsMonitor);
                Assert.AreEqual(2, loaded.language);
                Assert.IsFalse(loaded.trackMap);
                Assert.AreEqual(0, loaded.speedDisplay);
                Assert.AreEqual(2, loaded.resolution);
                Assert.IsFalse(loaded.Kilometres);

                // unreadable JSON must not throw: the defaults come back
                File.WriteAllText(path, "{ not json");
                var broken = ConfigurationSettings.Load(path);
                Assert.IsTrue(broken.weaponsMonitor);
                Assert.AreEqual(1, broken.speedDisplay);

                // a partial file keeps the defaults for the fields it does not name
                File.WriteAllText(path, "{\"language\": 1}");
                var partial = ConfigurationSettings.Load(path);
                Assert.AreEqual(1, partial.language);
                Assert.IsTrue(partial.weaponsMonitor);
                Assert.IsTrue(partial.trackMap);

                // an out-of-range language is clamped to English
                File.WriteAllText(path, "{\"language\": 9}");
                Assert.AreEqual(0, ConfigurationSettings.Load(path).language);

                // an out-of-range resolution is clamped to High
                File.WriteAllText(path, "{\"resolution\": 7}");
                Assert.AreEqual(0, ConfigurationSettings.Load(path).resolution);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Test]
        public void TheDefaultFileSitsInTheProjectOrBuildFolder()
        {
            string folder = Path.GetDirectoryName(Application.dataPath);
            Assert.AreEqual(Path.Combine(folder, ConfigurationSettings.FileName), ConfigurationSettings.DefaultPath);
            StringAssert.EndsWith("slipstream-config.json", ConfigurationSettings.DefaultPath);
        }

        [Test]
        public void TheArchiveGivesTheTwoLanguagesStringTables()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");
            var contentSettings = OpenContent();
            var art = new ConfigurationArt();
            try
            {
                Assert.IsTrue(art.TryBuild(out var problem), problem?.ToString());

                var config = art.Table("config", 0);
                Assert.AreEqual("Configuration", config.Get("TITL"));
                Assert.AreEqual("General", config.Get("BUT1"));
                Assert.AreEqual("Continue", config.Get("BUT4"));
                Assert.AreEqual("Sound", config.Get("BUT6"));

                var configFrench = art.Table("config", 1);
                Assert.AreEqual("Générale", configFrench.Get("BUT1"));
                Assert.AreEqual("Commandes", configFrench.Get("BUT2"));
                Assert.AreEqual("Son", configFrench.Get("BUT6"));

                var configGerman = art.Table("config", 2);
                Assert.AreEqual("Konfiguration", configGerman.Get("TITL"));
                Assert.AreEqual("Verschiedenes", configGerman.Get("BUT1"));
                Assert.AreEqual("Weiter", configGerman.Get("BUT4"));

                var general = art.Table("general", 0);
                Assert.AreEqual("Rear Monitor:", general.Get("CAT1"));
                Assert.AreEqual("Weapons Monitor:", general.Get("CAT2"));
                Assert.AreEqual("Language:", general.Get("CAT3"));
                Assert.AreEqual("Track map:", general.Get("CAT4"));
                Assert.AreEqual("Speed Display:", general.Get("CAT5"));
                Assert.AreEqual("Ok", general.Get("BUT1"));
                Assert.AreEqual("General", general.Get("TITL"));
                Assert.AreEqual("Off", general.Get("OFF0"));
                Assert.AreEqual("On", general.Get("OFF1"));

                var generalFrench = art.Table("general", 1);
                Assert.AreEqual("Moniteur arrière:", generalFrench.Get("CAT1"));
                Assert.AreEqual("Général", generalFrench.Get("TITL"));

                var generalGerman = art.Table("general", 2);
                Assert.AreEqual("Waffenmonitor:", generalGerman.Get("CAT2"));
                Assert.AreEqual("Aus", generalGerman.Get("OFF0"));
                Assert.AreEqual("Ein", generalGerman.Get("OFF1"));

                CollectionAssert.AreEqual(new[] { "English", "Francais", "Deutsch" }, ConfigurationArt.LanguageNames);
                Assert.AreEqual("mph", ConfigurationArt.SpeedLabel(0));
                Assert.AreEqual("km/h", ConfigurationArt.SpeedLabel(1));
                Assert.AreEqual("km/h", ConfigurationArt.SpeedLabel(7), "any non-zero value is km/h");

                var detail = art.Table("detail", 0);
                Assert.AreEqual("Detail", detail.Get("TITL"));
                Assert.AreEqual("Ok", detail.Get("BUT1"));
                Assert.AreEqual("Détail", art.Table("detail", 1).Get("TITL"));
                Assert.AreEqual("Details", art.Table("detail", 2).Get("TITL"));
            }
            finally
            {
                art.Release();
                ContentRuntime.Shutdown();
                UnityEngine.Object.DestroyImmediate(contentSettings);
            }
        }

        [Test]
        public void TheFontAssetFindsTheDecodedAccentedGlyphs()
        {
            // CNFFONT's glyphs are CP437 byte codes and the string tables are decoded to Unicode,
            // so TMP has to key the glyph under the decoded character: French 'é' is byte 0x82.
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");
            var contentSettings = OpenContent();
            TMP_FontAsset asset = null;
            try
            {
                var font = FontFile.Parse(Read("cnffont.fnt"), "cnffont.fnt").Value;
                asset = TmpFontBuilder.Build(font, "cnffont test");
                Assert.IsNotNull(asset);
                Assert.IsTrue(asset.characterLookupTable.TryGetValue('é', out TMP_Character accent),
                              "U+00E9 resolves to the glyph at code 0x82");
                Assert.AreEqual(TmpFontBuilder.AtlasRect(font, 0x82), accent.glyph.glyphRect);
                Assert.IsTrue(asset.characterLookupTable.TryGetValue('O', out _), "ASCII still resolves");
            }
            finally
            {
                if (asset != null)
                {
                    UnityEngine.Object.DestroyImmediate(asset.material);
                    UnityEngine.Object.DestroyImmediate(asset);
                }
                ContentRuntime.Shutdown();
                UnityEngine.Object.DestroyImmediate(contentSettings);
            }
        }

        [Test]
        public void TheBodySliceIsGaragebAtTheSameScreenCoordinatesAndHoverIsGaragea()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");
            var contentSettings = OpenContent();
            var art = new ConfigurationArt();
            try
            {
                Assert.IsTrue(art.TryBuild(out var problem), problem?.ToString());

                // the palette is GARAGEA's: the border indices and CNFFONT's ink 0xB1
                // (the eight-bit values are MenuArt.PaletteToRgb's own truncation of v*255/63)
                Assert.AreEqual("cnffont.fnt", ConfigurationArt.FontId);
                Assert.AreEqual("garagea.spr", FontPaletteTable.ScreenFor(ConfigurationArt.FontId));
                Assert.AreEqual(new Color32(194, 194, 194, 255), art.PaletteColour(ConfigurationArt.EdgeTop));
                Assert.AreEqual(new Color32(222, 222, 222, 255), art.PaletteColour(ConfigurationArt.EdgeLeft));
                Assert.AreEqual(new Color32(48, 48, 48, 255), art.PaletteColour(ConfigurationArt.EdgeDark));
                Assert.AreEqual(new Color32(242, 242, 255, 255), art.PaletteColour(0xB1), "CNFFONT's white face");
                Assert.AreEqual(new Color32(20, 40, 52, 255), art.PaletteColour(0x72), "CNFFONT's drop shadow");

                // General row 1: (25,43)-(157,61) -> the inside is 131x17, texture rectangle bottom-up
                var rect = ConfigurationScreen.RootRects[1];
                var normal = art.BodySprite(false, rect, "normal");
                var hover = art.BodySprite(true, rect, "hover");
                Assert.IsNotNull(normal);
                Assert.IsNotNull(hover);
                Assert.AreEqual(new Rect(26f, 139f, 131f, 17f), normal.rect);
                Assert.AreEqual(normal.rect, hover.rect);
                Assert.AreNotSame(normal.texture, hover.texture, "hover draws GARAGEA, not GARAGEB");

                // one interior pixel is GARAGEB's own index resolved through GARAGEA's palette.
                // The texture rectangles are bottom-up, so the fifth interior row from the bottom
                // is texture y = rect.y + 5 = screen row 55.
                var overlay = SpriteFile.Parse(Read("garageb.spr"), "garageb.spr").Value;
                int screenX = rect[0] + 1 + 5;
                int screenY = rect[3] - 1 - 5;
                var pixels = normal.texture.GetPixels32();
                int tx = (int)normal.rect.x + 5;
                int ty = (int)normal.rect.y + 5;
                var actual = pixels[ty * normal.texture.width + tx];
                int index = overlay.Indices[screenY * 320 + screenX];
                Assert.AreEqual(art.PaletteColour(index), actual);
                Assert.AreEqual(new Color32(210, 210, 210, 255), actual, "GARAGEB index 0x28 through GARAGEA");

                // CNFBLOCK is index 0xA5 on transparent 0: the block is mostly clear with light-blue ink
                var block = art.Block;
                Assert.AreEqual(119, block.texture.width);
                Assert.AreEqual(19, block.texture.height);
                int clear = 0, ink = 0;
                var inkColour = art.PaletteColour(ConfigurationArt.BlockInk);
                foreach (var pixel in block.texture.GetPixels32())
                {
                    if (pixel.a == 0) clear++;
                    else if (pixel.r == inkColour.r && pixel.g == inkColour.g && pixel.b == inkColour.b) ink++;
                }
                Assert.Greater(clear, 1000);
                Assert.Greater(ink, 500);
            }
            finally
            {
                art.Release();
                ContentRuntime.Shutdown();
                UnityEngine.Object.DestroyImmediate(contentSettings);
            }
        }
    }
}
