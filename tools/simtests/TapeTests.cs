using System;
using System.IO;
using Slipstream.Sim;
using Xunit;

namespace SimTests
{
    /// <summary>The input/time tape reader (tools/recomp32/tape.h).</summary>
    public class TapeTests
    {
        [Fact]
        public void RejectsWhatItCannotRead()
        {
            Assert.Throws<TapeFormatException>(() => TapeFile.Parse(new byte[4]));

            byte[] badMagic = SyntheticTape(1);
            badMagic[3] = (byte)'X';
            Assert.Throws<TapeFormatException>(() => TapeFile.Parse(badMagic));

            byte[] badVersion = SyntheticTape(1);
            badVersion[0x08] = 2;
            Assert.Throws<TapeFormatException>(() => TapeFile.Parse(badVersion));

            byte[] truncated = SyntheticTape(2);
            Array.Resize(ref truncated, TapeFile.HeaderSize + TapeFile.RecordSize + 7);
            Assert.Throws<TapeFormatException>(() => TapeFile.Parse(truncated));
        }

        [Fact]
        public void RoundTripsOneStepWithTwoEvents()
        {
            TapeFile tape = TapeFile.Parse(SyntheticTape(1));
            Assert.Equal(1u, tape.FileVersion);
            TapeStep step = Assert.Single(tape.Steps);

            Assert.Equal(7u, step.Step);
            Assert.Equal(0x1234u, step.Polls);
            Assert.Equal(15u, step.Delta);
            Assert.Equal(196u, step.DeltaScale);
            Assert.Equal(66u, step.InverseDelta);
            Assert.Equal((ushort)1, step.MouseButtons);
            Assert.Equal(-3, step.MouseX);
            Assert.Equal(11, step.MouseY);
            Assert.Equal(2, step.Events.Length);
            Assert.Equal(TapeEventKind.KeyMake, step.Events[0].Kind);
            Assert.Equal(0x1Cu, (uint)step.Events[0].Code);
            Assert.Equal(TapeEventKind.Mouse, step.Events[1].Kind);
            Assert.Equal(5, step.Events[1].X);
            Assert.Equal(-2, step.Events[1].Y);
            Assert.Equal(TapeFile.KeyBytes, step.KeyTable.Length);
        }

        /// <summary>
        /// The derived quantities are a rule, not a table: check them against every step of a real
        /// tape.  Set SLIP_REFTAPE to a tape the harness wrote (SLIP_TAPE=...); the test skips
        /// when the file is absent, so a clean checkout still passes.
        /// </summary>
        [Fact]
        public void RealTapeDerivedQuantitiesAreARule()
        {
            string path = Environment.GetEnvironmentVariable("SLIP_REFTAPE");
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;   // nothing recorded here

            TapeFile tape = TapeFile.Load(path);
            Assert.True(tape.Steps.Count > 100, "a useful tape has more than 100 steps");

            int checkedSteps = 0;
            foreach (TapeStep step in tape.Steps)
            {
                if (step.Delta == 0) continue;                              // before the clock starts
                Assert.Equal(SimulationClock.DeltaScaleOf(step.Delta), step.DeltaScale);
                Assert.Equal(SimulationClock.InverseDeltaOf(step.Delta), step.InverseDelta);
                Assert.InRange(step.Delta, SimulationClock.MinDelta, SimulationClock.MaxDelta);

                bool known = step.Delta == 14 || step.Delta == 15 || step.Delta == 28 || step.Delta == 29
                             || step.Delta == 42 || step.Delta == 43 || step.Delta == 57 || step.Delta == 58;
                Assert.True(known, "delta " + step.Delta + " is not a sum of 14/15 ms retraces");
                checkedSteps++;
            }

            Assert.True(checkedSteps > 100, "the clock starts early in a run");
        }

        static byte[] SyntheticTape(int steps)
        {
            var b = new byte[TapeFile.HeaderSize + steps * TapeFile.RecordSize];
            for (int i = 0; i < TapeFile.MagicLength; i++) b[i] = (byte)TapeFile.Magic[i];
            WriteU32(b, 0x08, TapeFile.Version);
            WriteU32(b, 0x0C, TapeFile.RecordSize);
            WriteU32(b, 0x10, TapeFile.KeyBytes);
            WriteU32(b, 0x14, TapeFile.MaxEvents);

            int o = TapeFile.HeaderSize;
            WriteU32(b, o + 0x00, 7);
            WriteU32(b, o + 0x04, 0x1234);
            WriteU32(b, o + 0x08, 15);
            WriteU32(b, o + 0x0C, 196);
            WriteU32(b, o + 0x10, 66);
            b[o + 0x14] = 1;
            b[o + 0x16] = 0xFD;
            b[o + 0x17] = 0xFF;
            b[o + 0x18] = 11;
            b[o + 0x1A] = 2;
            b[o + 0x1C] = (byte)TapeEventKind.KeyMake;
            b[o + 0x1D] = 0x1C;
            b[o + 0x24] = (byte)TapeEventKind.Mouse;
            b[o + 0x26] = 5;
            b[o + 0x28] = 0xFE;
            b[o + 0x29] = 0xFF;
            return b;
        }

        static void WriteU32(byte[] b, int o, uint v)
        {
            b[o] = (byte)v;
            b[o + 1] = (byte)(v >> 8);
            b[o + 2] = (byte)(v >> 16);
            b[o + 3] = (byte)(v >> 24);
        }
    }
}
