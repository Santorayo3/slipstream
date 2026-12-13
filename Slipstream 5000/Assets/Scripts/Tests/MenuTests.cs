// The front-end menu's two measurable rules (docs/formats/mainmenu.md): the dissolve sequence
// FUN_0003259E walks, and where FUN_0005B9A4 stamps the label into the button bitmap.
using System;
using System.IO;
using NUnit.Framework;
using Slipstream.Editor;
using Slipstream.Game;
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

        static ContentSettings OpenContent()
        {
            var settings = ScriptableObject.CreateInstance<ContentSettings>();
            settings.SetPaths(Archive(), Path.Combine(Path.GetTempPath(), "slipstream-menu-tests-" +
                                                              Guid.NewGuid().ToString("N").Substring(0, 8)));
            var opened = ContentRuntime.Initialize(settings);
            Assert.IsTrue(opened.Ok, opened.Problem?.ToString());
            return settings;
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
        /// y 2..13 and MENUFONT measures the string as 90.  Comparing against the same button with no
        /// label finds exactly the stamped pixels, whatever colour the picture happens to be.
        /// </summary>
        [Test]
        public void TheLabelIsStampedCentredIntoTheButtonBitmap()
        {
            string archive = Archive();
            if (archive == null) Assert.Ignore("res/game/SLIPCD.RES is not present");

            var settings = OpenContent();

            Sprite plain = null, labelled = null;
            try
            {
                Assert.IsTrue(MenuArt.TryBuild(1, "", out var blank, out var problem), problem?.ToString());
                Assert.IsTrue(MenuArt.TryBuild(1, "One Player", out var written, out problem), problem?.ToString());

                Assert.AreEqual(19, written.X);
                Assert.AreEqual(28, written.Y);
                Assert.AreEqual(120, written.Width);
                Assert.AreEqual(15, written.Height);

                plain = blank.Normal;
                labelled = written.Normal;
                var texture = labelled.texture;
                var before = plain.texture.GetPixels32();
                var after = texture.GetPixels32();

                int minX = int.MaxValue, maxX = -1, minY = int.MaxValue, maxY = -1;
                int stamped = 0;
                for (int y = 0; y < texture.height; y++)
                {
                    for (int x = 0; x < texture.width; x++)
                    {
                        int at = y * texture.width + x;
                        if (before[at].r == after[at].r && before[at].g == after[at].g &&
                            before[at].b == after[at].b) continue;

                        stamped++;
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
                }

                // texture rows run bottom-up, so the drawn rows 2..13 are the texture's 12..1
                Assert.AreEqual(15, minX);
                Assert.AreEqual(104, maxX);
                Assert.AreEqual(1, minY);
                Assert.AreEqual(12, maxY);
                Assert.AreEqual(417, stamped, "the original button blob has 417 text pixels");
            }
            finally
            {
                if (plain != null) UnityEngine.Object.DestroyImmediate(plain.texture);
                if (labelled != null) UnityEngine.Object.DestroyImmediate(labelled.texture);
                if (plain != null) UnityEngine.Object.DestroyImmediate(plain);
                if (labelled != null) UnityEngine.Object.DestroyImmediate(labelled);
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
            try
            {
                var row = go.AddComponent<MenuRow>();
                row.Configure(1, "OPT1");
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
    }
}
