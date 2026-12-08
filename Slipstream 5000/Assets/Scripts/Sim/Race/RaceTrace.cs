// Reader for the simulation-state stream, version 2 (docs/sim-contract.md).
//
// The stream is what the harness writes (`SLIP_SIM_SNAPSHOT`) and what the C# race writes
// (SimulationState + SnapshotWriter); this reader is how the race scene shows a *measured* race
// before the vehicle update is transcribed, and how a test compares a replay with a capture.
//
// The header is self-describing, so the reader takes the fields it knows by name and ignores the
// rest - a later version can add a field without breaking this one.
using System;
using System.IO;
using System.Text;

namespace Slipstream.Sim
{
    /// <summary>One captured race, read back from a .simrec file.</summary>
    public sealed class RaceTrace
    {
        readonly byte[] _bytes;
        readonly int _recordStart;
        readonly int _recordSize;
        readonly int _count;

        RaceTrace(byte[] bytes, int recordStart, int recordSize, int count, uint version)
        {
            _bytes = bytes;
            _recordStart = recordStart;
            _recordSize = recordSize;
            _count = count;
            Version = version;
        }

        public uint Version { get; }
        public int Count => _count;

        public static RaceTrace Load(string path)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            return Parse(File.ReadAllBytes(path));
        }

        public static RaceTrace Parse(byte[] bytes)
        {
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            if (bytes.Length < 0x18) throw new InvalidDataException("the stream is " + bytes.Length + " bytes; the header alone is 24");

            var magic = Encoding.ASCII.GetString(bytes, 0, 8);
            if (!magic.StartsWith(SnapshotWriter.Magic, StringComparison.Ordinal))
                throw new InvalidDataException("not a simulation state stream: magic is \"" + magic.TrimEnd('\0') + "\"");

            uint version = U32(bytes, 0x08);
            int recordSize = (int)U32(bytes, 0x0C);
            int fieldCount = (int)U32(bytes, 0x10);
            if (version != SnapshotWriter.Version)
                throw new InvalidDataException("stream version " + version + ", this reader speaks " + SnapshotWriter.Version);
            if (recordSize != SimulationState.RecordSize)
                throw new InvalidDataException("record size " + recordSize + ", the contract says " + SimulationState.RecordSize);
            if (fieldCount <= 0 || fieldCount > 256)
                throw new InvalidDataException("field count " + fieldCount);

            int at = 0x18;
            for (int i = 0; i < fieldCount; i++)
            {
                if (at + 12 > bytes.Length) throw new InvalidDataException("the field table runs past the end");
                int nameLength = U16(bytes, at + 8);
                at += 12 + nameLength;
                at += (4 - (nameLength & 3)) & 3;
            }
            if (at > bytes.Length) throw new InvalidDataException("the field table runs past the end");

            int count = (bytes.Length - at) / recordSize;
            if (at + count * recordSize != bytes.Length)
                throw new InvalidDataException("the stream holds " + (bytes.Length - at) +
                                               " bytes of records, not a multiple of " + recordSize);
            return new RaceTrace(bytes, at, recordSize, count, version);
        }

        /// <summary>The contract record at <paramref name="index"/>, context fields included.</summary>
        public SimulationState RecordAt(int index)
        {
            if (index < 0 || index >= _count) throw new ArgumentOutOfRangeException(nameof(index));
            int o = _recordStart + index * _recordSize;
            var st = new SimulationState
            {
                Step = U32(_bytes, o + 0x000),
                Polls = U64(_bytes, o + 0x008),
                Pc = U32(_bytes, o + 0x010),
                GameClock = U64(_bytes, o + 0x018),
                Phase = U32(_bytes, o + 0x020),
                Track = U16(_bytes, o + 0x024),
                Laps = U16(_bytes, o + 0x026),
                Countdown = U16(_bytes, o + 0x028),
                Drivers = U16(_bytes, o + 0x02A),
                Opponents = U16(_bytes, o + 0x02C),
                AiPlayer = U16(_bytes, o + 0x02E),
                AxisYaw = I32(_bytes, o + 0x030),
                AxisPitch = I32(_bytes, o + 0x034),
                AxisRoll = I32(_bytes, o + 0x038),
                FrameDelta = U32(_bytes, o + 0x10E4),
                DeltaScale = U32(_bytes, o + 0x10E8),
                InverseDelta = U32(_bytes, o + 0x10EC),
                RngA = U16(_bytes, o + 0x10F0),
                RngB = U16(_bytes, o + 0x10F2),
                RngC = U16(_bytes, o + 0x10F4),
            };
            Buffer.BlockCopy(_bytes, o + 0x040, st.DriverRecords, 0, SimulationState.DriverBytes);
            Buffer.BlockCopy(_bytes, o + 0x34C, st.EntityRecords, 0, SimulationState.EntityBytes);
            return st;
        }

        /// <summary>The record at <paramref name="index"/> as a race state.</summary>
        public RaceState StateAt(int index)
        {
            var state = new RaceState();
            state.Restore(RecordAt(index));
            return state;
        }

        public ulong PollsAt(int index)
        {
            if (index < 0 || index >= _count) throw new ArgumentOutOfRangeException(nameof(index));
            return U64(_bytes, _recordStart + index * _recordSize + 0x008);
        }

        /// <summary>The first record whose phase is a race (0x11/0x12/0x13), or -1.</summary>
        public int FirstRaceIndex()
        {
            for (int i = 0; i < _count; i++)
            {
                uint phase = U32(_bytes, _recordStart + i * _recordSize + 0x020);
                if (phase == GameplayConstants.RaceModePractice || phase == GameplayConstants.RaceModeSingleRace ||
                    phase == GameplayConstants.RaceModeChampionship)
                    return i;
            }
            return -1;
        }

        /// <summary>The first record of a loaded race: a driver record with its slot already written.</summary>
        public int FirstDrivenRaceIndex()
        {
            for (int i = 0; i < _count; i++)
            {
                int o = _recordStart + i * _recordSize;
                if (U16(_bytes, o + 0x02A) == 0) continue;
                if (U16(_bytes, o + 0x040 + 0x28) == 0) continue;      // driver 0's slot
                return i;
            }
            return -1;
        }

        static uint U32(byte[] b, int o) => (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24));
        static ushort U16(byte[] b, int o) => (ushort)(b[o] | (b[o + 1] << 8));
        static int I32(byte[] b, int o) => (int)U32(b, o);
        static ulong U64(byte[] b, int o) => U32(b, o) | ((ulong)U32(b, o + 4) << 32);
    }
}
