using System;

namespace Slipstream.Sim
{
    /// <summary>
    /// The original's time base, measured from the reference run (docs/formats/clock.md).
    ///
    /// The 70 Hz retrace ISR (FUN_00012E3A) advances a 64-bit accumulator: it adds
    /// <see cref="TickUnits"/> to the low dword (<c>[0x12E58]</c>) and, to the high dword
    /// (<c>[0x12E54]</c>, the millisecond reading), adds <see cref="TickMs"/> plus one when the
    /// low dword wrapped.  So one retrace is 14 or 15 ms depending on where the fraction sits,
    /// and the accumulator after two retraces is exactly <c>0x1C92480000</c> - the value the
    /// reference run holds at its first real frame.
    ///
    /// Every frame (FUN_00012E7C..FUN_00012F2C) reads the millisecond dword, subtracts the
    /// previous reading, clamps the difference to [<see cref="MinDelta"/>, <see cref="MaxDelta"/>]
    /// and derives <see cref="DeltaScale"/> and <see cref="InverseDelta"/> from it.  Those three
    /// values are what every gameplay rule multiplies by.
    ///
    /// Nothing here uses UnityEngine, floats or the host clock: a step advances the model by a
    /// whole number of retraces, which is what makes the simulation reproducible.
    /// </summary>
    public sealed class SimulationClock
    {
        public const int RetracesPerSecond = 70;
        /// <summary><c>[0x12D64]</c>: the sub-millisecond amount a retrace adds.</summary>
        public const uint TickUnits = 1227096064;
        /// <summary><c>[0x12D60]</c>: milliseconds a retrace adds, before the carry.</summary>
        public const uint TickMs = 14;
        /// <summary><c>[0x12D60]</c> is also the floor of a frame's delta.</summary>
        public const uint MinDelta = 14;
        /// <summary>The jump clamp FUN_00012E7C applies.</summary>
        public const uint MaxDelta = 1000;
        public const int DefaultStepRetraces = 1;

        uint _milliseconds;
        uint _fraction;

        /// <summary>Retraces elapsed since the clock was reset.</summary>
        public long Retraces { get; private set; }

        /// <summary>The game's millisecond reading, <c>[0x12E54]</c>.</summary>
        public uint Milliseconds => _milliseconds;

        /// <summary>The sub-millisecond dword, <c>[0x12E58]</c>.</summary>
        public uint Fraction => _fraction;

        /// <summary>The millisecond dword of any accumulator value.</summary>
        public static uint MillisecondsOf(ulong accumulator) => (uint)(accumulator >> 32);

        /// <summary>
        /// The accumulator <paramref name="ticks"/> retraces before <paramref name="accumulator"/> -
        /// the exact inverse of <see cref="Tick"/>, so a recorded value can be walked backwards to
        /// ask which frame length produced it.
        /// </summary>
        public static ulong PreviousAccumulator(ulong accumulator, int ticks)
        {
            if (ticks < 0) throw new ArgumentOutOfRangeException(nameof(ticks));
            ulong high = accumulator >> 32;
            ulong low = (uint)accumulator;
            for (int i = 0; i < ticks; i++)
            {
                bool borrow = low < TickUnits;
                high -= TickMs + (borrow ? 1UL : 0UL);
                low = (low - TickUnits) & 0xFFFFFFFFUL;
            }
            return (high << 32) | low;
        }

        /// <summary>The 64-bit accumulator the contract's <c>game_clock</c> field carries.</summary>
        public ulong Accumulator => ((ulong)_milliseconds << 32) | _fraction;

        /// <summary>This frame's delta, <c>[0x12D6C]</c>.</summary>
        public uint FrameDelta { get; private set; }

        /// <summary><c>[0x12D70]</c>, the 16.16 scale the physics multiplies by.</summary>
        public uint DeltaScale { get; private set; }

        /// <summary><c>[0x12D68]</c>, <c>1000 / delta</c>.</summary>
        public uint InverseDelta { get; private set; }

        /// <summary>One retrace ISR tick.</summary>
        public void Tick()
        {
            ulong low = (ulong)_fraction + TickUnits;
            _fraction = (uint)low;
            _milliseconds += TickMs + (low > uint.MaxValue ? 1u : 0u);
            Retraces++;
        }

        /// <summary>
        /// <c>((delta &gt;&gt; 2) &lt;&lt; 16) / 1000</c>, exactly as FUN_00012F2C computes it: the
        /// delta is first floored to a multiple of four, then turned into 16.16.
        /// </summary>
        public static uint DeltaScaleOf(uint delta) => (uint)(((ulong)(delta >> 2) << 16) / 1000UL);

        /// <summary><c>1000 / delta</c>, truncated; zero delta has no inverse and reports 0.</summary>
        public static uint InverseDeltaOf(uint delta) => delta == 0 ? 0u : 1000u / delta;

        /// <summary>Advance by whole retraces and recompute the frame's three values.</summary>
        public uint Advance(int retraces = DefaultStepRetraces)
        {
            if (retraces < 0) throw new ArgumentOutOfRangeException(nameof(retraces));
            if (retraces == 0) return FrameDelta;

            uint before = _milliseconds;
            for (int i = 0; i < retraces; i++) Tick();
            return CompleteFrame(before);
        }

        /// <summary>
        /// Recompute the frame's three values from the millisecond reading a frame started at.
        /// Exposed so a driver that ticks the clock itself (a replay, a tool) gets exactly the
        /// same clamping and derivation as <see cref="Advance"/>.
        /// </summary>
        public uint CompleteFrame(uint millisecondsBefore)
        {
            uint delta = _milliseconds - millisecondsBefore;    // 32-bit subtract, like the guest
            if (delta > MaxDelta) delta = MaxDelta;
            if (delta < MinDelta) delta = MinDelta;

            FrameDelta = delta;
            DeltaScale = DeltaScaleOf(delta);
            InverseDelta = InverseDeltaOf(delta);
            return delta;
        }

        /// <summary>Jump the clock without producing a frame delta (a load or a pause).</summary>
        public void Skip(int retraces)
        {
            if (retraces < 0) throw new ArgumentOutOfRangeException(nameof(retraces));
            for (int i = 0; i < retraces; i++) Tick();
        }

        public void Reset()
        {
            _milliseconds = 0;
            _fraction = 0;
            Retraces = 0;
            FrameDelta = 0;
            DeltaScale = 0;
            InverseDelta = 0;
        }
    }
}
