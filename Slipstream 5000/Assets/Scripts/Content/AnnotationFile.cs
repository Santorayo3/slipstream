// The .ANN: a screen's caption script.  See docs/formats/ann.md.
//
// The first eight bytes name the screen the script belongs to - a .ST0/.ST1/.ST2 entry
// (`NORPREV `, `CHIPREV `, ...) - and every 4-character tag in the script is a key of that screen's own
// string table: all 128 tags of the nine track entries resolve there (proved in AnnotationTests).
//
//   +0x00 char[8] the screen name (space padded)
//   +0x08 u32     0 on all nine entries
//   +0x0C u32     0x2AF8 (11000) on all nine entries - not decoded
//   +0x10        the script, four record kinds that tile the entry exactly:
//
//     kind 1,  4 bytes: u16 kind, u16 value                  (500, 3500, 2500, 5000, 2000, 4000 ...)
//     kind 2,  8 bytes: u16 kind, char[4] tag, u16 trailing  (trailing is 0 in every shipped record)
//     kind 3,  2 bytes: u16 kind                             (one per file, always the last record)
//     kind 6, 14 bytes: u16 kind, u32 value, u16 flags, char[4] tag, u16 trailing
//                                                            (flags 2 and trailing 0 everywhere)
//
// What the values mean is not established; the layout is, because the four kinds tile all nine entries
// with nothing left over and no unknown kind appears.
using System;
using System.Collections.Generic;

namespace Slipstream.Content
{
    /// <summary>One step of a screen's script.</summary>
    public sealed class AnnotationStep
    {
        public AnnotationStep(int offset, int kind, int value, int flags, string tag, int trailing)
        {
            Offset = offset;
            Kind = kind;
            Value = value;
            Flags = flags;
            Tag = tag;
            Trailing = trailing;
        }

        /// <summary>The record's offset in the entry.</summary>
        public int Offset { get; }
        /// <summary>1, 2, 3 or 6 - the only kinds the shipped entries use.</summary>
        public int Kind { get; }
        /// <summary>Kind 1: the word at +2.  Kind 6: the dword at +2.  Otherwise 0.</summary>
        public int Value { get; }
        /// <summary>Kind 6: the word at +6 (2 on every shipped record).  Otherwise 0.</summary>
        public int Flags { get; }
        /// <summary>Kind 2 and 6: the 4-character string tag, or null.</summary>
        public string Tag { get; }
        /// <summary>Kind 2: the word at +6.  Kind 6: the word at +12.  Both 0 in every shipped record.</summary>
        public int Trailing { get; }

        /// <summary>Kind 3: the script's last record.</summary>
        public bool IsEnd => Kind == 3;

        /// <summary>The record's own size in the entry.</summary>
        public int Bytes => Kind == 1 ? 4 : Kind == 2 ? 8 : Kind == 3 ? 2 : 14;

        public override string ToString() =>
            "step@0x" + Offset.ToString("x") + " kind " + Kind + (Tag != null ? " \"" + Tag + "\"" : "");
    }

    /// <summary>A parsed .ANN: the screen it belongs to and its script.</summary>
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
        /// <summary>The dword at +0x08: 0 on every shipped entry.</summary>
        public int Unknown08 { get; }
        /// <summary>The dword at +0x0C: 0x2AF8 on every shipped entry, not decoded.</summary>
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
        /// Parses a .ANN entry.  The four record kinds have to tile the entry exactly and the script has
        /// to end on the kind-3 record - the two things that make "this is a script" checkable.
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
                int size;
                int value = 0, flags = 0, trailing = 0;
                string tag = null;
                switch (kind)
                {
                    case 1:
                        size = 4;
                        if (at + size > bytes.Length) return Cut(at, size, bytes.Length, label);
                        value = U16(bytes, at + 2);
                        break;
                    case 2:
                        size = 8;
                        if (at + size > bytes.Length) return Cut(at, size, bytes.Length, label);
                        tag = Ascii(bytes, at + 2);
                        trailing = U16(bytes, at + 6);
                        break;
                    case 3:
                        size = 2;
                        break;
                    case 6:
                        size = 14;
                        if (at + size > bytes.Length) return Cut(at, size, bytes.Length, label);
                        value = I32(bytes, at + 2);
                        flags = U16(bytes, at + 6);
                        tag = Ascii(bytes, at + 8);
                        trailing = U16(bytes, at + 12);
                        break;
                    default:
                        return ContentResult<AnnotationFile>.Fail(ContentError.BadFormat,
                            "record kind " + kind + " at 0x" + at.ToString("x") + " is not one of 1, 2, 3, 6",
                            label);
                }

                steps.Add(new AnnotationStep(at, kind, value, flags, tag, trailing));
                at += size;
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
