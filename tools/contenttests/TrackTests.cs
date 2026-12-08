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
        public void TheBoxesGeometryIsAPoolAndPanelLists()
        {
            string path = TestContent.Archive();
            if (TestContent.Skipped(path)) return;

            var graph = TrackSlotGraph.Parse(TestContent.ReadEntry(path, "NORWAY", ".TRD")).Value;
            var trc = TestContent.ReadEntry(path, "NORWAY", ".TRC");
            var boxes = CollectBoxes(graph);
            var geometry = TrackGeometry.Parse(trc, boxes, "NORWAY.TRC");
            Assert.True(geometry.Ok, geometry.Problem?.ToString());
            var track = geometry.Value;

            Assert.Equal(0x8E25, track.BoxPoolEnd);

            // box 0x50ca: the slot 0x067a stands in it; its pool is at 0x50e4 and its panels at 0x512e
            var box = track.Boxes[0x50CA];
            Assert.Equal(0x50E4, box.Pool.Offset);
            Assert.Equal(12, box.Pool.Count);
            Assert.Equal(-2.080f, box.Pool.Vertices[0].WorldX, 3);
            Assert.Equal(-1.865f, box.Pool.Vertices[0].WorldY, 3);
            Assert.Equal(1.411f, box.Pool.Vertices[0].WorldZ, 3);

            Assert.Equal(14, box.Panels.Count);
            var first = box.Panels[0];
            Assert.Equal(6, first.EntryCount);
            Assert.False(first.HasWideEntries);
            Assert.Equal(-16375, first.NormalX);
            Assert.Equal(475, first.NormalY);
            Assert.Equal(-198, first.NormalZ);
            Assert.Equal(0x01, first.Flags);
            Assert.Equal(new[] { 10, 9, 8, 7, 6, 5 }, first.Indices);
            Assert.Equal(0x0C + 6 * 2, first.Bytes);

            // a wide panel keeps its entries verbatim and exposes no indices: the entries are NOT
            // indices (measured: their first words run past the pool), so nothing is claimed about them
            var wide = box.Panels.First(p => p.HasWideEntries);
            Assert.Equal(0x8003, wide.Kind);
            Assert.Empty(wide.Indices);
            Assert.Equal(18, wide.Entries.Length);
            Assert.Equal(0x0C + 3 * 6, wide.Bytes);

            // the name table starts at the pool end and tiles the rest of the file exactly
            Assert.Equal(40, track.Names.Count);
            Assert.Equal("DUMMY", track.Names[0]);
            Assert.Contains("TRACKWALL1", track.Names);
        }

        /// <summary>
        /// Every box every slot names parses, on all ten tracks: each 2-byte panel entry indexes into the
        /// pool of its own box (a reader failure would name an out-of-range index), and the name table
        /// accounts for every byte after the box pool.  This is the structural proof of the geometry
        /// section - 8 850 panels in 814 boxes - and the same one that refutes the old "box+0x02 is a
        /// sibling link" reading: the values are vertex pools.
        /// </summary>
        [Fact]
        public void EveryBoxesPanelsIndexTheirOwnVertexPool()
        {
            string path = TestContent.Archive();
            if (TestContent.Skipped(path)) return;

            int boxes = 0, panels = 0, indices = 0, wide = 0, vertices = 0, geometryPanels = 0, geometryVertices = 0;
            foreach (string trackName in ContentRequirements.TrackNames)
            {
                var graph = TrackSlotGraph.Parse(TestContent.ReadEntry(path, trackName, ".TRD"),
                                                 trackName + ".TRD").Value;
                var trc = TestContent.ReadEntry(path, trackName, ".TRC");
                var offsets = CollectBoxes(graph);
                var geometry = TrackGeometry.Parse(trc, offsets, trackName + ".TRC");
                Assert.True(geometry.Ok, trackName + ".TRC: " + geometry.Problem);

                var track = geometry.Value;
                Assert.True(track.Names.Count > 10, trackName + " has " + track.Names.Count + " names");
                Assert.Equal(trc.Length - track.BoxPoolEnd, 2 + track.Names.Count * TrackGeometry.NameRecordBytes);

                int panelsBefore = panels, verticesBefore = vertices;
                foreach (var box in track.Boxes.Values)
                {
                    boxes++;
                    Assert.True(box.Pool.Count > 2, trackName + " box 0x" + box.BoxOffset.ToString("x") + " pool");
                    vertices += box.Pool.Count;
                    foreach (var panel in box.Panels)
                    {
                        panels++;
                        if (panel.HasWideEntries) { wide++; continue; }
                        foreach (int index in panel.Indices)
                        {
                            Assert.InRange(index, 0, box.Pool.Count - 1);
                            indices++;
                        }
                    }
                }

                // the summary properties agree with the walk of the boxes themselves
                Assert.Equal(panels - panelsBefore, track.PanelCount);
                Assert.Equal(vertices - verticesBefore, track.VertexCount);
                geometryPanels += track.PanelCount;
                geometryVertices += track.VertexCount;
            }

            // the shipped archive's own totals: 814 boxes reached over the ten tracks, 8 850 panels, of
            // which 4 812 carry six-byte entries; 17 931 two-byte vertex indices, all in range
            Assert.Equal(814, boxes);
            Assert.Equal(8850, panels);
            Assert.Equal(4812, wide);
            Assert.Equal(17931, indices);
            Assert.Equal(10992, vertices);
            Assert.Equal(panels, geometryPanels);
            Assert.Equal(vertices, geometryVertices);
        }

        [Fact]
        public void ABrokenGeometryIsRejectedByName()
        {
            string path = TestContent.Archive();
            if (TestContent.Skipped(path)) return;

            var graph = TrackSlotGraph.Parse(TestContent.ReadEntry(path, "NORWAY", ".TRD")).Value;
            byte[] trc = TestContent.ReadEntry(path, "NORWAY", ".TRC");
            var offsets = CollectBoxes(graph);
            Assert.True(TrackGeometry.Parse(trc, offsets, "good").Ok);

            var truncated = new byte[trc.Length - 1];
            Array.Copy(trc, truncated, truncated.Length);
            var cut = TrackGeometry.Parse(truncated, offsets, "short.trc");
            Assert.False(cut.Ok);
            Assert.Equal(ContentError.SizeMismatch, cut.Problem.Code);

            var outside = TrackGeometry.Parse(trc, new[] { 0xFFFF }, "outside.trc");
            Assert.False(outside.Ok);
            Assert.Equal(ContentError.BoxOutOfRange, outside.Problem.Code);

            // a panel whose pool is too small for its indices is a named failure, not a clamped read
            var smallPool = (byte[])trc.Clone();
            int poolAt = 0x50E4;
            // the pool of box 0x50ca cut to two vertices: the panels index 5..10 into it
            smallPool[poolAt] = 0x02; smallPool[poolAt + 1] = 0x00;
            var broken = TrackGeometry.Parse(smallPool, offsets, "smallpool.trc");
            Assert.False(broken.Ok);
            Assert.Equal(ContentError.ValueOutOfRange, broken.Problem.Code);
        }

        /// <summary>
        /// The .TRD group table (docs/formats/track.md, "the group table"): the count lives at
        /// `word[+0x02]`, the records carry their own sizes, and they tile the pool exactly.  The count
        /// and the starts are what tie the .TRD to the .TRK: one group per scenery leaf, and every leaf's
        /// entry offset is a group start.
        /// </summary>
        [Fact]
        public void TheGroupTableTilesThePoolAndMatchesEverySceneryLeaf()
        {
            string path = TestContent.Archive();
            if (TestContent.Skipped(path)) return;

            int groups = 0, slots = 0;
            foreach (string trackName in ContentRequirements.TrackNames)
            {
                var table = TrackGroupTable.Parse(TestContent.ReadEntry(path, trackName, ".TRD"), trackName + ".TRD");
                Assert.True(table.Ok, trackName + ".TRD groups: " + table.Problem);

                var tree = TrackTree.Parse(TestContent.ReadEntry(path, trackName, ".TRK"), trackName + ".TRK");
                Assert.True(tree.Ok, trackName + ".TRK: " + tree.Problem);

                var leaves = tree.Value.Nodes.Where(n => n.IsLeaf).Select(n => n.Entry).OrderBy(v => v).ToList();
                var starts = table.Value.Groups.Select(g => g.Offset).OrderBy(v => v).ToList();
                Assert.Equal(leaves.Count, table.Value.Groups.Count);
                Assert.Equal(starts, leaves);

                groups += table.Value.Groups.Count;
                slots += table.Value.SlotRecordCount;
            }

            Assert.Equal(330, groups);
            Assert.Equal(1206, slots);
        }
        /// <summary>
        /// The .TRC's box table is variable-size and the word at +0x06 points at its count
        /// (docs/formats/trc-geometry.md).  The records have to tile `[count + 2, pool end)` exactly on
        /// all ten tracks - 1 211 boxes - and HAWAII is the one whose count does not sit at 0x0A.
        /// </summary>
        [Fact]
        public void TheBoxTableTilesTheBoxPoolOnEveryTrack()
        {
            string path = TestContent.Archive();
            if (TestContent.Skipped(path)) return;

            int boxes = 0;
            foreach (string trackName in ContentRequirements.TrackNames)
            {
                byte[] trc = TestContent.ReadEntry(path, trackName, ".TRC");
                int countAt = trc[0x06] | (trc[0x07] << 8);
                int poolEnd = trc[0x08] | (trc[0x09] << 8);
                int count = trc[countAt] | (trc[countAt + 1] << 8);
                Assert.Equal(countAt == 0x0A ? 0x0A : 0x2EEA, countAt);

                int at = countAt + 2;
                for (int i = 0; i < count; i++)
                {
                    int size = trc[at] | (trc[at + 1] << 8);
                    Assert.InRange(size, 0x14, poolEnd - at);
                    at += size;
                }
                Assert.Equal(poolEnd, at);
                boxes += count;
            }
            Assert.Equal(1211, boxes);
        }
        /// <summary>Every box offset a slot can reach, in graph order (the box pool is not a flat array).</summary>
        static List<int> CollectBoxes(TrackSlotGraph graph)
        {
            var offsets = new List<int>();
            var seenBoxes = new HashSet<int>();
            var seenSlots = new HashSet<int>();
            var pending = new Queue<int>();
            pending.Enqueue(graph.First);
            while (pending.Count > 0)
            {
                int at = pending.Dequeue();
                if (!seenSlots.Add(at)) continue;
                TrackSlot slot;
                if (!graph.TryGet(at, out slot)) continue;
                int box = slot.BoxOffset;
                if (box != 0 && seenBoxes.Add(box)) offsets.Add(box);
                for (int k = 0; k < 3; k++)
                {
                    int next = slot.Neighbour(k);
                    if (next != 0 && !seenSlots.Contains(next)) pending.Enqueue(next);
                }            }
            offsets.Sort();
            return offsets;
        }

        [Fact]
        public void EveryTrackParsesAndCrossChecks()
        {            string path = TestContent.Archive();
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
        {            string path = TestContent.Archive();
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
