// The front-end menu's two measurable rules (docs/formats/mainmenu.md): the dissolve sequence
// FUN_0003259E walks, and where FUN_0005B9A4 puts the label over the button bitmap.
using System;
using System.IO;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Editor;
using Slipstream.Game;
using Slipstream.Sim;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Slipstream.Tests
{
    public class MenuTests
    {
        static string Archive()
        {
            string path = Path.Combine(BuildAudit.RepositoryRoot(), "res", "game", "SLIPCD.RES");
            return File.Exists(path) ? path : null;
        }

        static byte[] Read(string id)
        {
            Assert.IsTrue(MenuArt.TryRead(id, out byte[] bytes, out var problem), problem?.ToString());
            return bytes;
        }

        static ContentSettings OpenContent()
        {
            var settings = ScriptableObject.CreateInstance<ContentSettings>();
            settings.SetPaths(Archive(), Path.Combine(Path.GetTempPath(), "slipstream-menu-tests-" +
                                                              Guid.NewGuid().ToString("N").Substring(0, 8)));
            var opened = ContentRuntime.Initialize(settings);
            Assert.IsTrue(opened.Ok, opened.Problem?.ToString());
            return settings;
        }

        [SetUp]
        public void UseDefaultLanguage()
        {
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            CheatState.Reset();
        }

        [TearDown]
        public void ResetCheat()
        {
            CheatState.Reset();
        }

        /// <summary>
        /// The hidden word "REFINERY": the dword scan-code sequence at 0x4CD43 (R E F I N E R Y),
        /// the toggle at 0x4D207 and the message at 0x4D463 with its SMALL.FNT placement.
        /// </summary>
        [Test]
        public void TheRefineryScanCodesToggleTheCheatFlag()
        {
            Assert.AreEqual(0x53FC8, CheatState.FlagAddress);
            CollectionAssert.AreEqual(new[] { 0x13, 0x12, 0x21, 0x17, 0x31, 0x12, 0x13, 0x15 },
                                      CheatState.Sequence, "R E F I N E R Y at 0x4CD43");
            Assert.AreEqual("Cheating will get you everywhere.", CheatState.Message);
            Assert.AreEqual("small.fnt", CheatState.MessageFontId);
            Assert.AreEqual(0xBE, CheatState.MessageRow);
            Assert.AreEqual(0, CheatState.MessageLeft);
            Assert.AreEqual(0x13F, CheatState.MessageRight);

            CheatState.Reset();
            for (int i = 0; i < CheatState.Sequence.Length; i++)
            {
                bool toggled = CheatState.Feed(CheatState.Sequence[i]);
                Assert.AreEqual(i == CheatState.Sequence.Length - 1, toggled, "key " + i);
                Assert.AreEqual(i == CheatState.Sequence.Length - 1 ? 0 : i + 1, CheatState.Progress);
            }
            Assert.IsTrue(CheatState.Enabled, "the terminating Y toggles [0x53FC8]");

            // completing the word again toggles the switch back off
            for (int i = 0; i < CheatState.Sequence.Length; i++) CheatState.Feed(CheatState.Sequence[i]);
            Assert.IsFalse(CheatState.Enabled);

            // 0x4D20E: a mismatch resets the pointer to 0x4CD43, and the same key is not retried as
            // the start of a new match
            CheatState.Feed(0x13);
            Assert.AreEqual(1, CheatState.Progress);
            CheatState.Feed(0x13);
            Assert.AreEqual(0, CheatState.Progress, "a second R is not the start of a new word");
            CheatState.Feed(0x12);
            Assert.AreEqual(0, CheatState.Progress, "E cannot start the word either");
        }

        /// <summary>
        /// The sequence is fixed: seed 0x5A4A, then v = (v + 1) >> 1, ^ 0xB400 when (v + 1) is odd.
        /// The texture is in texture space, so its top row is the original's first row of pixels.
        /// </summary>
        [Test]
        public void DissolvePatternIsTheOriginalsSequence()
        {
            var pattern = MenuArt.Pattern(120, 15);
            Assert.IsNotNull(pattern);
            Assert.AreEqual(120, pattern.width);
            Assert.AreEqual(15, pattern.height);

            var expected = new[] { 0x9925, 0x4C93, 0x264A, 0xA725, 0x5393, 0x29CA };
            for (int i = 0; i < expected.Length; i++)
            {
                float actual = pattern.GetPixel(i, 14).r;
                Assert.AreEqual(expected[i], Mathf.RoundToInt(actual), "pixel " + i);
            }
        }

        /// <summary>
        /// The pattern is cached per size: the menu rows (120x15), the track list (132x15) and the
        /// Best Drivers rows (256x46) live in materials at the same time, so requesting one size
        /// must not destroy another.
        /// </summary>
        [Test]
        public void EachPatternSizeKeepsItsOwnTexture()
        {
            var button = MenuArt.Pattern(120, 15);
            var row = MenuArt.Pattern(256, 46);
            Assert.IsNotNull(button, "the 120x15 pattern is still alive");
            Assert.IsNotNull(row, "the 256x46 pattern is alive");
            Assert.AreNotSame(button, row);
            Assert.AreEqual(120, button.width);
            Assert.AreEqual(15, button.height);
            Assert.AreEqual(256, row.width);
            Assert.AreEqual(46, row.height);
            Assert.AreSame(button, MenuArt.Pattern(120, 15), "the same size answers the cached texture");
        }

        /// <summary>The blitter stores a pixel only when the sequence value is below the level.</summary>
        [Test]
        public void DissolvePatternDrawsMoreAsTheLevelRises()
        {
            var pattern = MenuArt.Pattern(120, 15);
            var pixels = pattern.GetPixels(0);

            int previous = -1;
            foreach (float level in new[] { 0f, 4096f, 16384f, 32768f, 49152f, 65535f })
            {
                int drawn = Count(pixels, level);
                Assert.GreaterOrEqual(drawn, previous, "level " + level + " must not draw fewer pixels");
                previous = drawn;
            }

            Assert.AreEqual(0, Count(pixels, 0f));
            Assert.AreEqual(pixels.Length, Count(pixels, 65535f));
        }

        static int Count(Color[] pixels, float level)
        {
            int drawn = 0;
            foreach (var pixel in pixels)
                if (pixel.r < level) drawn++;
            return drawn;
        }

        /// <summary>
        /// "One Player" is centred in the 120-pixel button and starts at y = 2 - the placement measured
        /// in guest RAM at the main menu, where the button blob at 0x3FA5CE4 holds ink at x 15..104,
        /// y 2..13 and MENUFONT measures the string as 90.  The label is a TMP line now, so what is
        /// pinned is that box, the measure, and that the bitmaps stayed the archive's own.
        /// </summary>
        [Test]
        public void TheLabelIsCentredInTheButtonBitmap()
        {
            string archive = Archive();
            if (archive == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            var settings = OpenContent();
            try
            {
                Assert.IsTrue(MenuArt.TryReadLabel("OPT1", out string label, out var problem), problem?.ToString());
                Assert.AreEqual("One Player", label);

                Assert.IsTrue(MenuArt.TryBuild(1, out var art, out problem), problem?.ToString());
                Assert.AreEqual(19, art.X);
                Assert.AreEqual(28, art.Y);
                Assert.AreEqual(120, art.Width);
                Assert.AreEqual(15, art.Height);

                // the box: whole width, pen row 2, centred on MENUFONT's measure
                var font = ScreenText.FontOf(MenuArt.FontId);
                Assert.AreEqual(90, font.Measure(label), "MENUFONT's measure of \"One Player\"");
                Assert.AreEqual(2, MenuArt.LabelTop);
                int left = (art.Width - font.Measure(label)) / 2;
                Assert.AreEqual(15, left, "the pen column");
                Assert.AreEqual(104, left + font.Measure(label) - 1, "the last inked column");

                // 417 ink pixels: every non-zero glyph byte the string uses
                int inked = 0;
                foreach (char c in label)
                    foreach (byte index in font.Glyph(c))
                        if (index != 0) inked++;
                Assert.AreEqual(417, inked);

                // and the bitmap is the archive's own picture - no ink was drawn into it
                var raw = SpriteFile.Parse(Read("mainbt_1.spr"), "mainbt_1.spr").Value;
                var palette = SpriteFile.Parse(Read("mainmenu.spr"), "mainmenu.spr").Value.Palette;
                byte[] rgb = raw.ToRgb(palette);
                var pixels = art.Normal.texture.GetPixels32();
                Assert.AreEqual(raw.Width * raw.Height, pixels.Length);
                for (int y = 0; y < raw.Height; y++)
                {
                    int row = (raw.Height - 1 - y) * raw.Width;
                    for (int x = 0; x < raw.Width; x++)
                    {
                        var pixel = pixels[row + x];
                        if (pixel.a == 0) continue;
                        int at = (y * raw.Width + x) * 3;
                        Assert.AreEqual(rgb[at], pixel.r, "pixel " + x + "," + y + " r");
                        Assert.AreEqual(rgb[at + 1], pixel.g, "pixel " + x + "," + y + " g");
                        Assert.AreEqual(rgb[at + 2], pixel.b, "pixel " + x + "," + y + " b");
                    }
                }
            }
            finally
            {
                ContentRuntime.Shutdown();
                UnityEngine.Object.DestroyImmediate(settings);
            }
        }

        /// <summary>
        /// The port's sixth main-menu row: "Quit Game" is not in the original MAINMENU.ST tables,
        /// so the label is supplied in the three languages; the archive's own sixth button pair
        /// sits at (19,123), 120x15, and its label fits the bitmap's box.
        /// </summary>
        [Test]
        public void ThePortAddedQuitGameRowUsesTheSixthButtonAndThreeLanguageLabel()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            Assert.IsTrue(MenuArt.TryReadLabel(MenuArt.QuitGameTag, 0, out string english, out _));
            Assert.IsTrue(MenuArt.TryReadLabel(MenuArt.QuitGameTag, 1, out string french, out _));
            Assert.IsTrue(MenuArt.TryReadLabel(MenuArt.QuitGameTag, 2, out string german, out _));
            Assert.AreEqual("Quit Game", english);
            Assert.AreEqual("Quitter le jeu", french);
            Assert.AreEqual("Spiel beenden", german);

            var settings = OpenContent();
            try
            {
                Assert.IsTrue(MenuArt.TryBuild(6, out var art, out var problem), problem?.ToString());
                Assert.AreEqual(19, art.X);
                Assert.AreEqual(123, art.Y, "MAINBT_6 sits below OPT5's row at y=104");
                Assert.AreEqual(120, art.Width);
                Assert.AreEqual(15, art.Height);

                var font = ScreenText.FontOf(MenuArt.FontId);
                Assert.LessOrEqual(font.Measure(english), art.Width, "the label fits the 120-pixel button");
            }
            finally
            {
                ContentRuntime.Shutdown();
                UnityEngine.Object.DestroyImmediate(settings);
            }
        }

        /// <summary>
        /// FUN_0004D2C5 draws the row under the pointer with MAINBTH&lt;n&gt; and the others with
        /// MAINBT_&lt;n&gt; - the two bitmaps the widget loads for every row.  Hovering therefore
        /// swaps the sprite and nothing else.
        /// </summary>
        [Test]
        public void HoveringSwapsTheButtonToItsHighlightedBitmap()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            var settings = OpenContent();
            var go = new GameObject("row", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            var labelGo = new GameObject("Label", typeof(RectTransform), typeof(CanvasRenderer),
                                         typeof(TextMeshProUGUI));
            labelGo.transform.SetParent(go.transform, false);
            try
            {
                var row = go.AddComponent<MenuRow>();
                row.Configure(1, "OPT1", labelGo.GetComponent<TMP_Text>());
                Assert.IsTrue(row.Build(out var problem), problem?.ToString());

                var image = go.GetComponent<Image>();
                var normal = image.sprite;
                Assert.IsNotNull(normal);

                row.SetHovered(true);
                Assert.AreNotSame(normal, image.sprite, "the hovered row draws MAINBTH1");
                Assert.AreEqual("mainbth1.spr", image.sprite.name);

                row.SetHovered(false);
                Assert.AreEqual("mainbt_1.spr", image.sprite.name);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                ContentRuntime.Shutdown();
                UnityEngine.Object.DestroyImmediate(settings);
            }
        }

        /// <summary>
        /// The attract race's configuration is FUN_000557B6's prologue (0x5581A..0x558CB):
        /// Single Race (0x12) with one player ([0x543F4] = 0), ten driver records, the random
        /// track and vehicle, one lap ([0x5440E] = 1), [0x54410] = [0x54414] = 1 and
        /// [0x50254] = 1.
        /// </summary>
        [Test]
        public void TheAttractRaceConfigCarriesThePrologueWords()
        {
            RaceConfig race = RaceConfig.AttractRace(4, 9);
            Assert.IsTrue(race.Attract);
            Assert.AreEqual(RaceBootMode.SingleRace, race.Mode);
            Assert.AreEqual(4, race.TrackId);
            Assert.AreEqual(9, race.Vehicle);
            Assert.AreEqual(10, race.Field);
            Assert.IsFalse(race.TwoPlayer);
            Assert.IsFalse(race.Loadout.Supplied);
            Assert.Throws<ArgumentOutOfRangeException>(() => RaceConfig.AttractRace(0, 5));
            Assert.Throws<ArgumentOutOfRangeException>(() => RaceConfig.AttractRace(6, 11));
        }

        /// <summary>
        /// The attract picks draw from the game's own 16-bit generator (FUN_0002428D, the shipped
        /// seed 0x5A4A/0x0248/0xB753) scaled by FUN_000242C0: EAX = 9; CALL; INC EAX -> 1..10,
        /// repeated while the result equals the word it replaces (0x55860, 0x5587A).
        /// </summary>
        [Test]
        public void TheAttractSequenceFollowsTheGamesGeneratorAndNeverRepeatsAWord()
        {
            var attract = new AttractSequence();
            RaceConfig first = attract.NextRace();
            Assert.AreEqual(1, first.TrackId, "the first draw: 0x13E5 -> (0x13E5 * 10 >> 16) + 1");
            Assert.AreEqual(5, first.Vehicle, "the second draw: 0x72BF -> 5");
            Assert.IsTrue(first.Attract);

            RaceConfig second = attract.NextRace();
            Assert.AreEqual(2, second.TrackId, "0x2E2B -> 2, different from 1");
            Assert.AreEqual(3, second.Vehicle, "0x4871 -> 3, different from 5");
            Assert.AreEqual(second.TrackId, attract.Track);
            Assert.AreEqual(second.Vehicle, attract.Vehicle);

            RaceConfig previous = second;
            for (int i = 0; i < 200; i++)
            {
                RaceConfig next = attract.NextRace();
                Assert.GreaterOrEqual(next.TrackId, 1);
                Assert.LessOrEqual(next.TrackId, 10);
                Assert.GreaterOrEqual(next.Vehicle, 1);
                Assert.LessOrEqual(next.Vehicle, 10);
                Assert.AreNotEqual(previous.TrackId, next.TrackId, "the track never repeats the last word");
                Assert.AreNotEqual(previous.Vehicle, next.Vehicle, "the vehicle never repeats the last word");
                previous = next;
            }
        }
    }
}
