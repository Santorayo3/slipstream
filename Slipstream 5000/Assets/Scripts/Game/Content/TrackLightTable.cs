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
//
// The second table here is `+0x09` = 0x8F (`FUN_0003FA5C`, `0x3F10C[15]`): the road cells NEWYORK is
// built from.  It works the same way - a block at `0x3FBE0` (4 corners, 82 slots) and 16 quads from the
// pointers at `0x3FB00`, 8 states of 2 - in the two ends of the record named "SDFloorLight", and unlike
// the other high modes it also fills the panel body first (the walker's own shaded fill).  See
// docs/formats/trc-geometry.md, "The road cells: +0x09 mode 0x8F".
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
        /// <summary>
        /// CAN's "SDOrangeLight" base index (the record's +0x10) - the unlit ceiling-light quad, measured
        /// 18 in the running game's `[0x3EFD6]`.  Each track's own values come from its named record
        /// (`MaterialName`, `TrackMeshGroup.PaletteIndex` / `PaletteTop`); the constants are CAN's.
        /// </summary>
        public const int BaseIndex = 18;

        /// <summary>CAN's "SDOrangeLight" lit index (the runtime +0x14), measured 47 in `[0x3EFDA]`.</summary>
        public const int LitIndex = 47;

        /// <summary>The clock's rate in units per second (`[0x3F078]` advances ~1 150 per frame at ~14 Hz).</summary>
        public const double UnitsPerSecond = 16000.0;

        /// <summary>One phase step - `0x800` units of the 0x2000 window.</summary>
        public const int PhaseStep = 0x800;

        /// <summary>The length of the window the phase wraps in.</summary>
        public const int PhaseWindow = 0x2000;

        TrackLightTable(byte mode, string materialName, bool shadedBody, int cornerCount, int blockSize,
                        int[] source, TrackLightQuad[] quads, bool pulse = false)
        {
            Mode = mode;
            MaterialName = materialName;
            ShadedBody = shadedBody;
            CornerCount = cornerCount;
            BlockSize = blockSize;
            _source = source;
            Quads = quads;
            Pulse = pulse;
            _slots = new float[blockSize][];
            _resolving = new bool[blockSize];
        }

        public byte Mode { get; }
        /// <summary>
        /// The .MAT record whose ramp the two colours are: `FUN_0001A024` looks the name up in the track's
        /// own library at load and `FUN_0001A165` reads its runtime `+0x10` (base) and `+0x14` (top), so
        /// the unlit and lit indices are the record's two ends, not constants.  "SDOrangeLight" for the
        /// ceiling lights (mode 0x01), "SDFloorLight" for the road cells (mode 0x8F).
        /// </summary>
        public string MaterialName { get; }

        /// <summary>
        /// True when the mode itself fills the panel body before its quads: mode 0x8F calls
        /// `FUN_0003F53B(EAX=0, EDX=-1)` first, which is `FUN_0001A711` -> `FUN_0001BA7D`, the walker's
        /// own shaded fill (colour from the panel normal, stippled).  A high mode normally gets no body
        /// from the walker (`FUN_0003948C` calls `FUN_0001995B`), so without this the road panels would
        /// have no surface behind their cells.
        /// </summary>
        public bool ShadedBody { get; }

        /// <summary>
        /// True for mode 0x1E (`FUN_00040865`): the quads take the named record's ramp walked by the
        /// per-frame triangle wave `[0x3F004]` (0.5..0.75 of the ramp, `FUN_0003F26E`), not the two-state
        /// blink of the ceiling lights.  Its colour record is "SDBlueLight".
        /// </summary>
        public bool Pulse { get; }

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

        /// <summary>The light pattern the flag byte names, or null when the mode is not one of the three.</summary>
        public static TrackLightTable For(byte mode)
        {
            switch (mode)
            {
                case 0x01: return Ceiling;
                case 0x1E: return Refuel;
                case FloorMode: return Floor;
                default: return null;
            }
        }

        /// <summary>The road-cell mode: `0x3F10C[15]` = `FUN_0003FA5C` (`+0x09` = 0x8F).</summary>
        public const byte FloorMode = 0x8F;

        /// <summary>
        /// Mode 0x01's block (`0x3F810`, 4 corners and 146 slots) and its quads: the four-state group from
        /// `0x3F6C0` and the eight-state group from `0x3F6E0`.
        /// </summary>
        static readonly TrackLightTable Ceiling = new TrackLightTable(
            0x01, "SDOrangeLight", false, 4, 0x92,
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

        /// <summary>
        /// Mode 0x8F (`FUN_0003FA5C`, `0x3F10C[15]`): the road cells.  NEWYORK's 41 `TrackFloor1` panels,
        /// its `TrackWall1` walls and 45 of its `Cage Inside` panels run it.  The routine first calls
        /// `FUN_0003F53B(EAX=0, EDX=-1)` = `FUN_0001A711`, the walker's own shaded body fill (colour from
        /// the panel normal, stippled - the same surface an ordinary panel gets), then fills **16 quads**
        /// out of the block at `0x3FBE0` (4 corners, 0x52 = 82 slots): eight states of two quads from the
        /// pointer table at `0x3FB00` (`0x3FB40`/`0x3FB90`, `0x3FB4A`/`0x3FB9A`, ... `0x3FB86`/`0x3FBD6`),
        /// every one in `SDFloorLight`'s base index and the ones whose `state & 3` is the animation phase
        /// in its top index - the same `(([0x3F078] & 0x1FFF) ^ 0x1FFF) >> 11` phase the ceiling lights use
        /// (`0x3FA95`..`0x3FAA7`), and the same `CMP EBX, ECX` after `AND ECX, 3` (`0x3FAB5`..`0x3FAC0`).
        /// Beyond a projected depth of `0x1A0FE0` the routine returns without drawing anything
        /// (`0x3FA5C`), the same far branch the other modes have.
        /// </summary>
        static readonly TrackLightTable Floor = new TrackLightTable(
            FloorMode, "SDFloorLight", true, 4, 0x52,
            Words(
            "ffff ffff ffff ffff ffff ffff ffff ffff 0000 0003 0000 0004 0000 0005 0000 0006 " +
            "0000 0007 0001 0002 0001 0009 0001 000a 0001 000b 0001 000c 0000 0001 0000 000e " +
            "0000 000f 0000 0010 000f 0010 000e 000f 0013 000f 000e 0013 0001 000e 0016 000e " +
            "000e 0017 0016 0017 0001 0016 001a 0016 0001 001a 0008 000d 0008 001d 0008 001e " +
            "0008 001f 001e 001f 001d 001e 001e 0022 0022 001d 000d 001d 001d 0025 001d 0026 " +
            "0025 0026 000d 0025 0025 0029 0029 000d 0003 0004 0003 002c 0003 002d 0003 002e " +
            "0009 0002 0002 0030 0002 0031 0002 0032 0002 0003 0003 0034 0003 0035 0003 0036 " +
            "0036 0035 0034 0035 0039 0035 0034 0039 0002 0034 0034 003c 003d 0034 003c 003d " +
            "0002 003c 003c 0040 0002 0040 002f 0033 002f 0043 002f 0044 0043 0044 0044 0045 " +
            "0044 0046 0043 0046 0033 0043 004a 0043 0043 004b 004a 004b 0033 004a 004e 004a " +
            "0033 004e 002f 0045 "),
            new[]
            {
                // 0x3FB00: state -> 0x3FB40/0x3FB90, 0x3FB4A/0x3FB9A, ... 0x3FB86/0x3FBD6
                new TrackLightQuad(0, 0x00, 0x11, 0x20, 0x08), new TrackLightQuad(0, 0x2f, 0x51, 0x37, 0x03),
                new TrackLightQuad(1, 0x10, 0x12, 0x21, 0x1f), new TrackLightQuad(1, 0x45, 0x47, 0x38, 0x36),
                new TrackLightQuad(2, 0x0f, 0x14, 0x23, 0x1e), new TrackLightQuad(2, 0x44, 0x48, 0x3a, 0x35),
                new TrackLightQuad(3, 0x13, 0x15, 0x24, 0x22), new TrackLightQuad(3, 0x46, 0x49, 0x3b, 0x39),
                new TrackLightQuad(4, 0x0e, 0x18, 0x27, 0x1d), new TrackLightQuad(4, 0x43, 0x4c, 0x3e, 0x34),
                new TrackLightQuad(5, 0x17, 0x19, 0x28, 0x26), new TrackLightQuad(5, 0x4b, 0x4d, 0x3f, 0x3d),
                new TrackLightQuad(6, 0x16, 0x1b, 0x2a, 0x25), new TrackLightQuad(6, 0x4a, 0x4f, 0x41, 0x3c),
                new TrackLightQuad(7, 0x1a, 0x1c, 0x2b, 0x29), new TrackLightQuad(7, 0x4e, 0x50, 0x42, 0x40),
            });

        /// <summary>
        /// Mode 0x1E (`FUN_00040865`, `0x3F080[0x1E]`): eight quads of the refuel bays over the panel's own
        /// shaded body fill.  The block at `0x4097C` is 4 corners and 78 slots - the first 78 slots of
        /// mode 0x01's 146-slot subdivision, word for word - and the eight polygon lists at
        /// `0x4092C`..`0x40972` (each 10 bytes: u16 count 4, then four slots) are
        /// (20,22,23,21), (54,56,57,55), (26,28,29,27), (60,62,63,61), (32,34,35,33), (70,72,73,71),
        /// (38,40,41,39), (74,76,77,75).  Every one is filled by `FUN_00019F0A` in `[0x3F004]`, the
        /// per-frame value `FUN_0003F26E` interpolates between "SDBlueLight"'s base and top
        /// (`FUN_0001A024`/`FUN_0001A165`, looked up from the name at `0x3F20C`): the clock `[0x3F078]`
        /// masked to 0x3FFF, folded at 0x2000, halved and offset by 0x2000, then walked over the ramp
        /// (`64 + (79 - 64) * value >> 14`, i.e. palette 71..75 on CHICAGO).  Measured: CHICAGO 12 panels,
        /// LONDON 12, HAWAII 21, TOKYO 14, NEWYORK 10.
        /// </summary>
        static readonly TrackLightTable Refuel = new TrackLightTable(
            0x1E, "SDBlueLight", false, 4, 78,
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
            "0040 0042 0041 0043 0040 0044 0041 0045 002e 0044 002f 0045"),
            new[]
            {
                new TrackLightQuad(0, 20, 22, 23, 21), new TrackLightQuad(0, 54, 56, 57, 55),
                new TrackLightQuad(0, 26, 28, 29, 27), new TrackLightQuad(0, 60, 62, 63, 61),
                new TrackLightQuad(0, 32, 34, 35, 33), new TrackLightQuad(0, 70, 72, 73, 71),
                new TrackLightQuad(0, 38, 40, 41, 39), new TrackLightQuad(0, 74, 76, 77, 75),
            }, true);

        static int[] Words(string hex)
        {
            var parts = hex.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            var words = new int[parts.Length];
            for (int i = 0; i < parts.Length; i++) words[i] = Convert.ToInt32(parts[i], 16);
            return words;
        }
    }
}