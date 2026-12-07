// The constants shared by the readers: the archive's own words, the extension catalogue and the
// structural rules a name has to obey (docs/content-pipeline.md, section 2).
using System;
using System.Collections.Generic;
using System.Text;

namespace Slipstream.Content
{
    public static class ContentFormats
    {
        /// <summary>Version of the readers and of the manifest they write.  Bump on a layout change.</summary>
        public const int ReadersVersion = 1;

        /// <summary>The 16-byte key the directory XORs into name+extension+padding ([0x1F180]).</summary>
        public const string DirectoryKey = "SOFTWAREREFINERY";

        public const int DirectoryEntryBytes = 0x1C;
        public const int DirectoryEntryNameBytes = 8;
        public const int DirectoryEntryExtensionBytes = 4;
        public const uint EntryTypeFile = 2;
        public const int MaxEntries = 65535;
        public const int TrailerBytes = 4;

        /// <summary>The nineteen extensions the shipped archives use (measured, docs/content-pipeline.md).</summary>
        public static readonly string[] KnownExtensions =
        {
            ".SMP", ".SPR", ".SHP", ".ST0", ".ST1", ".ST2", ".ANN", ".MAT", ".FNT", ".ART",
            ".TRC", ".TRD", ".TRK", ".CAM", ".PAL", ".HMP", ".BNK", ".ZON", ".BIN",
        };

        static readonly HashSet<string> Known =
            new HashSet<string>(KnownExtensions, StringComparer.OrdinalIgnoreCase);

        public static bool IsKnownExtension(string extension) =>
            !string.IsNullOrEmpty(extension) && Known.Contains(extension);

        /// <summary>
        /// A directory name is eight printable ASCII bytes, space padded, with no path separator and
        /// no dot.  It must not be blank after trimming.
        /// </summary>
        public static bool IsValidName(byte[] entry, int offset, out string problem)
        {
            int lastUsed = -1;
            for (int i = 0; i < DirectoryEntryNameBytes; i++)
                if (entry[offset + i] != (byte)' ') lastUsed = i;
            if (lastUsed < 0)
            {
                problem = "the name is blank";
                return false;
            }
            for (int i = 0; i <= lastUsed; i++)
            {
                byte b = entry[offset + i];
                if (b == (byte)' ')
                {
                    problem = "space at position " + i + " inside the name";
                    return false;
                }
                if (b < 0x21 || b > 0x7E)
                {
                    problem = "byte 0x" + b.ToString("x2") + " at position " + i + " is not printable";
                    return false;
                }
                if (b == (byte)'/' || b == (byte)'\\' || b == (byte)':' || b == (byte)'.')
                {
                    problem = "'" + (char)b + "' at position " + i + " is not allowed in a name";
                    return false;
                }
            }
            for (int i = lastUsed + 1; i < DirectoryEntryNameBytes; i++)
            {
                if (entry[offset + i] != (byte)' ')
                {
                    problem = "byte 0x" + entry[offset + i].ToString("x2") + " at position " + i +
                              " is not the space padding the name is padded with";
                    return false;
                }
            }
            problem = null;
            return true;
        }

        /// <summary>The extension field is a dot and one to three printable characters.</summary>
        public static bool IsValidExtension(byte[] entry, int offset, out string extension, out string problem)
        {
            extension = null;
            if (entry[offset] != (byte)'.')
            {
                problem = "the extension does not start with '.'";
                return false;
            }
            int length = 1;
            while (length < DirectoryEntryExtensionBytes && entry[offset + length] != 0) length++;
            for (int i = 1; i < length; i++)
            {
                byte b = entry[offset + i];
                if (b < 0x21 || b > 0x7E)
                {
                    problem = "byte 0x" + b.ToString("x2") + " at position " + i + " is not printable";
                    return false;
                }
            }
            for (int i = length; i < DirectoryEntryExtensionBytes; i++)
            {
                if (entry[offset + i] != 0)
                {
                    problem = "the extension is not NUL padded";
                    return false;
                }
            }
            extension = Encoding.ASCII.GetString(entry, offset, length);
            problem = null;
            return length > 1;
        }

        /// <summary>
        /// A loose MATHS.BIN is accepted by the picker on structure only: three even, increasing table
        /// offsets that fit in the file.  The table layout itself is verified by GameplayTables, the
        /// single parser of that file.
        /// </summary>
        public static bool LooksLikeLooseMathsBin(byte[] bytes)
        {
            if (bytes == null) return false;
            return LooksLikeLooseMathsBin(bytes, bytes.Length);
        }

        /// <summary>The header-only form, for deciding whether a file is worth opening.</summary>
        public static bool LooksLikeLooseMathsBin(byte[] header, long fileLength)
        {
            if (header == null || header.Length < 6 || fileLength < 8) return false;
            int t1 = header[0] | (header[1] << 8);
            int t2 = header[2] | (header[3] << 8);
            int t3 = header[4] | (header[5] << 8);
            return t1 >= 6 && (t1 & 1) == 0 && t2 > t1 && (t2 & 1) == 0 && t3 > t2 && (t3 & 1) == 0 &&
                   t3 + 2 <= fileLength;
        }
    }
}
