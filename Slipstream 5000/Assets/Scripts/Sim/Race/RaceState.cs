// One step of a race, as the rules see it.  Everything in here is also in the simulation-state
// contract (docs/sim-contract.md), so a step of the C# race is directly comparable with a step of
// the translation.
//
// The two record tables own the game's own bytes; the scalars are the words the contract names.
// Nothing in here is presentation state, and nothing here is a helper around the rules - the clock
// and the PRNG are part of the state because the original's rules read them.
using System;

namespace Slipstream.Sim
{
    /// <summary>One frame's controls: the three axes and the button bits (GameplayConstants).</summary>
    public readonly struct RaceInput
    {
        public RaceInput(int yaw, int pitch, int roll, int buttons)
        {
            Yaw = yaw;
            Pitch = pitch;
            Roll = roll;
            Buttons = buttons;
        }

        /// <summary>Axis 1 at [0x54420], ±AxisFullScale.</summary>
        public int Yaw { get; }
        /// <summary>Axis 2 at [0x54422], ±AxisFullScale.</summary>
        public int Pitch { get; }
        /// <summary>The button word at [0x54424].</summary>
        public int Roll { get; }
        public int Buttons { get; }

        public bool Has(int mask) => (Buttons & mask) != 0;

        public RaceInput WithButtons(int buttons) => new RaceInput(Yaw, Pitch, Roll, buttons);

        public static RaceInput None => default;

        public override string ToString() =>
            "yaw=" + Yaw + " pitch=" + Pitch + " roll=" + Roll + " buttons=" + Buttons;
    }

    /// <summary>The race state of one frame: the contract's fields, backed by the two record tables.</summary>
    public sealed class RaceState
    {
        /// <summary>[0x543F0]: 0 front end, 0x11 Practice, 0x12 Single Race, 0x13 Championship.</summary>
        public uint Phase;
        /// <summary>[0x543FC].</summary>
        public ushort Track;
        /// <summary>[0x5440E].</summary>
        public ushort Laps;
        /// <summary>[0x54408].</summary>
        public ushort Countdown;
        /// <summary>[0x54440].</summary>
        public ushort Opponents;
        /// <summary>[0x50254]: the game's autopilot instead of the keyboard.</summary>
        public ushort AiPlayer;
        /// <summary>The live axes ([0x54420], [0x54422], [0x54424]).</summary>
        public int AxisYaw;
        public int AxisPitch;
        public int AxisRoll;

        /// <summary>[0x12E54]:0x12E58, the 64-bit clock accumulator.</summary>
        public ulong GameClock;
        /// <summary>[0x12D6C], [0x12D70], [0x12D68].</summary>
        public uint FrameDelta;
        public uint DeltaScale;
        public uint InverseDelta;
        /// <summary>[0x24254], [0x24256], [0x24258].</summary>
        public ushort RngA;
        public ushort RngB;
        public ushort RngC;

        public readonly DriverRecordTable Drivers = new DriverRecordTable();
        public readonly EntityRecordTable Entities = new EntityRecordTable();

        /// <summary>Fills a contract record from this state; <paramref name="step"/> is its index.</summary>
        public SimulationState Snapshot(uint step)
        {
            var st = new SimulationState
            {
                Step = step,
                GameClock = GameClock,
                Phase = Phase,
                Track = Track,
                Laps = Laps,
                Countdown = Countdown,
                Drivers = Drivers.Count,
                Opponents = Opponents,
                AiPlayer = AiPlayer,
                AxisYaw = AxisYaw,
                AxisPitch = AxisPitch,
                AxisRoll = AxisRoll,
                FrameDelta = FrameDelta,
                DeltaScale = DeltaScale,
                InverseDelta = InverseDelta,
                RngA = RngA,
                RngB = RngB,
                RngC = RngC,
            };
            Buffer.BlockCopy(Drivers.Raw, 0, st.DriverRecords, 0, SimulationState.DriverBytes);
            Buffer.BlockCopy(Entities.Raw, 0, st.EntityRecords, 0, SimulationState.EntityBytes);
            return st;
        }

        /// <summary>Copies this state into another one (the previous state, a replay buffer).</summary>
        public void CopyTo(RaceState other)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            if (ReferenceEquals(other, this)) return;
            other.GameClock = GameClock;
            other.Phase = Phase;
            other.Track = Track;
            other.Laps = Laps;
            other.Countdown = Countdown;
            other.Opponents = Opponents;
            other.AiPlayer = AiPlayer;
            other.AxisYaw = AxisYaw;
            other.AxisPitch = AxisPitch;
            other.AxisRoll = AxisRoll;
            other.FrameDelta = FrameDelta;
            other.DeltaScale = DeltaScale;
            other.InverseDelta = InverseDelta;
            other.RngA = RngA;
            other.RngB = RngB;
            other.RngC = RngC;
            other.Drivers.Count = Drivers.Count;
            Buffer.BlockCopy(Drivers.Raw, 0, other.Drivers.Raw, 0, SimulationState.DriverBytes);
            Buffer.BlockCopy(Entities.Raw, 0, other.Entities.Raw, 0, SimulationState.EntityBytes);
        }

        /// <summary>Takes a contract record's state (a load, a replay step, a test fixture).</summary>
        public void Restore(SimulationState st)
        {
            if (st == null) throw new ArgumentNullException(nameof(st));
            GameClock = st.GameClock;
            Phase = st.Phase;
            Track = st.Track;
            Laps = st.Laps;
            Countdown = st.Countdown;
            Opponents = st.Opponents;
            AiPlayer = st.AiPlayer;
            AxisYaw = st.AxisYaw;
            AxisPitch = st.AxisPitch;
            AxisRoll = st.AxisRoll;
            FrameDelta = st.FrameDelta;
            DeltaScale = st.DeltaScale;
            InverseDelta = st.InverseDelta;
            RngA = st.RngA;
            RngB = st.RngB;
            RngC = st.RngC;
            Drivers.Load(st.DriverRecords, 0, st.Drivers);
            Entities.Load(st.EntityRecords, 0);
        }
    }
}
