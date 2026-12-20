using NUnit.Framework;
using Slipstream.Game;

namespace Slipstream.Tests
{
    /// <summary>
    /// The race's sound rules (docs/race-screen.md section 15).  Every expectation is the original's
    /// own number: the id table at `0x4b7c4` (1-based, `[0x4b7c4 + 4*id] = 0x4b004 + 4*slot`),
    /// `FUN_00021f87`'s distance, and `FUN_0004b769`'s volume, which is linear from 0x7fff at the
    /// listener to 0 at 0x11df0.
    /// </summary>
    public class RaceAudioTests
    {
        /// <summary>
        /// The 16 ids `FUN_0004b92a` is called with, and the name slot each one names.  Read from the
        /// image: `[0x4b7c8]` is `0x4b018` (slot 5, CRASH.SMP), `[0x4b7d4]` is `0x4b038` (slot 13,
        /// WATERHIT.SMP - the "8 for water" the collision code at 0x50ab6 chooses) and `[0x4b804]` is
        /// `0x4b05c` (slot 22, AMBLER.SMP).
        /// </summary>
        [Test]
        public void TheIdTableIsTheOriginals()
        {
            Assert.AreEqual(5, RaceAudio.SlotOfId(1));      // CRASH.SMP
            Assert.AreEqual(3, RaceAudio.SlotOfId(2));      // SCRAPE2.SMP
            Assert.AreEqual(4, RaceAudio.SlotOfId(3));      // SCRAPE1.SMP
            Assert.AreEqual(6, RaceAudio.SlotOfId(4));      // BLASTER.SMP
            Assert.AreEqual(7, RaceAudio.SlotOfId(5));      // MISSILE.SMP
            Assert.AreEqual(8, RaceAudio.SlotOfId(6));      // BONUSCOL.SMP
            Assert.AreEqual(11, RaceAudio.SlotOfId(7));     // MINEDROP.SMP
            Assert.AreEqual(13, RaceAudio.SlotOfId(8));     // WATERHIT.SMP
            Assert.AreEqual(14, RaceAudio.SlotOfId(9));     // EXPLOSN.SMP
            Assert.AreEqual(15, RaceAudio.SlotOfId(10));    // LASERHIT.SMP
            Assert.AreEqual(16, RaceAudio.SlotOfId(11));    // DISRUPTR.SMP
            Assert.AreEqual(17, RaceAudio.SlotOfId(12));    // ENGSTART.SMP
            Assert.AreEqual(19, RaceAudio.SlotOfId(13));    // BOMBER.SMP
            Assert.AreEqual(20, RaceAudio.SlotOfId(14));    // SCRAMBLE.SMP
            Assert.AreEqual(21, RaceAudio.SlotOfId(15));    // HYPERNEU.SMP
            Assert.AreEqual(22, RaceAudio.SlotOfId(16));    // AMBLER.SMP

            // id 0 is "slot free", and the table has no 17th entry (its neighbour is the next table)
            Assert.AreEqual(-1, RaceAudio.SlotOfId(0));
            Assert.AreEqual(-1, RaceAudio.SlotOfId(17));
        }

        /// <summary>
        /// `FUN_00021f87`: the magnitudes are sorted and the largest plus a quarter of the other two is
        /// returned - the game's approximation of a length, which the 0x11df0 cut-off is calibrated to.
        /// </summary>
        [Test]
        public void TheDistanceIsTheOriginalsApproximation()
        {
            Assert.AreEqual(0, RaceAudio.Distance(0, 0, 0));
            Assert.AreEqual(0x100, RaceAudio.Distance(0x100, 0, 0));
            Assert.AreEqual(0x100, RaceAudio.Distance(-0x100, 0, 0));          // magnitudes only
            Assert.AreEqual(0x80 + (0x40 >> 2), RaceAudio.Distance(0, 0x40, 0x80));
            Assert.AreEqual(0x1800, RaceAudio.Distance(0x1000, 0x1000, 0x1000));   // max + (two others >> 2)
            Assert.AreEqual(0x11DF0, RaceAudio.Distance(0x11DF0, 0, 0));
        }

        /// <summary>
        /// `FUN_0004b769`: `0x7fff * (0x11df0 - d) / 0x11df0`; at 0 the original takes the branch that
        /// plays without a volume, i.e. full, and past the cut-off `FUN_0004b4db` does not play at all.
        /// </summary>
        [Test]
        public void TheVolumeIsLinearToTheCutOff()
        {
            Assert.AreEqual(1f, RaceAudio.VolumeAt(0), 1e-6f);
            Assert.AreEqual(1f, RaceAudio.VolumeAt(-5), 1e-6f);
            Assert.AreEqual(0.5f, RaceAudio.VolumeAt(RaceAudio.MaxDistance / 2), 1e-4f);
            Assert.AreEqual(0.75f, RaceAudio.VolumeAt(RaceAudio.MaxDistance / 4), 1e-4f);
            Assert.AreEqual(0f, RaceAudio.VolumeAt(RaceAudio.MaxDistance), 1e-6f);
            Assert.AreEqual(0f, RaceAudio.VolumeAt(RaceAudio.MaxDistance + 1), 1e-6f);
        }

        /// <summary>
        /// The two ways `FUN_0004b4db` reaches the empty distance (`0x4b61e`) and thus full volume:
        /// `mode = 0` (`0x4b5ad`, the countdown's ENGSTART), and - at a race's listener mode 1 - a
        /// voice whose object is one of the listener's own (`0x4b5c1`, `0x4b5ca`).  That second case
        /// is the player's own blaster, hull hits, scrapes and pickups: the machine plays them
        /// unattenuated, so the port must not drop them.  A mode-2 voice carries its own position and
        /// so is never "own", and with listener mode 0 the listener is a point that no object can be.
        /// </summary>
        [Test]
        public void AnOwnCraftVoicePlaysAtFullVolume()
        {
            const int craft = 0x6cc, other = 0x570;

            // measured in a race: BLASTER/SCRAPE2/BONUSCOL arrive with obj = 0x6cc, the craft the
            // listener block names (obj1), and LASERHIT arrives with other crafts' handles
            Assert.IsTrue(RaceAudio.PlaysUnattenuated(1, craft, 1, craft, 0));
            Assert.IsTrue(RaceAudio.PlaysUnattenuated(1, craft, 1, other, craft));
            Assert.IsFalse(RaceAudio.PlaysUnattenuated(1, other, 1, craft, 0));

            // the countdown's ENGSTART: mode 0, no object, no position
            Assert.IsTrue(RaceAudio.PlaysUnattenuated(0, 0, 0, 0, 0));
            Assert.IsTrue(RaceAudio.PlaysUnattenuated(0, 0, 1, craft, 0));

            // a mode-2 CRASH carries its position (0x5098d), so the own-object test does not apply
            Assert.IsFalse(RaceAudio.PlaysUnattenuated(2, craft, 1, craft, 0));

            // listener mode 0: the listener is the stored point, so no voice is the listener's own
            Assert.IsFalse(RaceAudio.PlaysUnattenuated(1, craft, 0, craft, 0));
        }

        /// <summary>
        /// The four samples that go straight to the driver (`FUN_0004b840`, `FUN_0004b975`,
        /// `FUN_0004b99d`, `FUN_0004b86d`) are not in the id table, so the port must look for them in
        /// the play block as well.
        /// </summary>
        [Test]
        public void TheDirectSlotsAreTheOnesTheVoiceTableCannotShow()
        {
            foreach (int slot in RaceAudio.DirectSlots)
                for (int id = 1; id <= 16; id++)
                    Assert.AreNotEqual(slot, RaceAudio.SlotOfId(id), "slot " + slot + " is in the id table");

            CollectionAssert.AreEquivalent(new[] { 2, 12, 18, 23 }, RaceAudio.DirectSlots);
        }

        /// <summary>
        /// The engine slot's +0x10 is the touched-this-frame counter (FUN_0004b86d increments it,
        /// FUN_0004b498 clears it after the play pass); FUN_0004b4db stops a loop and clears the slot
        /// when its object is set and +0x10 is zero.  +0x0c is never read.
        /// </summary>
        [Test]
        public void AnEngineSlotIsOnlyActiveWhileTouchedThisFrame()
        {
            Assert.IsTrue(RaceAudio.EngineActive(true, true, 2, 0x6cc, 1));
            Assert.IsTrue(RaceAudio.EngineActive(true, true, 1, 0x6cc, 3));
            Assert.IsFalse(RaceAudio.EngineActive(true, true, 2, 0x6cc, 0), "the stop test");
            Assert.IsFalse(RaceAudio.EngineActive(true, true, 2, 0, 1), "no craft on the slot");
            Assert.IsFalse(RaceAudio.EngineActive(false, true, 2, 0x6cc, 1));
            Assert.IsFalse(RaceAudio.EngineActive(true, false, 2, 0x6cc, 1));
            Assert.IsFalse(RaceAudio.EngineActive(true, true, 0, 0x6cc, 1));
        }
    }
}
