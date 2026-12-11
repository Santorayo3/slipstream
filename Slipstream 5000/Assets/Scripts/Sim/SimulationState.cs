// The simulation-state contract, version 2 - the C# end of the wire format that
// tools/recomp32/simstate.h defines and the harness writes with SLIP_SIM_SNAPSHOT.
// The byte map and the semantics are in docs/sim-contract.md.
//
// This file is deliberately Unity-free (System.IO only): the Unity project compiles it as an
// asset, and tools/simstub links the very same file to prove the format from outside Unity.
using System;
using System.IO;
using System.Text;

namespace Slipstream.Sim
{
    public enum SimKind : ushort { U8 = 1, U16 = 2, U32 = 3, I16 = 4, I32 = 5, U64 = 6, Bytes = 7 }

    [Flags]
    public enum SimFlags : ushort { None = 0, Context = 1 }   // Context: written, never compared

    public readonly struct SimField
    {
        public readonly SimKind Kind;
        public readonly ushort Count;
        public readonly uint Offset;
        public readonly SimFlags Flags;
        public readonly string Name;

        public SimField(SimKind kind, ushort count, uint offset, SimFlags flags, string name)
        {
            Kind = kind; Count = count; Offset = offset; Flags = flags; Name = name;
        }
    }

    /// <summary>One simulation step, exactly the fields the harness records.</summary>
    public sealed class SimulationState
    {
        public const int DriverCount = 10;
        public const int DriverStride = 0x4e;
        public const int DriverBytes = DriverCount * DriverStride;    // 780
        public const int EntityCount = 64;
        public const int EntityStride = 0xae;
        public const int EntityBytes = EntityCount * EntityStride;    // 11136
        public const int EntitiesRaw = 0x34c;
        public const int FrameDeltaOffset = EntitiesRaw + EntityBytes;      // the v2 block follows the arrays
        public const int RecordSize = (FrameDeltaOffset + 0x12 + 15) & ~15; // 0x2ee0 at 64 records

        public uint Step;
        public ulong Polls;          // context: the harness clock
        public uint Pc;              // context: the guest pc at the capture
        public ulong GameClock;      // the 64-bit accumulator at 0x12e54:0x12e58 (hi:lo)
        public uint Phase;           // [0x543f0] race mode (0 = front end, 0x11/0x12/0x13)
        public ushort Track;         // [0x543fc]
        public ushort Laps;          // [0x5440e]
        public ushort Countdown;     // [0x54408]
        public ushort Drivers;       // word at 0x54444: how many driver records exist
        public ushort Opponents;     // [0x54440]
        public ushort AiPlayer;      // [0x50254]
        public int AxisYaw;          // [0x54420]
        public int AxisPitch;        // [0x54422]
        public int AxisRoll;         // [0x54424]
        public byte[] DriverRecords = new byte[DriverBytes];
        public byte[] EntityRecords = new byte[EntityBytes];
        public uint FrameDelta;      // [0x12d6c] delta ms of this frame
        public uint DeltaScale;      // [0x12d70] ((delta >> 2) << 16) / 1000
        public uint InverseDelta;    // [0x12d68] 1000 / delta
        public ushort RngA;          // [0x24254]
        public ushort RngB;          // [0x24256]
        public ushort RngC;          // [0x24258]

        public static readonly SimField[] Fields =
        {
            new SimField(SimKind.U32,   1,          0x000, SimFlags.None,    "step"),
            new SimField(SimKind.U64,   1,          0x008, SimFlags.Context, "polls"),
            new SimField(SimKind.U32,   1,          0x010, SimFlags.Context, "pc"),
            new SimField(SimKind.U64,   1,          0x018, SimFlags.None,    "game_clock"),
            new SimField(SimKind.U32,   1,          0x020, SimFlags.None,    "phase"),
            new SimField(SimKind.U16,   1,          0x024, SimFlags.None,    "track"),
            new SimField(SimKind.U16,   1,          0x026, SimFlags.None,    "laps"),
            new SimField(SimKind.U16,   1,          0x028, SimFlags.None,    "countdown"),
            new SimField(SimKind.U16,   1,          0x02a, SimFlags.None,    "drivers"),
            new SimField(SimKind.U16,   1,          0x02c, SimFlags.None,    "opponents"),
            new SimField(SimKind.U16,   1,          0x02e, SimFlags.None,    "ai_player"),
            new SimField(SimKind.I32,   1,          0x030, SimFlags.None,    "axis_yaw"),
            new SimField(SimKind.I32,   1,          0x034, SimFlags.None,    "axis_pitch"),
            new SimField(SimKind.I32,   1,          0x038, SimFlags.None,    "axis_roll"),
            new SimField(SimKind.Bytes, DriverBytes, 0x040, SimFlags.None,   "driver_records"),
            new SimField(SimKind.Bytes, EntityBytes, EntitiesRaw, SimFlags.None, "entity_records"),
            new SimField(SimKind.U32,   1,          FrameDeltaOffset, SimFlags.None, "frame_delta"),
            new SimField(SimKind.U32,   1,          FrameDeltaOffset + 4, SimFlags.None,  "delta_scale"),
            new SimField(SimKind.U32,   1,          FrameDeltaOffset + 8, SimFlags.None,  "inverse_delta"),
            new SimField(SimKind.U16,   1,          FrameDeltaOffset + 0xc, SimFlags.None, "rng_a"),
            new SimField(SimKind.U16,   1,          FrameDeltaOffset + 0xe, SimFlags.None, "rng_b"),
            new SimField(SimKind.U16,   1,          FrameDeltaOffset + 0x10, SimFlags.None, "rng_c"),
        };
    }

    /// <summary>Writes the versioned stream: header (magic, version, field table) then records.</summary>
    public static class SnapshotWriter
    {
        public const string Magic = "SLIPSIM";
        public const uint Version = 2;

        public static void WriteHeader(Stream s)
        {
            var w = new BinaryWriter(s, Encoding.ASCII, leaveOpen: true);
            var magic = Encoding.ASCII.GetBytes(Magic);
            w.Write(magic);                       // "SLIPSIM" plus its NUL, 8 bytes
            w.Write(new byte[8 - magic.Length]);
            w.Write(Version);
            w.Write((uint)SimulationState.RecordSize);
            w.Write((uint)SimulationState.Fields.Length);
            w.Write(0u);
            foreach (var f in SimulationState.Fields)
            {
                var name = Encoding.ASCII.GetBytes(f.Name);
                w.Write((ushort)f.Kind);
                w.Write(f.Count);
                w.Write(f.Offset);
                w.Write((ushort)name.Length);
                w.Write((ushort)f.Flags);
                w.Write(name);
                w.Write(new byte[(4 - (name.Length & 3)) & 3]);
            }
            w.Flush();
        }

        public static void Write(Stream s, SimulationState st)
        {
            var rec = new byte[SimulationState.RecordSize];
            Put(rec, 0x000, st.Step);
            Put(rec, 0x008, st.Polls);
            Put(rec, 0x010, st.Pc);
            Put(rec, 0x018, st.GameClock);
            Put(rec, 0x020, st.Phase);
            Put(rec, 0x024, st.Track);
            Put(rec, 0x026, st.Laps);
            Put(rec, 0x028, st.Countdown);
            Put(rec, 0x02a, st.Drivers);
            Put(rec, 0x02c, st.Opponents);
            Put(rec, 0x02e, st.AiPlayer);
            Put(rec, 0x030, st.AxisYaw);
            Put(rec, 0x034, st.AxisPitch);
            Put(rec, 0x038, st.AxisRoll);
            Buffer.BlockCopy(st.DriverRecords, 0, rec, 0x040, SimulationState.DriverBytes);
            Buffer.BlockCopy(st.EntityRecords, 0, rec, SimulationState.EntitiesRaw, SimulationState.EntityBytes);
            Put(rec, SimulationState.FrameDeltaOffset, st.FrameDelta);
            Put(rec, SimulationState.FrameDeltaOffset + 4, st.DeltaScale);
            Put(rec, SimulationState.FrameDeltaOffset + 8, st.InverseDelta);
            Put(rec, SimulationState.FrameDeltaOffset + 0xc, st.RngA);
            Put(rec, SimulationState.FrameDeltaOffset + 0xe, st.RngB);
            Put(rec, SimulationState.FrameDeltaOffset + 0x10, st.RngC);
            s.Write(rec, 0, rec.Length);
        }

        static void Put(byte[] b, int off, uint v) => BitConverter.GetBytes(v).CopyTo(b, off);
        static void Put(byte[] b, int off, int v) => BitConverter.GetBytes(v).CopyTo(b, off);
        static void Put(byte[] b, int off, ushort v) => BitConverter.GetBytes(v).CopyTo(b, off);
        static void Put(byte[] b, int off, ulong v) => BitConverter.GetBytes(v).CopyTo(b, off);
    }
}





