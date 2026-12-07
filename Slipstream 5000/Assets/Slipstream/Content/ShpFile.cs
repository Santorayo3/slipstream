// A `.SHP` mesh's proved part (docs/formats/shp.md).  What is decoded here is the header, the face
// table and the material-name table; the vertex *semantics* (which bytes are x/y/z, the fourth word
// and its scale) are still open, so a face exposes its raw vertex bytes and no vertex type.
//
// Proved against the files and the running game:
//   * the entry is loaded verbatim into guest RAM and read in place (RACER0 at 0x8BF430);
//   * walking the face records with the drawer's stride formula ends exactly on the header's +0x10
//     word - on RACER0 (200 faces, 0x54 -> 0x24C4) and on HAWPALM1 (2 faces, 0x54 -> 0xA8);
//   * the name table at +0x18 is a u16 count and 0x12-byte records of sixteen characters and a u16.
using System;
using System.Collections.Generic;
using System.Text;

namespace Slipstream.Content
{
    /// <summary>One face record.  The vertex bytes are kept raw until their fields are measured.</summary>
    public readonly struct ShpFace
    {
        public int Offset { get; }
        /// <summary>The whole flags word: bits 0..13 vertex count, bit 14 8-byte vertices, bit 15 +4 bytes.</summary>
        public int Flags { get; }
        public int VertexCount { get; }
        /// <summary>Bytes per vertex: 8 with 0x4000, 6 with 0x8000, 12 with both, 2 with neither.</summary>
        public int VertexStride { get; }
        /// <summary>Material index, at record +0x08.  0xFF means none; the renderer adds 0x2F/0x30.</summary>
        public int MaterialIndex { get; }
        /// <summary>Where the vertex bytes start (record +0x0C).</summary>
        public int VertexOffset { get; }
        public int Bytes { get; }
        public int TrailingOffset => VertexOffset + VertexCount * VertexStride;

        public ShpFace(int offset, int flags, int vertexCount, int vertexStride, int materialIndex, int vertexOffset)
        {
            Offset = offset;
            Flags = flags;
            VertexCount = vertexCount;
            VertexStride = vertexStride;
            MaterialIndex = materialIndex;
            VertexOffset = vertexOffset;
            Bytes = 12 + vertexCount * vertexStride;
        }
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
        static readonly byte[] Empty = new byte[0];

        readonly byte[] _bytes;

        ShpFile(byte[] bytes, int size, int faceTable, int faceEnd, int nameTable,
                List<ShpFace> faces, List<ShpMaterialName> names, int unaccountedBytes)
        {
            _bytes = bytes;
            Size = size;
            FaceTableOffset = faceTable;
            FaceEnd = faceEnd;
            NameTableOffset = nameTable;
            Faces = faces;
            MaterialNames = names;
            UnaccountedBytes = unaccountedBytes;
        }

        /// <summary>The header's size word: equals the entry's length.</summary>
        public int Size { get; }
        /// <summary>Header +0x14: where the face table starts (82 on every file seen so far).</summary>
        public int FaceTableOffset { get; }
        /// <summary>The end of the last face record - must equal the header's +0x10 word.</summary>
        public int FaceEnd { get; }
        /// <summary>Header +0x18: where the material-name table starts.</summary>
        public int NameTableOffset { get; }
        public IReadOnlyList<ShpFace> Faces { get; }
        public IReadOnlyList<ShpMaterialName> MaterialNames { get; }
        /// <summary>
        /// Bytes between the end of the face walk and the header's face-end word.  Zero on RACER0 and
        /// HAWPALM1, i.e. the stride formula accounts for every face byte there; RACER1 leaves 0x68
        /// bytes unaccounted, which is a real open question - the region needs its own decode.
        /// </summary>
        public int UnaccountedBytes { get; }

        /// <summary>The raw vertex bytes of a face (n × VertexStride).</summary>
        public byte[] VertexBytes(ShpFace face)
        {
            var bytes = new byte[face.VertexCount * face.VertexStride];
            Array.Copy(_bytes, face.VertexOffset, bytes, 0, bytes.Length);
            return bytes;
        }

        public static ContentResult<ShpFile> Parse(byte[] bytes, string label = "mesh")
        {
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            if (bytes.Length < 0x20)
                return ContentResult<ShpFile>.Fail(ContentError.TooShort,
                    "a mesh header is at least 0x20 bytes; the entry is " + bytes.Length, label);

            int size = I32(bytes, 0x08);
            if (size != bytes.Length)
                return ContentResult<ShpFile>.Fail(ContentError.SizeMismatch,
                    "the header says " + size + " bytes at +0x08, the entry is " + bytes.Length, label);

            int faceTable = I32(bytes, 0x14);
            int faceEndWord = I32(bytes, 0x10);
            int nameTable = I32(bytes, 0x18);

            if (faceTable < 0x20 || faceTable + 2 > bytes.Length)
                return ContentResult<ShpFile>.Fail(ContentError.BadHeader,
                    "the face table offset 0x" + faceTable.ToString("x") + " is outside this " + bytes.Length +
                    "-byte entry", label);
            if (nameTable <= 0 || nameTable + 2 > bytes.Length)
                return ContentResult<ShpFile>.Fail(ContentError.BadHeader,
                    "the name table offset 0x" + nameTable.ToString("x") + " is outside this " + bytes.Length +
                    "-byte entry", label);

            int count = U16(bytes, faceTable);
            var faces = new List<ShpFace>(count);
            int p = faceTable + 2;
            for (int i = 0; i < count; i++)
            {
                if (p + 12 > bytes.Length || p + 12 > nameTable)
                    return ContentResult<ShpFile>.Fail(ContentError.BadHeader,
                        "face " + i + " starts at 0x" + p.ToString("x") + ", past the entry or the name table", label);

                int flags = U16(bytes, p);
                // FUN_0001E240: w starts at 2 (so a 6-byte vertex even with no format bit), then
                // +6 for 0x4000 and +4 for 0x8000; the vertex count is the low fourteen bits.
                int width = 2;
                if ((flags & 0x4000) != 0) width += 6;
                if ((flags & 0x8000) != 0) width += 4;
                int vertexCount = flags & 0x3FFF;
                int stride = 12 + vertexCount * width;
                if (p + stride > nameTable)
                    return ContentResult<ShpFile>.Fail(ContentError.BadHeader,
                        "face " + i + " at 0x" + p.ToString("x") + " needs " + stride +
                        " bytes, which runs past the name table at 0x" + nameTable.ToString("x"), label);

                faces.Add(new ShpFace(p, flags, vertexCount, width, U16(bytes, p + 0x08), p + 0x0C));
                p += stride;
            }

            if (p > faceEndWord)
                return ContentResult<ShpFile>.Fail(ContentError.BadHeader,
                    "the " + count + " face records end at 0x" + p.ToString("x") + ", past the header's face-end " +
                    "word 0x" + faceEndWord.ToString("x"), label);
            if (faceEndWord > nameTable)
                return ContentResult<ShpFile>.Fail(ContentError.BadHeader,
                    "the header's face-end word 0x" + faceEndWord.ToString("x") + " is past the name table at 0x" +
                    nameTable.ToString("x"), label);

            int nameCount = U16(bytes, nameTable);
            var names = new List<ShpMaterialName>(nameCount);
            int q = nameTable + 2;
            for (int i = 0; i < nameCount; i++)
            {
                if (q + 0x12 > bytes.Length)
                    return ContentResult<ShpFile>.Fail(ContentError.BadHeader,
                        "name record " + i + " at 0x" + q.ToString("x") + " runs past the entry", label);
                string name = Encoding.ASCII.GetString(bytes, q, 16).TrimEnd(' ', '\0');
                names.Add(new ShpMaterialName(U16(bytes, q + 0x10), name));
                q += 0x12;
            }

            return ContentResult<ShpFile>.Success(
                new ShpFile(bytes, size, faceTable, p, nameTable, faces, names, faceEndWord - p));
        }

        /// <summary>The material name a face's index refers to, or null.</summary>
        public ShpMaterialName? MaterialOf(ShpFace face)
        {
            foreach (var name in MaterialNames)
                if (name.Index == face.MaterialIndex) return name;
            return null;
        }

        static int U16(byte[] b, int o) => b[o] | (b[o + 1] << 8);
        static int I32(byte[] b, int o) => b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24);
    }
}
