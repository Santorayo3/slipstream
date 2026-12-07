using System;
using System.Collections.Generic;
using System.IO;

namespace Slipstream.Sim
{
    public enum TapeEventKind : byte
    {
        KeyMake = 1,
        KeyBreak = 2,
        Mouse = 3,
    }

    /// <summary>One input event of a step: a scan-code make/break or a mouse event.</summary>
    public readonly struct TapeEvent
    {
        public TapeEvent(TapeEventKind kind, byte code, short x, short y, ushort buttons)
        {
            Kind = kind;
            Code = code;
            X = x;
            Y = y;
            Buttons = buttons;
        }

        public TapeEventKind Kind { get; }
        public byte Code { get; }       // scan code for keys, 0 for mouse
        public short X { get; }         // mouse dx
        public short Y { get; }         // mouse dy
        public ushort Buttons { get; }  // mouse button mask for a mouse event

        public override string ToString() =>
            Kind == TapeEventKind.Mouse
                ? "mouse " + X + "," + Y + " b=" + Buttons
                : (Kind == TapeEventKind.KeyMake ? "make " : "break ") + Code.ToString("x2");
    }

    /// <summary>One step of the input/time tape: the frame's delta and the events it was fed.</summary>
    public sealed class TapeStep
    {
        internal TapeStep()
        {
            Events = Array.Empty<TapeEvent>();
            KeyTable = Array.Empty<byte>();
        }

        public uint Step { get; internal set; }
        /// <summary>The guest poll the record was taken at.  Context only; never replayed.</summary>
        public uint Polls { get; internal set; }
        /// <summary><c>[0x12D6C]</c>: the frame delta in ms the original measured.</summary>
        public uint Delta { get; internal set; }
        /// <summary><c>[0x12D70]</c>.</summary>
        public uint DeltaScale { get; internal set; }
        /// <summary><c>[0x12D68]</c>.</summary>
        public uint InverseDelta { get; internal set; }
        public ushort MouseButtons { get; internal set; }
        public short MouseX { get; internal set; }
        public short MouseY { get; internal set; }
        public TapeEvent[] Events { get; internal set; }
        /// <summary>The input module's key table at the capture, kept for diagnosis.</summary>
        public byte[] KeyTable { get; internal set; }
    }

    /// <summary>
    /// Reader for the input/time tape, version 1 (tools/recomp32/tape.h).  The tape says what
    /// the machine was fed; a reimplementation replays these events, not the key table.
    /// </summary>
    public sealed class TapeFile
    {
        public const int MagicLength = 8;
        public const string Magic = "SLIPTAPE";
        public const uint Version = 1;
        public const int HeaderSize = 0x20;
        public const int KeyBytes = 0x108;
        public const int MaxEvents = 8;
        public const int EventSize = 8;
        public const int RecordSize = 0x1C + MaxEvents * EventSize + KeyBytes;   // 356

        readonly List<TapeStep> _steps = new List<TapeStep>();

        public uint FileVersion { get; private set; }
        public IReadOnlyList<TapeStep> Steps => _steps;

        public static TapeFile Load(string path) => Parse(File.ReadAllBytes(path));

        public static TapeFile Parse(byte[] bytes)
        {
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            if (bytes.Length < HeaderSize)
                throw new TapeFormatException("tape is " + bytes.Length + " bytes, the header alone is " + HeaderSize);
            for (int i = 0; i < MagicLength; i++)
                if (bytes[i] != (byte)Magic[i])
                    throw new TapeFormatException("not a tape: magic is not \"" + Magic + "\"");

            uint version = ReadU32(bytes, 0x08);
            if (version != Version)
                throw new TapeFormatException("tape version " + version + ", this reader speaks " + Version);
            int recordSize = (int)ReadU32(bytes, 0x0C);
            if (recordSize != RecordSize)
                throw new TapeFormatException("record size " + recordSize + ", the format says " + RecordSize);
            int keyBytes = (int)ReadU32(bytes, 0x10);
            if (keyBytes != KeyBytes)
                throw new TapeFormatException("key table is " + keyBytes + " bytes, the format says " + KeyBytes);
            int maxEvents = (int)ReadU32(bytes, 0x14);
            if (maxEvents != MaxEvents)
                throw new TapeFormatException("max events " + maxEvents + ", the format says " + MaxEvents);

            int count = (bytes.Length - HeaderSize) / RecordSize;
            if (HeaderSize + count * RecordSize != bytes.Length)
                throw new TapeFormatException("tape is " + (bytes.Length - HeaderSize) +
                                              " bytes of records, not a multiple of " + RecordSize);

            var tape = new TapeFile { FileVersion = version };
            for (int i = 0; i < count; i++)
                tape._steps.Add(ParseStep(bytes, HeaderSize + i * RecordSize));
            return tape;
        }

        static TapeStep ParseStep(byte[] b, int o)
        {
            int eventCount = ReadU16(b, o + 0x1A);
            if (eventCount > MaxEvents)
                throw new TapeFormatException("step " + ReadU32(b, o) + " has " + eventCount +
                                              " events, the format holds " + MaxEvents);

            var events = new TapeEvent[eventCount];
            for (int e = 0; e < eventCount; e++)
            {
                int p = o + 0x1C + e * EventSize;
                events[e] = new TapeEvent(
                    (TapeEventKind)b[p],
                    b[p + 1],
                    (short)ReadU16(b, p + 2),
                    (short)ReadU16(b, p + 4),
                    ReadU16(b, p + 6));
            }

            var keyTable = new byte[KeyBytes];
            Buffer.BlockCopy(b, o + 0x5C, keyTable, 0, KeyBytes);

            return new TapeStep
            {
                Step = ReadU32(b, o + 0x00),
                Polls = ReadU32(b, o + 0x04),
                Delta = ReadU32(b, o + 0x08),
                DeltaScale = ReadU32(b, o + 0x0C),
                InverseDelta = ReadU32(b, o + 0x10),
                MouseButtons = ReadU16(b, o + 0x14),
                MouseX = (short)ReadU16(b, o + 0x16),
                MouseY = (short)ReadU16(b, o + 0x18),
                Events = events,
                KeyTable = keyTable,
            };
        }

        static uint ReadU32(byte[] b, int o) =>
            (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24));

        static ushort ReadU16(byte[] b, int o) => (ushort)(b[o] | (b[o + 1] << 8));
    }

    public sealed class TapeFormatException : Exception
    {
        public TapeFormatException(string message) : base(message) { }
    }
}
