using System.Linq;
using Slipstream.Content;
using Xunit;

namespace ContentTests
{
    /// <summary>
    /// The .CAM camera stations (docs/formats/cam.md).  The format's proof is the running game's own
    /// copy: FUN_00043b4a copies exactly 720 bytes of the track's .CAM to 0x42E1C, and an attract race
    /// on NORWAY leaves <c>NORWAY.CAM</c> there byte for byte - the dump is not needed here, the reader
    /// is held to the 60-record size and to the shapes the walk depends on.
    /// </summary>
    public class CameraTests
    {
        static CameraFile Entry(string track)
        {
            string path = TestContent.Archive();
            Assert.False(TestContent.Skipped(path), "the archive is missing");
            var parsed = CameraFile.Parse(TestContent.ReadEntry(path, track, ".CAM"), track + ".CAM");
            Assert.True(parsed.Ok, parsed.Problem?.ToString());
            return parsed.Value;
        }

        [Fact]
        public void EveryTrackHasSixtyStationsOfTwelveBytes()
        {
            foreach (string track in ContentRequirements.TrackNames)
            {
                CameraFile cam = Entry(track);
                Assert.Equal(CameraFile.Bytes, cam.Size);
                Assert.Equal(CameraFile.StationCount, cam.Stations.Count);
                Assert.Equal(CameraFile.Bytes, cam.Stations.Sum(s => CameraFile.StationBytes));

                // a placed station is a position, not a marker: the -1 slot is the only sentinel
                foreach (var station in cam.Stations)
                {
                    if (station.IsEmpty) continue;
                    Assert.InRange(station.X, -1000f, 1000f);
                    Assert.InRange(station.Y, -1000f, 1000f);
                    Assert.InRange(station.Z, -1000f, 1000f);
                }
                Assert.InRange(cam.PlacedCount, 1, CameraFile.StationCount - 1);
            }
        }

        /// <summary>
        /// The stations are spread around the track in x and z, not one point repeated: the selection
        /// only means something if the candidates are apart.  Two things are deliberately not asserted -
        /// how high they sit (NEWYORK's are all within 0.73 world units of each other on y, LONDON's
        /// span 5.9) and that no position occurs twice (CHICAGO has 41 placed stations but only 31
        /// distinct positions, so repetition is part of the data).
        /// </summary>
        [Fact]
        public void TheStationsAreSpreadOut()
        {
            foreach (string track in ContentRequirements.TrackNames)
            {
                CameraFile cam = Entry(track);
                var placed = cam.Stations.Where(s => !s.IsEmpty).ToList();
                Assert.True(placed.Count >= 17, track + " has only " + placed.Count + " placed stations");

                Assert.True(placed.Max(s => s.X) - placed.Min(s => s.X) > 1f, track + ": x does not spread");
                Assert.True(placed.Max(s => s.Z) - placed.Min(s => s.Z) > 1f, track + ": z does not spread");
            }
        }

        /// <summary>
        /// The selection FUN_00044ccc performs: the placed station nearest to the subject, ties to the
        /// lower index.  NORWAY's first station is the one that has to come back for its own position.
        /// </summary>
        [Fact]
        public void TheNearestStationIsTheOneTheGameWouldPick()
        {
            CameraFile cam = Entry("NORWAY");
            var first = cam.Stations.First(s => !s.IsEmpty);

            var pick = cam.Nearest(first.RawX, first.RawY, first.RawZ);
            Assert.Equal(first.Index, pick.Index);

            // a point a world unit away in x still picks the same station when nothing is closer
            var nearby = cam.Nearest(first.RawX + 65536 / 4, first.RawY, first.RawZ);
            Assert.Equal(first.Index, nearby.Index);
        }

        [Fact]
        public void ASizeOtherThanSevenTwentyIsRejected()
        {
            var shortEntry = new byte[CameraFile.Bytes - 12];
            var result = CameraFile.Parse(shortEntry, "short.cam");
            Assert.False(result.Ok);
            Assert.Equal(ContentError.SizeMismatch, result.Problem.Code);

            var tooLong = new byte[CameraFile.Bytes + 12];
            var longResult = CameraFile.Parse(tooLong, "long.cam");
            Assert.False(longResult.Ok);
            Assert.Equal(ContentError.SizeMismatch, longResult.Problem.Code);
        }

        [Fact]
        public void NorwayHoldsTheStationsTheGameCopied()
        {
            CameraFile cam = Entry("NORWAY");

            // the first placed station and the count of empty slots, as they are in NORWAY.CAM
            var first = cam.Stations.First(s => !s.IsEmpty);
            Assert.Equal(0, first.Index);
            Assert.Equal(43.344f, first.X, 3);
            Assert.Equal(2.273f, first.Y, 3);
            Assert.Equal(74.757f, first.Z, 3);
            Assert.Equal(31, cam.Stations.Count(s => s.IsEmpty));
        }
    }
}
