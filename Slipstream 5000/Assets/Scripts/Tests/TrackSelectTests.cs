// The Choose Track screen's measurable rules (docs/formats/track-select.md): the ten row rectangles
// FUN_0005b84e tests, the row-to-track permutation at 0x54e10, the labels at 0x54e21, the globe's two
// angles, the hover level's rate and the pictures' own places.
//
// The expected numbers are the original's own.  The rectangles are TRKBT_<n>.SPR's headers, which are
// what the loader copies into 0x5b362 (182, 25 + 17n) 132x15; the names' place was measured on a frame
// of the running game - "Arizona" occupies x 36..95, y 3..12 of row 1's 132x15 bitmap, centred because
// 36 = (132 - STARFONT's 60-pixel measure) / 2 - and London's angles were measured in guest RAM at
// 0x5b77b/0x5b77d (0x4600, 0x160b) on the same run.
using System;
using System.IO;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Editor;
using Slipstream.Game;
using UnityEngine;

namespace Slipstream.Tests
{
    public class TrackSelectTests
    {
        static string Archive()
        {
            string path = Path.Combine(BuildAudit.RepositoryRoot(), "res", "game", "SLIPCD.RES");
            return File.Exists(path) ? path : null;
        }

        static void OpenContent()
        {
            var settings = ScriptableObject.CreateInstance<ContentSettings>();
            settings.SetPaths(Archive(), Path.Combine(Path.GetTempPath(), "slipstream-track-tests-" +
                                                              Guid.NewGuid().ToString("N").Substring(0, 8)));
            var opened = ContentRuntime.Initialize(settings);
            Assert.IsTrue(opened.Ok, opened.Problem?.ToString());
        }

        static TrackSelectArt BuildArt()
        {
            OpenContent();
            var art = new TrackSelectArt();
            Assert.IsTrue(art.TryBuild(out var problem), problem?.ToString());
            return art;
        }

        // ---------------------------------------------------------------- the rows

        [Test]
        public void TheTenRowsAreTheSpriteRectangles()
        {
            // TRKBT_0.SPR's header: 132x15 at (182, 25); the next one is 17 rows lower
            Assert.AreEqual(new RectInt(182, 25, 132, 15), TrackSelect.RowRect(1));
            Assert.AreEqual(new RectInt(182, 42, 132, 15), TrackSelect.RowRect(2));
            Assert.AreEqual(new RectInt(182, 178, 132, 15), TrackSelect.RowRect(10));
            Assert.AreEqual(17, TrackSelect.RowPitch);
        }

        [Test]
        public void TheHitTestIsInclusiveAndSkipsTheGaps()
        {
            // FUN_0005b84e fails a rectangle only when CX < x1, x2 < CX, DX < y1 or y2 < DX
            Assert.AreEqual(1, TrackSelect.RowAt(182, 25));
            Assert.AreEqual(1, TrackSelect.RowAt(313, 39));
            Assert.AreEqual(1, TrackSelect.RowAt(250, 30));
            Assert.AreEqual(2, TrackSelect.RowAt(250, 42));
            Assert.AreEqual(10, TrackSelect.RowAt(250, 192));

            Assert.AreEqual(0, TrackSelect.RowAt(181, 30), "left of the column");
            Assert.AreEqual(0, TrackSelect.RowAt(314, 30), "right of the column");
            Assert.AreEqual(0, TrackSelect.RowAt(250, 24), "above the first row");
            Assert.AreEqual(0, TrackSelect.RowAt(250, 40), "the two-row gap between rows 1 and 2");
            Assert.AreEqual(0, TrackSelect.RowAt(250, 193), "below the last row");
        }

        [Test]
        public void TheRowToTrackMapIsThePermutationAt0x54e10()
        {
            int[] expected = { 6, 1, 7, 8, 4, 9, 5, 2, 3, 10 };
            for (int row = 1; row <= 10; row++) Assert.AreEqual(expected[row - 1], TrackSelect.TrackOf(row));

            Assert.AreEqual(0, TrackSelect.TrackOf(0));
            Assert.AreEqual(0, TrackSelect.TrackOf(11));
        }

        [Test]
        public void TheLabelsAreTheTrackNamesAt0x54e21()
        {
            string[] expected = { "Arizona", "Chicago", "Amazon", "London", "Norway",
                                  "Egypt", "France", "Hawaii", "Tokyo", "New York" };
            for (int row = 1; row <= 10; row++) Assert.AreEqual(expected[row - 1], TrackSelect.LabelOf(row));
        }

        // ---------------------------------------------------------------- the globe

        [Test]
        public void LondonSitsAtTheAnglesMeasuredInGuestRam()
        {
            // 8 = London: (longitude, latitude) = (0, 59)
            Assert.AreEqual(0x4600, TrackSelect.YawOf(8));
            Assert.AreEqual(0x160b, TrackSelect.PitchOf(8));

            // row 1 is track 6, so the screen opens on Arizona's site
            Assert.AreEqual(6, TrackSelect.TrackOf(1));
            Assert.AreEqual(new TrackSite(-105, 39), TrackSelect.SiteOfRow(1));
        }

        [Test]
        public void TheAnglesAreDegreesTimes65536Over360()
        {
            // yaw = (lon + 180) * 0x10000 / 360 - 0x4000 + 0x600, one turn being 0x10000
            foreach (int track in new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 })
            {
                var site = TrackSelect.SiteOfTrack(track);
                int yaw = (site.Longitude + 0xb4) * 0x10000 / 0x168 - 0x4000 + 0x600;
                int pitch = (0x5a - site.Latitude) * 0x10000 / 0x168;
                Assert.AreEqual(yaw & 0xffff, TrackSelect.YawOf(track), "yaw of track " + track);
                Assert.AreEqual(pitch & 0xffff, TrackSelect.PitchOf(track), "pitch of track " + track);
            }
        }

        [Test]
        public void ThePoleIsTheTopOfTheGlobe()
        {
            // pitch 0 is the north pole: (sin 0 cos yaw, cos 0, sin 0 sin yaw) = +Y
            var north = TrackGlobeView.SiteDirection(new Vector2(123f, 0f));
            Assert.AreEqual(0f, north.x, 1e-4f);
            Assert.AreEqual(1f, north.y, 1e-4f);
            Assert.AreEqual(0f, north.z, 1e-4f);

            // and every site rides the sphere of radius 0x7d0
            foreach (int track in new[] { 1, 6, 8, 10 })
            {
                var site = TrackSelect.SiteDirection(track);
                Assert.AreEqual(1f, site.magnitude, 1e-4f, "track " + track + " is not on the unit sphere");
            }
        }

        [Test]
        public void AHoverTakesTheGlobeThroughItsWholeTurn()
        {
            // 0x5b0d9: (0x3000 * delta) >> 14 per frame, delta in milliseconds
            Assert.AreEqual(750, TrackSelect.AdvanceLevel(0, 1000f));
            Assert.AreEqual(16383, TrackSelect.AdvanceLevel(0, 21845f));
            Assert.AreEqual(0x4000, TrackSelect.AdvanceLevel(0, 21846f), "0x4000 / 0.75 = 21845.3 ms");
            Assert.AreEqual(0x4000, TrackSelect.AdvanceLevel(0x4000, 1000f), "the clamp at 0x5b0e5");
            Assert.AreEqual(0f, TrackSelect.LevelPerMillisecond - 0.75f, 1e-5f);
        }

        [Test]
        public void TheGlobeWindowIsTheProjectionCentre()
        {
            Assert.AreEqual(91, TrackSelect.WindowCentreX);
            Assert.AreEqual(109, TrackSelect.WindowCentreY);
            Assert.AreEqual(0x100, TrackSelect.FocalPixels);
            Assert.AreEqual(0x1964, TrackSelect.GlobeDistance);
            Assert.AreEqual(0x7d0, TrackSelect.GlobeRadius);
        }

        // ---------------------------------------------------------------- the pictures

        [Test]
        public void TheStarfieldCarriesTheScreensPalette()
        {
            var art = BuildArt();
            try
            {
                Assert.AreEqual(320, art.Backdrop.texture.width);
                Assert.AreEqual(200, art.Backdrop.texture.height);
                Assert.IsNotNull(art.Palette);
                Assert.AreEqual(248, art.Palette.Count);
                Assert.AreEqual(0, art.Palette.FirstIndex);
            }
            finally
            {
                art.Release();
            }
        }

        [Test]
        public void TheTitleIsChTrackWithChooseTrackStampedIn()
        {
            var art = BuildArt();
            try
            {
                Assert.AreEqual("Choose Track", art.TitleText);
                Assert.AreEqual(176, art.Title.texture.width);
                Assert.AreEqual(15, art.Title.texture.height);

                // pen row 3, centred over the bar's 176 pixels: (176 - 106) / 2 = 35
                var ink = StampBounds(ReadSprite(TrackSelect.TitleId), art.Palette, art.Title.texture);
                Assert.AreEqual(35, ink.xMin, 1, "the title's pen column");
                Assert.AreEqual(3, ink.yMin, 1, "the title's pen row");
            }
            finally
            {
                art.Release();
            }
        }

        [Test]
        public void EveryRowIsItsSpriteWithTheTrackNameStampedIn()
        {
            var art = BuildArt();
            try
            {
                Assert.AreEqual(10, art.Rows.Length);
                for (int row = 1; row <= 10; row++)
                {
                    var built = art.Rows[row - 1];
                    Assert.IsTrue(built.IsValid, "row " + row);
                    Assert.AreEqual(182, built.X);
                    Assert.AreEqual(25 + 17 * (row - 1), built.Y);
                    Assert.AreEqual(132, built.Width);
                    Assert.AreEqual(15, built.Height);
                }

                // measured on the reference frame: "Arizona" at x 36..95, y 3..12 of row 1
                var label = StampBounds(ReadSprite(TrackSelect.RowId(1)), art.Palette, art.Rows[0].Normal.texture);
                Assert.AreEqual(36, label.xMin, 1);
                Assert.AreEqual(95, label.xMax, 1);
                Assert.AreEqual(3, label.yMin, 1);
                Assert.AreEqual(12, label.yMax, 1);
            }
            finally
            {
                art.Release();
            }
        }

        [Test]
        public void TheRowIdsAreTheTemplatesPatchedAt0x5b46c()
        {
            // "TRKBT??.SPR" with '_' then '0'..'9', then 'H' for the lit set
            Assert.AreEqual("trkbt_0.spr", TrackSelect.RowId(1));
            Assert.AreEqual("trkbt_9.spr", TrackSelect.RowId(10));
            Assert.AreEqual("trkbth0.spr", TrackSelect.RowHighlightId(1));
            Assert.AreEqual("trkbth9.spr", TrackSelect.RowHighlightId(10));
        }

        /// <summary>
        /// Where the stamped text landed: every texel whose colour is not the picture's own.  The
        /// original stamps *into* the bitmap (FUN_0005b9a4), so the label cannot be measured separately
        /// from the picture - only by comparing the two.
        /// </summary>
        static RectInt StampBounds(SpriteFile sprite, PaletteFile palette, Texture2D stamped)
        {
            byte[] rgb = sprite.ToRgb(palette);
            var pixels = stamped.GetPixels32();
            int width = sprite.Width;
            int height = sprite.Height;

            int minX = width, maxX = -1, minY = height, maxY = -1;
            for (int y = 0; y < height; y++)
            {
                int row = (height - 1 - y) * width;   // texture space runs bottom-up
                for (int x = 0; x < width; x++)
                {
                    int at = (y * width + x) * 3;
                    var pixel = pixels[row + x];
                    bool clear = pixel.a == 0;
                    if (!clear && pixel.r == rgb[at] && pixel.g == rgb[at + 1] && pixel.b == rgb[at + 2])
                        continue;

                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }

            return new RectInt(minX, minY, maxX - minX + 1, maxY - minY + 1);
        }

        static SpriteFile ReadSprite(string id)
        {
            Assert.IsTrue(MenuArt.TryRead(id, out byte[] bytes, out var problem), problem?.ToString());
            var parsed = SpriteFile.Parse(bytes, id);
            Assert.IsTrue(parsed.Ok, parsed.Problem?.ToString());
            return parsed.Value;
        }
    }
}
