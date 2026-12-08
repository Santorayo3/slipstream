using System;
using System.Collections.Generic;
using System.Linq;
using Slipstream.Content;
using Xunit;

namespace ContentTests
{
    /// <summary>
    /// The .TRK scenery tree (docs/formats/trk.md).  What is pinned here is what the running game's
    /// own walkers assume: the two tables tile the entry, every child and corner names a record, the
    /// tree reaches every record exactly once, every node is a 2 x 2 x 2 lattice box, and the facing
    /// vector is a unit vector in the 1/16384 the .TRC normals use.
    /// </summary>
    public class TrackTreeTests
    {
        static TrackTree Entry(string track)
        {
            string path = TestContent.Archive();
            Assert.False(TestContent.Skipped(path), "the archive is missing");
            var parsed = TrackTree.Parse(TestContent.ReadEntry(path, track, ".TRK"), track + ".TRK");
            Assert.True(parsed.Ok, parsed.Problem?.ToString());
            return parsed.Value;
        }

        static string Lattice(TrackVertex v) => v.LatticeX + ":" + v.LatticeY + ":" + v.LatticeZ;

        [Fact]
        public void TheTwoTablesTileTheEntry()
        {
            foreach (string track in ContentRequirements.TrackNames)
            {
                TrackTree tree = Entry(track);

                // 0x13C header, then the box table, then the vertex table, then EOF - exactly
                Assert.Equal(TrackTree.HeaderBytes, tree.BoxTableOffset);
                Assert.Equal(tree.BoxTableOffset + 2 + tree.Nodes.Count * TrackTree.BoxRecordBytes,
                             tree.VertexTableOffset);
                Assert.Equal(tree.VertexTableOffset + 2 + tree.Vertices.Count * TrackTree.VertexRecordBytes,
                             tree.Size);
            }
        }

        [Fact]
        public void EveryNodeIsA2x2x2LatticeBoxAndTheTreeReachesEveryRecordOnce()
        {
            int leaves = 0, branches = 0;
            foreach (string track in ContentRequirements.TrackNames)
            {
                TrackTree tree = Entry(track);

                foreach (var node in tree.Nodes)
                {
                    if (node.IsLeaf) leaves++; else branches++;

                    // Parse proved the walk reaches this record exactly once; the corners are the
                    // eight combinations of two lattice values per axis
                    var corners = tree.CornersOf(node);
                    Assert.Equal(8, corners.Count);
                    Assert.Equal(2, corners.Select(c => c.LatticeX).Distinct().Count());
                    Assert.Equal(2, corners.Select(c => c.LatticeY).Distinct().Count());
                    Assert.Equal(2, corners.Select(c => c.LatticeZ).Distinct().Count());
                    Assert.Equal(8, corners.Select(Lattice).Distinct().Count());
                }

                // a full binary tree: one more leaf than branch
                Assert.Equal(tree.Nodes.Count(n => !n.IsLeaf) + 1, tree.Nodes.Count(n => n.IsLeaf));
            }

            Assert.Equal(330, leaves);
            Assert.Equal(320, branches);
            Assert.Equal(650, leaves + branches);
        }

        [Fact]
        public void TheFacingVectorIsAUnitVector()
        {
            foreach (string track in ContentRequirements.TrackNames)
            {
                TrackTree tree = Entry(track);
                double length = Math.Sqrt((double)tree.Facing.RawX * tree.Facing.RawX +
                                          (double)tree.Facing.RawY * tree.Facing.RawY +
                                          (double)tree.Facing.RawZ * tree.Facing.RawZ);
                Assert.InRange(length, TrackTree.DirectionUnit - 1.0, TrackTree.DirectionUnit + 1.0);
            }
        }

        [Fact]
        public void TheGridIsTwoStaggeredRowsOfFiveAtOneHeight()
        {
            foreach (string track in ContentRequirements.TrackNames)
            {
                TrackTree tree = Entry(track);
                Assert.Equal(TrackTree.GridSlots, tree.Grid.Count);

                // the ten grid slots are two rows of five, all at the same height, no slot twice
                Assert.Single(tree.Grid.Select(p => p.RawY).Distinct());
                var rows = new[]
                {
                    tree.Grid.Take(5).Select(p => p.RawX + ":" + p.RawZ).ToList(),
                    tree.Grid.Skip(5).Select(p => p.RawX + ":" + p.RawZ).ToList(),
                };
                Assert.Equal(5, rows[0].Distinct().Count());
                Assert.Equal(5, rows[1].Distinct().Count());
                Assert.Empty(rows[0].Intersect(rows[1]));

                // the start-line pair ends on grid slot 0 and starts 0.298 world units before it
                Assert.Equal(tree.Grid[0].RawX, tree.StartLine[1].RawX);
                Assert.Equal(tree.Grid[0].RawY, tree.StartLine[1].RawY);
                Assert.Equal(tree.Grid[0].RawZ, tree.StartLine[1].RawZ);
                double gap = Math.Sqrt(Math.Pow(tree.StartLine[0].X - tree.StartLine[1].X, 2) +
                                       Math.Pow(tree.StartLine[0].Y - tree.StartLine[1].Y, 2) +
                                       Math.Pow(tree.StartLine[0].Z - tree.StartLine[1].Z, 2));
                Assert.InRange(gap, 0.29, 0.31);
            }
        }

        /// <summary>
        /// NORWAY's own numbers, so the reader is held to a named case as well as to the ten-track
        /// sweep: the box table at 0x13C, 35 nodes of which 18 are leaves, the vertex table at 0x486
        /// with 58 records, the root's eight corners on the first eight vertex records, and the grid
        /// the game reports.
        /// </summary>
        [Fact]
        public void NorwayDecodesToTheRecordedShape()
        {
            TrackTree tree = Entry("NORWAY");

            Assert.Equal(0x658, tree.Size);
            Assert.Equal(0x13C, tree.BoxTableOffset);
            Assert.Equal(0x486, tree.VertexTableOffset);
            Assert.Equal(35, tree.Nodes.Count);
            Assert.Equal(58, tree.Vertices.Count);
            Assert.Equal(18, tree.Nodes.Count(n => n.IsLeaf));

            var root = tree.NodeAt(tree.RootOffset);
            Assert.NotNull(root);
            Assert.Equal(0x13E, root.Offset);
            Assert.False(root.IsLeaf);
            Assert.Equal(0x2BE, root.FirstChild);
            Assert.Equal(0x156, root.SecondChild);
            Assert.Equal(new[] { 0x488, 0x490, 0x498, 0x4A0, 0x4A8, 0x4B0, 0x4B8, 0x4C0 }, root.Corners);

            Assert.Equal(new[] { "12:156:264", "12:156:324", "60:156:324", "60:156:264",
                                 "12:168:264", "12:168:324", "60:168:324", "60:168:264" },
                         tree.CornersOf(root).Select(Lattice));

            // the leaf 0x019E and the entry it draws
            var leaf = tree.NodeAt(0x019E);
            Assert.NotNull(leaf);
            Assert.True(leaf.IsLeaf);
            Assert.Equal(0x1E80, leaf.Entry);

            // the grid's first slot and the facing the game reports for NORWAY
            Assert.Equal(37.092f, tree.Grid[0].X, 3);
            Assert.Equal(2.929f, tree.Grid[0].Y, 3);
            Assert.Equal(76.401f, tree.Grid[0].Z, 3);
            Assert.Equal(-15544, tree.Facing.RawX);
            Assert.Equal(16, tree.Facing.RawY);
            Assert.Equal(5178, tree.Facing.RawZ);
        }

        [Fact]
        public void ABrokenTreeIsRejectedByName()
        {
            string path = TestContent.Archive();
            if (TestContent.Skipped(path)) return;
            byte[] trk = TestContent.ReadEntry(path, "NORWAY", ".TRK");
            Assert.True(TrackTree.Parse(trk, "good").Ok);

            var truncated = new byte[trk.Length - 1];
            Array.Copy(trk, truncated, truncated.Length);
            var cut = TrackTree.Parse(truncated, "short.trk");
            Assert.False(cut.Ok);
            Assert.Equal(ContentError.SizeMismatch, cut.Problem.Code);

            // a corner that does not name a vertex record
            var offCorner = (byte[])trk.Clone();
            offCorner[0x13E + 0x08] = 0xFF;
            offCorner[0x13E + 0x09] = 0x00;
            var corner = TrackTree.Parse(offCorner, "corner.trk");
            Assert.False(corner.Ok);
            Assert.Equal(ContentError.BoxOutOfRange, corner.Problem.Code);

            // a second child that points at the first's record: the tree would draw it twice
            var twice = (byte[])trk.Clone();
            twice[0x13E + 0x04] = twice[0x13E + 0x02];
            twice[0x13E + 0x05] = twice[0x13E + 0x03];
            var shared = TrackTree.Parse(twice, "twice.trk");
            Assert.False(shared.Ok);
            Assert.Equal(ContentError.BoxOutOfRange, shared.Problem.Code);
        }
    }
}
