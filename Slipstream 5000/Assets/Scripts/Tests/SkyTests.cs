// The sky transcribed from the shipped executable (docs/race-screen.md sections 10 and 11): the
// billboards (TrackSky) and the palette ramp behind them (SkyRamp).  The angles are checked against
// the direction vectors the running game holds in its billboard block, the pictures against the
// archive (the six CAN records' sizes are the six sprites' headers, in the loader's order, which is
// what proves the sprite-index mapping), and the ramp's band offsets against the framebuffer of a
// running race.
using System.IO;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Editor;
using Slipstream.Game;
using UnityEngine;

namespace Slipstream.Tests
{
    public class SkyTests
    {
        static string Archive()
        {
            string path = Path.Combine(BuildAudit.RepositoryRoot(), "res", "game", "SLIPCD.RES");
            return File.Exists(path) ? path : null;
        }

        [Test]
        public void CanHasTheSixRecordsFromTheExecutable()
        {
            TrackSky sky = TrackSky.ForTrack("CAN");
            Assert.IsNotNull(sky);
            Assert.AreEqual(6, sky.Cells.Count);
            Assert.AreEqual(0x10, sky.ScrollSpeed);
            Assert.AreEqual(0x90, sky.BackgroundIndex);

            Assert.AreEqual("cancld1a.spr", sky.Cells[0].SpriteId);
            Assert.AreEqual(0x0000, sky.Cells[0].Azimuth);
            Assert.AreEqual(0x0B00, sky.Cells[0].Elevation);
            Assert.AreEqual("cancld2a.spr", sky.Cells[1].SpriteId);
            Assert.AreEqual(0x3000, sky.Cells[1].Azimuth);
            Assert.AreEqual(0x0A80, sky.Cells[1].Elevation);
            Assert.AreEqual("cancld1b.spr", sky.Cells[2].SpriteId);
            Assert.AreEqual(0x5300, sky.Cells[2].Azimuth);
            Assert.AreEqual("cancld2b.spr", sky.Cells[3].SpriteId);
            Assert.AreEqual(0x9000, sky.Cells[3].Azimuth);
            Assert.AreEqual("cancld1c.spr", sky.Cells[4].SpriteId);
            Assert.AreEqual(0xB800, sky.Cells[4].Azimuth);
            Assert.AreEqual("cancld2c.spr", sky.Cells[5].SpriteId);
            Assert.AreEqual(0xE000, sky.Cells[5].Azimuth);
            Assert.IsNull(TrackSky.ForTrack("CHICAGO"));
        }

        [Test]
        public void TheAnglesProduceTheDirectionVectorsTheGameHolds()
        {
            TrackSky sky = TrackSky.ForTrack("CAN");
            // --dump-mem of the billboard block in an Arizona race, 2.14 (0x4000 = 1.0)
            var expected = new[]
            {
                new Vector3(0, 4369, 15790),
                new Vector3(14635, 4175, 6061),
                new Vector3(14091, 4418, -7094),
                new Vector3(-6081, 3980, -14682),
                new Vector3(-15575, 4029, -3098),
                new Vector3(-11272, 3785, 11271),
            };

            for (int i = 0; i < expected.Length; i++)
            {
                Vector3 v = TrackSky.Direction(sky.Cells[i], 0) * 0x4000;
                Assert.AreEqual(expected[i].x, v.x, 3f, "cell " + i + " x");
                Assert.AreEqual(expected[i].y, v.y, 3f, "cell " + i + " y");
                Assert.AreEqual(expected[i].z, v.z, 3f, "cell " + i + " z");
            }
        }

        [Test]
        public void TheLayerAngleAddsToTheAzimuth()
        {
            TrackSky sky = TrackSky.ForTrack("CAN");
            Vector3 before = TrackSky.Direction(sky.Cells[1], 0);
            Vector3 after = TrackSky.Direction(sky.Cells[1], 0x1000); // +22.5 degrees
            Assert.AreEqual(0x3000 + 0x1000, (ushort)(sky.Cells[1].Azimuth + 0x1000));

            float az0 = Mathf.Atan2(before.x, before.z) * Mathf.Rad2Deg;
            float az1 = Mathf.Atan2(after.x, after.z) * Mathf.Rad2Deg;
            Assert.AreEqual(22.5f, Mathf.DeltaAngle(az0, az1), 0.01f);
            Assert.AreEqual(before.y, after.y, 1e-5f, "the layer turns about Y; the elevation does not move");
        }

        [Test]
        public void TheRampIsTheSkyRecordAndTheCallsLevels()
        {
            SkyRamp ramp = SkyRamp.ForTrack("CAN");
            Assert.IsNotNull(ramp);
            Assert.AreEqual(0x9F, ramp.TopIndex, "CAN.MAT record 29's +0x14, the horizon's index");
            Assert.AreEqual(0x90, ramp.BaseIndex, "the same record's +0x10, above the last band");
            Assert.AreEqual(0x600, ramp.Shade, "the callback's EBP");
            Assert.AreEqual(16, ramp.Levels, "the callback's DL");
            Assert.AreEqual(SkyRamp.GradientLevels, ramp.Levels, "the DL every gradient callback sets");
            Assert.AreEqual(0.1875f, ramp.Compression, 1e-6f, "2 * 0x600 / 0x4000");
            Assert.AreEqual("can.pal", ramp.PaletteId);
            Assert.IsNull(SkyRamp.ForTrack("FRANCE"), "the screen's France is the data's CAVE");
        }

        static void AssertRamp(SkyRamp ramp, string track, string palette, int top, int baseIndex, int shade)
        {
            Assert.IsNotNull(ramp, track);
            Assert.AreEqual(track, ramp.Track);
            Assert.AreEqual(palette, ramp.PaletteId, track + "'s own palette");
            Assert.AreEqual(top, ramp.TopIndex, track + ": the Sky record's +0x14");
            Assert.AreEqual(baseIndex, ramp.BaseIndex, track + ": the Sky record's +0x10");
            Assert.AreEqual(shade, ramp.Shade, track + ": the draw callback's EBP");
            Assert.AreEqual(16, ramp.Levels, track + ": the draw callback's DL");
            Assert.AreEqual(2f * shade / SkyRamp.Quadrant, ramp.Compression, 1e-6f, track + ": 2 * EBP / 0x4000");
        }

        [Test]
        public void EveryTrackHasItsOwnCallbacksRamp()
        {
            // 0x42C18: the per-track draw callback, by the game's own id - 1 (0x43B4A's DEC EAX)
            AssertRamp(SkyRamp.Chicago, "CHICAGO", "chicago.pal", 0x9F, 0x90, 0x600);
            AssertRamp(SkyRamp.Hawaii, "HAWAII", "hawaii.pal", 0x9F, 0x90, 0x1800);
            AssertRamp(SkyRamp.Norway, "NORWAY", "norway.pal", 0x9F, 0x90, 0xC00);
            AssertRamp(SkyRamp.Cave, "CAVE", "cave.pal", 0x9F, 0x90, 0x600);
            AssertRamp(SkyRamp.Can, "CAN", "can.pal", 0x9F, 0x90, 0x600);
            AssertRamp(SkyRamp.Amazon, "AMAZON", "amazon.pal", 0x9F, 0x90, 0x1200);
            AssertRamp(SkyRamp.London, "LONDON", "london.pal", 0x9F, 0x90, 0x1200);
            AssertRamp(SkyRamp.Egypt, "EGYPT", "egypt.pal", 0x9F, 0x90, 0x600);
            AssertRamp(SkyRamp.NewYork, "NEWYORK", "newyork.pal", 0xB8, 0xB8, 0x1200);
            Assert.AreEqual(SkyRamp.Chicago.Shade, SkyRamp.Cave.Shade, "one callback, 0x43368, serves both");

            // ForTrack answers for the ten names the archive uses, in the game's own order
            Assert.AreEqual(10, ContentRequirements.TrackNamesById.Length);
            for (int id = 1; id <= ContentRequirements.TrackNamesById.Length; id++)
            {
                string name = ContentRequirements.TrackName(id);
                Assert.AreEqual(name, SkyRamp.ForTrack(name).Track, "game id " + id);
            }
        }

        [Test]
        public void TheTwoFlatSkiesAreFlat()
        {
            // TOKYO's callback (0x43698) builds no level table: it sets EBP = 1 and FUN_0002CC14 fills
            // the viewport with that palette index, so the whole sky is entry 1 - (1,2,3) in TOKYO.PAL
            SkyRamp tokyo = SkyRamp.Tokyo;
            Assert.IsTrue(tokyo.IsFlat);
            Assert.AreEqual(1, tokyo.Levels);
            Assert.AreEqual(0x01, tokyo.TopIndex);
            Assert.AreEqual(0x01, tokyo.BaseIndex);
            for (int i = 0; i <= 8; i++)
                Assert.AreEqual(0x01, tokyo.IndexAtTangent(i * 0.1f), "tangent " + (i * 0.1f));
            Assert.AreEqual(0x01, tokyo.IndexAtTangent(-0.5f), "and below the horizon");

            // NEWYORK walks the ramp, but its Sky record holds R == G == 184, so every level is 184
            SkyRamp newYork = SkyRamp.NewYork;
            Assert.IsFalse(newYork.IsFlat);
            for (int level = 0; level < newYork.Levels; level++)
                Assert.AreEqual(0xB8, newYork.IndexAtTangent(newYork.Tangent(level)), "level " + level);
            Assert.AreEqual(0xB8, newYork.IndexAtTangent(1f));
        }

        [Test]
        public void TheShadeSetsHowFarUpTheSkyTheRampReaches()
        {
            // tan(elevation_15) = 2 * EBP / 0x4000 * tan^2(42.1875 deg): the four shades the callbacks use
            Assert.AreEqual(8.76f, Mathf.Atan(SkyRamp.Can.Tangent(15)) * Mathf.Rad2Deg, 0.02f);
            Assert.AreEqual(17.12f, Mathf.Atan(SkyRamp.Norway.Tangent(15)) * Mathf.Rad2Deg, 0.02f);
            Assert.AreEqual(24.80f, Mathf.Atan(SkyRamp.Amazon.Tangent(15)) * Mathf.Rad2Deg, 0.02f);
            Assert.AreEqual(24.80f, Mathf.Atan(SkyRamp.London.Tangent(15)) * Mathf.Rad2Deg, 0.02f);
            Assert.AreEqual(31.64f, Mathf.Atan(SkyRamp.Hawaii.Tangent(15)) * Mathf.Rad2Deg, 0.02f);

            // and V_15 in the original's own pixels: 0x100 * 2 * EBP / 0x4000 * tan^2
            Assert.AreEqual(39.43f, SkyRamp.Can.Offset(15), 0.01f);
            Assert.AreEqual(78.86f, SkyRamp.Norway.Offset(15), 0.01f);
            Assert.AreEqual(118.29f, SkyRamp.Amazon.Offset(15), 0.01f);
            Assert.AreEqual(157.72f, SkyRamp.Hawaii.Offset(15), 0.01f);
        }

        [Test]
        public void TheRampsAreTheSkyRecordsOfTheTracksMaterials()
        {
            string path = Archive();
            Assert.IsNotNull(path, "res/game/SLIPCD.RES holds every track's .MAT and .PAL");

            using (var archive = ResArchive.Open(path).Value)
            {
                foreach (string name in ContentRequirements.TrackNamesById)
                {
                    SkyRamp ramp = SkyRamp.ForTrack(name);
                    Assert.IsNotNull(ramp, name);

                    var palette = archive.Read(ContentId.Parse(ramp.PaletteId));
                    Assert.IsTrue(palette.Ok, ramp.PaletteId + ": " + palette.Problem);
                    var parsedPalette = PaletteFile.ParseTrackPalette(palette.Value, ramp.PaletteId);
                    Assert.IsTrue(parsedPalette.Ok,
                        ramp.PaletteId + " is the track palette the ramp's indices name");

                    if (ramp.IsFlat) continue; // Tokyo's callback paints index 1 and reads no record

                    var read = archive.Read(ContentId.FromEntry(name, ".MAT"));
                    Assert.IsTrue(read.Ok, name + ".MAT: " + read.Problem);
                    var library = MaterialFile.Parse(read.Value, name + ".MAT");
                    Assert.IsTrue(library.Ok, name + ".MAT: " + library.Problem);

                    MaterialRecord? sky = library.Value.Find("Sky");
                    Assert.IsNotNull(sky, name + ".MAT has no Sky record");
                    // FUN_0001D6F7 walks level 0 = +0x14 (ShadeTop) down to +0x10 (ShadeBase)
                    Assert.AreEqual(sky.Value.ShadeBase, ramp.BaseIndex, name + ": the Sky record's +0x10");
                    Assert.AreEqual(sky.Value.ShadeTop, ramp.TopIndex, name + ": the Sky record's +0x14");

                    if (name == "CAN")
                    {
                        // CAN.PAL 0x90..0x9F is the ramp the document measures: (23,30,56) to (38,45,63)
                        byte r, g, b;
                        Assert.IsTrue(parsedPalette.Value.TryComponent(ramp.BaseIndex, out r, out g, out b));
                        Assert.AreEqual("23,30,56", r + "," + g + "," + b, "CAN.PAL 0x90, the sky's top");
                        Assert.IsTrue(parsedPalette.Value.TryComponent(ramp.TopIndex, out r, out g, out b));
                        Assert.AreEqual("38,45,63", r + "," + g + "," + b, "CAN.PAL 0x9F, the horizon");
                    }
                }
            }
        }

        [Test]
        public void TheBandOffsetsAreTheSquaredTangents()
        {
            SkyRamp ramp = SkyRamp.Can;
            // FUN_0001D6F7's V, in whole pixels: 48 * tan^2(k * 45/16 deg)
            var expected = new[] { 0, 0, 0, 1, 1, 3, 4, 6, 8, 10, 13, 17, 21, 26, 32, 39 };
            for (int level = 0; level < expected.Length; level++)
                Assert.AreEqual(expected[level], ramp.IntegerOffset(level), "level " + level);

            Assert.AreEqual(0f, ramp.Offset(0), 1e-4f);
            Assert.AreEqual(39.43f, ramp.Offset(15), 0.01f, "the last band starts 39 px above the horizon");
            Assert.AreEqual(8.756f, Mathf.Atan(ramp.Tangent(15)) * Mathf.Rad2Deg, 0.01f,
                "39 px at 256 px per tangent is 8.76 degrees: the whole ramp is a rim over the horizon");
        }

        [Test]
        public void TheRampPaintsThePaletteEntriesFromTheHorizonUp()
        {
            SkyRamp ramp = SkyRamp.Can;
            Assert.AreEqual(0x9F, ramp.IndexAtTangent(0f), "the horizon is the ramp's lightest entry");
            Assert.AreEqual(0x97, ramp.IndexAtTangent(ramp.Tangent(9) * 0.999f));
            Assert.AreEqual(0x96, ramp.IndexAtTangent(ramp.Tangent(9)), "a boundary belongs to the band above it");
            Assert.AreEqual(0x90, ramp.IndexAtTangent(ramp.Tangent(15)));
            Assert.AreEqual(0x90, ramp.IndexAtTangent(1f), "straight up is the base index");
            Assert.AreEqual(0x9F, ramp.IndexAtTangent(-0.2f), "below the horizon the first band continues");
        }

        [Test]
        public void TheMeasuredBandsAreThisRamp()
        {
            // A canyon frame of the running game: the sky's eight bands cross the corner at exactly 45
            // degrees and change colour on the lines x+y = 184..224.  Fitted to those lines, the horizon
            // is x+y = 239.5, so each band boundary's perpendicular distance is (239.5 - c) / sqrt(2);
            // the band that changes colour on that line is the one whose *upper* edge it is.
            var index = new[] { 0x90, 0x91, 0x92, 0x93, 0x94, 0x95, 0x96 };
            var line = new[] { 184.0, 194.0, 202.0, 208.0, 213.7, 220.0, 224.0 };
            const double horizon = 239.5;

            for (int i = 0; i < index.Length; i++)
            {
                int level = 0x9F - index[i];
                double distance = (horizon - line[i]) / System.Math.Sqrt(2.0);
                Assert.AreEqual(SkyRamp.Can.Offset(level), distance, 1.2,
                    "band 0x" + index[i].ToString("x2") + " (level " + level + ")");
            }
        }

        [Test]
        public void TheDriftIsTheMeasuredIncrement()
        {
            // the harness's frame: delta 57 ms -> DeltaScale 0x395; speed 0x10 -> 0x3950 << 2 = 0xE540,
            // and the far accumulator an eighth of it (the running game held 0x21A680 / 0x434D0)
            uint near = 0, far = 0;
            TrackSky.Advance(ref near, ref far, 0x10, 0x395);
            Assert.AreEqual(0xE540u, near);
            Assert.AreEqual(0x1CA8u, far);
        }

        [Test]
        public void TheRecordsAreTheArchivesSprsInLoaderOrder()
        {
            string path = Archive();
            Assert.IsNotNull(path, "res/game/SLIPCD.RES is the archive the ids are checked against");
            TrackSky sky = TrackSky.ForTrack("CAN");
            var sizes = new[]
            {
                new Vector2Int(158, 56), new Vector2Int(142, 47), new Vector2Int(148, 57),
                new Vector2Int(142, 53), new Vector2Int(140, 35), new Vector2Int(146, 36),
            };

            using (var archive = ResArchive.Open(path).Value)
            {
                for (int i = 0; i < sky.Cells.Count; i++)
                {
                    var read = archive.Read(ContentId.Parse(sky.Cells[i].SpriteId));
                    Assert.IsTrue(read.Ok, sky.Cells[i].SpriteId + ": " + read.Problem);
                    var parsed = SpriteFile.Parse(read.Value, sky.Cells[i].SpriteId);
                    Assert.IsTrue(parsed.Ok, sky.Cells[i].SpriteId + ": " + parsed.Problem);
                    Assert.AreEqual(sizes[i].x, parsed.Value.Width, sky.Cells[i].SpriteId + " width");
                    Assert.AreEqual(sizes[i].y, parsed.Value.Height, sky.Cells[i].SpriteId + " height");
                    Assert.AreEqual(-1, parsed.Value.TransparentIndex,
                        sky.Cells[i].SpriteId + " is an opaque picture; the sky index is its background");
                }
            }
        }
    }
}
