// A `.SHP` mesh (docs/formats/shp.md).  Everything here is proved against the files and the running
// game:
//   * the entry is loaded verbatim into guest RAM and read in place (RACER0 at 0x8BF430);
//   * the header's +0x10 word starts a `u16 count` followed by `count` six-byte vertices, each three
//     little-endian 16-bit coordinates in 1/64 world units - the unit the track boxes use;
//   * the header's +0x20..+0x34 words (six i32) are exactly the minimum and maximum of those
//     vertices, on all 280 entries (tools/contenttests asserts it for every one);
//   * a face record is a 12-byte header followed by the face's vertex data: `n` = flags & 0x3FFF,
//     then n u16 pool indices, then n 1/16384 normals (+6 bytes each, bit 14) and n 1/16384
//     texture coordinates (+4 bytes each, bit 15) - three arrays in that order, not interleaved
//     (FUN_0001C753 adds n*2, or n*8 when bit 14 is set, before reading the coordinates);
//   * walking every face ends exactly on the +0x10 word on all ten race ships;
//   * the renderer reads the pool count at +0x10 (pc 0x26242) and then every vertex two bytes at a time
//     with the six-byte stride (pc 0x1DD7C, a `rep movsw` of three words) - measured with
//     GUEST_WATCH_READ in an attract race;
//   * the name table at +0x18 is a u16 count and 0x12-byte records of sixteen characters and a u16.
//
// The optional section between the vertex pool and the name table (header +0x0C names its start when
// it is present) is a `u16 count` and `count` records of 0x18 bytes.  It is decoded structurally only -
// the renderer reaches it through a path that was not followed - and the mesh does not need it.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Slipstream.Content
{
    /// <summary>A mesh vertex position in 1/64 of the world unit the track boxes use.</summary>
    public readonly struct ShpVertex
    {
        public int X { get; }
        public int Y { get; }
        public int Z { get; }

        public ShpVertex(int x, int y, int z)
        {
            X = x;
            Y = y;
            Z = z;
        }
    }

    /// <summary>
    /// A direction in 1/16384 of a unit: the face normal and the per-vertex normals use that scale
    /// (0x4000 is 1.0), and so do the texture coordinates.
    /// </summary>
    public readonly struct ShpVector
    {
        public int X { get; }
        public int Y { get; }
        public int Z { get; }

        public ShpVector(int x, int y, int z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        /// <summary>The squared length; a unit direction is 16384² = 268 435 456 plus rounding.</summary>
        public long LengthSquared => (long)X * X + (long)Y * Y + (long)Z * Z;

        public override string ToString() =>
            "(" + X.ToString(CultureInfo.InvariantCulture) + "," + Y.ToString(CultureInfo.InvariantCulture) +
            "," + Z.ToString(CultureInfo.InvariantCulture) + ")";
    }

    /// <summary>A texture coordinate in 1/16384 of the texture.</summary>
    public readonly struct ShpUv
    {
        public int U { get; }
        public int V { get; }

        public ShpUv(int u, int v)
        {
            U = u;
            V = v;
        }
    }

    /// <summary>
    /// One face record: the 12-byte header (flags, the face normal, the material index) and the
    /// per-vertex records that follow it.
    /// </summary>
    public sealed class ShpFace
    {
        public ShpFace(int offset, int flags, int vertexCount, int vertexStride, int materialIndex, int attribute,
                       int vertexOffset, ShpVector normal, int[] indices, ShpVector[] vertexNormals,
                       ShpUv[] textureCoordinates)
        {
            Offset = offset;
            Flags = flags;
            VertexCount = vertexCount;
            VertexStride = vertexStride;
            MaterialIndex = materialIndex;
            Attribute = attribute;
            VertexOffset = vertexOffset;
            Normal = normal;
            Indices = indices;
            VertexNormals = vertexNormals;
            TextureCoordinates = textureCoordinates;
            Bytes = 12 + vertexCount * vertexStride;
        }

        public int Offset { get; }
        /// <summary>The whole flags word: bits 0..13 vertex count, bit 14 normals, bit 15 texture coordinates.</summary>
        public int Flags { get; }
        public int VertexCount { get; }
        /// <summary>Bytes per vertex record: 2, 6 with 0x4000, 8 with 0x8000, 12 with both.</summary>
        public int VertexStride { get; }
        /// <summary>Material index, at record +0x08.  0xFF means none; the renderer adds 0x2F/0x30.</summary>
        public int MaterialIndex { get; }
        /// <summary>
        /// Record +0x0A, the word after the material index: a face attribute word whose bit 2 hides the
        /// face (`FUN_000260FC`: `TEST word ptr [EDI+0xA],4`).  Zero on 7 310 of the 7 611 shipped faces;
        /// non-zero on 301, 294 of them with bit 2 set.  The other bits are not decoded.
        /// </summary>
        public int Attribute { get; }
        /// <summary>Bit 2 of <see cref="Attribute"/>: the face is not drawn.</summary>
        public const int HiddenBit = 0x0004;
        public bool Hidden => (Attribute & HiddenBit) != 0;
        /// <summary>Record +0x02..+0x06, a unit direction in 1/16384 (zero when the face has none).</summary>
        public ShpVector Normal { get; }
        /// <summary>One index per vertex, into <see cref="ShpFile.Vertices"/>.</summary>
        public int[] Indices { get; }
        /// <summary>One unit normal per vertex, or null when bit 14 is clear (Gouraud shading).</summary>
        public ShpVector[] VertexNormals { get; }
        /// <summary>One texture coordinate per vertex, or null when bit 15 is clear.</summary>
        public ShpUv[] TextureCoordinates { get; }
        /// <summary>Where the vertex records start (record +0x0C).</summary>
        public int VertexOffset { get; }
        public int Bytes { get; }
        public int TrailingOffset => VertexOffset + VertexCount * VertexStride;

        public bool HasVertexNormals => VertexNormals != null;
        public bool HasTextureCoordinates => TextureCoordinates != null;
    }

    /// <summary>A material name the face material indices refer to.</summary>
    public readonly struct ShpMaterialName
    {
        /// <summary>The index as stored in the file (the renderer draws with index + 0x2F or + 0x30).</summary>
        public int Index { get; }
        public string Name { get; }

        public ShpMaterialName(int index, string name)
        {
            Index = index;
            Name = name;
        }
    }

    public sealed class ShpFile
    {
        readonly byte[] _bytes;

        ShpFile(byte[] bytes, int size, int faceTable, int faceEnd, int vertexPool, int nameTable,
                int tailOffset, List<ShpVertex> vertices, List<ShpFace> faces, List<ShpMaterialName> names,
                int extraCount, int extraBytes, int scaleExponent, int[] worldBounds)
        {
            _bytes = bytes;
            Size = size;
            FaceTableOffset = faceTable;
            FaceEnd = faceEnd;
            VertexPoolOffset = vertexPool;
            NameTableOffset = nameTable;
            TailOffset = tailOffset;
            Vertices = vertices;
            Faces = faces;
            MaterialNames = names;
            ExtraSectionCount = extraCount;
            ExtraSectionBytes = extraBytes;
            ScaleExponent = scaleExponent;
            WorldBounds = worldBounds;
        }

        /// <summary>The header's size word: equals the entry's length.</summary>
        public int Size { get; }
        /// <summary>Header +0x14: where the face table starts (82 on every file seen so far).</summary>
        public int FaceTableOffset { get; }
        /// <summary>Where the face walk ends.  Measured on all 280 entries: it is the vertex pool.</summary>
        public int FaceEnd { get; }
        /// <summary>Header +0x10: `u16 count` followed by count six-byte vertex positions.</summary>
        public int VertexPoolOffset { get; }
        /// <summary>Header +0x18: where the material-name table starts.</summary>
        public int NameTableOffset { get; }
        /// <summary>
        /// Header +0x0C: the start of the optional section after the pool, or zero when the file has
        /// none.  Measured equal to the end of the pool whenever the section exists.
        /// </summary>
        public int TailOffset { get; }

        public IReadOnlyList<ShpVertex> Vertices { get; }
        public IReadOnlyList<ShpFace> Faces { get; }
        public IReadOnlyList<ShpMaterialName> MaterialNames { get; }

        /// <summary>
        /// Header +0x02: the power-of-two scale the meshes' vertices are drawn at.  Measured: the
        /// header's bounding box at +0x20..+0x34 is the vertex pool's bounds times 2^exponent on all
        /// but one clamped field of the 280 entries (2 for HAWPALM1, 32 for EGYSPHIX, 64 for LONBEN).
        /// </summary>
        public int ScaleExponent { get; }

        /// <summary>The world scale of the vertex pool: <c>1 &lt;&lt; ScaleExponent</c>.</summary>
        public int WorldScale => 1 << ScaleExponent;

        /// <summary>Header +0x20..+0x34: xMin,xMax,yMin,yMax,zMin,zMax times <see cref="WorldScale"/>.</summary>
        public IReadOnlyList<int> WorldBounds { get; }

        /// <summary>Records of the optional 0x18-byte section (0 when the file has none).</summary>
        public int ExtraSectionCount { get; }
        /// <summary>Bytes the optional section occupies, its own count word included (0 when absent).</summary>
        public int ExtraSectionBytes { get; }

        /// <summary>The raw vertex bytes of a face (n × VertexStride), for the byte-level checks.</summary>
        public byte[] VertexBytes(ShpFace face)
        {
            var bytes = new byte[face.VertexCount * face.VertexStride];
            Array.Copy(_bytes, face.VertexOffset, bytes, 0, bytes.Length);
            return bytes;
        }

        /// <summary>The material name a face's index refers to, or null.</summary>
        public ShpMaterialName? MaterialOf(ShpFace face)
        {
            foreach (var name in MaterialNames)
                if (name.Index == face.MaterialIndex) return name;
            return null;
        }

        /// <summary>The optional section's raw records (count × 0x18), or an empty array.</summary>
        public byte[] ExtraSection()
        {
            var bytes = new byte[ExtraSectionCount * 0x18];
            if (bytes.Length != 0) Array.Copy(_bytes, FaceEnd + 2, bytes, 0, bytes.Length);
            return bytes;
        }

        public static ContentResult<ShpFile> Parse(byte[] bytes, string label = "mesh")
        {
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            if (bytes.Length < 0x38)
                return ContentResult<ShpFile>.Fail(ContentError.TooShort,
                    "a mesh header is at least 0x38 bytes; the entry is " + bytes.Length, label);

            int size = I32(bytes, 0x08);
            if (size != bytes.Length)
                return ContentResult<ShpFile>.Fail(ContentError.SizeMismatch,
                    "the header says " + size + " bytes at +0x08, the entry is " + bytes.Length, label);

            int faceTable = I32(bytes, 0x14);
            int vertexPool = I32(bytes, 0x10);
            int nameTable = I32(bytes, 0x18);
            int tail = I32(bytes, 0x0C);

            if (faceTable < 0x38 || faceTable + 2 > bytes.Length)
                return ContentResult<ShpFile>.Fail(ContentError.BadHeader,
                    "the face table offset 0x" + faceTable.ToString("x") + " is outside this " + bytes.Length +
                    "-byte entry", label);
            if (nameTable <= 0 || nameTable + 2 > bytes.Length)
                return ContentResult<ShpFile>.Fail(ContentError.BadHeader,
                    "the name table offset 0x" + nameTable.ToString("x") + " is outside this " + bytes.Length +
                    "-byte entry", label);
            if (vertexPool < faceTable + 2 || vertexPool + 2 > nameTable)
                return ContentResult<ShpFile>.Fail(ContentError.BadHeader,
                    "the vertex pool offset 0x" + vertexPool.ToString("x") + " is not between the face table " +
                    "and the name table at 0x" + nameTable.ToString("x"), label);

            int count = U16(bytes, vertexPool);
            int poolEnd = vertexPool + 2 + count * 6;
            if (poolEnd > nameTable)
                return ContentResult<ShpFile>.Fail(ContentError.BadHeader,
                    "the vertex pool says " + count + " vertices, which end at 0x" + poolEnd.ToString("x") +
                    ", past the name table at 0x" + nameTable.ToString("x"), label);

            var vertices = new List<ShpVertex>(count);
            for (int i = 0; i < count; i++)
            {
                int at = vertexPool + 2 + i * 6;
                vertices.Add(new ShpVertex(I16(bytes, at), I16(bytes, at + 2), I16(bytes, at + 4)));
            }

            int faceCount = U16(bytes, faceTable);
            var faces = new List<ShpFace>(faceCount);
            int p = faceTable + 2;
            for (int i = 0; i < faceCount; i++)
            {
                if (p + 12 > vertexPool)
                    return ContentResult<ShpFile>.Fail(ContentError.BadHeader,
                        "face " + i + " starts at 0x" + p.ToString("x") + ", past the vertex pool at 0x" +
                        vertexPool.ToString("x"), label);

                int flags = U16(bytes, p);
                int width = 2;
                if ((flags & 0x4000) != 0) width += 6;
                if ((flags & 0x8000) != 0) width += 4;
                int vertexCount = flags & 0x3FFF;
                int stride = 12 + vertexCount * width;
                if (vertexCount == 0)
                    return ContentResult<ShpFile>.Fail(ContentError.BadHeader,
                        "face " + i + " at 0x" + p.ToString("x") + " has no vertices (flags 0x" +
                        flags.ToString("x4") + ")", label);
                if (p + stride > vertexPool)
                    return ContentResult<ShpFile>.Fail(ContentError.BadHeader,
                        "face " + i + " at 0x" + p.ToString("x") + " needs " + stride +
                        " bytes, which runs past the vertex pool at 0x" + vertexPool.ToString("x"), label);

                int at = p + 12;
                var indices = new int[vertexCount];
                for (int v = 0; v < vertexCount; v++)
                {
                    indices[v] = U16(bytes, at + 2 * v);
                    if (indices[v] >= count)
                        return ContentResult<ShpFile>.Fail(ContentError.BadHeader,
                            "face " + i + " vertex " + v + " indexes vertex " + indices[v] + " of " + count,
                            label);
                }

                int extras = at + 2 * vertexCount;
                ShpVector[] normals = null;
                if ((flags & 0x4000) != 0)
                {
                    normals = new ShpVector[vertexCount];
                    for (int v = 0; v < vertexCount; v++)
                    {
                        int q = extras + 6 * v;
                        normals[v] = new ShpVector(I16(bytes, q), I16(bytes, q + 2), I16(bytes, q + 4));
                    }
                    extras += 6 * vertexCount;
                }

                ShpUv[] uvs = null;
                if ((flags & 0x8000) != 0)
                {
                    uvs = new ShpUv[vertexCount];
                    for (int v = 0; v < vertexCount; v++)
                    {
                        int q = extras + 4 * v;
                        uvs[v] = new ShpUv(I16(bytes, q), I16(bytes, q + 2));
                    }
                }

                var normal = new ShpVector(I16(bytes, p + 2), I16(bytes, p + 4), I16(bytes, p + 6));
                faces.Add(new ShpFace(p, flags, vertexCount, width, U16(bytes, p + 0x08), U16(bytes, p + 0x0A), at,
                                      normal, indices, normals, uvs));
                p += stride;
            }

            if (p > vertexPool)
                return ContentResult<ShpFile>.Fail(ContentError.BadHeader,
                    "the " + faceCount + " face records end at 0x" + p.ToString("x") + ", past the vertex pool " +
                    "at 0x" + vertexPool.ToString("x"), label);

            int extraCount = 0;
            int extraBytes = 0;
            if (poolEnd < nameTable)
            {
                extraCount = U16(bytes, poolEnd);
                extraBytes = 2 + extraCount * 0x18;
                if (poolEnd + extraBytes > nameTable)
                    return ContentResult<ShpFile>.Fail(ContentError.BadHeader,
                        "the section after the vertex pool says " + extraCount + " records of 0x18 bytes, which " +
                        "end at 0x" + (poolEnd + extraBytes).ToString("x") + ", past the name table at 0x" +
                        nameTable.ToString("x"), label);
            }
            if (tail != 0 && tail != poolEnd)
                return ContentResult<ShpFile>.Fail(ContentError.BadHeader,
                    "the header's tail offset 0x" + tail.ToString("x") + " is neither zero nor the end of the " +
                    "vertex pool at 0x" + poolEnd.ToString("x"), label);

            int nameCount = U16(bytes, nameTable);
            var names = new List<ShpMaterialName>(nameCount);
            int q2 = nameTable + 2;
            for (int i = 0; i < nameCount; i++)
            {
                if (q2 + 0x12 > bytes.Length)
                    return ContentResult<ShpFile>.Fail(ContentError.BadHeader,
                        "name record " + i + " at 0x" + q2.ToString("x") + " runs past the entry", label);
                string name = Encoding.ASCII.GetString(bytes, q2, 16).TrimEnd(' ', '\0');
                names.Add(new ShpMaterialName(U16(bytes, q2 + 0x10), name));
                q2 += 0x12;
            }

            return ContentResult<ShpFile>.Success(
                new ShpFile(bytes, size, faceTable, p, vertexPool, nameTable, tail, vertices, faces, names,
                            extraCount, extraBytes, U16(bytes, 0x02), new[]
                            {
                                I32(bytes, 0x20), I32(bytes, 0x24), I32(bytes, 0x28),
                                I32(bytes, 0x2C), I32(bytes, 0x30), I32(bytes, 0x34),
                            }));
        }

        /// <summary>
        /// The mesh as Wavefront OBJ: one `v` per pool vertex (divided by 64), the normals as `vn` and
        /// the texture coordinates as `vt` (both divided by 16384), and one `usemtl` group per face
        /// material.  Deterministic - the reference dump is compared as text.
        /// </summary>
        public string ToObj(string name = "mesh")
        {
            var culture = CultureInfo.InvariantCulture;
            var text = new StringBuilder();
            text.Append("# Slipstream .SHP ").Append(name).Append('\n');
            text.Append("# ").Append(Vertices.Count).Append(" vertices (1/64 unit), ")
                .Append(Faces.Count).Append(" faces, ").Append(MaterialNames.Count).Append(" material names\n");
            text.Append("o ").Append(SafeName(name)).Append('\n');

            foreach (var vertex in Vertices)
                text.Append("v ").Append(Vertex(vertex.X)).Append(' ').Append(Vertex(vertex.Y)).Append(' ')
                    .Append(Vertex(vertex.Z)).Append('\n');

            // normals and texture coordinates are emitted once each, in first-use order, so the text
            // depends only on the file's own bytes
            var normalIds = new Dictionary<string, int>();
            var uvIds = new Dictionary<string, int>();
            var normalLines = new StringBuilder();
            var uvLines = new StringBuilder();
            var body = new StringBuilder();

            foreach (var face in Faces)
            {
                string material = face_MaterialName(face);
                body.Append("usemtl ").Append(SafeName(material)).Append('\n');
                body.Append("f");
                for (int v = 0; v < face.VertexCount; v++)
                {
                    body.Append(' ').Append(face.Indices[v] + 1);
                    if (face.TextureCoordinates != null)
                    {
                        var uv = face.TextureCoordinates[v];
                        string key = uv.U + "," + uv.V;
                        int id;
                        if (!uvIds.TryGetValue(key, out id))
                        {
                            id = uvIds.Count + 1;
                            uvIds.Add(key, id);
                            uvLines.Append("vt ").Append(Direction(uv.U)).Append(' ')
                                   .Append(Direction(uv.V)).Append('\n');
                        }
                        body.Append('/').Append(id);
                    }

                    var normal = face.VertexNormals != null ? face.VertexNormals[v] : face.Normal;
                    string nkey = normal.X + "," + normal.Y + "," + normal.Z;
                    int nid;
                    if (!normalIds.TryGetValue(nkey, out nid))
                    {
                        nid = normalIds.Count + 1;
                        normalIds.Add(nkey, nid);
                        normalLines.Append("vn ").Append(Direction(normal.X)).Append(' ')
                                  .Append(Direction(normal.Y)).Append(' ').Append(Direction(normal.Z))
                                  .Append('\n');
                    }
                    body.Append(face.TextureCoordinates != null ? "/" : "//").Append(nid);
                }
                body.Append('\n');
            }

            text.Append(uvLines).Append(normalLines).Append(body);
            return text.ToString();
        }

        string face_MaterialName(ShpFace face)
        {
            var name = MaterialOf(face);
            return name.HasValue ? name.Value.Name : "NONE";
        }

        static string Vertex(int value) => (value / 64.0).ToString("0.######", CultureInfo.InvariantCulture);
        static string Direction(int value) => (value / 16384.0).ToString("0.######", CultureInfo.InvariantCulture);

        /// <summary>An OBJ-safe token for a name (letters, digits, underscore, hyphen, dot; the rest becomes '_').</summary>
        public static string SafeName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "unnamed";
            var chars = new char[name.Length];
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                chars[i] = (c >= '0' && c <= '9') || (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') ||
                           c == '_' || c == '-' || c == '.'
                    ? c : '_';
            }
            return new string(chars);
        }

        static int U16(byte[] b, int o) => b[o] | (b[o + 1] << 8);
        static int I16(byte[] b, int o) => (short)(b[o] | (b[o + 1] << 8));
        static int I32(byte[] b, int o) => b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24);
    }
}
