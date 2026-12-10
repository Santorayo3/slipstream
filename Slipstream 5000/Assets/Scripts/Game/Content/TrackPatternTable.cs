// The procedural fill of the "road strip" panels (docs/formats/trc-geometry.md, "the strip pattern").
//
// A panel whose flag byte `+0x09` names one of the strip modes is not filled with its own polygon at
// close range.  `FUN_0003F2C8` dispatches on that byte through the table at `0x3F10C`, and every strip
// mode (0x86..0x8B) runs `FUN_0003F32A` first: it projects the panel's own corners into a *block* of
// 64-byte vertex records (`[0x18884]`, one per slot), and `FUN_0001DCF7` fills the rest of the block
// from a word table in the code segment - every generated slot is the **midpoint of two earlier
// slots** (`FUN_0003F4F2` averages the two projected positions), so the block is a dyadic subdivision
// of the panel.  The mode routine then fills three polygons out of that block (`FUN_0003F53B`) and a
// list of short spans (`FUN_00019F48`), all of them *slot* polygons - the fill never touches the
// panel's corners directly.
//
// This file is a transcription of those tables, not a model of the look: the word arrays are the
// block descriptors verbatim (corner count, block size, then the midpoint pairs), and the passes and
// spans are the code tables verbatim.  Measured on the tunnel floor of CAN (slot 0x87A, box 0x6543,
// panel 9, `+0x09` = 0x89) in the running game:
//
//   slot 3 = midpoint(slot 0, slot 1)  ->  x = (-59164 + 62864)/2 = 1850 = 0x073A, exactly the
//   projected x the record held; slots 4, 5, 10 and 11 check out the same way.
//
// and the six spans of that mode come out at constant barycentric `lambda0` = 1/8..6/8, each running
// from `lambda1` = 1/8 to `1 - lambda0`: a staircase of transverse lines across the strip, which is
// the "ramp" the original shows on a tunnel floor.
using System;
using System.Collections.Generic;

namespace Slipstream.Content
{
    /// <summary>One polygon of a strip fill: slot numbers into the block, and which of the two colours it takes.</summary>
    public readonly struct TrackPatternPass
    {
        public TrackPatternPass(bool border, params int[] slots)
        {
            Border = border;
            Slots = slots;
        }

        /// <summary>True when the pass is filled with the block's second material (SDYellow), not the panel's.</summary>
        public bool Border { get; }

        public IReadOnlyList<int> Slots { get; }

        public override string ToString() => (Border ? "border " : "body ") + Slots.Count + " slots";
    }

    /// <summary>
    /// One span of a strip fill: the line between two slots, drawn in the panel's colour plus or minus
    /// one ramp entry (`0x3f06c` for the record whose flag word is zero, `0x3f068` otherwise; measured
    /// 8 and 6 for TrackFloor1, whose body colour is 7).
    /// </summary>
    public readonly struct TrackPatternSpan
    {
        public TrackPatternSpan(int from, int to, int offset)
        {
            From = from;
            To = to;
            Offset = offset;
        }

        public int From { get; }

        public int To { get; }

        /// <summary>The dash's step inside the panel's shade ramp: +1 or -1, from the record's flag word.</summary>
        public int Offset { get; }

        public override string ToString() => "span " + From + ".." + To + " " + Offset.ToString("+0;-0");
    }

    /// <summary>
    /// A strip mode's tables: the block of slots `FUN_0003F32A`/`FUN_0001DCF7` build from the panel's
    /// corners, the polygons `FUN_0003F53B` fills, and the spans `FUN_00019F48` draws.
    /// </summary>
    public sealed class TrackPatternTable
    {
        /// <summary>
        /// The colour of the two border passes, as the 16-byte name the renderer searches the .MAT table
        /// for (`FUN_0001A05F` compares four dwords of each 0x54-byte runtime entry and returns the index;
        /// measured 15 = "SDYellow" on every strip panel of a CAN race).
        /// </summary>
        public const string BorderMaterialName = "SDYellow";

        /// <summary>
        /// How thick a span is, as a fraction of the panel's own lambda0 extent.  The original draws it
        /// one pixel wide on a 320x200 screen, which for a full-width panel is about this fraction; a
        /// *baked* mesh cannot be one pixel wide at every distance, so the thickness is the one
        /// presentation choice this transcription makes (docs/unity-plan.md, Tier B).
        /// </summary>
        public const float SpanThickness = 1f / 256f;

        TrackPatternTable(byte mode, int cornerCount, int blockSize, int[] source, TrackPatternPass[] passes,
                          TrackPatternSpan[] spans)
        {
            Mode = mode;
            CornerCount = cornerCount;
            BlockSize = blockSize;
            _source = source;
            Passes = passes;
            Spans = spans;
            _slots = new float[blockSize][];
        }

        public byte Mode { get; }

        /// <summary>How many corners the panel of this mode must have; the block's first slots are those corners.</summary>
        public int CornerCount { get; }

        /// <summary>How many slots the block holds (the source array has two words per slot from slot 3 on).</summary>
        public int BlockSize { get; }

        public IReadOnlyList<TrackPatternPass> Passes { get; }

        public IReadOnlyList<TrackPatternSpan> Spans { get; }

        readonly int[] _source;
        readonly float[][] _slots;

        /// <summary>The vertices this panel contributes: every pass slot once, and four per span.</summary>
        public int VertexCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < Passes.Count; i++) count += Passes[i].Slots.Count;
                return count + 4 * Spans.Count;
            }
        }

        /// <summary>
        /// The slot's position as weights over the panel's corners: the corners themselves for the first
        /// <see cref="CornerCount"/> slots, and the midpoint of its two parents for every one after that.
        /// </summary>
        public float[] Lambda(int slot)
        {
            if (slot < 0 || slot >= BlockSize) throw new ArgumentOutOfRangeException(nameof(slot));
            var lambda = _slots[slot];
            if (lambda != null) return lambda;
            lambda = new float[CornerCount];
            if (slot < CornerCount)
            {
                lambda[slot] = 1f;
            }
            else
            {
                int a = _source[slot * 2], b = _source[slot * 2 + 1];
                if (a >= slot || b >= slot || a >= BlockSize || b >= BlockSize)
                    throw new InvalidOperationException("the block's slot " + slot + " refers forward (" + a + ", " + b + ")");
                var pa = Lambda(a);
                var pb = Lambda(b);
                for (int j = 0; j < CornerCount; j++) lambda[j] = (pa[j] + pb[j]) * 0.5f;
            }
            _slots[slot] = lambda;
            return lambda;
        }

        /// <summary>
        /// The strip table a panel's flag byte names, or null when the mode's fill has not been read yet.
        /// An unknown mode stays an ordinary flat panel - a guess here would be a rule the original does
        /// not have.
        /// </summary>
        public static TrackPatternTable For(byte mode)
        {
            switch (mode)
            {
                case 0x07: return Mode07;
                case 0x86: return Mode86;
                case 0x87: return Mode87;
                case 0x88: return Mode87;   // FUN_00040E76 is FUN_00040CCC word for word, tables included
                case 0x89: return Mode89;
                case 0x8A: return Mode89;   // 0x4124C..0x41288 is a word-for-word copy of 0x410A0..0x410B8
                case 0x8B: return Mode8B;
                default: return null;
            }
        }

        /// <summary>
        /// Mode 0x86 (`FUN_00040AB8`): the four-corner strip.  Block descriptor at `0x40C18` (4 corners,
        /// 44 slots), passes at `0x40BA4` (0,1,11,6), `0x40BAC` (8,13,2,3), `0x40BB4` (6,11,13,8), spans at
        /// `0x40BBC` (count 15, six-byte records from `0x40BC0`).
        ///
        /// Every pass record is four words (`0x40BA4`..`0x40BC0` holds 0,1,11,6 / 8,13,2,3 / 6,11,13,8,
        /// read off the listing).  The second record's fourth word is the far-left **corner, slot 3**: a
        /// three-slot pass there leaves a triangular hole along one long edge of the panel (measured: 190 of
        /// 3600 samples of the panel uncovered, widest at the far edge, which is a crack that widens with
        /// distance in perspective).  The three passes then tile the panel exactly: the bands v &lt;= 1/8
        /// and v &gt;= 7/8 and the body between them.  Mode 0x89's middle record repeats its third slot
        /// (`0x410AC`/`0x410AE` = 5, 5) - a quad with a doubled corner, i.e. the triangle a three-corner
        /// panel needs - so three slots are that shape exactly.
        /// </summary>
        static readonly TrackPatternTable Mode86 = new TrackPatternTable(
            0x86, 4, 44,
            Words("ffff ffff ffff ffff ffff ffff ffff ffff 0000 0003 0000 0004 0000 0005 0003 0004" +
                  " 0003 0007 0001 0002 0001 0009 0001 000a 0002 0009 0002 000c 0006 000b 0008 000d" +
                  " 0008 000f 000d 000f 000b 000e 0006 000e 0012 000e 000e 0013 0006 0013 0008 0010" +
                  " 0010 000f 000f 0011 0011 000d 0012 000b 0006 0016 0016 0013 0013 0015 0015 000e" +
                  " 000e 0014 0014 0012 0012 001b 001b 000b 0008 0017 0017 0010 0010 0018 0018 000f" +
                  " 000f 0019 0019 0011 0011 001a 001a 000d"),
            new[]
            {
                new TrackPatternPass(true, 0, 1, 11, 6),
                new TrackPatternPass(true, 8, 13, 2, 3),
                new TrackPatternPass(false, 6, 11, 13, 8),
            },
            new[]
            {
                new TrackPatternSpan(28, 36, -1), new TrackPatternSpan(22, 23, +1),
                new TrackPatternSpan(29, 37, -1), new TrackPatternSpan(19, 16, +1),
                new TrackPatternSpan(30, 38, -1), new TrackPatternSpan(21, 24, +1),
                new TrackPatternSpan(31, 39, -1), new TrackPatternSpan(14, 15, +1),
                new TrackPatternSpan(32, 40, -1), new TrackPatternSpan(20, 25, +1),
                new TrackPatternSpan(33, 41, -1), new TrackPatternSpan(18, 17, +1),
                new TrackPatternSpan(34, 42, -1), new TrackPatternSpan(27, 26, +1),
                new TrackPatternSpan(35, 43, -1),
            });

        /// <summary>
        /// Modes 0x89 and 0x8A (`FUN_00040FAA`, `FUN_00041156`): the three-corner strip that draws the
        /// tunnel floors and the start line.  Block descriptor at `0x410DE` (3 corners, 29 slots, words
        /// from `0x410E2`), passes at `0x410A0` (4 slots), `0x410A8` (3), `0x410AE` (4), spans at
        /// `0x410B8` (count 6, records from `0x410BA`).  Beyond that the panel is filled flat with the
        /// panel material's ramp when its projected depth is above 0x29B300 (`CMP EAX,0x29B300`).
        /// </summary>
        static readonly TrackPatternTable Mode89 = new TrackPatternTable(
            0x89, 3, 29,
            Words("ffff ffff ffff ffff ffff ffff 0000 0001 0001 0003 0001 0004 0000 0003 0000 0006" +
                  " 0003 0006 0003 0004 0001 0002 000a 0002 0002 000b 000a 0001 0001 000d 0000 0002" +
                  " 0000 000f 0000 0010 0010 000f 000f 0002 0012 000f 0002 0013 0013 000b 000a 000f" +
                  " 0017 000f 0007 0018 0016 0018 0018 0019 0007 0019"),
            new[]
            {
                new TrackPatternPass(true, 12, 2, 0, 7),
                new TrackPatternPass(true, 1, 14, 5),
                new TrackPatternPass(false, 5, 14, 12, 7),
            },
            new[]
            {
                new TrackPatternSpan(22, 5, +1), new TrackPatternSpan(26, 4, -1),
                new TrackPatternSpan(24, 9, +1), new TrackPatternSpan(27, 3, -1),
                new TrackPatternSpan(25, 8, +1), new TrackPatternSpan(28, 6, -1),
            });

        /// <summary>
        /// Modes 0x87 and 0x88 (`FUN_00040CCC`, `FUN_00040E76`): the other three-corner strip.  Both
        /// routines build the block at `0x40DFE` (3 corners, 29 slots, words from `0x40E02`) and then fill
        /// the passes at `0x40DC2`/`0x40DCA`/`0x40DD0` (0x87) or `0x40F6C`/`0x40F74`/`0x40F7A` (0x88) and
        /// the six spans at `0x40DD8`/`0x40F84` - the two tables are word for word the same, and the
        /// routines differ only in the scratch word the border colour is parked in, so one transcription
        /// serves both modes.
        ///
        /// The passes are the band along the corner0-corner1 edge (`lambda2 &lt;= 1/8`, border, 15/64), the
        /// sliver at corner 2 (`lambda0, lambda2 &lt;= 1/8`, border, 1/64 - the block's slot 5 is
        /// `midpoint(2, 4)`, which is why the pass is a triangle here and a quad in the 4-corner modes) and
        /// the remaining 48/64 (body).  Beyond a projected depth of 0x29B300 the panel is filled flat with
        /// the panel material's ramp (`CMP EAX,0x29B300 / JG`).
        /// </summary>
        static readonly TrackPatternTable Mode87 = new TrackPatternTable(
            0x87, 3, 29,
            Words("ffff ffff ffff ffff ffff ffff 0000 0002 0002 0003 0002 0004 0000 0003 0000 0006" +
                  " 0003 0006 0003 0004 0001 0002 000a 0001 0001 000b 000a 0002 0002 000d 0000 0001" +
                  " 0000 000f 0000 0010 0010 000f 000f 0001 0012 000f 0001 0013 0013 000b 000a 000f" +
                  " 0017 000f 0007 0018 0016 0018 0018 0019 0007 0019"),
            new[]
            {
                new TrackPatternPass(true, 1, 12, 7, 0),
                new TrackPatternPass(true, 2, 5, 14),
                new TrackPatternPass(false, 7, 12, 14, 5),
            },
            new[]
            {
                new TrackPatternSpan(22, 5, +1), new TrackPatternSpan(26, 4, -1),
                new TrackPatternSpan(24, 9, +1), new TrackPatternSpan(27, 3, -1),
                new TrackPatternSpan(25, 8, +1), new TrackPatternSpan(28, 6, -1),
            });

        /// <summary>
        /// Mode 0x8B (`FUN_0004128A`): the four-corner strip **without the spans**.  The block descriptor at
        /// `0x41356` holds 4 corners and only 14 slots (`0x4135A`..`0x41391`, the first ten midpoint pairs of
        /// mode 0x86's block), and the three passes at `0x4133E`/`0x41346`/`0x4134E` are mode 0x86's own
        /// `(0,1,11,6)`, `(8,13,2,3)`, `(6,11,13,8)` - so the fill is the same three polygons and the ramp
        /// dashes are simply absent (the routine never calls `FUN_00019F48`).  Its far branch fills the panel
        /// flat with `EBP = 4`, i.e. it is a quad mode throughout.
        /// </summary>
        static readonly TrackPatternTable Mode8B = new TrackPatternTable(
            0x8B, 4, 14,
            Words("ffff ffff ffff ffff ffff ffff ffff ffff 0000 0003 0000 0004 0000 0005 0003 0004" +
                  " 0003 0007 0001 0002 0001 0009 0001 000a 0002 0009 0002 000c"),
            new[]
            {
                new TrackPatternPass(true, 0, 1, 11, 6),
                new TrackPatternPass(true, 8, 13, 2, 3),
                new TrackPatternPass(false, 6, 11, 13, 8),
            },
            new TrackPatternSpan[0]);

        /// <summary>
        /// Mode 0x07 (`FUN_00040523`): the one fill that draws **nothing but spans**.  It builds the block
        /// at `0x405E2` (4 corners, 44 slots, words from `0x405E6` - a *different* subdivision from mode
        /// 0x86's), then loops over the 16 records at `0x40580` calling `FUN_00019F48` and never calls
        /// `FUN_0003F53B` at all: the panel's own polygon is not filled, so the gaps between the lines show
        /// whatever is behind them, exactly as the original's cleared screen does.
        ///
        /// The records are four closed quadrilaterals of four segments each (`24-23-42-43-24`,
        /// `21-20-39-40-21`, `17-16-35-36-17`, `14-13-32-33-14`), and inside a group the first two segments
        /// carry the flag word 0 and the last two carry 1 - i.e. one shade for the two edges that face one
        /// way and the other shade for the other two, which is what gives the pattern its relief.  The
        /// colour is the current ramp entry +-1 (`FUN_0001a98c` with `EBX = +1` and `-1`), the same pair of
        /// steps the strip modes' spans use.
        ///
        /// CAN is the only track that uses it, on 12 panels: the eight `TrackOuter1` panels of the bridge
        /// (boxes `0x2E40` and `0x2B7A`) and the four `DamSide` panels of the dam (`0x04AE`).
        /// </summary>
        static readonly TrackPatternTable Mode07 = new TrackPatternTable(
            0x07, 4, 44,
            Words("ffff ffff ffff ffff ffff ffff ffff ffff 0000 0003 0000 0004 0000 0005 0001 0002" +
                  " 0001 0007 0001 0008 0009 0006 0009 000a 0009 000b 0009 000c 000c 000b 000a 000b" +
                  " 000b 000f 000a 000f 0006 000a 000a 0012 000a 0013 0012 0013 0006 0012 0016 0012" +
                  " 0006 0016 0003 0004 0003 0019 0002 0007 0002 001b 001c 001a 001c 001d 001c 001e" +
                  " 001c 001f 001e 001f 001e 001d 001e 0022 0022 001d 001a 001d 001d 0025 001d 0026" +
                  " 0025 0026 0025 001a 0025 0029 001a 0029"),
            new TrackPatternPass[0],
            new[]
            {
                // two edges one way, two the other: the closed outlines are the data's own groups
                new TrackPatternSpan(24, 23, +1), new TrackPatternSpan(23, 42, +1),
                new TrackPatternSpan(42, 43, -1), new TrackPatternSpan(43, 24, -1),
                new TrackPatternSpan(21, 20, +1), new TrackPatternSpan(20, 39, +1),
                new TrackPatternSpan(39, 40, -1), new TrackPatternSpan(40, 21, -1),
                new TrackPatternSpan(17, 16, +1), new TrackPatternSpan(16, 35, +1),
                new TrackPatternSpan(35, 36, -1), new TrackPatternSpan(36, 17, -1),
                new TrackPatternSpan(14, 13, +1), new TrackPatternSpan(13, 32, +1),
                new TrackPatternSpan(32, 33, -1), new TrackPatternSpan(33, 14, -1),
            });

        /// <summary>Reads a transcribed word array: four hex digits per word, whitespace separated.</summary>
        static int[] Words(string hex)
        {
            var parts = hex.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            var words = new int[parts.Length];
            for (int i = 0; i < parts.Length; i++) words[i] = Convert.ToInt32(parts[i], 16);
            return words;
        }
    }
}
