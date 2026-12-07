using Slipstream.Sim;
using Xunit;

namespace SimTests
{
    /// <summary>
    /// The time base (docs/formats/clock.md).  Every expected number is measured from the
    /// reference run: the accumulator value, the 14/15 and 28/29 quantisation, and the two
    /// derived quantities the physics multiplies by.
    /// </summary>
    public class ClockTests
    {
        [Fact]
        public void AccumulatorMatchesTheRecordedFirstFrame()
        {
            var clock = new SimulationClock();
            clock.Tick();
            clock.Tick();

            Assert.Equal(0x1C92480000UL, clock.Accumulator);   // 0x12E54:0x12E58 in the reference run
            Assert.Equal(28u, clock.Milliseconds);
            Assert.Equal(0x92480000u, clock.Fraction);
            Assert.Equal(2L, clock.Retraces);
        }

        [Fact]
        public void OneRetracePerFrameGivesThe1415Sequence()
        {
            var clock = new SimulationClock();
            var deltas = new uint[8];
            for (int i = 0; i < deltas.Length; i++) deltas[i] = clock.Advance(1);

            Assert.Equal(new uint[] { 14, 14, 14, 15, 14, 14, 14, 15 }, deltas);
            Assert.Equal(114u, clock.Milliseconds);
        }

        [Fact]
        public void TwoRetracesPerFrameGivesThe2829Sequence()
        {
            var clock = new SimulationClock();
            var deltas = new uint[4];
            for (int i = 0; i < deltas.Length; i++) deltas[i] = clock.Advance(2);

            Assert.Equal(new uint[] { 28, 29, 28, 29 }, deltas);
        }

        [Theory]
        [InlineData(14u, 196u, 71u)]
        [InlineData(15u, 196u, 66u)]
        [InlineData(28u, 458u, 35u)]
        [InlineData(29u, 458u, 34u)]
        [InlineData(42u, 655u, 23u)]
        [InlineData(43u, 655u, 23u)]
        [InlineData(57u, 917u, 17u)]
        [InlineData(58u, 917u, 17u)]
        public void DerivedQuantitiesMatchTheMeasuredTable(uint delta, uint scale, uint inverse)
        {
            Assert.Equal(scale, SimulationClock.DeltaScaleOf(delta));
            Assert.Equal(inverse, SimulationClock.InverseDeltaOf(delta));
        }

        [Fact]
        public void ZeroDeltaHasNoInverse()
        {
            Assert.Equal(0u, SimulationClock.InverseDeltaOf(0));
        }

        [Fact]
        public void DeltaIsClampedToTheMeasuredWindow()
        {
            var clock = new SimulationClock();
            clock.Skip(1000);
            Assert.Equal(SimulationClock.MinDelta, clock.Advance(1));

            clock.Reset();
            Assert.Equal(SimulationClock.MaxDelta, clock.Advance(500));
            Assert.Equal(SimulationClock.MaxDelta, clock.FrameDelta);
        }

        [Fact]
        public void ZeroRetraceStepKeepsTheLastDelta()
        {
            var clock = new SimulationClock();
            uint first = clock.Advance(1);
            Assert.Equal(first, clock.Advance(0));
            Assert.Equal(1L, clock.Retraces);
        }

        [Fact]
        public void ResetClearsEverything()
        {
            var clock = new SimulationClock();
            clock.Advance(3);
            clock.Reset();

            Assert.Equal(0L, clock.Retraces);
            Assert.Equal(0UL, clock.Accumulator);
            Assert.Equal(0u, clock.FrameDelta);
            Assert.Equal(0u, clock.DeltaScale);
            Assert.Equal(0u, clock.InverseDelta);
            Assert.Equal(14u, clock.Advance(1));
        }
    }
}
