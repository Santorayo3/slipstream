using NUnit.Framework;
using Slipstream.Game;

namespace Slipstream.Tests
{
    /// <summary>
    /// The race music theme selector (0x590dc..0x5916b) and the front-end sound tables
    /// (SELECT.SMP, REFINERY.SMP, and the vehicle panel's 0x45842 per-craft samples).
    /// </summary>
    public class FrontEndSoundTests
    {
        [Test]
        public void TheRaceThemeIsTheRankThemeOfTheChosenSong()
        {
            // 0x590f8: EAX = [rank*4 + 0x59112] -> theme index; 0x59105: [0x59326 + 4*song]
            Assert.AreEqual(0x3D, RaceMusic.ThemeFor(0, 1));   // INGAME2 rank 1 -> index 3
            Assert.AreEqual(0x3D, RaceMusic.ThemeFor(1, 2));   // INGAME3 rank 2 -> index 2
            Assert.AreEqual(0x3D, RaceMusic.ThemeFor(2, 9));   // INGAME4 rank 9 -> index 3
            Assert.AreEqual(0x3B, RaceMusic.ThemeFor(3, 4));   // INGAME6 rank 4 -> index 3

            // finished (bit 15) or rank 0 takes the second entry [theme + 4] at 0x5913e;
            // INGAME6's second entry is 0x3D, the other three songs' is 0x3C
            int[] defaultTheme = { 0x3C, 0x3C, 0x3C, 0x3D };
            for (int song = 0; song < 4; song++)
            {
                Assert.AreEqual(defaultTheme[song], RaceMusic.ThemeFor(song, 0, finished: true));
                Assert.AreEqual(defaultTheme[song], RaceMusic.ThemeFor(song, 1, finished: true));
                Assert.AreEqual(defaultTheme[song], RaceMusic.ThemeFor(song, 0));
            }
        }

        [Test]
        public void TheBranchIdHasTheDriversHighBit()
        {
            // FUN_000624f2 ORs 0x80 into the theme value before jumping
            Assert.AreEqual(0xBE, RaceMusic.BranchId(0x3E));
            Assert.AreEqual(0xBF, RaceMusic.BranchId(0x3F));
            Assert.AreEqual(0xBB, RaceMusic.BranchId(0x3B));
            Assert.AreEqual(0xBC, RaceMusic.BranchId(0x3C));
            Assert.AreEqual(0xBD, RaceMusic.BranchId(0x3D));
        }

        [Test]
        public void TheVehiclePanelSampleIsTheZonesEntryInThe0x45842Table()
        {
            CollectionAssert.AreEqual(new[]
            {
                "em47.smp", "em50.smp", "em49.smp", "ef45.smp", "em51.smp",
                "em52.smp", "em48.smp", "ef43.smp", "ef44.smp", "em53.smp",
            }, new[]
            {
                VehicleView.PanelSample(1), VehicleView.PanelSample(2), VehicleView.PanelSample(3),
                VehicleView.PanelSample(4), VehicleView.PanelSample(5), VehicleView.PanelSample(6),
                VehicleView.PanelSample(7), VehicleView.PanelSample(8), VehicleView.PanelSample(9),
                VehicleView.PanelSample(10),
            });
            Assert.IsNull(VehicleView.PanelSample(0));
            Assert.IsNull(VehicleView.PanelSample(11));
        }

        [Test]
        public void TheFrontEndSampleIdsAreTheArchiveNames()
        {
            Assert.AreEqual("select.smp", FrontEndAudio.SelectId);
            Assert.AreEqual("refinery.smp", FrontEndAudio.StudioLogoId);
        }
    }
}
