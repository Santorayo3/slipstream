// The split-screen two-player race's own rules: the two camera viewports of FUN_00044812
// (docs/race-screen.md section 4), the two player records of FUN_00058448 (+0x02 = 0 / 1),
// the two-player HUD's console rows, and the per-player lookups the second camera, HUD and
// sight read.
using System;
using NUnit.Framework;
using Slipstream.Game;
using Slipstream.Sim;
using UnityEngine;

namespace Slipstream.Tests
{
    public class SplitScreenTests
    {
        static void Put(byte[] raw, int offset, int value)
        {
            raw[offset] = (byte)value;
            raw[offset + 1] = (byte)(value >> 8);
            raw[offset + 2] = (byte)(value >> 16);
            raw[offset + 3] = (byte)(value >> 24);
        }

        [Test]
        public void TheTwoViewportsAreTheUpperAndLowerHalves()
        {
            // FUN_00044812: columns 4..0x13B always; two players P1 rows 0..0x57, P2 rows 0x65..0xBB
            Assert.AreEqual(new Rect(0f, 0f, 1f, 1f), RaceCamera.ViewportRect(false, 1),
                            "one player keeps the whole screen");
            Assert.AreEqual(new Rect(0f, 0f, 1f, 1f), RaceCamera.ViewportRect(false, 2));

            Rect top = RaceCamera.ViewportRect(true, 1);
            Assert.AreEqual(4f / 320f, top.x, 1e-6f);
            Assert.AreEqual(312f / 320f, top.width, 1e-6f);
            Assert.AreEqual(1f - 88f / 200f, top.y, 1e-6f, "rows 0..87 end above row 88");
            Assert.AreEqual(88f / 200f, top.height, 1e-6f);

            Rect bottom = RaceCamera.ViewportRect(true, 2);
            Assert.AreEqual(1f - 188f / 200f, bottom.y, 1e-6f, "rows 101..187 start 13 rows below P1's");
            Assert.AreEqual(87f / 200f, bottom.height, 1e-6f);
            Assert.AreEqual(top.x, bottom.x, 1e-6f);
            Assert.AreEqual(top.width, bottom.width, 1e-6f);

            // the 13 rows between the views are nobody's camera: 0x58..0x64
            double gap = (top.yMin - bottom.yMax) * 200.0;
            Assert.AreEqual(13.0, gap, 1e-3);
        }

        [Test]
        public void TheTwoPlayerConsoleSitsUnderEachViewport()
        {
            // FUN_0004429D blits CONS_BH<n> at (4, y1 + 1), 12 rows tall under CONS_TH<n>'s 8 rows;
            // the second player's block ends on the screen's last row, the first player's ends 100
            // rows above the bottom - the split the viewports leave (rows 88..100)
            float p1Bottom = RaceHud.ScreenHeight - (RaceHud.SplitTopY1 + 13f);
            float p2Bottom = RaceHud.ScreenHeight - (RaceHud.SplitBottomY1 + 13f);
            Assert.AreEqual(100f, p1Bottom, 1e-4f);
            Assert.AreEqual(0f, p2Bottom, 1e-4f);
            Assert.AreEqual(RaceHud.SplitConsoleHeight, RaceHud.SplitConsoleTopHeight + RaceHud.SplitConsoleBottomHeight);
            // the block is 20 rows: 8 top + 12 bottom, rows 80..99 for player 1, 180..199 for player 2
            Assert.AreEqual(20f, RaceHud.SplitConsoleHeight, 1e-4f);
            Assert.AreEqual(RaceHud.SplitTopY1 - 7f, p1Bottom - RaceHud.SplitConsoleHeight, 1e-4f);
        }

        [Test]
        public void TheSecondPlayerIsTheRecordMarkedOne()
        {
            // the loader at 0x588BC keeps +0x02 == 0 in [0x543DD] and +0x02 == 1 in [0x543DF]
            var drivers = new DriverRecordTable();
            drivers.Count = 10;
            for (int r = 0; r < 10; r++)
                drivers.Raw[r * DriverRecordTable.Stride + 2] = 2;          // the AI records
            drivers.Raw[0 * DriverRecordTable.Stride + 2] = 0;
            drivers.Raw[1 * DriverRecordTable.Stride + 2] = 1;

            Assert.AreEqual(0, drivers.PlayerSlot(0));
            Assert.AreEqual(1, drivers.PlayerSlot(1));
            Assert.AreEqual(2, drivers.PlayerSlot(2));
            Assert.AreEqual(0, drivers.FindPlayerRecord(1));
            Assert.AreEqual(1, drivers.FindPlayerRecord(2));

            drivers.Count = 1;                                               // one player: no second record
            Assert.AreEqual(-1, drivers.FindPlayerRecord(2));
        }

        [Test]
        public void TheSecondPlayersWeaponComesFromTheSecondRecord()
        {
            // 0x522C0 reads the vehicle block's type and then the *owner's* driver record for the
            // two weapon slots (0x52265: dword[record + 0x32] / +0x36)
            var state = new RaceState();
            state.Drivers.Count = 10;
            state.Drivers.Raw[1 * DriverRecordTable.Stride + 2] = 1;        // record 1 = player 2
            Put(state.Drivers.Raw, 0 * DriverRecordTable.Stride + 0x32, 5);  // player 1: Seeker
            Put(state.Drivers.Raw, 1 * DriverRecordTable.Stride + 0x32, 7);  // player 2: Scrambler
            Put(state.Drivers.Raw, 0 * DriverRecordTable.Stride + 0x1A, EntityRecordTable.HandleOf(10));
            Put(state.Drivers.Raw, 1 * DriverRecordTable.Stride + 0x1A, EntityRecordTable.HandleOf(9));
            state.Entities.Raw[9 * EntityRecordTable.Stride + 0x74] = 1;
            state.Entities.Raw[10 * EntityRecordTable.Stride + 0x74] = 1;

            Assert.AreEqual(5, RaceSight.WeaponId(state, 10), "player 1's record");
            Assert.AreEqual(7, RaceSight.WeaponId(state, 9), "player 2's record");
            Assert.AreEqual(1, RaceSight.DriverRecordOfEntity(state, 9));
            Assert.AreEqual(0, RaceSight.DriverRecordOfEntity(state, 10));
        }

        [Test]
        public void TheSplitScreenConfigIsTheTwoPlayersRace()
        {
            var loadout = new RaceLoadout(3, 4, 5, 6, 1, 3, 3000);
            var race = RaceConfig.SplitScreen(RaceBootMode.SingleRace, 6, 8, 3, loadout, loadout);

            Assert.IsTrue(race.TwoPlayer);
            Assert.AreEqual(RaceBootMode.SingleRace, race.Mode);
            Assert.AreEqual(6, race.TrackId);
            Assert.AreEqual(8, race.Vehicle);
            Assert.AreEqual(3, race.SecondVehicle);
            Assert.AreEqual(10, race.Field, "a full field unless Head to Head is chosen");
            Assert.IsTrue(race.Loadout.Supplied);
            Assert.IsTrue(race.SecondLoadout.Supplied);
            Assert.IsFalse(RaceConfig.Track(RaceBootMode.SingleRace, 6).TwoPlayer);

            var headToHead = RaceConfig.SplitScreen(RaceBootMode.SingleRace, 2, 1, 2,
                                                    RaceLoadout.None, RaceLoadout.None, 2);
            Assert.AreEqual(2, headToHead.Field);

            // the second showroom refuses the first player's craft, and two players is mode 0x12
            Assert.Throws<ArgumentException>(() =>
                RaceConfig.SplitScreen(RaceBootMode.SingleRace, 6, 5, 5, RaceLoadout.None, RaceLoadout.None));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                RaceConfig.SplitScreen(RaceBootMode.Practice, 6, 1, 2, RaceLoadout.None, RaceLoadout.None));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                RaceConfig.SplitScreen(RaceBootMode.SingleRace, 6, 1, 2, RaceLoadout.None, RaceLoadout.None, 3));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                RaceConfig.SplitScreen(RaceBootMode.SingleRace, 6, 0, 2, RaceLoadout.None, RaceLoadout.None));
        }
    }
}
