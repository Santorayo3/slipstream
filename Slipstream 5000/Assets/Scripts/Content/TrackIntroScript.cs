// The nnnINT / nnnIN1 .ANN scripts the Championship's track introduction plays.
//
// They share the .ANN header with the track-card scripts (docs/formats/ann.md):
//
//   +0x00 char[8] the screen name, e.g. "CHIINT  " - the .ST<language> stem (0x285f5)
//   +0x08 u32     0 = FACE.SPR + MOUTH_/EYES_/LIDS_/BROWS_, nonzero = FFACE.SPR + F-prefixed (0x5752a)
//   +0x0C u32     zero on every shipped entry
//   +0x10         the script, five record kinds that tile the entry exactly:
//
//     kind 1,  4 bytes: u16 kind, u16 waitMs
//     kind 2,  8 bytes: u16 kind, char[4] tag, u16 trailing (the sample handle 0x5816e patches)
//     kind 3,  2 bytes: u16 kind                    - wait for the voice, then the screen ends
//     kind 4,  4 + n:   u16 kind, u16 length, length bytes of face-animation commands
//     kind 5,  6 bytes: u16 kind, char[4] tag       - a caption with no sample of its own
//
// The screen loop 0x573b7 runs it (docs/formats/track-intro.md): kind 1 waits, kind 2 shows a
// caption and starts its voice sample, kind 4 starts a lip-sync animation slot, kind 5 shows a
// caption, and kind 3 ends the screen once the voice has finished.
using System.Collections.Generic;

namespace Slipstream.Content
{
    /// <summary>One step of a track introduction's caption script.</summary>
    public sealed class TrackIntroStep
    {
        public TrackIntroStep(int offset, int kind, int waitMs, string tag, int faceOffset, int faceLength)
        {
            Offset = offset;
            Kind = kind;
            WaitMs = waitMs;
            Tag = tag;
            FaceOffset = faceOffset;
            FaceLength = faceLength;
        }

        /// <summary>The record's offset in the entry.</summary>
        public int Offset { get; }
        /// <summary>1 wait, 2 caption + voice, 3 end, 4 face animation, 5 caption.</summary>
        public int Kind { get; }
        /// <summary>Kind 1: the delay in milliseconds.  Otherwise 0.</summary>
        public int WaitMs { get; }
        /// <summary>Kind 2 and 5: the 4-character caption tag (a key of the screen's string table).</summary>
        public string Tag { get; }
        /// <summary>Kind 4: where the face-animation command bytes start in the entry.</summary>
        public int FaceOffset { get; }
        /// <summary>Kind 4: the number of face-animation command bytes.</summary>
        public int FaceLength { get; }

        public override string ToString()
        {
            switch (Kind)
            {
                case 1: return "wait " + WaitMs + " ms";
                case 2: return "caption " + Tag + " + voice";
                case 3: return "end";
                case 4: return "face animation (" + FaceLength + " bytes)";
                case 5: return "caption " + Tag;
                default: return "kind " + Kind;
            }
        }
    }

    /// <summary>A parsed nnnINT / nnnIN1 script.</summary>
    public sealed class TrackIntroScript
    {
        public const int HeaderBytes = 0x10;

        TrackIntroScript(string screen, int faceSet, int unknown0C, IReadOnlyList<TrackIntroStep> steps)
        {
            Screen = screen;
            FaceSet = faceSet;
            Unknown0C = unknown0C;
            Steps = steps;
        }

        /// <summary>The screen's name, trimmed - the .ST0/.ST1/.ST2 stem (e.g. "CHIINT").</summary>
        public string Screen { get; }
        /// <summary>
        /// The dword at +0x08: 0 selects FACE.SPR and the MOUTH_/EYES_/LIDS_/BROWS_ families,
        /// nonzero FFACE.SPR and the F-prefixed families (0x5752a -> 0x41c0a's AX argument).
        /// Five of the ten tracks carry 1 (Tokyo, Arizona, Amazon, London, New York).
        /// </summary>
        public int FaceSet { get; }
        /// <summary>The dword at +0x0C: 0 on every shipped entry.</summary>
        public int Unknown0C { get; }
        /// <summary>The steps, in file order.</summary>
        public IReadOnlyList<TrackIntroStep> Steps { get; }

        /// <summary>The caption tags the script names, in order.</summary>
        public IReadOnlyList<string> Tags
        {
            get
            {
                var tags = new List<string>();
                foreach (var step in Steps)
                    if (step.Tag != null) tags.Add(step.Tag);
                return tags;
            }
        }

        /// <summary>
        /// Parses a track introduction script.  The five record kinds have to tile the entry exactly
        /// and the script has to end on the kind-3 record.
        /// </summary>
        public static ContentResult<TrackIntroScript> Parse(byte[] bytes, string label = "track intro")
        {
            if (bytes == null)
                return ContentResult<TrackIntroScript>.Fail(ContentError.TooShort, "no bytes", label);
            if (bytes.Length <= HeaderBytes)
                return ContentResult<TrackIntroScript>.Fail(ContentError.TooShort,
                    "a track introduction header is " + HeaderBytes + " bytes; this entry is " + bytes.Length,
                    label);

            var steps = new List<TrackIntroStep>();
            int at = HeaderBytes;
            while (at < bytes.Length)
            {
                if (at + 2 > bytes.Length)
                    return ContentResult<TrackIntroScript>.Fail(ContentError.SizeMismatch,
                        "a record at 0x" + at.ToString("x") + " is cut short", label);

                int kind = U16(bytes, at);
                int size, wait = 0, faceOffset = 0, faceLength = 0;
                string tag = null;
                switch (kind)
                {
                    case 1:
                        size = 4;
                        if (at + size > bytes.Length) return Cut(at, size, bytes.Length, label);
                        wait = U16(bytes, at + 2);
                        break;
                    case 2:
                        size = 8;
                        if (at + size > bytes.Length) return Cut(at, size, bytes.Length, label);
                        tag = Ascii(bytes, at + 2);
                        break;
                    case 3:
                        size = 2;
                        break;
                    case 4:
                        if (at + 4 > bytes.Length) return Cut(at, 4, bytes.Length, label);
                        faceLength = U16(bytes, at + 2);
                        size = 4 + faceLength;
                        if (at + size > bytes.Length) return Cut(at, size, bytes.Length, label);
                        faceOffset = at + 4;
                        break;
                    case 5:
                        size = 6;
                        if (at + size > bytes.Length) return Cut(at, size, bytes.Length, label);
                        tag = Ascii(bytes, at + 2);
                        break;
                    default:
                        return ContentResult<TrackIntroScript>.Fail(ContentError.BadFormat,
                            "record kind " + kind + " at 0x" + at.ToString("x") +
                            " is not one of 1, 2, 3, 4, 5", label);
                }

                steps.Add(new TrackIntroStep(at, kind, wait, tag, faceOffset, faceLength));
                at += size;
            }

            if (steps.Count == 0 || steps[steps.Count - 1].Kind != 3)
                return ContentResult<TrackIntroScript>.Fail(ContentError.BadFormat,
                    "the script does not end on the kind-3 record", label);

            return ContentResult<TrackIntroScript>.Success(
                new TrackIntroScript(Ascii8(bytes, 0), I32(bytes, 0x08), I32(bytes, 0x0C), steps));
        }

        static ContentResult<TrackIntroScript> Cut(int at, int size, int length, string label) =>
            ContentResult<TrackIntroScript>.Fail(ContentError.SizeMismatch,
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
