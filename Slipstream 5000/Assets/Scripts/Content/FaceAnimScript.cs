// The face-animation bytecode the track introduction's kind-4 script record carries, and the
// static idle/blink program the screen starts (docs/formats/track-intro.md).
//
// One stream is a sequence of u16 opcodes read by FUN_00041da2; operands follow the opcode:
//
//   op 0,  4 bytes: u16 waitMs                 (41edd)
//   op 1,  6 bytes: u32 target                 (41e48, jump)
//   op 2,  6 bytes: u32 target                 (41e4c, loop: jump and remember the return)
//   op 3,  6 bytes: u32 target                 (41e65, spawn a second slot on the same stream)
//   op 4,  6 bytes: u16 layer, u16 delta       (41e73, add to the layer's frame; 0x41f27 wraps >= count to 0)
//   op 5,  2 bytes: stop                       (41ea0)
//   op 6,  6 bytes: u16 layer, u16 frame       (41e8e, set the layer's frame; 0x41f27 wraps >= count to 0)
//   op 7,  6 bytes: u16 low, u16 high          (41ec0, wait a random time in [low, high))
//   op 8,  4 bytes: u16 elapsedMs              (41ea7, wait until the slot's elapsed time is past it)
//
// The targets are addresses in the original: the static idle/blink program at 0x57a29 jumps to
// 0x57a49, an absolute dword.  Every shipped .ANN face stream is a straight timeline (no op 1/2/3)
// ending in op 5, so the port keeps the field raw and interprets targets as offsets into a program
// (TrackIntro.IdleProgram normalises the static program to that form).
//
// The four layers are the reporter's mouth, eyes, lids and brows (docs/formats/track-intro.md).
using System.Collections.Generic;

namespace Slipstream.Content
{
    /// <summary>One command in a face-animation stream.</summary>
    public readonly struct FaceAnimCommand
    {
        public FaceAnimCommand(int offset, int op, int a, int b, int size)
        {
            Offset = offset;
            Op = op;
            A = a;
            B = b;
            Size = size;
        }

        /// <summary>The command's offset, relative to the start of its stream.</summary>
        public int Offset { get; }
        public int Op { get; }
        public int A { get; }
        public int B { get; }
        public int Size { get; }
    }

    /// <summary>Parser for the face-animation command streams.</summary>
    public static class FaceAnimScript
    {
        /// <summary>The four expression layers the stream addresses: mouth, eyes, lids, brows.</summary>
        public const int LayerCount = 4;

        public static int OpcodeSize(int op)
        {
            switch (op)
            {
                case 0: return 4;
                case 1: return 6;
                case 2: return 6;
                case 3: return 6;
                case 4: return 6;
                case 5: return 2;
                case 6: return 6;
                case 7: return 6;
                case 8: return 4;
                default: return 0;
            }
        }

        /// <summary>
        /// Parses the <paramref name="length"/> bytes of a stream starting at <paramref name="start"/>.
        /// The opcodes have to tile the stream exactly and every layer index has to be one of the four.
        /// Target fields are kept raw - every shipped .ANN stream is linear.
        /// </summary>
        public static ContentResult<IReadOnlyList<FaceAnimCommand>> Parse(byte[] bytes, int start, int length,
                                                                        string label = "face script")
        {
            if (bytes == null)
                return ContentResult<IReadOnlyList<FaceAnimCommand>>.Fail(ContentError.TooShort, "no bytes", label);
            if (start < 0 || length < 0 || start + length > bytes.Length)
                return ContentResult<IReadOnlyList<FaceAnimCommand>>.Fail(ContentError.SizeMismatch,
                    "the face script runs from 0x" + start.ToString("x") + " for " + length +
                    " bytes, past the " + bytes.Length + "-byte entry", label);
            if (length == 0)
                return ContentResult<IReadOnlyList<FaceAnimCommand>>.Fail(ContentError.TooShort,
                    "the face script is empty", label);

            var commands = new List<FaceAnimCommand>();
            int at = 0;
            while (at < length)
            {
                if (at + 2 > length)
                    return ContentResult<IReadOnlyList<FaceAnimCommand>>.Fail(ContentError.SizeMismatch,
                        "a command at 0x" + at.ToString("x") + " is cut short", label);

                int op = U16(bytes, start + at);
                int size = OpcodeSize(op);
                if (size == 0)
                    return ContentResult<IReadOnlyList<FaceAnimCommand>>.Fail(ContentError.BadFormat,
                        "face opcode " + op + " at 0x" + at.ToString("x") + " is not one of 0..8", label);
                if (at + size > length)
                    return ContentResult<IReadOnlyList<FaceAnimCommand>>.Fail(ContentError.SizeMismatch,
                        "the op-" + op + " command at 0x" + at.ToString("x") + " needs " + size +
                        " bytes but only " + (length - at) + " are left", label);

                int a = 0, b = 0;
                switch (op)
                {
                    case 0:
                    case 8:
                        a = U16(bytes, start + at + 2);
                        break;
                    case 1:
                    case 2:
                    case 3:
                        a = I32(bytes, start + at + 2);
                        break;
                    case 4:
                    case 6:
                        a = U16(bytes, start + at + 2);
                        b = U16(bytes, start + at + 4);
                        if (a >= FaceAnimScript.LayerCount)
                            return ContentResult<IReadOnlyList<FaceAnimCommand>>.Fail(ContentError.BadFormat,
                                "the op-" + op + " layer " + a + " at 0x" + at.ToString("x") +
                                " is not one of the four expression layers", label);
                        break;
                    case 7:
                        a = U16(bytes, start + at + 2);
                        b = U16(bytes, start + at + 4);
                        break;
                }

                commands.Add(new FaceAnimCommand(at, op, a, b, size));
                at += size;
            }

            return ContentResult<IReadOnlyList<FaceAnimCommand>>.Success(commands);
        }

        static int U16(byte[] b, int o) => b[o] | (b[o + 1] << 8);
        static int I32(byte[] b, int o) => b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24);
    }
}
