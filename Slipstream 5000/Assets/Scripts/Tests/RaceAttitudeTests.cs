using NUnit.Framework;
using Slipstream.Game;
using Slipstream.Sim;
using UnityEngine;

namespace Slipstream.Tests
{
    /// <summary>
    /// The craft's attitude is the entity's own 3x3 matrix (docs/formats/records.md, +0x48), not the
    /// direction vector: the cockpit view copies those bytes into its view entity, so the bank the
    /// player sees in a turn is the matrix's up row.  These cases use two matrices measured from a
    /// running Single Race - the spawn attitude, and one frame of a full left turn - so a regression
    /// to "forward with the world's up" fails here.
    /// </summary>
    public class RaceAttitudeTests
    {
        const int PlayerEntity = 10;

        // measured at the spawn of the Arizona Single Race (frame 0 of the run)
        static readonly int[] Level = { 16286, 0, 1776, 24, 16382, -221, -1776, 223, 16286 };

        // measured with the stick at full left, twelve frames later: same forward, banked
        static readonly int[] Banked = { 11950, 11135, -1276, -11183, 11971, -258, 758, 1060, 16332 };

        static RaceState States(int[] attitude)
        {
            var state = new RaceState();
            int at = state.Entities.OffsetOf(PlayerEntity) + 0x48;
            for (int i = 0; i < 9; i++)
            {
                state.Entities.Raw[at + i * 2] = (byte)attitude[i];
                state.Entities.Raw[at + i * 2 + 1] = (byte)(attitude[i] >> 8);
            }
            return state;
        }

        static Vector3 Row(int[] attitude, int first) =>
            new Vector3(attitude[first], attitude[first + 1], attitude[first + 2]).normalized;

        [Test]
        public void TheHeadingIsTheMatrixItself()
        {
            foreach (var attitude in new[] { Level, Banked })
            {
                var state = States(attitude);
                Quaternion heading = RaceSession.HeadingOf(state, PlayerEntity);

                Assert.Less(Vector3.Angle(heading * Vector3.forward, Row(attitude, 6)), 0.1f,
                            "the nose is the matrix's forward row");
                Assert.Less(Vector3.Angle(heading * Vector3.up, Row(attitude, 3)), 0.1f,
                            "the pot is the matrix's up row - that is the bank");
            }
        }

        [Test]
        public void ALevelCraftHasNoBank()
        {
            var state = States(Level);
            Quaternion heading = RaceSession.HeadingOf(state, PlayerEntity);
            Assert.Less(Vector3.Angle(heading * Vector3.up, Vector3.up), 1f,
                        "the spawn attitude is level to within its own quantisation");
        }

        [Test]
        public void ATurningCraftIsBankedByTheMatrixAndNotLevelled()
        {
            var state = States(Banked);
            Quaternion heading = RaceSession.HeadingOf(state, PlayerEntity);
            Vector3 forward = Row(Banked, 6);
            Vector3 levelUp = Vector3.ProjectOnPlane(Vector3.up, forward).normalized;

            Assert.AreEqual(42.9f, Vector3.Angle(heading * Vector3.up, levelUp), 0.5f,
                            "the measured bank of that frame, about the craft's own forward axis");
            Assert.Greater(Vector3.Angle(heading * Vector3.up, levelUp), 30f, "a real bank, not a level view");
        }

        [Test]
        public void ARecordWithoutAnAttitudeFallsBackToItsDirection()
        {
            var state = new RaceState();
            int at = state.Entities.OffsetOf(PlayerEntity) + 0x5A;       // the direction only
            state.Entities.Raw[at] = 0x00;                               // (0, 0, 0x4000) = +Z
            state.Entities.Raw[at + 1] = 0x00;
            state.Entities.Raw[at + 3] = 0x00;
            state.Entities.Raw[at + 4] = 0x40;

            Quaternion heading = RaceSession.HeadingOf(state, PlayerEntity);
            Assert.Less(Vector3.Angle(heading * Vector3.forward, Vector3.forward), 0.1f);
        }
    }
}
