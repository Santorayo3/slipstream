using System.Collections.Generic;
using System.Linq;
using Slipstream.Content;
using Xunit;

namespace ContentTests
{
    /// <summary>The moving doors of the original (`FUN_0003C324`, docs/formats/doors.md).</summary>
    public class DoorTests
    {
        static TrackDoorTable ReadDoors(string archive, string track, out TrackGeometry geometry)
        {
            byte[] trd = TestContent.ReadEntry(archive, track, ".TRD");
            byte[] trc = TestContent.ReadEntry(archive, track, ".TRC");
            var graph = TrackSlotGraph.Parse(trd, track + ".TRD").Value;
            var scenery = TrackScenery.Parse(trd, track + ".TRD").Value;
            var offsets = new List<int>();
            foreach (var slot in graph.Slots)
                if (slot.BoxOffset != 0 && !offsets.Contains(slot.BoxOffset)) offsets.Add(slot.BoxOffset);
            foreach (var slot in scenery.Slots)
                if (slot.BoxOffset != 0 && !offsets.Contains(slot.BoxOffset)) offsets.Add(slot.BoxOffset);
            var doorBoxes = TrackDoorTable.BoxOffsets(trd, track + ".TRD");
            Assert.True(doorBoxes.Ok, doorBoxes.Problem?.ToString());
            foreach (int offset in doorBoxes.Value)
                if (!offsets.Contains(offset)) offsets.Add(offset);

            var parsed = TrackGeometry.Parse(trc, offsets, track + ".TRC");
            Assert.True(parsed.Ok, parsed.Problem?.ToString());
            geometry = parsed.Value;
            var doors = TrackDoorTable.Parse(trd, geometry, track + ".TRD");
            Assert.True(doors.Ok, doors.Problem?.ToString());
            return doors.Value;
        }

        [Fact]
        public void DoorCountsMatchTheOriginalTables()
        {
            string path = TestContent.Archive();
            if (TestContent.Skipped(path)) return;

            var expected = new Dictionary<string, int>
            {
                { "CHICAGO", 1 }, { "EGYPT", 2 }, { "HAWAII", 2 }, { "LONDON", 1 }, { "TOKYO", 5 },
            };
            foreach (string track in ContentRequirements.TrackNames)
            {
                TrackGeometry geometry;
                var doors = ReadDoors(path, track, out geometry);
                int want = expected.TryGetValue(track, out int n) ? n : 0;
                Assert.Equal(want, doors.Doors.Count);
            }
        }

        [Fact]
        public void TokyoDoorZeroMatchesTheMeasuredRecord()
        {
            string path = TestContent.Archive();
            if (TestContent.Skipped(path)) return;

            TrackGeometry geometry;
            var doors = ReadDoors(path, "TOKYO", out geometry);
            Assert.Equal(5, doors.Doors.Count);
            var door = doors.Doors[0];
            Assert.Equal(43921, door.HalfWidth);
            Assert.Equal(24128, door.HalfHeight);
            Assert.Equal(43904, door.TemplateHalfWidth);
            Assert.Equal(24128, door.TemplateHalfHeight);
            Assert.Equal(new[] { -5694, 0, 15363, 0, 16384, 0, -15363, 0, -5694 }, door.Basis);
            Assert.Equal(0, door.MotionX);
            Assert.Equal(0x4000, door.MotionY);
            Assert.Equal(0, door.MotionZ);
            Assert.Equal(24128, door.Center.RawY);
            Assert.Equal(48256, door.PointC.RawY);
            Assert.Equal(70876, door.StopA.RawY);
            Assert.Equal(47502, door.Start.RawY);
        }

        [Fact]
        public void TokyoDoorMaterialNamesItsTexture()
        {
            string path = TestContent.Archive();
            if (TestContent.Skipped(path)) return;

            var materials = MaterialFile.Parse(TestContent.ReadEntry(path, "TOKYO", ".MAT"), "TOKYO.MAT");
            Assert.True(materials.Ok, materials.Problem?.ToString());
            var door = materials.Value.Find("DOORS");
            Assert.True(door.HasValue, "TOKYO.MAT has no DOORS record");
            Assert.Equal("doors.spr", door.Value.TextureName);
        }

        [Fact]
        public void EveryDoorIsAFlaggedListAPanelWithMatchingCorners()
        {
            string path = TestContent.Archive();
            if (TestContent.Skipped(path)) return;

            foreach (string track in ContentRequirements.TrackNames)
            {
                TrackGeometry geometry;
                var doors = ReadDoors(path, track, out geometry);
                foreach (var door in doors.Doors)
                {
                    Assert.NotEqual(0, door.Visibility & TrackVisibility.MaskBits);
                    var box = geometry.Boxes[door.BoxOffset];
                    var panel = box.Panels.Single(p => p.Offset == door.PanelOffset);
                    Assert.True((panel.Flags & TrackDoorTable.DoorFlag) != 0);
                    Assert.True(door.HalfWidth > 0);
                    Assert.True(door.HalfHeight > 0);
                    Assert.Equal((door.HalfWidth >> 6) << 6,
                        door.MotionY == 0 ? door.TemplateHalfHeight : door.TemplateHalfWidth);
                    Assert.Equal((door.HalfHeight >> 6) << 6,
                        door.MotionY == 0 ? door.TemplateHalfWidth : door.TemplateHalfHeight);
                    Assert.Equal(door.Start.RawX, (door.StopA.RawX + door.Center.RawX) >> 1);
                    Assert.Equal(door.Start.RawY, (door.StopA.RawY + door.Center.RawY) >> 1);
                    Assert.Equal(door.Start.RawZ, (door.StopA.RawZ + door.Center.RawZ) >> 1);
                    double along = (double)(door.SourceOrigin.RawX - door.Center.RawX) * door.Basis[6] +
                                   (double)(door.SourceOrigin.RawY - door.Center.RawY) * door.Basis[7] +
                                   (double)(door.SourceOrigin.RawZ - door.Center.RawZ) * door.Basis[8];
                    Assert.NotEqual(0.0, along);
                }
            }
        }
    }
}
