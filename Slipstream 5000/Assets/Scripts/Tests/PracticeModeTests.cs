// The Practice race configuration: mode 0x11, one driver record, and the showroom's craft
// carried as the vehicle word FUN_00058448's AX reaches FUN_0005854F with
// (docs/formats/race-config.md, "Where the setup begins").
using NUnit.Framework;
using Slipstream.Sim;

namespace Slipstream.Tests
{
    public class PracticeModeTests
    {
        [Test]
        public void ThePracticeConfigIsOnePlayerPracticeWithTheShowroomCraft()
        {
            var race = RaceConfig.Practice(6, 3);

            Assert.AreEqual(RaceBootMode.Practice, race.Mode);
            Assert.AreEqual(0x11, race.ModeWord);
            Assert.AreEqual(6, race.TrackId);
            Assert.AreEqual(0, race.TrackRow);
            Assert.AreEqual(3, race.Vehicle, "the showroom's craft");
            Assert.IsFalse(race.TwoPlayer);
            Assert.IsFalse(race.Loadout.Supplied, "Practice has no garage to write a loadout");
            Assert.AreEqual(0, race.Field);

            var fixture = RaceConfig.Track(RaceBootMode.Practice, 6, RaceLoadout.None);
            Assert.AreEqual(RaceBootMode.Practice, fixture.Mode);
            Assert.AreEqual(0, fixture.Vehicle, "0 keeps the fixture's own craft");

            Assert.Throws<System.ArgumentOutOfRangeException>(() => RaceConfig.Practice(0, 3));
            Assert.Throws<System.ArgumentOutOfRangeException>(() => RaceConfig.Practice(11, 3));
            Assert.Throws<System.ArgumentOutOfRangeException>(() => RaceConfig.Practice(6, 11));
            Assert.Throws<System.ArgumentOutOfRangeException>(() => RaceConfig.Practice(6, -1));
        }
    }
}
