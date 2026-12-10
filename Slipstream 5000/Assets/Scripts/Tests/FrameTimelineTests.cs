using NUnit.Framework;
using Slipstream.Game;

namespace Slipstream.Tests
{
    /// <summary>
    /// The presentation clock's bracket rule (docs/unity-plan.md D2, FrameTimeline).  The machine's
    /// race frames are 71-114 ms apart, so what matters is not the arithmetic but the two
    /// invariants a player feels: the picture never steps backwards when the pair changes, and it
    /// never guesses past the newest frame (a guess is what overshoots and snaps back).
    /// </summary>
    public class FrameTimelineTests
    {
        static readonly double[] Uneven = { 1000, 1071, 1157, 1243, 1314 };

        static float Blended(double[] times, int older, float alpha) =>
            (float)(times[older] + (times[older + 1] - times[older]) * alpha);

        [Test]
        public void TheMomentBetweenTwoFramesGivesThatPairAndTheFraction()
        {
            // 1220 sits inside 1157..1243, 63 ms of 86 in.
            Assert.IsTrue(FrameTimeline.Bracket(Uneven, Uneven.Length, 1220, 0, out int older, out float alpha));
            Assert.AreEqual(2, older, "1157..1243");
            Assert.AreEqual(63.0 / 86.0, alpha, 1e-5);
        }

        [Test]
        public void TheDelayChoosesThePairBehindTheNewestFrame()
        {
            // One interval behind the newest frame: the moment is the second-newest frame exactly.
            double now = Uneven[Uneven.Length - 1];
            double delay = FrameTimeline.Span(Uneven, Uneven.Length);
            Assert.IsTrue(FrameTimeline.Bracket(Uneven, Uneven.Length, now, delay, out int older, out float alpha));
            Assert.AreEqual(Uneven.Length - 2, older);
            Assert.AreEqual(0f, alpha, 1e-6);
        }

        [Test]
        public void TheBlendedSampleIsTheMomentItselfAcrossEveryPairBoundary()
        {
            // Sweep the moment through the whole window: the sample must equal the moment wherever
            // the moment is inside it, so the pair changing - which happens at every frame - cannot
            // move the picture (a discontinuity here is the snap a player reports on a turn).
            for (double at = Uneven[0]; at <= Uneven[Uneven.Length - 1]; at += 1.0)
            {
                Assert.IsTrue(FrameTimeline.Bracket(Uneven, Uneven.Length, at, 0, out int older, out float alpha));
                Assert.AreEqual(at, Blended(Uneven, older, alpha), 0.01, "at " + at);
            }
        }

        [Test]
        public void AMomentPastTheNewestFrameHoldsItRatherThanGuessing()
        {
            Assert.IsTrue(FrameTimeline.Bracket(Uneven, Uneven.Length, 2000, 0, out int older, out float alpha));
            Assert.AreEqual(Uneven.Length - 2, older);
            Assert.AreEqual(1f, alpha);
            Assert.AreEqual(Uneven[Uneven.Length - 1], Blended(Uneven, older, alpha), 1e-4);
        }

        [Test]
        public void AMomentBeforeTheOldestFrameHoldsIt()
        {
            Assert.IsTrue(FrameTimeline.Bracket(Uneven, Uneven.Length, 10, 0, out int older, out float alpha));
            Assert.AreEqual(0, older);
            Assert.AreEqual(0f, alpha);
        }

        [Test]
        public void OneFrameHasNoBracketAndNoSpan()
        {
            Assert.IsFalse(FrameTimeline.Bracket(Uneven, 1, 1000, 0, out _, out _));
            Assert.AreEqual(0.0, FrameTimeline.Span(Uneven, 1));
        }

        [Test]
        public void TheSpanIsTheIntervalOfTheLastTwoFrames()
        {
            Assert.AreEqual(71.0, FrameTimeline.Span(Uneven, Uneven.Length), "1314 - 1243");
        }
    }
}
