//
// The .ANN caption scripts: the track introduction scripts (CHIINT..NYCIN1, parsed by
// TrackIntroScript) and the track-preview / countdown scripts (CHICAGO.ANN, COLORADO.ANN, ...)
// share this header; this reader is the preview script format, transcribed from the runtime
// dispatcher in FUN_00057a79 (docs/formats/ann.md).
//
//   +0x00 char[8] the screen name (space padded) - a .ST0/.ST1/.ST2 entry
//   +0x08 u32     header word; 0 in the shipped preview entries
//   +0x0C u32     initial timer in milliseconds (FUN_00057a79 stores it at 0x5805A and then
//                 0x5440A with [0x54408] = 1); it varies per track
//   +0x10        the script: records of kinds 0..6 that tile the entry exactly and end on kind 3
//
//     kind 0, 10 bytes: u16 kind, u32 value, u32 value2   wait until FUN_00035372 equals the pair
//     kind 1,  4 bytes: u16 kind, u16 milliseconds          wait
//     kind 2,  8 bytes: u16 kind, char[4] tag, u16 trailing caption + voice sample (trailing is
//                                                          patched by FUN_0005816E)
//     kind 3,  2 bytes: u16 kind                           wait for the voice, then end
//     kind 4,  4+N    : u16 kind, u16 N, N bytes           skip N bytes
//     kind 5,  6 bytes: u16 kind, char[4] tag              caption only
//     kind 6,  6 bytes: u16 kind, u32 progress             wait while FUN_0003BD0D > progress
//
// The earlier reader treated kind 6 as a combined 14-byte record (a misreading of the 6-byte
// wait followed by the next kind-2 caption); the runtime treats them as two records.  Kind 5
// occurs in COLORADO.ANN and kind 0 / 4 are part of the runtime switch though the shipped
// preview entries use only 1, 2, 3, 5 and 6.
using System;
using System.Collections.Generic;

namespace Slipstream.Content
{
    /// <summary>One step of a track preview script.</summary>
    public sealed class AnnotationStep
    {
        public AnnotationStep(int offset, int kind, int value, int value2, string tag, int length)
        {
            Offset = offset;
            Kind = kind;
            Value = value;
            Value2 = value2;
            Tag = tag;
            Length = length;
        }

        /// <summary>The record's offset in the entry.</summary>
        public int Offset { get; }
        /// <summary>0..6 - the runtime's record kinds (docs/formats/ann.md).</summary>
        public int Kind { get; }
        /// <summary>
        /// Kind 0: the first dword at +2.  Kind 1: the wait word at +2.  Kind 2: the trailing word
        /// at +6.  Kind 4: the byte count.  Kind 6: the progress threshold dword at +2.  Else 0.
        /// </summary>
        public int Value { get; }
        /// <summary>Kind 0: the second dword at +6.  Otherwise 0.</summary>
        public int Value2 { get; }
        /// <summary>Kind 2 and 5: the 4-character string tag, or null.</summary>
        public string Tag { get; }
        /// <summary>Kind 4: the number of bytes skipped after the header (Value also holds it).</summary>
        public int Length { get; }

        /// <summary>Kind 3: the script's last record.</summary>
        public bool IsEnd => Kind == 3;

        /// <summary>The record's own size in the entry.</summary>
        public int Bytes =>
            Kind == 0 ? 10 : Kind == 1 ? 4 : Kind == 2 ? 8 : Kind == 3 ? 2 :
            Kind == 4 ? 4 + Length : Kind == 5 ? 6 : Kind == 6 ? 6 : 0;

        public override string ToString() =>
            "step@0x" + Offset.ToString("x") + " kind " + Kind + (Tag != null ? " \"" + Tag + "\"" : "");
    }

    /// <summary>A parsed .ANN preview script: the screen it belongs to and its steps.</summary>
    public sealed class AnnotationFile
    {
        public const int HeaderBytes = 0x10;

        AnnotationFile(string screen, int unknown08, int unknown0C, IReadOnlyList<AnnotationStep> steps)
        {
            Screen = screen;
            Unknown08 = unknown08;
            Unknown0C = unknown0C;
            Steps = steps;
        }

        /// <summary>The screen's name, trimmed - one of the .ST0/.ST1/.ST2 entries.</summary>
        public string Screen { get; }
        /// <summary>The dword at +0x08: 0 on every shipped preview entry.</summary>
        public int Unknown08 { get; }
        /// <summary>
        /// The dword at +0x0C: the initial timer in milliseconds (FUN_00057a79 stores it at
        /// 0x5805A -> 0x5440A with [0x54408] = 1).  It varies per track (2000..18000).
        /// </summary>
        public int Unknown0C { get; }
        /// <summary>The script, in file order.</summary>
        public IReadOnlyList<AnnotationStep> Steps { get; }

        /// <summary>The tags the script shows, in order (the keys of the screen's string table).</summary>
        public IReadOnlyList<string> Tags
        {
            get
            {
                var tags = new List<string>();
                foreach (var step in Steps) if (step.Tag != null) tags.Add(step.Tag);
                return tags;
            }
        }

        /// <summary>
        /// Parses a preview .ANN entry.  The runtime's record kinds 0..6 have to tile the entry
        /// exactly and the script has to end on the kind-3 record.
        /// </summary>
        public static ContentResult<AnnotationFile> Parse(byte[] bytes, string label = "annotations")
        {
            if (bytes == null)
                return ContentResult<AnnotationFile>.Fail(ContentError.TooShort, "no bytes", label);
            if (bytes.Length <= HeaderBytes)
                return ContentResult<AnnotationFile>.Fail(ContentError.TooShort,
                    "a .ANN header is " + HeaderBytes + " bytes; this entry is " + bytes.Length, label);

            var steps = new List<AnnotationStep>();
            int at = HeaderBytes;
            while (at < bytes.Length)
            {
                if (at + 2 > bytes.Length)
                    return ContentResult<AnnotationFile>.Fail(ContentError.SizeMismatch,
                        "a record at 0x" + at.ToString("x") + " is cut short", label);

                int kind = U16(bytes, at);
                int value = 0, value2 = 0, length = 0;
                string tag = null;
                switch (kind)
                {
                    case 0:
                        if (at + 10 > bytes.Length) return Cut(at, 10, bytes.Length, label);
                        value = I32(bytes, at + 2);
                        value2 = I32(bytes, at + 6);
                        break;
                    case 1:
                        if (at + 4 > bytes.Length) return Cut(at, 4, bytes.Length, label);
                        value = U16(bytes, at + 2);
                        break;
                    case 2:
                        if (at + 8 > bytes.Length) return Cut(at, 8, bytes.Length, label);
                        tag = Ascii(bytes, at + 2);
                        value = U16(bytes, at + 6);
                        break;
                    case 3:
                        break;
                    case 4:
                        if (at + 4 > bytes.Length) return Cut(at, 4, bytes.Length, label);
                        length = U16(bytes, at + 2);
                        value = length;
                        if (at + 4 + length > bytes.Length) return Cut(at, 4 + length, bytes.Length, label);
                        break;
                    case 5:
                        if (at + 6 > bytes.Length) return Cut(at, 6, bytes.Length, label);
                        tag = Ascii(bytes, at + 2);
                        break;
                    case 6:
                        if (at + 6 > bytes.Length) return Cut(at, 6, bytes.Length, label);
                        value = I32(bytes, at + 2);
                        break;
                    default:
                        return ContentResult<AnnotationFile>.Fail(ContentError.BadFormat,
                            "record kind " + kind + " at 0x" + at.ToString("x") + " is not one of 0..6",
                            label);
                }

                var step = new AnnotationStep(at, kind, value, value2, tag, length);
                steps.Add(step);
                at += step.Bytes;
            }

            if (steps.Count == 0 || !steps[steps.Count - 1].IsEnd)
                return ContentResult<AnnotationFile>.Fail(ContentError.BadFormat,
                    "the script does not end on the kind-3 record", label);

            return ContentResult<AnnotationFile>.Success(
                new AnnotationFile(Ascii8(bytes, 0), I32(bytes, 0x08), I32(bytes, 0x0C), steps));
        }

        static ContentResult<AnnotationFile> Cut(int at, int size, int length, string label) =>
            ContentResult<AnnotationFile>.Fail(ContentError.SizeMismatch,
                "the record at 0x" + at.ToString("x") + " needs " + size + " bytes but only " +
                (length - at) + " are left", label);

        static string Ascii(byte[] bytes, int at) =>
            System.Text.Encoding.ASCII.GetString(bytes, at, 4).TrimEnd(' ', '\0');

        static string Ascii8(byte[] bytes, int at)
        {
            int end = at;
            while (end < at + 8 && bytes[end] != 0) end++;
            return System.Text.Encoding.ASCII.GetString(bytes, at, end - at).TrimEnd(' ');
        }

        static int U16(byte[] b, int o) => b[o] | (b[o + 1] << 8);
        static int I32(byte[] b, int o) => b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24);
    }
}
