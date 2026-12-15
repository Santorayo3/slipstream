// A `.MAT` material library (docs/formats/mat.md).  Proven against the files and the running game:
// the loader FUN_00018D0F reads `u16 count`, `u16 version` (must be 1 - the program's own message is
// "raw3DSetMaterials - material data wrong version"), then `count` 46-byte records, and builds the
// 0x54-byte runtime entries the renderer reads (dumped from a NORWAY attract race and compared field
// by field in tools/contenttests).
//
// Source record (46 bytes):
//   +0x00  char[16]  name (the loader stores it uppercased)
//   +0x10  u8        the shade ramp's base - a palette index, not an R component
//   +0x11  u8        the shade ramp's top (the loader's `ShadeGreen` below)
//   +0x12  u8        B - copied verbatim to the runtime entry's +0x50; no read of it is decoded yet
//   +0x13  u8        flag  (0/1 in the shipped files)
//   +0x14  u8        flag  (0/1)
//   +0x15  u8        flag  (0/1)
//   +0x16  u16       2.14 factor (0 or 0x4000 = 1.0 in most records)
//   +0x18  u16       2.14 factor
//   +0x1A  u16       2.14 factor
//   +0x1C  u16       2.14 factor
//   +0x1E  u16       shift, 0..3 (see the green shade below)
//   +0x20  u16       not read by the loader; zero in every shipped record
//   +0x22  char[12]  texture (an .SPR file name, or 0xFF padding when the material has none)
//
// Runtime entry (0x54 bytes, the table the renderer reads):
//   +0x00  char[16]  name, uppercased
//   +0x10  u32       the ramp's base (source +0x10)
//   +0x14  u32       the ramp's top: (base + clamp(G - base)) - (2^shift - 1)
//   +0x18  u16       sign-extended flag (+0x14)
//   +0x1A  u16       sign-extended flag (+0x15)
//   +0x1C  u32       factor (+0x16)
//   +0x20  u32       factor (+0x18)
//   +0x24  u32       factor (+0x1A)
//   +0x28  u32       factor (+0x1C)
//   +0x2C  u32       shift (+0x1E)
//   +0x30  u32       sign-extended flag (+0x13)
//   +0x34  char[12]  texture (+0x22)
//   +0x50  u32       B
//
// The green shade is what the loader computes: `delta = G - R` (a byte subtraction); a negative delta
// or one above 0x70 becomes 0x70; the entry stores `R + delta - (2^shift - 1)`, the rounding-down
// the renderer's shift by `shift` needs.  So +0x10 and +0x14 are the two ends of a *palette ramp*: the
// renderer picks an index between them (FUN_0001a290, see TrackMeshBuilder.ShadeIndex), which is why
// CAN's TrackFloor1 (4 -> 18) is a grey floor and not a "dark green" one.  The three source bytes are
// therefore a ramp pair plus one undecoded byte, not an RGB triple.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Slipstream.Content
{
    public readonly struct MaterialRecord
    {
        public MaterialRecord(string name, int red, int green, int blue, int flag13, int flag14, int flag15,
                              int factor16, int factor18, int factor1A, int factor1C, int shift,
                              string textureName)
        {
            Name = name;
            Red = red;
            Green = green;
            Blue = blue;
            Flag13 = flag13;
            Flag14 = flag14;
            Flag15 = flag15;
            Factor16 = factor16;
            Factor18 = factor18;
            Factor1A = factor1A;
            Factor1C = factor1C;
            Shift = shift;
            TextureName = textureName;
        }

        /// <summary>The sixteen characters as stored, trimmed (the file uses mixed case).</summary>
        public string Name { get; }
        /// <summary>The name as the loader stores it in the runtime table: uppercased.</summary>
        public string RuntimeName => Name.ToUpperInvariant();

        public int Red { get; }
        public int Green { get; }
        public int Blue { get; }

        /// <summary>
        /// The bottom of the record's shade ramp: the byte at +0x10, which the loader copies to the runtime
        /// entry's +0x10.  These three bytes are *not* a colour - the renderer paints an untextured panel
        /// with a palette index inside [ShadeBase, ShadeTop] chosen by the panel's light term
        /// (TrackMeshBuilder.ShadeIndex, mat.md "the shade ramp").
        /// </summary>
        public int ShadeBase => Red;
        /// <summary>The top of the shade ramp, as the runtime entry holds it at +0x14.</summary>
        public int ShadeTop => ShadeGreen;

        public int Flag13 { get; }
        public int Flag14 { get; }
        public int Flag15 { get; }

        /// <summary>The four 2.14 factors at record +0x16..+0x1C (0x4000 is 1.0).</summary>
        public int Factor16 { get; }
        public int Factor18 { get; }
        public int Factor1A { get; }
        public int Factor1C { get; }

        /// <summary>Record +0x1E: the shift the green shade is rounded for (0..3 in the shipped data).</summary>
        public int Shift { get; }

        /// <summary>The .SPR name at record +0x22, or "" when the twelve bytes are 0xFF padding.</summary>
        public string TextureName { get; }

        /// <summary>
        /// Green as the runtime table holds it: <c>(R + clamp(G - R, 0..0x70)) - (2^shift - 1)</c>.
        /// The measured NORWAY table matches this formula on every record.
        /// </summary>
        public int ShadeGreen
        {
            get
            {
                int delta = Green - Red;
                if (delta < 0 || delta > 0x70) delta = 0x70;
                return Red + delta - ((1 << (Shift & 31)) - 1);
            }
        }

        public override string ToString() =>
            Name + " rgb(" + Red + "," + Green + "," + Blue + ")";
    }

    public sealed class MaterialFile
    {
        /// <summary>The record size measured on every shipped `.MAT` (0x2E).</summary>
        public const int RecordBytes = 46;
        /// <summary>The only version word the loader accepts.</summary>
        public const int SupportedVersion = 1;

        MaterialFile(int count, int version, List<MaterialRecord> materials)
        {
            Count = count;
            Version = version;
            Materials = materials;
        }

        public int Count { get; }
        public int Version { get; }
        public IReadOnlyList<MaterialRecord> Materials { get; }

        /// <summary>The index of the first record with <paramref name="name"/> (case-insensitive), or -1.</summary>
        public int IndexOf(string name)
        {
            if (string.IsNullOrEmpty(name)) return -1;
            for (int i = 0; i < Materials.Count; i++)
                if (string.Equals(Materials[i].Name, name, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        /// <summary>The first record with <paramref name="name"/> (case-insensitive), or null.</summary>
        public MaterialRecord? Find(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            foreach (var record in Materials)
                if (string.Equals(record.Name, name, StringComparison.OrdinalIgnoreCase)) return record;
            return null;
        }

        public static ContentResult<MaterialFile> Parse(byte[] bytes, string label = "materials")
        {
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            if (bytes.Length < 4 + RecordBytes)
                return ContentResult<MaterialFile>.Fail(ContentError.TooShort,
                    "a material library is at least " + (4 + RecordBytes) + " bytes; the entry is " +
                    bytes.Length, label);

            int count = U16(bytes, 0);
            int version = U16(bytes, 2);
            if (count == 0)
                return ContentResult<MaterialFile>.Fail(ContentError.BadHeader,
                    "the library says it holds no materials", label);
            if (version != SupportedVersion)
                return ContentResult<MaterialFile>.Fail(ContentError.BadFormat,
                    "the header's version word is " + version + "; the loader only accepts " +
                    SupportedVersion, label);

            long expected = 4L + (long)count * RecordBytes;
            if (expected != bytes.Length)
                return ContentResult<MaterialFile>.Fail(ContentError.SizeMismatch,
                    count + " records of " + RecordBytes + " bytes plus a 4-byte header need " + expected +
                    " bytes, the entry is " + bytes.Length, label);

            var materials = new List<MaterialRecord>(count);
            for (int i = 0; i < count; i++)
            {
                int at = 4 + i * RecordBytes;
                string name = Encoding.ASCII.GetString(bytes, at, 16).TrimEnd(' ', '\0');
                if (name.Length == 0)
                    return ContentResult<MaterialFile>.Fail(ContentError.BadHeader,
                        "record " + i + " has no name", label);

                string texture = Texture(bytes, at + 0x22);
                materials.Add(new MaterialRecord(
                    name,
                    bytes[at + 0x10],
                    bytes[at + 0x11],
                    bytes[at + 0x12],
                    (sbyte)bytes[at + 0x13],
                    (sbyte)bytes[at + 0x14],
                    (sbyte)bytes[at + 0x15],
                    U16(bytes, at + 0x16),
                    U16(bytes, at + 0x18),
                    U16(bytes, at + 0x1A),
                    U16(bytes, at + 0x1C),
                    U16(bytes, at + 0x1E),
                    texture));
            }

            return ContentResult<MaterialFile>.Success(new MaterialFile(count, version, materials));
        }

        /// <summary>The twelve texture bytes as text: cut at the first NUL or 0xFF, trimmed.</summary>
        static string Texture(byte[] bytes, int at)
        {
            int end = at;
            while (end < at + 12 && bytes[end] != 0 && bytes[end] != 0xFF) end++;
            return Encoding.ASCII.GetString(bytes, at, end - at).TrimEnd();
        }

        static int U16(byte[] b, int o) => b[o] | (b[o + 1] << 8);
    }
}
