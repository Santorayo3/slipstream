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
            Assert.AreEqual(SkyRamp.Levels, 16, "the callback's DL");
            Assert.AreEqual(0.1875f, ramp.Compression, 1e-6f, "2 * 0x600 / 0x4000");
            Assert.AreEqual("can.pal", ramp.PaletteId);
            Assert.IsNull(SkyRamp.ForTrack("CHICAGO"), "the other tracks' callbacks are not read yet");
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
