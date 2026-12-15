// The .TRC geometry: the boxes' vertex pools and the panel lists that draw them.
// See docs/formats/trc-geometry.md and docs/formats/track.md, "the box table and the geometry".
//
// The .TRC is one blob; boxes are indexed from the slots (`slot+0x02` is a box offset, relative to
// the blob) and a box names two more structures:
//
//   box+0x02 -> a vertex pool:   u16 count, then count x { i16 x, y, z }      (1/1024 world units)
//   box+0x04 -> a panel list:    u16 count, then count panels
//   box+0x06 -> a second panel list, the same layout: the scenery the slot draw (FUN_00039a6e) walks
//               with FUN_0003872c right after the first list, gated on `flags & 0x15 == 0` instead of
//               `flags & 0x05 == 0`.  NEWYORK's skyline, towers, river and bridge decks are all in it.
//   panel:                       u16 kind (bit 15 = wide/textured, low 15 = corner count)
//                                i16 normal x, y, z                          (1/16384)
//                                u8 flags, u8 unknown09, u16 material index
//                                count corners: 2 bytes each (flat), 6 bytes each (wide)
//
// Proved, not assumed: `FUN_00038867` reads a vertex out of `word[ptr+2] + [0x33D44]` as
// `u16 count` + 6-byte `i16 x,y,z` shifted left six (so a value is 1/1024 of a world unit), and the
// culling walker `FUN_0003c324` passes the *box* as that pointer - so box+0x02 is the pool, not a
// sibling link (the earlier "next box" reading is refuted: the values are vertex pools, and every
// panel entry indexes into the pool they name - 0 out of range on all ten tracks).
//
// The corner payload is two parallel arrays, `count` u16 vertex indices and then `count` (i16 u, i16 v)
// texture coordinates in 1/16384 - not `count` records of (index, u, v).  Read as 6-byte records, 568
// of NORWAY's 600 first words run past the pool; read as two arrays, all 8 850 panels of the ten tracks
// keep every index inside its own pool, every coordinate in [0, 0x4000], and the four-corner panels come
// out as exact UV rectangles (0/0, 1/0, 1/1, 0/1 and their rotations and halves) - see
// docs/formats/trc-geometry.md, "the corner payload".  A flat panel carries no texture coordinates
// because it is shaded with the material's RGB instead.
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

    /// <summary>One texture coordinate in the file's units (1/16384: 0x4000 is the full texture width).</summary>
    public readonly struct TrackTexCoord
    {
        public TrackTexCoord(int u, int v) { U = u; V = v; }
        public int U { get; }
        public int V { get; }
        public float TextureU => U / 16384f;
        public float TextureV => V / 16384f;
        public override string ToString() => "(" + TextureU.ToString("0.###") + ", " + TextureV.ToString("0.###") + ")";
    }

    /// <summary>One panel: a polygon the track renderer draws, with its normal and its corner list.</summary>
    public sealed class TrackPanel
    {
        public TrackPanel(int offset, int kind, int normalX, int normalY, int normalZ, byte flags, byte unknown09,
                          int materialIndex, IReadOnlyList<int> indices, IReadOnlyList<TrackTexCoord> textureCoordinates)
        {
            Offset = offset;
            Kind = kind;
            NormalX = normalX;
            NormalY = normalY;
            NormalZ = normalZ;
            Flags = flags;
            Unknown09 = unknown09;
            MaterialIndex = materialIndex;
            Indices = indices;
            TextureCoordinates = textureCoordinates;
        }

        /// <summary>The panel's offset in the .TRC blob (what a slot's neighbour mesh offset names).</summary>
        public int Offset { get; }

        /// <summary>The raw kind word: bit 15 = wide (textured) corners, the low 15 bits the corner count.</summary>
        public int Kind { get; }

        /// <summary>True when the corners are 6 bytes each and carry texture coordinates.</summary>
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

        /// <summary>
        /// The word at +0x0A: the index of the .MAT record this panel is drawn with.  Measured as an index
        /// on nine of the ten tracks (0..count-1, and the counts sit one to three above the highest index
        /// used); the wide/flat split follows the record's own texture field (0 Dummy, 28 TrackFloor1,
        /// 29 TrackWall1, 30 TrackRoof1 carry no texture and are the flat panels).  NEWYORK's box 0x125c
        /// panel 4 holds 0x8048 - the one value in the ten tracks that is not an index - so it is recorded
        /// verbatim and consumers range-check it.
        /// </summary>
        public int MaterialIndex { get; }

        /// <summary>The vertex indices, into the box's pool, in file order (3..13 of them).</summary>
        public IReadOnlyList<int> Indices { get; }

        /// <summary>
        /// One texture coordinate per index for a wide (textured) panel; empty for a flat one, which is
        /// shaded with the material's RGB.
        /// </summary>
        public IReadOnlyList<TrackTexCoord> TextureCoordinates { get; }

        /// <summary>The panel's own size in the file.</summary>
        public int Bytes => 0x0C + EntryCount * (HasWideEntries ? 6 : 2);

        public override string ToString() =>
            "panel@0x" + Offset.ToString("x") + " n=" + EntryCount + (HasWideEntries ? " (wide)" : "") +
            " mat=" + MaterialIndex + " flags=0x" + Flags.ToString("x2");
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
        public TrackBoxGeometry(int boxOffset, TrackVertexPool pool, IReadOnlyList<TrackPanel> panels,
                                IReadOnlyList<TrackPanel> sceneryPanels = null, int visibility = 0)
        {
            BoxOffset = boxOffset;
            Pool = pool;
            Panels = panels;
            SceneryPanels = sceneryPanels ?? EmptyPanels;
            Visibility = visibility;
        }

        static readonly TrackPanel[] EmptyPanels = new TrackPanel[0];

        public int BoxOffset { get; }
        /// <summary>
        /// The raw word at box+0x16: the visibility gate `FUN_00039a6e` tests against the frame's view
        /// mask (`[0x33EF0]`), masked to 0x5F by `0x39d5a`.
        /// </summary>
        public int Visibility { get; }
        public TrackVertexPool Pool { get; }

        /// <summary>
        /// The box's first panel list (`box+0x04`): what `FUN_0003948c` draws first, gated on
        /// `flags &amp; 0x05 == 0` - the road, the tunnel walls and the rest of the route.
        /// </summary>
        public IReadOnlyList<TrackPanel> Panels { get; }

        /// <summary>
        /// The box's second panel list (`box+0x06`): what `FUN_0003872c` draws right after the first, gated
        /// on `flags &amp; 0x15 == 0` - the scenery of the box: skyline, towers, river, bridge decks
        /// (docs/formats/trc-geometry.md, "the second panel list").  Empty when the box has none.
        /// </summary>
        public IReadOnlyList<TrackPanel> SceneryPanels { get; }

        /// <summary>How many panels the box draws in all: both lists, in the order the renderer draws them.</summary>
        public int PanelCount => Panels.Count + SceneryPanels.Count;

        /// <summary>The panel at <paramref name="index"/> of <see cref="PanelCount"/>: list A, then list B.</summary>
        public TrackPanel PanelAt(int index) =>
            index < Panels.Count ? Panels[index] : SceneryPanels[index - Panels.Count];

        /// <summary>True when <paramref name="index"/> names a panel of the second (scenery) list.</summary>
        public bool IsSceneryPanel(int index) => index >= Panels.Count;

        /// <summary>Every vertex index both panel lists use.</summary>
        public int IndexCount
        {
            get
            {
                int count = 0;
                foreach (var panel in Panels) count += panel.Indices.Count;
                foreach (var panel in SceneryPanels) count += panel.Indices.Count;
                return count;
            }
        }
    }

    /// <summary>One name-table record: the surface name and the panel material key that selects it.</summary>
    public readonly struct TrackNameRecord
    {
        public TrackNameRecord(string name, int materialKey)
        {
            Name = name;
            MaterialKey = materialKey;
        }

        public string Name { get; }

        /// <summary>The word a panel's material field holds to name this surface (name table +0x10).</summary>
        public int MaterialKey { get; }
    }

    /// <summary>The geometry of one track: the header, the box pool, and the texture name table.</summary>
    public sealed class TrackGeometry
    {
        public const int HeaderBytes = 0x0C;

        /// <summary>char[16] name + u16 material key per record, after the box pool's end word.</summary>
        public const int NameRecordBytes = 18;

        TrackGeometry(int size, int format, int boxPoolEnd, int headerWords,
                      IReadOnlyDictionary<int, TrackBoxGeometry> boxes, IReadOnlyList<TrackNameRecord> nameRecords)
        {
            Size = size;
            Format = format;
            BoxPoolEnd = boxPoolEnd;
            Unknown0A = headerWords;
            Boxes = boxes;
            NameRecords = nameRecords;
            var names = new List<string>(nameRecords.Count);
            for (int i = 0; i < nameRecords.Count; i++) names.Add(nameRecords[i].Name);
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

        /// <summary>The name table with the material key each panel holds for that surface.</summary>
        public IReadOnlyList<TrackNameRecord> NameRecords { get; }

        /// <summary>Every panel of both lists of every parsed box (8 850 list-A panels over the ten shipped tracks).</summary>
        public int PanelCount
        {
            get
            {
                int count = 0;
                foreach (var box in Boxes.Values) count += box.PanelCount;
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
                                                         string label = "track geometry",
                                                         MaterialFile materials = null)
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

            var nameTable = ReadNames(bytes, poolEnd, label);
            if (!nameTable.Ok) return ContentResult<TrackGeometry>.Fail(nameTable.Problem);
            var nameRecords = nameTable.Value;
            Dictionary<int, int> materialByKey = null;
            if (materials != null)
            {
                materialByKey = new Dictionary<int, int>();
                for (int i = 0; i < nameRecords.Count; i++)
                {
                    var record = nameRecords[i];
                    if (materialByKey.ContainsKey(record.MaterialKey)) continue;
                    int index = materials.IndexOf(record.Name);
                    // FUN_00038b9f sets bit 15 when a key has no name-table record or its name is not
                    // in the .MAT, and the renderer's first act with a material word is `TEST DX,0x8000`
                    // + `XOR EDX,EDX` - material 0.
                    materialByKey[record.MaterialKey] = index >= 0 ? index : 0;
                }
            }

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
                    int sceneryOffset = U16(bytes, box + 6);
                    if (poolOffset == 0 || poolOffset >= poolEnd) continue;

                    var pool = ReadPool(bytes, poolOffset, poolEnd, label, box);
                    if (!pool.Ok) return ContentResult<TrackGeometry>.Fail(pool.Problem);
                    var panels = panelsOffset == 0
                        ? ContentResult<List<TrackPanel>>.Success(new List<TrackPanel>())
                        : ReadPanels(bytes, panelsOffset, poolEnd, pool.Value.Count, label, box);
                    if (!panels.Ok) return ContentResult<TrackGeometry>.Fail(panels.Problem);
                    var scenery = sceneryOffset == 0
                        ? ContentResult<List<TrackPanel>>.Success(new List<TrackPanel>())
                        : ReadPanels(bytes, sceneryOffset, poolEnd, pool.Value.Count, label, box);
                    if (!scenery.Ok) return ContentResult<TrackGeometry>.Fail(scenery.Problem);

                    IReadOnlyList<TrackPanel> panelList = panels.Value;
                    IReadOnlyList<TrackPanel> sceneryList = scenery.Value;
                    if (materialByKey != null)
                    {
                        panelList = RemapMaterials(panelList, materialByKey);
                        sceneryList = RemapMaterials(sceneryList, materialByKey);
                    }
                    int visibility = box + 0x18 <= bytes.Length ? U16(bytes, box + 0x16) : 0;
                    boxes[box] = new TrackBoxGeometry(box, pool.Value, panelList, sceneryList, visibility);
                }
            }

            return ContentResult<TrackGeometry>.Success(
                new TrackGeometry(size, format, poolEnd, headerWord, boxes, nameRecords));
        }

        static IReadOnlyList<TrackPanel> RemapMaterials(IReadOnlyList<TrackPanel> panels,
                                                        Dictionary<int, int> materialByKey)
        {
            var mapped = new List<TrackPanel>(panels.Count);
            for (int i = 0; i < panels.Count; i++)
            {
                var panel = panels[i];
                int key = panel.MaterialIndex & 0x7FFF;
                int material;
                if (!materialByKey.TryGetValue(key, out material)) material = 0;
                if (material == panel.MaterialIndex)
                {
                    mapped.Add(panel);
                    continue;
                }
                mapped.Add(new TrackPanel(panel.Offset, panel.Kind, panel.NormalX, panel.NormalY, panel.NormalZ,
                                          panel.Flags, panel.Unknown09, material, panel.Indices,
                                          panel.TextureCoordinates));
            }
            return mapped;
        }

        static ContentResult<List<TrackNameRecord>> ReadNames(byte[] bytes, int poolEnd, string label)
        {
            if (poolEnd + 2 > bytes.Length)
                return ContentResult<List<TrackNameRecord>>.Fail(ContentError.SizeMismatch,
                    "no room for the name table at 0x" + poolEnd.ToString("x"), label);

            int count = U16(bytes, poolEnd);
            if (poolEnd + 2 + count * NameRecordBytes != bytes.Length)
                return ContentResult<List<TrackNameRecord>>.Fail(ContentError.SizeMismatch,
                    "the name table says " + count + " names, which needs " +
                    (2 + count * NameRecordBytes) + " bytes, but " + (bytes.Length - poolEnd) +
                    " follow the box pool", label);

            var names = new List<TrackNameRecord>(count);
            for (int i = 0; i < count; i++)
            {
                int at = poolEnd + 2 + i * NameRecordBytes;
                names.Add(new TrackNameRecord(Ascii(bytes, at, 16), U16(bytes, at + 16)));
            }
            return ContentResult<List<TrackNameRecord>>.Success(names);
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

                // The payload is `entries` u16 vertex indices followed by (wide only) `entries` (u, v)
                // pairs - two arrays, not one array of 6-byte records.
                var indices = new List<int>(entries);
                for (int e = 0; e < entries; e++)
                {
                    int index = U16(bytes, at + 0x0C + e * 2);
                    if (index >= poolCount)
                        return ContentResult<List<TrackPanel>>.Fail(ContentError.ValueOutOfRange,
                            "box 0x" + box.ToString("x") + ": panel " + i + " indexes vertex " + index +
                            " outside the pool of " + poolCount, label);
                    indices.Add(index);
                }

                IReadOnlyList<TrackTexCoord> uvs = EmptyTexCoords;
                if (wide)
                {
                    int uvAt = at + 0x0C + entries * 2;
                    var list = new List<TrackTexCoord>(entries);
                    for (int e = 0; e < entries; e++)
                        list.Add(new TrackTexCoord(I16(bytes, uvAt + e * 4), I16(bytes, uvAt + e * 4 + 2)));
                    uvs = list;
                }

                panels.Add(new TrackPanel(at, kind, I16(bytes, at + 2), I16(bytes, at + 4), I16(bytes, at + 6),
                                          bytes[at + 8], bytes[at + 9], U16(bytes, at + 0x0A), indices, uvs));
                at += 0x0C + entryBytes;
            }

            return ContentResult<List<TrackPanel>>.Success(panels);
        }

        static readonly TrackTexCoord[] EmptyTexCoords = new TrackTexCoord[0];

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
