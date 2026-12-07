using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Slipstream.Content;
using Xunit;

namespace ContentTests
{
    /// <summary>
    /// The track readers (docs/formats/track.md).  The proof is inherited from step 1: the route the
    /// reader walks must equal the 59-slot route recorded out of the running game's memory, and CAN's
    /// walk must end at the leaf the harness documents.
    /// </summary>
    public class TrackTests
    {
        public const string NorwayRoute =
            "067a,1f1e,1efc,1e3c,1e5e,1d5a,1d7c,1d9e,04cc,04ee,0510,03b2,0418,03d4,03f6,01c8,01ea,020c," +
            "0294,0272,0250,022e,137a,139c,13be,1b56,1b34,1b12,1af0,1ace,1a8a,1aac,12d0,12f2,1314,1358," +
            "1098,10ba,0fb6,0fd8,0ffa,0e72,0e94,0eb6,0ed8,0ccc,0cee,0d10,0a92,0ab4,0ad6,0af8,0b1a,0882," +
            "081c,083e,0860,0658,069c";

        [Fact]
        public void NorwayRouteMatchesTheRecordedWalk()
        {
            string path = TestContent.Archive();
            if (TestContent.Skipped(path)) return;

            var graph = TrackSlotGraph.Parse(TestContent.ReadEntry(path, "NORWAY", ".TRD"));
            Assert.True(graph.Ok, graph.Problem?.ToString());
            var route = graph.Value.WalkRoute();
            Assert.Equal(59, route.Slots.Count);
            Assert.True(route.Closed);
            Assert.Equal(NorwayRoute, route.ToHexList());
        }

        [Fact]
        public void CanadaRouteEndsAtTheDocumentedLeaf()
        {
            string path = TestContent.Archive();
            if (TestContent.Skipped(path)) return;

            var graph = TrackSlotGraph.Parse(TestContent.ReadEntry(path, "CAN", ".TRD"));
            Assert.True(graph.Ok, graph.Problem?.ToString());
            var route = graph.Value.WalkRoute();
            Assert.NotEmpty(route.Slots);
            Assert.Equal(0x10CE, route.Slots[route.Slots.Count - 1]);
            Assert.False(route.Closed);
        }

        [Fact]
        public void SlotAndBoxAgreeWithTheDocumentedValues()
        {
            string path = TestContent.Archive();
            if (TestContent.Skipped(path)) return;

            var graph = TrackSlotGraph.Parse(TestContent.ReadEntry(path, "NORWAY", ".TRD")).Value;
            var boxes = TrackBoxTable.Parse(TestContent.ReadEntry(path, "NORWAY", ".TRC")).Value;

            Assert.Equal(0x067A, graph.First);
            Assert.Equal(0x069C, graph.Last);
            Assert.Equal(0x1F40, graph.PoolEnd);
            Assert.Equal(0x2FAA, graph.Size);

            var slot = graph.SlotAt(0x067A);
            Assert.Equal(1, slot.Type);
            Assert.Equal(0x50CA, slot.BoxOffset);
            Assert.Equal(0x069C, slot.Neighbour0);
            Assert.Equal(0x1F1E, slot.Neighbour1);
            Assert.Equal(0, slot.Neighbour2);
            Assert.Equal(34.080f, slot.Origin.X, 2);
            Assert.Equal(1.865f, slot.Origin.Y, 2);
            Assert.Equal(75.775f, slot.Origin.Z, 2);

            Assert.Equal(0x8E25, boxes.BoxPoolEnd);

            var box = boxes.BoxAt(0x50CA);
            Assert.True(box.Ok, box.Problem?.ToString());
            Assert.Equal(-2.08f, box.Value.WorldXLo, 2);
            Assert.Equal(2.08f, box.Value.WorldXHi, 2);
            Assert.Equal(-1.87f, box.Value.WorldYLo, 2);
            Assert.Equal(1.87f, box.Value.WorldYHi, 2);
            Assert.Equal(-2.09f, box.Value.WorldZLo, 2);
            Assert.Equal(2.09f, box.Value.WorldZHi, 2);
        }

        [Fact]
        public void EveryTrackParsesAndCrossChecks()
        {
            string path = TestContent.Archive();
            if (TestContent.Skipped(path)) return;

            foreach (string track in ContentRequirements.TrackNames)
            {
                var trd = TestContent.ReadEntry(path, track, ".TRD");
                var trc = TestContent.ReadEntry(path, track, ".TRC");
                var graph = TrackSlotGraph.Parse(trd, track + ".TRD");
                var boxes = TrackBoxTable.Parse(trc, track + ".TRC");
                Assert.True(graph.Ok, track + ".TRD: " + graph.Problem);
                Assert.True(boxes.Ok, track + ".TRC: " + boxes.Problem);
                Assert.Equal(trd.Length, graph.Value.Size);
                Assert.Equal(trc.Length, boxes.Value.Size);

                var validated = graph.Value.Validate(trc.Length);
                Assert.True(validated.Ok, track + ": " + validated.Problem);

                var route = graph.Value.WalkRoute();
                Assert.True(route.Slots.Count > 10, track + " walked only " + route.Slots.Count + " slots");
                Assert.Equal(track == "HAWAII" ? 0x2EEA : 0x000A, boxes.Value.Format);

                // every box a non-zero, enterable slot points at must parse
                foreach (var slot in graph.Value.Slots)
                {
                    if (slot.Type == 0 || slot.BoxOffset == 0) continue;
                    var box = boxes.Value.BoxAt(slot.BoxOffset);
                    Assert.True(box.Ok, track + " slot 0x" + slot.Offset.ToString("x") + ": " + box.Problem);
                }
            }
        }

        [Fact]
        public void EveryTrackEntryReadsBackByteIdentically()
        {
            string path = TestContent.Archive();
            if (TestContent.Skipped(path)) return;

            using (var archive = ResArchive.Open(path).Value)
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                foreach (string track in ContentRequirements.TrackNames)
                {
                    foreach (string extension in new[] { ".TRD", ".TRC" })
                    {
                        var id = ContentId.FromEntry(track, extension);
                        var entry = archive.Find(id).Value;
                        var read = archive.Read(entry);
                        Assert.True(read.Ok, read.Problem?.ToString());

                        var independent = new byte[entry.Size];
                        file.Seek(entry.Offset, SeekOrigin.Begin);
                        int got = 0;
                        while (got < independent.Length)
                        {
                            int n = file.Read(independent, got, independent.Length - got);
                            Assert.True(n > 0, entry.FileName + " is truncated");
                            got += n;
                        }
                        Assert.Equal(independent, read.Value);
                    }
                }
            }
        }

        [Fact]
        public void SizeWordThatDoesNotMatchIsNamed()
        {
            var bytes = SyntheticContent.Trd();
            SyntheticContent.PutU16(bytes, 0x00, (ushort)(bytes.Length + 2));
            var result = TrackSlotGraph.Parse(bytes, "synthetic.trd");
            Assert.False(result.Ok);
            Assert.Equal(ContentError.SizeMismatch, result.Problem.Code);
            Assert.Contains("synthetic.trd", result.Problem.Path);
        }

        [Fact]
        public void WrongFormatWordIsNamed()
        {
            var bytes = SyntheticContent.Trd();
            SyntheticContent.PutU16(bytes, 0x02, 0x000B);
            var result = TrackSlotGraph.Parse(bytes, "synthetic.trd");
            Assert.False(result.Ok);
            Assert.Equal(ContentError.BadFormat, result.Problem.Code);
        }

        [Fact]
        public void NeighbourOutsideThePoolIsNamed()
        {
            var bytes = SyntheticContent.Trd(0x12, 0x34);
            SyntheticContent.PutU16(bytes, 0x12 + 0x04, 0x9999);
            var result = TrackSlotGraph.Parse(bytes, "synthetic.trd");
            Assert.False(result.Ok);
            Assert.Equal(ContentError.SlotOutOfRange, result.Problem.Code);
            Assert.Contains("0x9999", result.Problem.Message);
        }

        [Fact]
        public void BoxPoolEndOutsideTheEntryIsNamed()
        {
            var bytes = SyntheticContent.Trc(0x40);
            SyntheticContent.PutU16(bytes, 0x08, 0x9999);
            var result = TrackBoxTable.Parse(bytes, "synthetic.trc");
            Assert.False(result.Ok);
            Assert.Equal(ContentError.BoxOutOfRange, result.Problem.Code);
        }
    }
}
