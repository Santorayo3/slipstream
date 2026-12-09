// The ceiling lights: the strip modes' sibling (docs/formats/trc-geometry.md, "the ceiling lights").
//
// `+0x09` = 0x01 (`FUN_0003F5BE`, reached through `0x3F080[1]`) does not fill the panel at all - it
// builds a block of 146 vertex slots from the panel's four corners (`FUN_0003F3C4` with the descriptor
// at `0x3F810`: 4 corners, 0x92 slots, then the midpoint pairs) and fills **24 quads** out of it:
//
//   * 4 states of 2 quads from the pointers at `0x3F6C0`, then
//   * if `FUN_0001ABCB` returns 3 (measured 3 on CAN's roof panels), 8 states of 2 quads from the
//     pointers at `0x3F6E0`.
//
// Every quad is drawn in `[0x3EFD6]` = 18 except the one whose state is the current phase, which is
// drawn in `[0x3EFDA]` = 47, so the row of lights chases.  The phase is
// `(([0x3F078] & 0x1FFF) ^ 0x1FFF) >> 11`, i.e. 0..3 counting *down* over each 0x2000 window; the clock
// in `[0x3F078]` advances about 1 150 units per frame, which is a 1/16 ms clock (16 000 units a
// second), so a step lasts 2 048/16 000 = 128 ms and the four-step cycle 512 ms.  The eighth-state
// group compares `state & 3`, so two of its quads are lit at a time.
//
// Slots are *not* in dependency order (slots 142..145 are the 1/32 inner corners and are referenced by
// slots 81, 129, ...), so a slot's weights are resolved recursively, which the block allows: there is no
// cycle (checked over all 146 slots).
using System;
using System.Collections.Generic;

namespace Slipstream.Content
{
    /// <summary>
    /// One quad of a ceiling-light fill: four slots of the block, and the state index that decides
    /// whether it is drawn lit.
    /// </summary>
    public readonly struct TrackLightQuad
    {
        public TrackLightQuad(int state, params int[] slots)
        {
            State = state;
            Slots = slots;
        }

        public int State { get; }

        public IReadOnlyList<int> Slots { get; }

        public override string ToString() => "light " + State + " (" + string.Join(",", Slots) + ")";
    }

    /// <summary>
    /// A mode's light pattern: the slot block the quads are drawn from, the quads themselves and the two
    /// palette indices of the fill.
    /// </summary>
    public sealed class TrackLightTable
    {
        /// <summary>The index an unlit quad is filled with: `[0x3EFD6]`, measured 18.</summary>
        public const int BaseIndex = 18;

        /// <summary>The index the lit quad is filled with: `[0x3EFDA]`, measured 47.</summary>
        public const int LitIndex = 47;

        /// <summary>The clock's rate in units per second (`[0x3F078]` advances ~1 150 per frame at ~14 Hz).</summary>
        public const double UnitsPerSecond = 16000.0;

        /// <summary>One phase step - `0x800` units of the 0x2000 window.</summary>
        public const int PhaseStep = 0x800;

        /// <summary>The length of the window the phase wraps in.</summary>
        public const int PhaseWindow = 0x2000;

        TrackLightTable(byte mode, int cornerCount, int blockSize, int[] source, TrackLightQuad[] quads)
        {
            Mode = mode;
            CornerCount = cornerCount;
            BlockSize = blockSize;
            _source = source;
            Quads = quads;
            _slots = new float[blockSize][];
            _resolving = new bool[blockSize];
        }

        public byte Mode { get; }
        public int CornerCount { get; }
        public int BlockSize { get; }
        public IReadOnlyList<TrackLightQuad> Quads { get; }

        /// <summary>Four vertices per quad.</summary>
        public int VertexCount => Quads.Count * 4;

        readonly int[] _source;
        readonly float[][] _slots;
        readonly bool[] _resolving;

        public float[] Lambda(int slot)
        {
            if (slot < 0 || slot >= BlockSize) throw new ArgumentOutOfRangeException(nameof(slot));
            var lambda = _slots[slot];
            if (lambda != null) return lambda;
            if (_resolving[slot]) throw new InvalidOperationException("the light block's slot " + slot + " is circular");
            _resolving[slot] = true;
            lambda = new float[CornerCount];
            if (slot < CornerCount)
            {
                lambda[slot] = 1f;
            }
            else
            {
                int parentA = _source[slot * 2], parentB = _source[slot * 2 + 1];
                if (parentA >= BlockSize || parentB >= BlockSize)
                    throw new InvalidOperationException("the light block's slot " + slot + " names (" + parentA + ", " +
                                                       parentB + "), outside 0.." + (BlockSize - 1));
                var a = Lambda(parentA);
                var b = Lambda(parentB);
                for (int j = 0; j < CornerCount; j++) lambda[j] = (a[j] + b[j]) * 0.5f;
            }
            _slots[slot] = lambda;
            _resolving[slot] = false;
            return lambda;
        }

        /// <summary>The light pattern the flag byte names, or null when the mode is not this one.</summary>
        public static TrackLightTable For(byte mode) => mode == 0x01 ? Ceiling : null;

        /// <summary>
        /// Mode 0x01's block (`0x3F810`, 4 corners and 146 slots) and its quads: the four-state group from
        /// `0x3F6C0` and the eight-state group from `0x3F6E0`.
        /// </summary>
        static readonly TrackLightTable Ceiling = new TrackLightTable(
            0x01, 4, 0x92,
            Words(
            "ffff ffff ffff ffff ffff ffff ffff ffff 0000 0003 0001 0002 0000 0004 0000 0006 " +
            "0004 0006 0001 0005 0001 0009 0005 0009 0007 000a 0008 000b 000a 000c 000d 000b " +
            "000c 0007 000d 0008 0010 0007 0011 0008 0007 0012 0008 0013 0010 0012 0013 0011 " +
            "000c 0010 000d 0011 0010 0018 0011 0019 000c 0018 000d 0019 000c 000e 000d 000f " +
            "000c 001e 000d 001f 000e 001e 000f 001f 000e 000a 000f 000b 000e 0024 000f 0025 " +
            "000a 0024 000b 0025 0003 0004 0002 0005 0004 002a 0003 002a 0005 002b 0002 002b " +
            "002c 002e 002d 002f 002c 0030 002d 0031 002c 0032 002d 0033 002c 0034 002d 0035 " +
            "0032 0034 0033 0035 0030 0032 0031 0033 003a 0032 0033 003b 0030 003a 0031 003b " +
            "0030 002e 0031 002f 0030 0040 0031 0041 002e 0040 002f 0041 0030 0042 0031 0043 " +
            "0040 0042 0041 0043 0040 0044 0041 0045 002e 0044 002f 0045 0000 0007 0001 000a " +
            "0003 002d 008e 008f 008f 0051 008f 0052 0052 0053 008f 0053 0052 0051 0052 0056 " +
            "0056 0051 008e 0051 0059 0051 008e 0059 005a 0051 005a 0059 0059 005b 008e 005b " +
            "004e 004f 004e 0060 004e 0061 0061 0060 004e 0062 0061 0062 0061 0063 0060 0063 " +
            "004f 0060 004f 0068 004f 0069 0068 0069 0060 0068 0068 006c 0060 006c 002f 0002 " +
            "0050 006f 0050 0070 0050 0071 0050 0072 0072 0071 0071 0070 0071 0075 0070 0075 " +
            "0070 006f 0070 0078 0070 0079 0079 0078 0078 006f 0078 007c 007c 006f 0090 0091 " +
            "007f 0091 0080 0091 0081 0091 0080 0081 007f 0080 0080 0084 0084 007f 007f 0090 " +
            "007f 0087 007f 0088 0088 0087 0087 0090 008b 0087 0090 008b 0000 004e 0001 004f " +
            "0002 006f 0003 0050 "),
            new[]
            {
                // 0x3F6C0: state -> 0x3F7C0/0x3F7CA, 0x3F7D4/0x3F7DE, 0x3F7E8/0x3F7F2, 0x3F7FC/0x3F806
                new TrackLightQuad(0, 0x14, 0x16, 0x17, 0x15), new TrackLightQuad(0, 0x36, 0x38, 0x39, 0x37),
                new TrackLightQuad(1, 0x1a, 0x1c, 0x1d, 0x1b), new TrackLightQuad(1, 0x3c, 0x3e, 0x3f, 0x3d),
                new TrackLightQuad(2, 0x20, 0x22, 0x23, 0x21), new TrackLightQuad(2, 0x46, 0x48, 0x49, 0x47),
                new TrackLightQuad(3, 0x26, 0x28, 0x29, 0x27), new TrackLightQuad(3, 0x4a, 0x4c, 0x4d, 0x4b),
                // 0x3F6E0: state -> 0x3F720/0x3F770, 0x3F72A/0x3F77A, ... 0x3F766/0x3F7B6
                new TrackLightQuad(0, 0x8e, 0x5f, 0x64, 0x4e), new TrackLightQuad(0, 0x50, 0x73, 0x82, 0x91),
                new TrackLightQuad(1, 0x5b, 0x5e, 0x65, 0x62), new TrackLightQuad(1, 0x72, 0x74, 0x83, 0x81),
                new TrackLightQuad(2, 0x59, 0x5d, 0x66, 0x61), new TrackLightQuad(2, 0x71, 0x76, 0x85, 0x80),
                new TrackLightQuad(3, 0x5a, 0x5c, 0x67, 0x63), new TrackLightQuad(3, 0x75, 0x77, 0x86, 0x84),
                new TrackLightQuad(4, 0x51, 0x58, 0x6e, 0x60), new TrackLightQuad(4, 0x70, 0x7a, 0x89, 0x7f),
                new TrackLightQuad(5, 0x56, 0x57, 0x6d, 0x6c), new TrackLightQuad(5, 0x79, 0x7b, 0x8a, 0x88),
                new TrackLightQuad(6, 0x52, 0x54, 0x6b, 0x68), new TrackLightQuad(6, 0x78, 0x7d, 0x8c, 0x87),
                new TrackLightQuad(7, 0x53, 0x55, 0x6a, 0x69), new TrackLightQuad(7, 0x7c, 0x7e, 0x8d, 0x8b),
            });

        static int[] Words(string hex)
        {
            var parts = hex.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            var words = new int[parts.Length];
            for (int i = 0; i < parts.Length; i++) words[i] = Convert.ToInt32(parts[i], 16);
            return words;
        }
    }
}