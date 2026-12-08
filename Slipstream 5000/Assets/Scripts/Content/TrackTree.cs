// The .TRK: the track's scenery tree.  See docs/formats/trk.md.
//
// The file is the tree the renderer culls with, not a mesh:
//
//   +0x00 u16  size (== the entry size)
//   +0x02 u16  0x2B on all ten tracks (not decoded)
//   +0x04 u16  0xFFFF on all ten tracks - read as a non-zero gate before the .TRD placement pass
//   +0x06 u16  0, +0x08 u16 0, +0x0A u16 0
//   +0x0C u16  offset of the box table: u16 count + count x 24-byte records
//   +0x0E u16  offset of the vertex table: u16 count + count x 8-byte records
//   +0x10 u16  0xFFFF on all ten tracks (not decoded)
//   +0x12 i16 x, +0x14 i16 y, +0x16 i16 z   the track's facing: a unit vector in 1/16384
//   +0x18      10 x 12-byte 16.16 positions: the starting grid, two staggered rows of five
//   +0x90      32 bytes, not decoded
//   +0xB0      2 x 12-byte 16.16 positions: the start-line segment (the second is grid slot 0)
//
//   box record, 24 bytes: i16 kind (-1 = leaf), u16 child A, u16 child B, u16 entry,
//                         8 x u16 corner (vertex-record offsets)        (0 = none for a child)
//   vertex record, 8 bytes: u16 lattice x, y, z, then two runtime bytes
//
// Proved from the code, not from a plausible hexdump:
//   FUN_000375c1 walks the table at +0x0E as `u16 count` + `count` 8-byte records and clears the
//   byte at +0x06 of each (once per frame); FUN_000375e3 then walks the table at +0x0C and
//   FUN_00037601 tests a node's 8 corners through +0x08 and recurses into +0x02/+0x04, treating
//   kind -1 as the leaf; FUN_00037712 resolves a vertex through a table at [0x33DB4] (12-byte
//   entries, one axis per lookup) plus the offset [0x33D98..0xA0] - so the three words are lattice
//   indices, not coordinates.  FUN_000593a6 reads the grid through FUN_00034c4c with the word LUT
//   at 0x556D4 (0,5,1,6,2,7,3,8,4,9 - a permutation of 0..9) and FUN_00034c95 reads the facing.
using System;
using System.Collections.Generic;

namespace Slipstream.Content
{
    /// <summary>One node of the scenery tree: a leaf draws its entry, a branch splits.</summary>
    public sealed class TrackTreeNode
    {
        public TrackTreeNode(int offset, int kind, int firstChild, int secondChild, int entry,
                             IReadOnlyList<int> corners)
        {
            Offset = offset;
            Kind = kind;
            FirstChild = firstChild;
            SecondChild = secondChild;
            Entry = entry;
            Corners = corners;
        }

        /// <summary>The record's offset in the .TRK entry.</summary>
        public int Offset { get; }

        /// <summary>The word at +0x00: -1 marks a leaf, anything else a branch.</summary>
        public int Kind { get; }

        public bool IsLeaf => Kind == -1;

        /// <summary>The two child record offsets (+0x02, +0x04); 0 = none.</summary>
        public int FirstChild { get; }
        public int SecondChild { get; }

        /// <summary>The word at +0x06 - what a leaf draws; the draw code adds it to [0x33D40].</summary>
        public int Entry { get; }

        /// <summary>The 8 corner vertex-record offsets (+0x08..+0x17), 0 = none.</summary>
        public IReadOnlyList<int> Corners { get; }

        public override string ToString() =>
            "node@0x" + Offset.ToString("x") + (IsLeaf ? " leaf -> 0x" + Entry.ToString("x") : " branch");
    }

    /// <summary>
    /// A vertex record: three lattice indices, resolved to a world position by the renderer's own
    /// 12-byte coordinate table, plus the two bytes the game uses as per-frame scratch.
    /// </summary>
    public readonly struct TrackVertex
    {
        public TrackVertex(int offset, int latticeX, int latticeY, int latticeZ, byte flags, byte resolved)
        {
            Offset = offset;
            LatticeX = latticeX;
            LatticeY = latticeY;
            LatticeZ = latticeZ;
            Flags = flags;
            Resolved = resolved;
        }

        /// <summary>The record's offset in the .TRK entry.</summary>
        public int Offset { get; }
        /// <summary>Offsets into the renderer's 12-byte coordinate table, one per axis (see the header).</summary>
        public int LatticeX { get; }
        public int LatticeY { get; }
        public int LatticeZ { get; }
        /// <summary>The byte at +0x06: 0 at the start of a frame, 0xFF once the corner was tested.</summary>
        public byte Flags { get; }
        /// <summary>The byte at +0x07: the result the visibility test stored for this corner.</summary>
        public byte Resolved { get; }

        public override string ToString() =>
            "vertex@0x" + Offset.ToString("x") + " [" + LatticeX + ", " + LatticeY + ", " + LatticeZ + "]";
    }

    /// <summary>The .TRK entry: the header, the starting grid and the scenery tree.</summary>
    public sealed class TrackTree
    {
        /// <summary>Every shipped .TRK puts its box table at this offset.</summary>
        public const int HeaderBytes = 0x13C;

        public const int BoxRecordBytes = 24;
        public const int VertexRecordBytes = 8;
        public const int GridSlots = 10;
        public const int GridRecordBytes = 12;
        public const int PositionRecordBytes = 12;

        /// <summary>The facing vector's unit: 0x4000 = 1.0, the same 1/16384 the .TRC normals use.</summary>
        public const int DirectionUnit = 16384;

        TrackTree(int size, int unknown02, int unknown04, int unknown06, int unknown08, int unknown0A,
                  int boxTable, int vertexTable, int unknown10, TrackVector3 facing,
                  IReadOnlyList<TrackVector3> grid, byte[] unknownMid, IReadOnlyList<TrackVector3> startLine,
                  IReadOnlyList<TrackTreeNode> nodes, IReadOnlyList<TrackVertex> vertices)
        {
            Size = size;
            Unknown02 = unknown02;
            Unknown04 = unknown04;
            Unknown06 = unknown06;
            Unknown08 = unknown08;
            Unknown0A = unknown0A;
            BoxTableOffset = boxTable;
            VertexTableOffset = vertexTable;
            Unknown10 = unknown10;
            Facing = facing;
            Grid = grid;
            UnknownMid = unknownMid;
            StartLine = startLine;
            Nodes = nodes;
            Vertices = vertices;
        }

        /// <summary>The header's size word; equals the entry's length.</summary>
        public int Size { get; }

        /// <summary>The words at +0x02, +0x04, +0x06, +0x08, +0x0A and +0x10, kept verbatim (not decoded).</summary>
        public int Unknown02 { get; }
        public int Unknown04 { get; }
        public int Unknown06 { get; }
        public int Unknown08 { get; }
        public int Unknown0A { get; }
        public int Unknown10 { get; }

        /// <summary>The offset of the box table's count word (+0x0C); the records follow it.</summary>
        public int BoxTableOffset { get; }
        /// <summary>The offset of the vertex table's count word (+0x0E); the records follow it.</summary>
        public int VertexTableOffset { get; }

        /// <summary>The track's facing direction (+0x12, +0x14, +0x16): unit length in 1/16384.</summary>
        public TrackVector3 Facing { get; }

        /// <summary>The ten starting positions (+0x18), 16.16: racer i starts on grid slot GridOrder[i].</summary>
        public IReadOnlyList<TrackVector3> Grid { get; }

        /// <summary>The 32 bytes at +0x90..+0xAF, kept verbatim (not decoded).</summary>
        public byte[] UnknownMid { get; }

        /// <summary>
        /// The two positions at +0xB0, 16.16: the start-line segment.  On all ten tracks the second is
        /// exactly grid slot 0 and the first is 0.298 world units before it.
        /// </summary>
        public IReadOnlyList<TrackVector3> StartLine { get; }

        /// <summary>Every node, in file order.</summary>
        public IReadOnlyList<TrackTreeNode> Nodes { get; }

        /// <summary>Every vertex record, in file order.</summary>
        public IReadOnlyList<TrackVertex> Vertices { get; }

        /// <summary>The first node's offset - the tree is rooted at the first record of the table.</summary>
        public int RootOffset => Nodes.Count == 0 ? 0 : Nodes[0].Offset;

        public TrackTreeNode NodeAt(int offset)
        {
            if (Nodes.Count == 0) return null;
            int index = (offset - (BoxTableOffset + 2)) / BoxRecordBytes;
            if (index < 0 || index >= Nodes.Count || Nodes[index].Offset != offset) return null;
            return Nodes[index];
        }

        public TrackVertex? VertexAt(int offset)
        {
            int index = (offset - (VertexTableOffset + 2)) / VertexRecordBytes;
            if (index < 0 || index >= Vertices.Count || Vertices[index].Offset != offset) return null;
            return Vertices[index];
        }

        /// <summary>
        /// The corner positions of a leaf as lattice triples, in the order the corners point at them -
        /// the same 2 x 2 x 2 box the fit test needs, without needing the renderer's coordinate table.
        /// </summary>
        public IReadOnlyList<TrackVertex> CornersOf(TrackTreeNode node)
        {
            var corners = new List<TrackVertex>(8);
            foreach (int offset in node.Corners)
            {
                TrackVertex? vertex = VertexAt(offset);
                if (vertex.HasValue) corners.Add(vertex.Value);
            }
            return corners;
        }

        /// <summary>
        /// Parses a .TRK entry.  The two tables have to tile the entry exactly, every child and every
        /// corner has to name a record, and the tree has to reach every box record once - the same
        /// invariants the game's own walkers rely on.
        /// </summary>
        public static ContentResult<TrackTree> Parse(byte[] bytes, string label = "track scenery")
        {
            if (bytes == null)
                return ContentResult<TrackTree>.Fail(ContentError.TooShort, "no bytes", label);
            if (bytes.Length < HeaderBytes)
                return ContentResult<TrackTree>.Fail(ContentError.TooShort,
                    "a .TRK header is " + HeaderBytes + " bytes; this entry is " + bytes.Length, label);

            int size = U16(bytes, 0x00);
            if (size != bytes.Length)
                return ContentResult<TrackTree>.Fail(ContentError.SizeMismatch,
                    "the header says " + size + " bytes; the entry is " + bytes.Length, label);

            int boxTable = U16(bytes, 0x0C);
            int vertexTable = U16(bytes, 0x0E);
            if (boxTable < 0x18 || boxTable + 2 > bytes.Length)
                return ContentResult<TrackTree>.Fail(ContentError.BadHeader,
                    "the box table offset 0x" + boxTable.ToString("x") + " is outside the entry", label);
            if (vertexTable < 0x18 || vertexTable + 2 > bytes.Length)
                return ContentResult<TrackTree>.Fail(ContentError.BadHeader,
                    "the vertex table offset 0x" + vertexTable.ToString("x") + " is outside the entry", label);

            int boxCount = U16(bytes, boxTable);
            int vertexCount = U16(bytes, vertexTable);
            int boxData = boxTable + 2;
            int vertexData = vertexTable + 2;
            if (boxCount == 0 || boxData + boxCount * BoxRecordBytes > bytes.Length)
                return ContentResult<TrackTree>.Fail(ContentError.SizeMismatch,
                    "a box table of " + boxCount + " records does not fit at 0x" + boxTable.ToString("x"), label);
            if (vertexCount == 0 || vertexData + vertexCount * VertexRecordBytes > bytes.Length)
                return ContentResult<TrackTree>.Fail(ContentError.SizeMismatch,
                    "a vertex table of " + vertexCount + " records does not fit at 0x" +
                    vertexTable.ToString("x"), label);
            if (vertexTable != boxData + boxCount * BoxRecordBytes)
                return ContentResult<TrackTree>.Fail(ContentError.SizeMismatch,
                    "the vertex table at 0x" + vertexTable.ToString("x") + " does not follow the box table, " +
                    "which ends at 0x" + (boxData + boxCount * BoxRecordBytes).ToString("x"), label);

            var nodes = new TrackTreeNode[boxCount];
            for (int i = 0; i < boxCount; i++)
            {
                int at = boxData + i * BoxRecordBytes;
                var corners = new int[8];
                for (int c = 0; c < 8; c++)
                {
                    int offset = U16(bytes, at + 0x08 + c * 2);
                    if (offset != 0 && !IsVertexRecord(offset, vertexData, vertexCount))
                        return ContentResult<TrackTree>.Fail(ContentError.BoxOutOfRange,
                            "box 0x" + at.ToString("x") + " names a corner at 0x" + offset.ToString("x") +
                            ", which is not a vertex record", label);
                    corners[c] = offset;
                }
                nodes[i] = new TrackTreeNode(at, I16(bytes, at), U16(bytes, at + 0x02), U16(bytes, at + 0x04),
                                             U16(bytes, at + 0x06), corners);
            }

            var vertices = new TrackVertex[vertexCount];
            for (int i = 0; i < vertexCount; i++)
            {
                int at = vertexData + i * VertexRecordBytes;
                vertices[i] = new TrackVertex(at, U16(bytes, at), U16(bytes, at + 2), U16(bytes, at + 4),
                                              bytes[at + 6], bytes[at + 7]);
            }

            var problem = Walk(nodes, boxData, label);
            if (problem != null) return ContentResult<TrackTree>.Fail(problem);

            var grid = new TrackVector3[GridSlots];
            for (int i = 0; i < GridSlots; i++)
                grid[i] = Position(bytes, 0x18 + i * GridRecordBytes);

            var startLine = new TrackVector3[2];
            startLine[0] = Position(bytes, 0xB0);
            startLine[1] = Position(bytes, 0xB0 + PositionRecordBytes);

            var unknownMid = new byte[0x20];
            Array.Copy(bytes, 0x90, unknownMid, 0, unknownMid.Length);

            var facing = new TrackVector3(I16(bytes, 0x12), I16(bytes, 0x14), I16(bytes, 0x16));

            return ContentResult<TrackTree>.Success(new TrackTree(
                size, U16(bytes, 0x02), U16(bytes, 0x04), U16(bytes, 0x06), U16(bytes, 0x08), U16(bytes, 0x0A),
                boxTable, vertexTable, U16(bytes, 0x10), facing, grid, unknownMid, startLine, nodes, vertices));
        }

        /// <summary>
        /// The tree the renderer sees: from the first record, every child must be a record offset, and
        /// every record must be reached exactly once (a shared or unreachable box would make the
        /// visibility test draw a piece twice or never).
        /// </summary>
        static ContentProblem Walk(TrackTreeNode[] nodes, int boxData, string label)
        {
            var seen = new bool[nodes.Length];
            var pending = new Stack<int>();
            pending.Push(boxData);
            int visited = 0;
            while (pending.Count > 0)
            {
                int at = pending.Pop();
                int index = (at - boxData) / BoxRecordBytes;
                if (index < 0 || index >= nodes.Length || nodes[index].Offset != at)
                    return new ContentProblem(ContentError.BoxOutOfRange,
                        "a child points at 0x" + at.ToString("x") + ", which is not a box record", label);
                if (seen[index])
                    return new ContentProblem(ContentError.BoxOutOfRange,
                        "box 0x" + at.ToString("x") + " is reached twice", label);
                seen[index] = true;
                visited++;
                TrackTreeNode node = nodes[index];
                if (node.IsLeaf) continue;
                if (node.FirstChild != 0) pending.Push(node.FirstChild);
                if (node.SecondChild != 0) pending.Push(node.SecondChild);
            }

            if (visited != nodes.Length)
                for (int i = 0; i < nodes.Length; i++)
                    if (!seen[i])
                        return new ContentProblem(ContentError.BoxOutOfRange,
                            "box 0x" + nodes[i].Offset.ToString("x") + " is in no branch - the tree does not " +
                            "reach it", label);
            return null;
        }

        static bool IsVertexRecord(int offset, int vertexData, int count) =>
            offset >= vertexData && (offset - vertexData) % VertexRecordBytes == 0 &&
            offset < vertexData + count * VertexRecordBytes;

        static TrackVector3 Position(byte[] bytes, int at) =>
            new TrackVector3(I32(bytes, at), I32(bytes, at + 4), I32(bytes, at + 8));

        static int U16(byte[] b, int o) => b[o] | (b[o + 1] << 8);
        static int I16(byte[] b, int o) => (short)(b[o] | (b[o + 1] << 8));
        static int I32(byte[] b, int o) => b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24);
    }
}
