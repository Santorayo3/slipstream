// The Championship series rules between races (FUN_000561cf, 0x55DAD..0x55DD7 and 0x54E0F): the
// points and prize tables, the standing order with its tie rule, the reversed grid and the series
// lengths (docs/formats/results.md section 1.4).
using NUnit.Framework;
using Slipstream.Sim;

namespace Slipstream.Tests
{
    public class ChampionshipSeriesTests
    {
        static DriverRecordTable Race(int[] ranks, int player = 0)
        {
            var table = new DriverRecordTable { Count = 10 };
            for (int r = 0; r < 10; r++)
            {
                table.SetVehicleType(r, r + 1);
                table.SetPlayerSlot(r, (ushort)(r == player ? 0 : 2));
                table.SetAiClass(r, r == player ? 3u : (uint)(r % 4));
                table.SetCash(r, 750);
                table.SetPoints(r, 0);
                table.SetRank(r, (ushort)ranks[r]);
                table.SetFinished(r, true);
            }
            return table;
        }

        [Test]
        public void TheSeriesLengthsAndRoundTracksAreTheOriginalTables()
        {
            Assert.AreEqual(6, ChampionshipSeries.SeriesLengthForDifficulty(0));
            Assert.AreEqual(8, ChampionshipSeries.SeriesLengthForDifficulty(1));
            Assert.AreEqual(10, ChampionshipSeries.SeriesLengthForDifficulty(2));
            Assert.AreEqual(10, ChampionshipSeries.SeriesLengthForDifficulty(9), "out of range clamps to the last length");

            Assert.AreEqual(8, ChampionshipSeries.NewGame(3).SeriesLength, "the shipped difficulty is 1");
            Assert.AreEqual(1, ChampionshipSeries.NewGame(3).Round);
            Assert.AreEqual(750, ChampionshipSeries.NewGame(3).Loadout.Cash);
            Assert.AreEqual(-1, ChampionshipSeries.NewGame(3).Loadout.LeftWeapon);
            Assert.IsFalse(ChampionshipSeries.NewGame(3).RosterKnown);

            var rounds = new[] { 6, 1, 7, 8, 4, 9, 5, 2, 3, 10 };
            for (int round = 1; round <= 10; round++)
                Assert.AreEqual(rounds[round - 1], ChampionshipSeries.TrackOfRound(round), "round " + round);
            Assert.AreEqual(0, ChampionshipSeries.TrackOfRound(0));
            Assert.AreEqual(0, ChampionshipSeries.TrackOfRound(11));
        }

        [Test]
        public void ThePointsStepAwardsRankPointsAndPrizeAndReversesTheGridNextRound()
        {
            // ranks assigned in reverse record order: the player (record 0) finishes last,
            // record 9 wins
            var ranks = new[] { 10, 9, 8, 7, 6, 5, 4, 3, 2, 1 };
            var table = Race(ranks);
            var series = ChampionshipSeries.NewGame(3);
            series.ApplyRaceResult(table);

            Assert.IsTrue(series.RosterKnown);
            for (int r = 0; r < 10; r++)
            {
                int rank = ranks[r];
                Assert.AreEqual(ChampionshipSeries.PointsByRank[rank - 1], series.Entries[r].Points,
                    "points at record " + r);
                Assert.AreEqual(750 + ChampionshipSeries.PrizeByRank[rank - 1], series.Entries[r].Cash,
                    "cash at record " + r);
                Assert.AreEqual(rank, series.Entries[r].Grid, "finishing rank kept until the grid reversal");
                Assert.AreEqual(r + 1, series.Entries[r].VehicleType);
                Assert.AreEqual(r == 0 ? 0 : 2, series.Entries[r].PlayerSlot);
                Assert.AreEqual(r == 0 ? 3 : r % 4, series.Entries[r].AiClass);
            }

            // record 9 won: 10 points, first; record 8 second with 6 points, ...
            Assert.AreEqual(1, series.Entries[9].Standing);
            Assert.AreEqual(2, series.Entries[8].Standing);
            Assert.AreEqual(3, series.Entries[7].Standing);
            Assert.AreEqual(4, series.Entries[6].Standing);
            Assert.AreEqual(5, series.Entries[5].Standing);
            Assert.AreEqual(6, series.Entries[4].Standing);

            // records 0..3 all scored zero; on equal points the later record wins the signed
            // CMP/JL tie (FUN_000561cf at 0x5621e), so they stand 7..10 in reverse record order.
            Assert.AreEqual(7, series.Entries[3].Standing);
            Assert.AreEqual(8, series.Entries[2].Standing);
            Assert.AreEqual(9, series.Entries[1].Standing);
            Assert.AreEqual(10, series.Entries[0].Standing);

            var rows = series.Standings();
            Assert.AreEqual(10, rows.Count);
            for (int i = 0; i < rows.Count; i++)
            {
                Assert.AreEqual(i + 1, rows[i].Place);
                Assert.AreEqual(i + 1, series.Entries[rows[i].Record].Standing);
            }
            Assert.AreEqual("Ted 'Malibu' Beech", rows[0].Name);
            Assert.AreEqual(10, rows[0].Points);
            Assert.IsTrue(rows[0].Ai);

            series.AdvanceRound();
            Assert.AreEqual(2, series.Round);
            for (int r = 0; r < 10; r++)
                Assert.AreEqual(0x0B - ranks[r], series.Entries[r].Grid, "grid at record " + r);
        }

        [Test]
        public void ThePlayerLoadoutAndVehicleAreReadBackFromTheFinishedRecords()
        {
            var ranks = new[] { 3, 4, 5, 6, 7, 8, 9, 10, 2, 1 };
            var table = Race(ranks);
            table.SetVehicleType(0, 7);                 // the player's craft
            table.SetWeaponId(0, 1, 2);                // left pod weapon id
            table.SetWeaponLevel(0, 1, 5);             // left rounds
            table.SetWeaponId(0, 2, -1);               // right pod empty
            table.SetWeaponLevel(0, 2, 0);
            table.SetTurboIndex(0, 3);
            table.SetSystemsMask(0, 5);                // Charger | Loader

            var series = ChampionshipSeries.NewGame(0);
            series.ApplyRaceResult(table);

            Assert.AreEqual(7, series.PlayerVehicle);
            Assert.IsTrue(series.Loadout.Supplied);
            Assert.AreEqual(2, series.Loadout.LeftWeapon);
            Assert.AreEqual(5, series.Loadout.LeftAmmo);
            Assert.AreEqual(-1, series.Loadout.RightWeapon);
            Assert.AreEqual(0, series.Loadout.RightAmmo);
            Assert.AreEqual(3, series.Loadout.Turbo);
            Assert.AreEqual(5, series.Loadout.Systems);
            Assert.AreEqual(750 + ChampionshipSeries.PrizeByRank[ranks[0] - 1], series.Loadout.Cash);
        }

        [Test]
        public void AnUnfinishedRecordScoresNothingButStillTakesAPlace()
        {
            var ranks = new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 };
            var table = Race(ranks);
            table.SetFinished(0, false);
            var series = ChampionshipSeries.NewGame(0);
            series.ApplyRaceResult(table);

            Assert.AreEqual(0, series.Entries[0].Points);
            Assert.AreEqual(750, series.Entries[0].Cash);
            Assert.GreaterOrEqual(series.Entries[0].Standing, 1);
            Assert.LessOrEqual(series.Entries[0].Standing, 10);
        }
    }
}
