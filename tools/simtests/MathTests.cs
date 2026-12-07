using System;
using System.IO;
using System.Numerics;
using Slipstream.Sim;
using Xunit;

namespace SimTests
{
    /// <summary>
    /// The integer helpers the simulation multiplies with, and the state writer.  The detailed
    /// table/trig suite lives in tools/gameplaytests; what is here is the part the headless runner
    /// depends on, so `dotnet test` alone is enough to trust a build.
    /// </summary>
    public class MathTests
    {
        [Theory]
        [InlineData(0u, 0u)]
        [InlineData(1u, 1u)]
        [InlineData(2u, 1u)]
        [InlineData(3u, 1u)]
        [InlineData(4u, 2u)]
        [InlineData(0xFFFFu, 255u)]
        [InlineData(65535u * 65535u, 65535u)]
        [InlineData(uint.MaxValue, 65535u)]
        public void Sqrt32IsTheExactFloor(uint value, uint expected)
        {
            Assert.Equal(expected, IntegerMath.Sqrt32(value));
        }

        [Fact]
        public void Sqrt64IsTheExactFloorForTheWholeRange()
        {
            Assert.Equal(0u, IntegerMath.Sqrt64(0));
            Assert.Equal(4294967295u, IntegerMath.Sqrt64(ulong.MaxValue));   // the clamp, not 2^32

            for (ulong i = 0; i < 1000; i++)
            {
                ulong v = (ulong)i * i;
                Assert.Equal(i, (ulong)IntegerMath.Sqrt64(v));
            }

            var random = new Random(12345);
            for (int i = 0; i < 200; i++)
            {
                ulong v = (ulong)(random.NextDouble() * ulong.MaxValue);
                ulong r = IntegerMath.Sqrt64(v);
                Assert.True(r * r <= v, "sqrt(" + v + ") = " + r + " overshoots");
                Assert.True((r + 1) * (r + 1) > v, "sqrt(" + v + ") = " + r + " undershoots");
            }
        }

        [Fact]
        public void SnapshotHeaderAndRecordAreTheContracts()
        {
            var state = new SimulationState
            {
                Step = 7,
                Polls = 0x1234567890UL,
                Pc = 0x2CBB3,
                GameClock = 0x1C92480000UL,
                Phase = 0x12,
                Track = 3,
                Laps = 2,
                Countdown = 0xFFFF,
                Drivers = 10,
                Opponents = 9,
                AiPlayer = 0,
                AxisYaw = -16384,
                AxisPitch = 16384,
                AxisRoll = 0,
                FrameDelta = 29,
                DeltaScale = 458,
                InverseDelta = 34,
                RngA = 1,
                RngB = 2,
                RngC = 3,
            };
            state.DriverRecords[0] = 0xAA;
            state.DriverRecords[SimulationState.DriverBytes - 1] = 0xBB;
            state.EntityRecords[17] = 0xCC;

            using var stream = new MemoryStream();
            SnapshotWriter.WriteHeader(stream);
            SnapshotWriter.Write(stream, state);
            byte[] bytes = stream.ToArray();

            Assert.Equal("SLIPSIM", System.Text.Encoding.ASCII.GetString(bytes, 0, 7));
            Assert.Equal(2u, BitConverter.ToUInt32(bytes, 0x08));                    // contract version
            Assert.Equal((uint)SimulationState.RecordSize, BitConverter.ToUInt32(bytes, 0x0C));
            Assert.Equal((uint)SimulationState.Fields.Length, BitConverter.ToUInt32(bytes, 0x10));

            int record = bytes.Length - SimulationState.RecordSize;                  // one record at the end
            Assert.Equal(7u, BitConverter.ToUInt32(bytes, record + 0x000));
            Assert.Equal(0x1234567890UL, BitConverter.ToUInt64(bytes, record + 0x008));
            Assert.Equal(0x1C92480000UL, BitConverter.ToUInt64(bytes, record + 0x018));
            Assert.Equal(0x12u, BitConverter.ToUInt32(bytes, record + 0x020));
            Assert.Equal((ushort)3, BitConverter.ToUInt16(bytes, record + 0x024));
            Assert.Equal((ushort)0xFFFF, BitConverter.ToUInt16(bytes, record + 0x028));
            Assert.Equal((byte)0xAA, bytes[record + 0x040]);
            Assert.Equal((byte)0xBB, bytes[record + 0x040 + SimulationState.DriverBytes - 1]);
            Assert.Equal((byte)0xCC, bytes[record + 0x34c + 17]);
            Assert.Equal(29u, BitConverter.ToUInt32(bytes, record + 0x10E4));
            Assert.Equal(458u, BitConverter.ToUInt32(bytes, record + 0x10E8));
            Assert.Equal(34u, BitConverter.ToUInt32(bytes, record + 0x10EC));
        }
    }
}
