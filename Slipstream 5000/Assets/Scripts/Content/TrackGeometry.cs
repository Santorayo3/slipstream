// The .TRC geometry: the boxes' vertex pools and the panel lists that draw them.
// See docs/formats/trc-geometry.md and docs/formats/track.md, "the box table and the geometry".
//
// The .TRC is one blob; boxes are indexed from the slots (`slot+0x02` is a box offset, relative to
// the blob) and a box names two more structures:
//
//   box+0x02 -> a vertex pool:   u16 count, then count x { i16 x, y, z }      (1/1024 world units)
//   box+0x04 -> a panel list:    u16 count, then count panels
//   panel:                       u16 kind (bit 15 = 6-byte entries, low 15 = count)
//                                i16 normal x, y, z                          (1/16384)
//                                u8 flags, u8 unknown09, u16 unknown0A
//                                count entries of 2 or 6 bytes
//
// Proved, not assumed: `FUN_00038867` reads a vertex out of `word[ptr+2] + [0x33D44]` as
// `u16 count` + 6-byte `i16 x,y,z` shifted left six (so a value is 1/1024 of a world unit), and the
// culling walker `FUN_0003c324` passes the *box* as that pointer - so box+0x02 is the pool, not a
// sibling link (the earlier "next box" reading is refuted: the values are vertex pools, and every
// 2-byte panel entry indexes into the pool they name - 0 out of range on all ten tracks).
//
// A 2-byte entry is a vertex index into the box's pool (0 out of range across the ten tracks).  A
// 6-byte entry is **not** an index (measured: 568 of 600 out of range on NORWAY) and its three words
// stay in the 1/16384 range, so it is kept verbatim and marked as not decoded.
using System;
using System.Collections.Generic;

namespace Slipstream.Content
{
    /// <summary>A point in the file's units (1/1024 of a world unit).</summary>
    public readonly struct TrackPoint
    {
        public TrackPoint(int x, int y, int z) { X = x; Y = y; Z = z; }
        public int X { get; }
        public int Y { get; }
        public int Z { get; }
        public float WorldX => X / 1024f;
        public float WorldY => Y / 1024f;
        public float WorldZ => Z / 1024f;
        public override string ToString() => "(" + WorldX.ToString("0.###") + ", " + WorldY.ToString("0.###") +
                                             ", " + WorldZ.ToString("0.###") + ")";
    }

    /// <summary>One panel: a polygon the track renderer draws, with its normal and its entries.</summary>
    public sealed class TrackPanel
    {
        public TrackPanel(int offset, int kind, int normalX, int normalY, int normalZ, byte flags, byte unknown09,
                          int unknown0A, IReadOnlyList<int> indices, byte[] entries)
        {
            Offset = offset;
            Kind = kind;
            NormalX = normalX;
            NormalY = normalY;
            NormalZ = normalZ;
            Flags = flags;
            Unknown09 = unknown09;
            Unknown0A = unknown0A;
            Indices = indices;
            Entries = entries;
        }

        /// <summary>The panel's offset in the .TRC blob (what a slot's neighbour mesh offset names).</summary>
        public int Offset { get; }

        /// <summary>The raw kind word: bit 15 = 6-byte entries, the low 15 bits the entry count.</summary>
        public int Kind { get; }

        /// <summary>True when the entries are 6 bytes each (their meaning is not decoded).</summary>
        public bool HasWideEntries => (Kind & 0x8000) != 0;

        public int EntryCount => Kind & 0x7FFF;

        /// <summary>The face normal in 1/16384 units (a unit vector: 0x4000 = 1.0).</summary>
        public int NormalX { get; }
        public int NormalY { get; }
        public int NormalZ { get; }

        /// <summary>The flag byte at +0x08; bits 0,1,2,3,5,6,7 are all used in the shipped tracks.</summary>
        public byte Flags { get; }

        /// <summary>The byte at +0x09: kept verbatim (0..7 and 0x80..0x93 occur).</summary>
        public byte Unknown09 { get; }

        /// <summary>The word at +0x0A: kept verbatim (a "texture name index" is refuted - CHICAGO uses 45..59 with 32 names).</summary>
        public int Unknown0A { get; }

        /// <summary>The entry bytes, verbatim (2 or 6 per entry).</summary>
        public byte[] Entries { get; }

        /// <summary>The vertex indices of a 2-byte-entry panel, into the box's pool; empty for a wide panel.</summary>
        public IReadOnlyList<int> Indices { get; }

        /// <summary>The panel's own size in the file.</summary>
        public int Bytes => 0x0C + EntryCount * (HasWideEntries ? 6 : 2);

        public override string ToString() =>
            "panel@0x" + Offset.ToString("x") + " n=" + EntryCount + (HasWideEntries ? " (wide)" : "") +
            " flags=0x" + Flags.ToString("x2");
    }

    /// <summary>A box's vertex pool: the `u16 count` and the 6-byte positions that follow it.</summary>
    public sealed class TrackVertexPool
    {
        public TrackVertexPool(int offset, IReadOnlyList<TrackPoint> vertices)
        {
            Offset = offset;
            Vertices = vertices;
        }

        /// <summary>The pool's offset in the .TRC (the value of the box's +0x02 word).</summary>
        public int Offset { get; }
        public IReadOnlyList<TrackPoint> Vertices { get; }
        public int Count => Vertices.Count;
    }

    /// <summary>One box's geometry: its pool and the panels drawn in it.</summary>
    public sealed class TrackBoxGeometry
    {
        public TrackBoxGeometry(int boxOffset, TrackVertexPool pool, IReadOnlyList<TrackPanel> panels)
        {
            BoxOffset = boxOffset;
            Pool = pool;
            Panels = panels;
        }

        public int BoxOffset { get; }
        public TrackVertexPool Pool { get; }
        public IReadOnlyList<TrackPanel> Panels { get; }

        /// <summary>Every vertex index the panel list uses (empty when every panel is wide).</summary>
        public int IndexCount
        {
            get
            {
                int count = 0;
                foreach (var panel in Panels) count += panel.Indices.Count;
                return count;
            }
        }
    }

    /// <summary>The geometry of one track: the header, the box pool, and the texture name table.</summary>
    public sealed class TrackGeometry
    {
        public const int HeaderBytes = 0x0C;

        /// <summary>char[16] + u16 per texture name, after the box pool's end word.</summary>
        public const int NameRecordBytes = 18;

        TrackGeometry(int size, int format, int boxPoolEnd, int headerWords,
                      IReadOnlyDictionary<int, TrackBoxGeometry> boxes, IReadOnlyList<string> names)
        {
            Size = size;
            Format = format;
            BoxPoolEnd = boxPoolEnd;
            Unknown0A = headerWords;
            Boxes = boxes;
            Names = names;
        }

        public int Size { get; }
        public int Format { get; }
        public int BoxPoolEnd { get; }

        /// <summary>The header word at +0x0A, still not decoded (0x54 on NORWAY, 0x52 on CAN, 0x70 on TOKYO).</summary>
        public int Unknown0A { get; }

        /// <summary>Geometry by box offset; a box whose +0x04 is 0 has none.</summary>
        public IReadOnlyDictionary<int, TrackBoxGeometry> Boxes { get; }

        /// <summary>The track's texture/scenery names (DUMMY, ROCK 2 BOTTOM, TRACKWALL1, ...).</summary>
        public IReadOnlyList<string> Names { get; }

        /// <summary>Every panel of every parsed box (8 850 over the ten shipped tracks).</summary>
        public int PanelCount
        {
            get
            {
                int count = 0;
                foreach (var box in Boxes.Values) count += box.Panels.Count;
                return count;
            }
        }

        /// <summary>Every vertex of every parsed box's pool (10 992 over the ten shipped tracks).</summary>
        public int VertexCount
        {
            get
            {
                int count = 0;
                foreach (var box in Boxes.Values) count += box.Pool.Count;
                return count;
            }
        }

        /// <summary>
        /// Parses the geometry of the boxes the caller names - the box pool is not a fixed-stride array
        /// (each box is followed by its own pool and panel lists), so the only way in is the slot graph:
        /// `<see cref="TrackSlotGraph"/>` gives every slot's box offset, and a box is parsed once.
        /// </summary>
        public static ContentResult<TrackGeometry> Parse(byte[] bytes, IReadOnlyList<int> boxOffsets,
                                                         string label = "track geometry")
        {
            if (bytes == null)
                return ContentResult<TrackGeometry>.Fail(ContentError.TooShort, "no bytes", label);
            if (bytes.Length < HeaderBytes)
                return ContentResult<TrackGeometry>.Fail(ContentError.TooShort,
                    "a .TRC header is " + HeaderBytes + " bytes; this entry is " + bytes.Length, label);

            int size = U16(bytes, 0);
            if (size != bytes.Length)
                return ContentResult<TrackGeometry>.Fail(ContentError.SizeMismatch,
                    "the header says " + size + " bytes; the entry is " + bytes.Length, label);

            int format = U16(bytes, 6);
            int poolEnd = U16(bytes, 8);
            if (poolEnd < HeaderBytes || poolEnd > bytes.Length)
                return ContentResult<TrackGeometry>.Fail(ContentError.BadHeader,
                    "the box pool ends at 0x" + poolEnd.ToString("x") + ", outside the entry", label);

            int headerWord = U16(bytes, 0x0A);

            var names = new List<string>();
            var nameTable = ReadNames(bytes, poolEnd, label);
            if (!nameTable.Ok) return ContentResult<TrackGeometry>.Fail(nameTable.Problem);
            names.AddRange(nameTable.Value);

            var boxes = new Dictionary<int, TrackBoxGeometry>();
            if (boxOffsets != null)
            {
                foreach (int box in boxOffsets)
                {
                    if (boxes.ContainsKey(box)) continue;
                    if (box < HeaderBytes || box + 0x14 > poolEnd)
                        return ContentResult<TrackGeometry>.Fail(ContentError.BoxOutOfRange,
                            "a slot names box 0x" + box.ToString("x") + ", outside the box pool", label);

                    int poolOffset = U16(bytes, box + 2);
                    int panelsOffset = U16(bytes, box + 4);
                    if (poolOffset == 0 || poolOffset >= poolEnd) continue;

                    var pool = ReadPool(bytes, poolOffset, poolEnd, label, box);
                    if (!pool.Ok) return ContentResult<TrackGeometry>.Fail(pool.Problem);
                    var panels = panelsOffset == 0
                        ? ContentResult<List<TrackPanel>>.Success(new List<TrackPanel>())
                        : ReadPanels(bytes, panelsOffset, poolEnd, pool.Value.Count, label, box);
                    if (!panels.Ok) return ContentResult<TrackGeometry>.Fail(panels.Problem);

                    boxes[box] = new TrackBoxGeometry(box, pool.Value, panels.Value);
                }
            }

            return ContentResult<TrackGeometry>.Success(
                new TrackGeometry(size, format, poolEnd, headerWord, boxes, names));
        }

        static ContentResult<List<string>> ReadNames(byte[] bytes, int poolEnd, string label)
        {
            if (poolEnd + 2 > bytes.Length)
                return ContentResult<List<string>>.Fail(ContentError.SizeMismatch,
                    "no room for the name table at 0x" + poolEnd.ToString("x"), label);

            int count = U16(bytes, poolEnd);
            if (poolEnd + 2 + count * NameRecordBytes != bytes.Length)
                return ContentResult<List<string>>.Fail(ContentError.SizeMismatch,
                    "the name table says " + count + " names, which needs " +
                    (2 + count * NameRecordBytes) + " bytes, but " + (bytes.Length - poolEnd) +
                    " follow the box pool", label);

            var names = new List<string>(count);
            for (int i = 0; i < count; i++)
            {
                int at = poolEnd + 2 + i * NameRecordBytes;
                names.Add(Ascii(bytes, at, 16));
            }
            return ContentResult<List<string>>.Success(names);
        }

        static ContentResult<TrackVertexPool> ReadPool(byte[] bytes, int offset, int poolEnd, string label, int box)
        {
            if (offset + 2 > poolEnd)
                return ContentResult<TrackVertexPool>.Fail(ContentError.BoxOutOfRange,
                    "box 0x" + box.ToString("x") + " names a vertex pool at 0x" + offset.ToString("x") +
                    ", past the pool end", label);

            int count = U16(bytes, offset);
            if (count == 0 || offset + 2 + count * 6 > poolEnd)
                return ContentResult<TrackVertexPool>.Fail(ContentError.SizeMismatch,
                    "box 0x" + box.ToString("x") + ": a pool of " + count + " vertices does not fit at 0x" +
                    offset.ToString("x"), label);

            var vertices = new TrackPoint[count];
            for (int i = 0; i < count; i++)
            {
                int at = offset + 2 + i * 6;
                vertices[i] = new TrackPoint(I16(bytes, at), I16(bytes, at + 2), I16(bytes, at + 4));
            }
            return ContentResult<TrackVertexPool>.Success(new TrackVertexPool(offset, vertices));
        }

        static ContentResult<List<TrackPanel>> ReadPanels(byte[] bytes, int offset, int poolEnd, int poolCount,
                                                          string label, int box)
        {
            if (offset + 2 > poolEnd)
                return ContentResult<List<TrackPanel>>.Fail(ContentError.BoxOutOfRange,
                    "box 0x" + box.ToString("x") + " names a panel list at 0x" + offset.ToString("x") +
                    ", past the pool end", label);

            int count = U16(bytes, offset);
            var panels = new List<TrackPanel>(count);
            int at = offset + 2;
            for (int i = 0; i < count; i++)
            {
                if (at + 0x0C > poolEnd)
                    return ContentResult<List<TrackPanel>>.Fail(ContentError.SizeMismatch,
                        "box 0x" + box.ToString("x") + ": panel " + i + " starts past the pool end", label);

                int kind = U16(bytes, at);
                int entries = kind & 0x7FFF;
                bool wide = (kind & 0x8000) != 0;
                int entryBytes = entries * (wide ? 6 : 2);
                if (entries == 0 || at + 0x0C + entryBytes > poolEnd)
                    return ContentResult<List<TrackPanel>>.Fail(ContentError.SizeMismatch,
                        "box 0x" + box.ToString("x") + ": panel " + i + " (" + entries + " entries) does not fit",
                        label);

                var raw = new byte[entryBytes];
                Array.Copy(bytes, at + 0x0C, raw, 0, entryBytes);

                List<int> indices;
                if (wide)
                {
                    indices = new List<int>();
                }
                else
                {
                    indices = new List<int>(entries);
                    bool outOfRange = false;
                    for (int e = 0; e < entries; e++)
                    {
                        int index = U16(bytes, at + 0x0C + e * 2);
                        if (index >= poolCount) outOfRange = true;
                        indices.Add(index);
                    }
                    if (outOfRange)
                        return ContentResult<List<TrackPanel>>.Fail(ContentError.ValueOutOfRange,
                            "box 0x" + box.ToString("x") + ": panel " + i + " indexes a vertex outside the pool of " +
                            poolCount, label);
                }

                panels.Add(new TrackPanel(at, kind, I16(bytes, at + 2), I16(bytes, at + 4), I16(bytes, at + 6),
                                          bytes[at + 8], bytes[at + 9], U16(bytes, at + 0x0A), indices, raw));
                at += 0x0C + entryBytes;
            }

            return ContentResult<List<TrackPanel>>.Success(panels);
        }

        static string Ascii(byte[] bytes, int at, int length)
        {
            int end = at;
            while (end < at + length && bytes[end] != 0) end++;
            return System.Text.Encoding.ASCII.GetString(bytes, at, end - at).TrimEnd(' ');
        }

        static int U16(byte[] b, int o) => b[o] | (b[o + 1] << 8);
        static int I16(byte[] b, int o) => (short)(b[o] | (b[o + 1] << 8));
    }
}
