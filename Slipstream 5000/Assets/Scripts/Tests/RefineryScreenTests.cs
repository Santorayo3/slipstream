// The Software Refinery screen's code-derived rules (FUN_000565FE / FUN_00056766,
// docs/formats/mainmenu.md): the two credit tables, the 2000 ms page timer, the PAT PHELAN
// sequence, the 70 Hz depth tween and the rotation/texture-angle steps.
using NUnit.Framework;
using Slipstream.Game;
using UnityEngine;

namespace Slipstream.Tests
{
    public class RefineryScreenTests
    {
        [Test]
        public void TheTwoCreditTablesHoldTheSeventeenEntriesAndTheirTwoLines()
        {
            Assert.AreEqual(17, RefineryScreen.EnglishCredits.Length);
            Assert.AreEqual(17, RefineryScreen.AlternateCredits.Length);
            Assert.AreEqual("Copyright (C) 1995, Gremlin Interactive Ltd\r" +
                            "Copyright (C) 1995, The Software Refinery Ltd",
                            RefineryScreen.EnglishCredits[0]);
            Assert.AreEqual("Product Director\rJames North-Hearn", RefineryScreen.EnglishCredits[16]);
            Assert.AreEqual("Product Director\rPatrick Phelan", RefineryScreen.AlternateCredits[16]);
            Assert.AreSame(RefineryScreen.AlternateCredits, RefineryScreen.Credits(true));
            Assert.AreSame(RefineryScreen.EnglishCredits, RefineryScreen.Credits(false));

            CollectionAssert.AreEqual(
                new[] { "Copyright (C) 1995, Gremlin Interactive Ltd",
                        "Copyright (C) 1995, The Software Refinery Ltd" },
                RefineryScreen.SplitLines(RefineryScreen.EnglishCredits[0]));
            Assert.AreEqual(0, RefineryScreen.SplitLines("").Length);
        }

        [Test]
        public void TheCreditRunAdvancesOnlyAfterTheTimerGoesNegativeAndEndsOnTheLastPage()
        {
            var run = new RefineryScreen.CreditRun(false);
            Assert.AreEqual(0, run.Index);
            Assert.AreEqual(2000, run.RemainingMs);
            run.Tick(1999);
            Assert.AreEqual(0, run.Index, "the timer is still non-negative, so the pointer stays");
            run.Tick(2);
            Assert.AreEqual(1, run.Index);
            Assert.AreEqual(2000, run.RemainingMs);

            for (int page = 1; page < RefineryScreen.EnglishCredits.Length; page++)
            {
                Assert.IsFalse(run.Finished, "page " + page);
                run.Tick(2001);
            }
            Assert.IsTrue(run.Finished, "the empty entry after the last page ends the screen");
            Assert.AreEqual(16, run.Index, "the last credit stays on screen while it is shown");
        }

        [Test]
        public void PatPhelanTogglesTheAlternateCreditsAfterItsNineScanCodes()
        {
            int index = 0;
            foreach (char key in "patphe")
                Assert.IsFalse(RefineryScreen.AdvancePatPhelan(ref index, key));
            Assert.IsFalse(RefineryScreen.AdvancePatPhelan(ref index, 'X'), "a mismatch resets the sequence");
            Assert.AreEqual(0, index);

            bool toggled = false;
            foreach (char key in "PATPHELAN")
                toggled = RefineryScreen.AdvancePatPhelan(ref index, key);
            Assert.IsTrue(toggled);
            Assert.AreEqual(0, index);
        }

        [Test]
        public void TheDepthTweenRunsFrom200To16500Over350TicksAndClampsAt2200()
        {
            var tween = new RefineryScreen.Tween();
            Assert.AreEqual(200f, tween.Value);
            Assert.AreEqual(2200f, tween.Depth, "FUN_00056766 clamps the draw depth to 0x898");

            tween.Advance(0.5f);
            Assert.Greater(tween.Value, 200f);
            Assert.Less(tween.Value, 16500f);

            tween.Advance(4.5f);
            Assert.AreEqual(16500f, tween.Value, "350 ticks at 70 Hz is five seconds");
            Assert.AreEqual(16500f, tween.Depth);
        }

        [Test]
        public void TheRotationStepsAndTextureAngleFollowTheRoutine()
        {
            var rotation = new RefineryScreen.Rotation();
            Assert.AreEqual(1f, rotation[0, 0]);
            Assert.AreEqual(0, rotation.TextureAngle);

            rotation.Advance(14);
            int fraction = ((14 >> 2) * 65536) / 1000;
            Assert.AreEqual(fraction, rotation.LastFraction);
            Assert.AreEqual((0x4000 * fraction) >> 14, rotation.LastAngleUnits);
            Assert.AreEqual((0x5000 * fraction) >> 14, rotation.TextureAngle);

            // the stored row is transposed into Unity's column-vector matrix
            var matrix = rotation.ToUnityMatrix();
            Assert.AreEqual(rotation[0, 2], matrix[2, 0]);
            Assert.AreEqual(rotation[2, 0], matrix[0, 2]);

            // every row of the orthogonalised matrix is still a unit vector
            Assert.AreEqual(1f, new Vector3(rotation[0, 0], rotation[0, 1], rotation[0, 2]).magnitude, 1e-4f);
            Assert.AreEqual(1f, new Vector3(rotation[1, 0], rotation[1, 1], rotation[1, 2]).magnitude, 1e-4f);
            Assert.AreEqual(1f, new Vector3(rotation[2, 0], rotation[2, 1], rotation[2, 2]).magnitude, 1e-4f);
        }

        [Test]
        public void TheRotationMatchesTheOriginalFirstRefineryFrame()
        {
            // Harness state at poll 4,460,000 (the first refinery frame from the identity matrix,
            // delta 43 ms -> fraction 655 -> FUN_00022F48/FUN_00023538 with sin and cos).
            var rotation = new RefineryScreen.Rotation();
            rotation.Advance(43);

            int[] expected =
            {
                16352, 1, -1025,
                -66, 16351, -1024,
                1023, 1026, 16319,
            };
            for (int row = 0; row < 3; row++)
            for (int column = 0; column < 3; column++)
                Assert.AreEqual(expected[row * 3 + column], rotation.Fixed(row, column),
                                "fixed word (" + row + "," + column + ")");
            Assert.AreEqual(818, rotation.TextureAngle, "texture angle after the 655 fraction step");
        }

        [Test]
        public void TextureScrollRowsWrapThePictureAtTheScreenAngles()
        {
            Assert.AreEqual(0, RefineryScreen.TextureScrollRows(0, 200));
            Assert.AreEqual(183, RefineryScreen.TextureScrollRows(15056, 200), "harness angle 15056");
            Assert.AreEqual(197, RefineryScreen.TextureScrollRows(16202, 200), "harness angle 16202");
        }

        [Test]
        public void TheRefineryClockRunsOriginalRetraceFramesAtAnyRenderRate()
        {
            foreach (float rate in new[] { 60f, 144f, 300f })
            {
                var clock = new RefineryScreen.RetraceClock();
                int steps = 0;
                int frames = Mathf.RoundToInt(rate);
                for (int i = 0; i < frames; i++)
                {
                    clock.AddTime(1f / rate);
                    while (clock.TryStep(out int deltaMs))
                    {
                        Assert.That(deltaMs, Is.InRange(14, 15), "one 70 Hz retrace is 14 or 15 ms");
                        steps++;
                    }
                }
                Assert.AreEqual(70, steps, "one second at " + rate + " render fps is 70 original frames");
            }

            var once = new RefineryScreen.RetraceClock();
            once.AddTime(1f);
            int count = 0;
            while (once.TryStep(out _)) count++;
            Assert.AreEqual(70, count);
        }
    }
}
